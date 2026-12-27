using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace ReverieWin.Services;

public sealed class LrcLine
{
    public double Time;
    public string Text = "";
    public string Tr = "";
}

// Keep at most a small listening history. Failed requests must be retried the
// next time the song is selected instead of pinning an empty result forever.
internal sealed class LyricsHistory
{
    internal const int Capacity = 64;
    private readonly Dictionary<(string Title,string Artist),(long Id,List<LrcLine> Lines)> _songs = new();
    private readonly Queue<(string Title,string Artist)> _order = new();
    private (string Title,string Artist) _current = ("","");
    internal (string Title,string Artist) Current => _current;
    internal long CurrentId { get; private set; }

    internal List<LrcLine>? Select((string Title,string Artist) key)
    {
        _current = key;
        _songs.TryGetValue(key, out var cached);
        CurrentId = cached.Id;
        return cached.Lines;
    }

    internal void Remember((string Title,string Artist) key, long id, List<LrcLine>? lines)
    {
        if (key == _current) CurrentId = id;
        if (lines is not { Count: > 0 }) return;
        if (!_songs.ContainsKey(key))
        {
            if (_songs.Count >= Capacity) _songs.Remove(_order.Dequeue());
            _order.Enqueue(key);
        }
        _songs[key] = (id, lines);
    }
}

/// <summary>
/// Fetches synced lyrics from NetEase Cloud Music (public search + lyric endpoints,
/// same flow the macOS app uses). Results are cached per title|artist.
/// </summary>
public static class LyricsService
{
    private static readonly HttpClient Http = Create();
    private static readonly LyricsHistory Cache = new();

