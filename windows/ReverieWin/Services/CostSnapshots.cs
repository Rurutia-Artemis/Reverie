using System.Buffers;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ReverieWin.Services;

// Row indexes stay local to a single file. Pricing tiers apply to one request, never
// the sum of all tokens for that day. Evidence is a digest, not session text or an ID.
internal readonly record struct CostCharge(int Row, string? Evidence, int Input, int Write, int Read, int Output, double Usd)
{
    internal void AddTo(CostRow row)
    {
        row.Input += Input;
        row.CacheWrite += Write;
        row.CacheRead += Read;
        row.Output += Output;
        row.Usd += Usd;
        row.Requests++;
    }
}

public sealed partial class CostScanner
{
    private static string RequestDigest(string value) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string Digest(IncrementalHash hash) => Convert.ToBase64String(hash.GetCurrentHash());

    // A complete-line prefix identifies each JSONL request. It is captured while
    // parsing those exact bytes, so no second comparison of two live files can
    // invalidate a saved deduction. Once copies diverge their subsequent records
    // have independent prefixes, even if their token counts later match again.
    private static void Publish(CostCache cache, CostScanResult result)
    {
        var claimed = new HashSet<(CostProvider, string, string)>();
        var totals = new Dictionary<(CostProvider, string, int), CostRow>();
        foreach (var (path, file) in cache.Files.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (file.LatestCodex is { } reading && (result.LatestCodex == null || reading.At > result.LatestCodex.At))
                result.LatestCodex = reading;
            var basename = Path.GetFileName(path).ToUpperInvariant();
            foreach (var charge in file.Charges)
            {
                var source = file.Rows[charge.Row];
                // Antigravity exposes a request ID spanning multiple databases.
                // Anonymous requests are independent even with identical usage.
                var scope = source.Provider == CostProvider.Antigravity ? "" : basename;
                if (charge.Evidence is string key && !claimed.Add((source.Provider, scope, key))) continue;
                var group = (source.Provider, source.Model, source.Day);
                if (!totals.TryGetValue(group, out var row))
                {
                    row = new CostRow { Day = source.Day, Model = source.Model, Provider = source.Provider };
                    totals.Add(group, row);
                }
                charge.AddTo(row);
            }
        }
        foreach (var row in totals.Values)
        {
            if (row.Usd > 0) result.Rows.Add(row);
            else result.UnpricedTokens.Add(row);
        }
    }

    private static void HashThrough(FileStream stream, long length, IncrementalHash hash, byte[] buffer)
    {
        while (length > 0)
        {
            int size = (int)Math.Min(length, buffer.Length);
            stream.ReadExactly(buffer, 0, size);
            hash.AppendData(buffer, 0, size);
            length -= size;
        }
    }

    private static FileStream OpenSnapshot(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);

    internal static void ScanJsonl(FileInfo fi, CostProvider provider, string root, CostCache cache,
        ref bool unpricedAny, Action? beforeCommit = null)
    {
        fi.Refresh();
        var size = fi.Length;
        var ticks = fi.LastWriteTimeUtc.Ticks;
        var created = fi.CreationTimeUtc.Ticks;
        cache.Files.TryGetValue(fi.FullName, out var previous);
        if (previous != null && previous.Size == size && previous.WriteTicks == ticks &&
            previous.CreatedTicks == created && previous.PrefixDigest != null) return;

        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            using var stream = OpenSnapshot(fi.FullName);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            // Never mutate published rows or offsets before the read succeeds.
            CostFileState next = new() { Root = root, PrefixDigest = Digest(hash) };
            if (previous is { Parsed: > 0, WriteTicks: >= 0, PrefixDigest: not null } &&
                size > previous.Size && previous.Parsed <= previous.Size && previous.CreatedTicks == created)
            {
                HashThrough(stream, previous.Parsed, hash, buffer);
                if (Digest(hash) == previous.PrefixDigest)
                    next = previous.Fork();
                else
                {
                    // Rewrite followed by growth, not a valid append.
                    hash.GetHashAndReset();
                    stream.Position = 0;
                }
            }

            bool unpriced = false;
            ReadLines(stream, size, hash, buffer, provider, next, ref unpriced);
            beforeCommit?.Invoke();
            fi.Refresh();
            if (fi.CreationTimeUtc.Ticks != created) return;
            if (fi.Length != size || fi.LastWriteTimeUtc.Ticks != ticks)
            {
                var currentLength = fi.Length;
                var currentTime = fi.LastWriteTimeUtc.Ticks;
                if (currentLength <= size) return;
                // An active writer may append during a scan. Only keep the complete
                // lines from the original snapshot if that prefix still verifies.
                using var current = OpenSnapshot(fi.FullName);
                using var check = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                HashThrough(current, next.Parsed, check, buffer);
                fi.Refresh();
                if (Digest(check) != next.PrefixDigest || fi.Length != currentLength ||
                    fi.CreationTimeUtc.Ticks != created || fi.LastWriteTimeUtc.Ticks != currentTime) return;
            }
            next.Size = size;
            next.WriteTicks = ticks;
            next.CreatedTicks = created;
            if (previous == null) cache.Files[fi.FullName] = next;
            else previous.Commit(next);
            unpricedAny |= unpriced;
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }

    private static void ReadLines(FileStream stream, long end, IncrementalHash hash, byte[] buffer,
        CostProvider provider, CostFileState next, ref bool unpriced)
    {
        var seen = new HashSet<string>(next.Seen, StringComparer.Ordinal);
        var pending = new LongLine();
        while (stream.Position < end)
        {
            long start = stream.Position;
            int count = (int)Math.Min(end - start, buffer.Length);
            stream.ReadExactly(buffer, 0, count);
            int last = Array.LastIndexOf(buffer, (byte)'\n', count - 1, count);
            int from = 0;
            while (from <= last)
            {
                int newline = Array.IndexOf(buffer, (byte)'\n', from, count - from);
                hash.AppendData(buffer, from, newline - from + 1);
                ReadOnlyMemory<byte> line = buffer.AsMemory(from, newline - from);
                if (pending.HasBytes) line = pending.Finish(line.Span);
                if (next.Parsed == 0 && line.Span.StartsWith(Encoding.UTF8.Preamble))
                    line = line[Encoding.UTF8.Preamble.Length..];
                ParseLine(line, provider, next, seen, hash, ref unpriced);
                from = newline + 1;
                next.Parsed = start + from;
            }
            // The line fragment at EOF is deliberately absent from the saved
            // fingerprint and offset. The next refresh rereads it in full.
            if (last >= 0) next.PrefixDigest = Digest(hash);
            if (from < count && stream.Position < end)
            {
                hash.AppendData(buffer, from, count - from);
                pending.Append(buffer.AsSpan(from, count - from));
            }
        }
    }

    // Large media payloads often share a line with token counts. Keep their bytes
    // in the fingerprint but bound the parser's working set by eliding very long
    // string contents. A string over 64 KiB cannot be a supported model or ID.
    private sealed class LongLine
    {
        private const int MaxKept = 16 << 20;
        private readonly MemoryStream data = new();
        private int quote = -1;
        private bool escaped, elide, overflow;
        internal bool HasBytes => data.Length > 0 || overflow;

        internal void Append(ReadOnlySpan<byte> bytes)
        {
            foreach (byte b in bytes)
            {
                if (overflow) return;
                if (quote < 0)
                {
                    if (b == '"') quote = (int)data.Length;
                }
                else if (escaped) escaped = false;
                else if (b == '\\') escaped = true;
                else if (b == '"')
                {
                    quote = -1;
                    elide = false;
                }
                if (quote >= 0 && !elide && data.Length - quote > 65536)
                {
                    data.SetLength(quote + 1);
                    elide = true;
                }
                if (elide) continue;
                if (data.Length == MaxKept) { overflow = true; return; }
                data.WriteByte(b);
            }
        }

        internal ReadOnlyMemory<byte> Finish(ReadOnlySpan<byte> bytes)
        {
            Append(bytes);
            var line = overflow ? ReadOnlyMemory<byte>.Empty : data.GetBuffer().AsMemory(0, (int)data.Length);
            data.SetLength(0);
            quote = -1;
            escaped = elide = overflow = false;
            return line;
        }
    }
}
