#if CALIBRATION
using System.IO;
using System.Text;
using System.Text.Json;

namespace ReverieWin.Services;

public sealed partial class CostScanner
{
    // Synthetic, isolated sources only. No scanner instance, account, network or shared cache.
    internal static void CheckSpendCopies(string folder)
    {
        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("Spend snapshot: " + name);
        }
        static string Claude(string id, int input) =>
            "{\"timestamp\":\"2026-12-22T10:00:00Z\",\"requestId\":\"fixture-private-" + id +
            "\",\"message\":{\"model\":\"claude-sonnet-5-5\",\"usage\":{\"input_tokens\":" + input + "}}}\n";
        const string codex = """{"type":"turn_context","payload":{"model":"gpt-6.3-astra"}}""" + "\n";
        static string Tokens(int counter) =>
            "{\"timestamp\":\"2026-12-22T10:00:00Z\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"info\":{\"total_token_usage\":{\"total_tokens\":" +
            counter + "},\"last_token_usage\":{\"input_tokens\":100,\"output_tokens\":20}}}}\n";
        static (long Tokens, int Requests) Total(CostCache ledger)
        {
            var result = new CostScanResult();
            Publish(ledger, result);
            return (result.Rows.Sum(r => r.Tokens), result.Rows.Sum(r => r.Requests));
        }
        var root = Directory.CreateDirectory(Path.Combine(folder, "copy-check-" + Guid.NewGuid().ToString("N"))).FullName;
        var keys = new[] { "active", "archive", "other" }
            .Select(x => Path.Combine(Directory.CreateDirectory(Path.Combine(root, x)).FullName, "session.jsonl")).ToArray();
        var a = keys[0]; var b = keys[1]; var c = keys[2];
        var dbA = Path.ChangeExtension(a, ".db");
        var dbB = Path.ChangeExtension(b, ".db");
        try
        {
            var cache = new CostCache();
            bool unknown = false;
            void Scan(string path, CostProvider kind = CostProvider.Claude, Action? beforeCommit = null) =>
                ScanJsonl(new FileInfo(path), kind, Path.GetDirectoryName(path)!, cache, ref unknown, beforeCommit);
            var first = Claude("a", 10);
            var second = Claude("b", 20);
            File.WriteAllText(a, first);
            File.Copy(a, b);
            Scan(a); Scan(b);
            Check(Total(cache) == (10, 1), "identical copies count once");
            string saved = JsonSerializer.Serialize(cache, CacheJson);
            Check(!saved.Contains("fixture-private-"), "request identifiers stay private");
            cache = JsonSerializer.Deserialize<CostCache>(saved, CacheJson)!;
            Check(cache.Compatible && Total(cache) == (10, 1), "snapshot round trip");
            cache.Files.Remove(a);
            Check(Total(cache) == (10, 1), "remaining copy takes over");
            Scan(a);
            File.AppendAllText(b, second + Claude("c", 30));
            File.AppendAllText(a, second + Claude("d", 40));
            File.WriteAllText(c, first + second + Claude("c", 30) + Claude("e", 50));
            Scan(b); Scan(a); Scan(c);
            Check(Total(cache) == (150, 5), "three forks only bill shared prefix once");
            var split = new CostScanResult();
            Publish(cache, split);
            Check(Math.Abs(split.Rows.Sum(r => r.Usd) - 0.00030) < 1e-10, "published USD amount ignores copied requests");
            cache.Files.Remove(b);
            Check(Total(cache) == (150, 5), "third fork owns missing peer's rows");
            cache.Files.Remove(c);
            File.WriteAllText(a, Claude("x", 12) + Claude("y", 23) + Claude("z", 34) + Claude("q", 45));
            Scan(a);
            Check(Total(cache) == (114, 4), "verify prefix before trusting append");
            File.WriteAllText(a, first);
            Scan(a);
            File.AppendAllText(a, second);
            Scan(a, beforeCommit: () => File.WriteAllText(a, Claude("x", 12) + second + Claude("r", 15)));
            Check(Total(cache) == (10, 1) && cache.Files[a].Parsed == first.Length, "changed prefix preserves last verified offset");
            Scan(a);
            Check(Total(cache) == (47, 3), "retry on next refresh");
            File.WriteAllText(a, first);
            Scan(a, beforeCommit: () => File.AppendAllText(a, second));
            Check(Total(cache) == (10, 1), "concurrent append commits original lines");
            Scan(a);
            Check(Total(cache) == (30, 2), "appended tail follows next refresh");
            File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddMinutes(-2));
            using (File.Open(a, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var partial = ScanSources(cache, [(CostProvider.Claude, Path.GetDirectoryName(a)!)], DateTime.MinValue, ref unknown);
                Check(partial.Rows.Sum(r => r.Tokens) == 30, "busy source retains last consistent values");
            }
            var old = cache.Files[a];
            old.Unpriced.Add("missing");
            InvalidateDynamic(cache);
            Check(old.WriteTicks == -1 && Total(cache) == (30, 2), "new prices invalidate without zeroing");
            Scan(a);
            Check(old.WriteTicks > 0 && old.Unpriced.Count == 0 && Total(cache) == (30, 2), "repriced clean snapshot");
            Check(!new CostCache { Version = 3 }.Compatible && !new CostCache { Zone = "other" }.Compatible &&
                !new CostCache { PricingVersion = "old" }.Compatible, "reject outdated cache, zone and prices");

            cache = new CostCache();
            var noPrice = codex.Replace("gpt-6.3-astra","gpt-test-no-tariff") +
                Tokens(120).Replace("\"input_tokens\":100", "\"input_tokens\":100,\"cached_input_tokens\":65,\"cache_write_input_tokens\":5");
            File.WriteAllText(a,noPrice);
            File.WriteAllText(b,noPrice);
            Scan(a, CostProvider.Codex); Scan(b, CostProvider.Codex);
            var localOnly = new CostScanResult();
            Publish(cache,localOnly);
            Check(unknown && localOnly.Rows.Count==0 && localOnly.UnpricedTokens.Single().Tokens==120 &&
                localOnly.UnpricedTokens.Single().Input==30 && !new CostCache{ Version=4 }.Compatible,
                "unpriced requests counted once without double counting cached input or exporting USD");
            unknown = false;

            cache = new CostCache();
            File.WriteAllText(a, codex + Tokens(120) + Tokens(240)[..7]);
            File.WriteAllText(b, codex + Tokens(120));
            Scan(a, CostProvider.Codex); Scan(b, CostProvider.Codex);
            Check(Total(cache) == (120, 1), "incomplete JSONL not billed");
            File.AppendAllText(a, Tokens(240)[7..] + Tokens(240));
            File.AppendAllText(b, Tokens(360));
            Scan(a, CostProvider.Codex); Scan(b, CostProvider.Codex);
            Check(Total(cache) == (360, 3) && cache.Files[a].RepeatedUsage == 1, "Codex cumulative counter per fork");
            cache = new CostCache();
            var padded = first.Replace("\"message\":", "\"content\":\"" + new string('z', 420_000) + "\",\"message\":");
            File.WriteAllText(a, padded + second, Encoding.UTF8);
            Scan(a);
            Check(Total(cache) == (30, 2) && cache.Files[a].Parsed == new FileInfo(a).Length, "chunk split, BOM and large payload");

            // Exercise the same lazy directory enumeration and read-only SQLite reader
            // used in production. Both stores are synthetic and under the check folder.
            static string Blob(bool identified, byte count)
            {
                var model = Encoding.UTF8.GetBytes("claude-sonnet-5-5");
                byte[] pair = [10, 10, .."request_id"u8, 18, 15, .."fixture-private"u8];
                byte[] field = identified ? [162, 1, (byte)pair.Length, ..pair] : [];
                byte[] body = [154, 1, (byte)model.Length, ..model, 34, 2, 16, count, ..field];
                return Convert.ToHexString(new byte[] { 10, (byte)body.Length }.Concat(body).ToArray());
            }
            static void WriteDb(string path, params string[] statements)
            {
                const int createAndWrite = 6;
                Check(Sqlite3.sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out var db, createAndWrite, IntPtr.Zero) == 0,
                    "open fixture database");
                try
                {
                    foreach (var sql in statements)
                    {
                        var stmt = Prepare(db, sql);
                        Check(stmt != IntPtr.Zero, "fixture SQL");
                        try { Check(Sqlite3.sqlite3_step(stmt) == Sqlite3.DONE, "write fixture"); }
                        finally { Sqlite3.sqlite3_finalize(stmt); }
                    }
                }
                finally { CloseSqlite(db); }
            }
            cache = new CostCache();
            WriteDb(dbA, "CREATE TABLE gen_metadata(idx INTEGER PRIMARY KEY, data BLOB)",
                $"INSERT INTO gen_metadata VALUES (0, x'{Blob(true,20)}'), (1, x'{Blob(false,20)}')");
            File.Copy(dbA, dbB);
            CostScanResult ScanBoth() => ScanSources(cache, [
                (CostProvider.Antigravity, Path.GetDirectoryName(dbA)!),
                (CostProvider.Antigravity, Path.GetDirectoryName(dbB)!)
            ], DateTime.MinValue, ref unknown);
            Check(ScanBoth().HasAntigravitySource && !unknown && Total(cache) == (60, 3),
                "cross-database ID dedup retains anonymous requests");
            Check(!JsonSerializer.Serialize(cache, CacheJson).Contains("fixture-private"), "no raw database request IDs");
            File.Delete(dbB);
            ScanBoth();
            Check(Total(cache) == (40, 2), "database removal");
            WriteDb(dbA, $"UPDATE gen_metadata SET data=x'{Blob(false,42)}' WHERE idx=1");
            File.SetLastWriteTimeUtc(dbA, DateTime.UtcNow.AddMinutes(-1));
            ScanBoth();
            Check(Total(cache) == (62, 2), "modified database row with unchanged maximum index");
        }
        finally
        {
            File.Delete(dbA);
            File.Delete(dbB);
            foreach (string path in keys)
            {
                File.Delete(path);
                Directory.Delete(Path.GetDirectoryName(path)!);
            }
            Directory.Delete(root);
        }
    }
}
#endif