    private static HttpClient Create(bool allowRedirects=true)
    {
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect=allowRedirects, UseCookies=allowRedirects })
            { Timeout = TimeSpan.FromSeconds(8) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Safari/537.36");
        c.DefaultRequestHeaders.Referrer = new Uri("https://music.163.com/");
        return c;
    }

    private static readonly AlbumArt Art = new(CreateImages(), Path.Combine(AppSettings.FolderPath, "Covers"), SearchSongsAsync);
    private static HttpClient CreateImages()
    {
        var client = Create(allowRedirects: false);
        client.MaxResponseContentBufferSize = 8 * 1024 * 1024;
        client.Timeout = TimeSpan.FromSeconds(5);
        return client;
    }

    // Lyrics and artwork usually start together. Don't send two identical searches,
    // and don't cancel lyrics just because the artwork consumer has moved on.
    private static readonly object SearchLock = new();
    private static (string Title, string Artist, long Start, Task<JsonElement>? Pending) _lastSearch;
    private static Task<JsonElement> SearchSongsAsync(string title, string artist)
    {
        lock (SearchLock)
        {
            var last = _lastSearch;
            if (last.Title == title && last.Artist == artist &&
                last.Pending is { IsCanceled:false, IsFaulted:false } pending &&
                (!pending.IsCompleted || Environment.TickCount64 - last.Start < 1500)) return pending;
            var task = FindSongsAsync(title, artist);
            _lastSearch = (title, artist, Environment.TickCount64, task);
            return task;
        }
    }

    private static async Task<JsonElement> FindSongsAsync(string title, string artist)
    {
        var q = Uri.EscapeDataString((title + " " + artist).Trim());
        using var search = await Http.GetAsync($"https://music.163.com/api/cloudsearch/pc?s={q}&type=1&limit=5").ConfigureAwait(false);
        search.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await search.Content.ReadAsStringAsync().ConfigureAwait(false));
        if (!doc.RootElement.TryGetProperty("result", out var result)) throw new InvalidDataException();
        return result.TryGetProperty("songs", out var songs) && songs.ValueKind == JsonValueKind.Array ? songs.Clone() : default;
    }

    public static async Task<BitmapSource?> FetchCoverAsync(string title, string artist,
        CancellationToken cancel = default, string album = "")
    {
        try
        {
            return await Task.Run(() => Art.GetAsync(title, artist, album, cancel), cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception) { return null; }
    }

    public static async Task<List<LrcLine>?> FetchAsync(string title, string artist)
    {
        var key = (title, artist);
        lock (Cache) if (Cache.Select(key) is { } hit) return hit;
        try
        {
            var songs = await SearchSongsAsync(title, artist);
            if (songs.ValueKind != JsonValueKind.Array || songs.GetArrayLength() == 0)
                return null;

            var lt = title.ToLowerInvariant();
            var la = artist.ToLowerInvariant();
            static string ArtistOf(JsonElement s)
            {
                foreach (var prop in new[] { "ar", "artists" })
                {
                    if (s.TryGetProperty(prop, out var ar) && ar.ValueKind == JsonValueKind.Array)
                    {
                        var names = new List<string>();
                        foreach (var a in ar.EnumerateArray())
                            names.Add(a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "");
                        return string.Join("/", names).ToLowerInvariant();
                    }
                }
                return "";
            }
            JsonElement best = default, first = default;
            var idx = 0;
            foreach (var s in songs.EnumerateArray())
            {
                if (idx++ == 0) first = s;
                var name = s.TryGetProperty("name", out var nm) ? (nm.GetString() ?? "").ToLowerInvariant() : "";
                if (best.ValueKind == JsonValueKind.Undefined && name == lt && la.Length > 0)
                {
                    var ar = ArtistOf(s);
                    if (ar.Contains(la) || la.Contains(ar)) best = s;
                }
            }
            if (best.ValueKind == JsonValueKind.Undefined)
            {
                foreach (var s in songs.EnumerateArray())
                {
                    var name = s.TryGetProperty("name", out var nm) ? (nm.GetString() ?? "").ToLowerInvariant() : "";
                    if (name == lt) { best = s; break; }
                }
            }
            if (best.ValueKind == JsonValueKind.Undefined) best = first;
            if (!best.TryGetProperty("id", out var idEl) || !idEl.TryGetInt64(out var id)) return null;
            lock (Cache) Cache.Remember(key, id, null);

            using var lyric = await Http.GetAsync(LyricUri(id));
            lyric.EnsureSuccessStatusCode();
            var lyricText = await lyric.Content.ReadAsStringAsync();
            using var ld = JsonDocument.Parse(lyricText);
            var lines = ReadSyncedLines(ld.RootElement);
            lock (Cache) Cache.Remember(key, id, lines);
            return lines;
        }
        catch
        {
            return null;
        }
    }

    // lv is the version already held by the client. Sending 1 for a cold
    // cache suppresses the original text on songs whose current version is 1.
    internal static string LyricUri(long id) =>
        $"https://music.163.com/api/song/lyric?id={id}&lv=-1&tv=-1";

    internal static List<LrcLine>? ReadSyncedLines(JsonElement root)
    {
        string? Text(string field) => root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty(field, out var block) && block.ValueKind == JsonValueKind.Object &&
            block.TryGetProperty("lyric", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
        return Parse(Text("lrc"), Text("tlyric"));
    }

    private static readonly string[] CreditHeads =
    {
        "作词", "作曲", "编曲", "制作人", "制作", "监制", "混音", "母带", "录音", "和声", "吉他", "贝斯", "鼓", "键盘",
        "弦乐", "出品", "发行", "企划", "统筹", "op", "sp", "lyricist", "lyrics", "composer", "arranger", "producer",
        "作詞", "作曲者", "編曲", "词", "曲"
    };

    private static bool IsCreditLine(string text)
    {
        var t = text.Trim();
        int colon = t.IndexOfAny(new[] { ':', '：' });
        if (colon <= 0) return false;
        var head = t.Substring(0, colon).Trim().ToLowerInvariant();
        return CreditHeads.Contains(head);
    }

    private static List<(double time, string text)> ParseLrc(string? lrc)
    {
        var outLines = new List<(double time, string text)>();
        if (string.IsNullOrWhiteSpace(lrc)) return outLines;
        var normalized = lrc.IndexOf("\\n", StringComparison.Ordinal) >= 0 ? lrc.Replace("\\n", "\n") : lrc;
        foreach (var raw in normalized.Split('\n'))
        {
            var rest = raw.Trim().TrimStart('\uFEFF');
            var stamps = new List<double>();
            while (rest.StartsWith("["))
            {
                int close = rest.IndexOf(']');
                if (close < 0) break;
                var tag = rest.Substring(1, close - 1);
                // The board adds six seconds to the final stamp when a player
                // has no timeline. Reject malformed or unrepresentable values.
                if (TryParseStamp(tag, out var ts) && ts >= 0 && ts < TimeSpan.MaxValue.TotalSeconds - 6)
                    stamps.Add(ts);
                rest = rest.Substring(close + 1);
            }
            var text = rest.Trim();
            if (stamps.Count == 0 || text.Length == 0) continue;
            foreach (var tm in stamps) outLines.Add((tm, text));
        }
        outLines.Sort((a, b) => a.time.CompareTo(b.time));
        return outLines;
    }

    /// <summary>
    /// 解析方括号内的 LRC 时间戳，兼容各家写法：
    ///   mm:ss / mm:ss.x / mm:ss.xx / mm:ss.xxx   （标准，秒可带任意位小数）
    ///   mm:ss:xx / mm:ss:xxx                     （网易云等：秒与小数之间也是冒号，按位数当小数）
    ///   hh:mm:ss.xxx                             （三段且最后一段带小数点 = 时:分:秒）
    ///   hh:mm:ss:xx                              （四段冒号 = 时:分:秒:小数）
    /// 全角冒号/句点/逗号小数、标签内多余空格、行首 BOM 也一并兼容；解析不了返回 false（[ti:] 等元数据标签）。
    /// </summary>
    private static bool TryParseStamp(string tag, out double seconds)
    {
        seconds = 0;
        var t = tag.Trim()
            .Replace('：', ':').Replace('．', '.')
            .Replace('，', ',').Replace(',', '.');
        var parts = t.Split(':');
        if (parts.Length < 2 || parts.Length > 4) return false;
        for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
        if (parts.Length == 2)
        {
            if (!TryNum(parts[0], out var m) || !TryNum(parts[1], out var s)) return false;
            seconds = m * 60 + s;
            return true;
        }
        if (parts.Length == 3)
        {
            if (!TryNum(parts[0], out var a) || !TryNum(parts[1], out var b) || !TryNum(parts[2], out var c)) return false;
            if (parts[2].Contains('.'))
            {
                // hh:mm:ss.xx（秒自带小数）
                seconds = a * 3600 + b * 60 + c;
                return true;
            }
            // mm:ss:xx（第三段是小数部分，按位数 /10^n）
            seconds = a * 60 + b + c / Math.Pow(10, parts[2].Length);
            return true;
        }
        // hh:mm:ss:xx（四段冒号）
        if (!TryNum(parts[0], out var h) || !TryNum(parts[1], out var mm) || !TryNum(parts[2], out var ss) || !TryNum(parts[3], out var ff)) return false;
        seconds = h * 3600 + mm * 60 + ss + ff / Math.Pow(10, parts[3].Length);
        return true;
    }

    private static bool TryNum(string s, out double v)
    {
        v = 0;
        return !string.IsNullOrWhiteSpace(s) &&
               double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    // NetEase can return a timed instrumental notice instead of an empty LRC.
    // Match the complete notice only. Never discard a short lyric or a mixed song.
    private static bool IsInstrumentalNotice(string text)
    {
        if (!text.Contains('纯') && !text.Contains('純')) return false;
        var compact = string.Concat(text.Where(c => !char.IsWhiteSpace(c) &&
            c is not ('，' or ',' or '。' or '.' or '！' or '!' or '\uFEFF' or '\u200B')));
        return compact is "纯音乐请欣赏" or "純音樂請欣賞";
    }

    private static List<LrcLine>? Parse(string? lrc, string? tlyric)
    {
        var lines = ParseLrc(lrc).Where(x => !IsCreditLine(x.text)).ToList();
        if (lines.Count == 0 || lines.All(x => IsInstrumentalNotice(x.text))) return null;
        var trans = ParseLrc(tlyric).Where(x => !IsCreditLine(x.text)).ToList();
        var list = new List<LrcLine>();
        int j = 0;
        foreach (var (time, text) in lines)
        {
            while (j < trans.Count && trans[j].time < time - 0.3) j++;
            var tr = "";
            if (j < trans.Count && Math.Abs(trans[j].time - time) <= 0.3)
            {
                tr = trans[j].text == text ? "" : trans[j].text;
                j++;
            }
            list.Add(new LrcLine { Time = time, Text = text, Tr = tr });
        }
        return list.Count > 0 ? list : null;
    }
}
