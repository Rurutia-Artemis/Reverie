using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ReverieWin.Services;

/// <summary>
/// 网易云客户端 3.x 在 Windows 上不注册可用的 SMTC 时间轴（Position/Duration 恒为 0），
/// 但会把播放事件写进 %LOCALAPPDATA%\NetEase\CloudMusic\cloudmusic.elog（逐字节替换编码）。
/// 这里移植 jx70/dsh-cloudmusic-player lib/elog.mjs 的解码 + 状态机回放，用来拿真实播放位置/时长。
/// </summary>
public sealed class NeteaseElog
{
    public static NeteaseElog Instance { get; } = new();

    public sealed class ElogTrack
    {
        public string SongId = "";
        public string Title = "";
        public string Artist = "";
        public string Album = "";
        public double DurationMs;
    }

    private sealed class Anchor { public double At; public double PositionMs; }

    private static readonly byte[] DecodeTable = BuildDecodeTable();
    private static readonly byte EncodedNewline = BuildEncodedNewline();

    private static byte[] BuildDecodeTable()
    {
        var t = new byte[256];
        for (int b = 0; b < 256; b++)
        {
            int high = b >> 4, low = b & 0x0f;
            int hex = (high ^ ((low + 8) % 16)) % 16;
            t[b] = (byte)((hex * 16 + (b >> 6) * 4 + ((~high) & 3)) & 0xff);
        }
        return t;
    }

    private static byte BuildEncodedNewline()
    {
        for (int b = 0; b < 256; b++) if (DecodeTable[b] == 0x0a) return (byte)b;
        return 0x91;
    }

    private static readonly Regex HeaderRe = new(
        @"^\[(\d+):(\d+):(\d{4})\/(\d{6}):(\d+):([A-Z]+):([\w.-]+)\((\d+)\)\](?:\s+\[(\d{4})-(\d{2})-(\d{2}) (\d{2}):(\d{2}):(\d{2})\])?",
        RegexOptions.Compiled);

    private const string MarkTrackPlay = "\"playOneTrackInPlayingList\"";
    private const string MarkTrackPriv = "\"checkPlayPrivilege\"";
    private const string MarkMetaPlay = "\"nativePlay\"";
    private const string MarkMetaCur = "\"refreshCurPlaying\"";
    private const string MarkStarted = "native播放资源load完成，开始播放";
    private const string MarkState = "\"native播放state\"";
    private const string MarkSeek = "\"setPlayingPosition\"";
    private const string MarkEnd = "\"onPlayEnd handle reason\"";
    private const string MarkExitApp = "exitApp";
    private static readonly Regex ProcExitRe = new(@"Process\s+(\d+)\s+exited", RegexOptions.Compiled);

    private const int MaxScanBytes = 16 * 1024 * 1024;

    private string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetEase", "CloudMusic", "cloudmusic.elog");
    private long _offset;
    private byte[] _carry = Array.Empty<byte>();
    private bool _started;

    private ElogTrack? _track;
    // The SMTC track and the file advance independently. Never put the previous
    // song's duration, seek receipt or pause state on the next song.
    internal bool MatchesTrack(string title, string artist)
    {
        if (_track == null || string.IsNullOrWhiteSpace(_track.Title)) return false;
        static string Normalize(string text)
        {
            try { return text.Trim().Normalize(NormalizationForm.FormKC); }
            catch (ArgumentException) { return text.Trim(); }
        }
        if (!string.Equals(Normalize(_track.Title), Normalize(title), StringComparison.OrdinalIgnoreCase)) return false;
        // The file only supplies the first performer. SMTC can list all of them.
        if (string.IsNullOrWhiteSpace(artist) || string.IsNullOrWhiteSpace(_track.Artist)) return true;
        var first = Normalize(_track.Artist);
        var artists = Normalize(artist);
        return string.Equals(artists, first, StringComparison.OrdinalIgnoreCase)
            || artists.StartsWith(first, StringComparison.OrdinalIgnoreCase)
                && artists[first.Length..].TrimStart() is ['/' or ',' or '&' or '、' or ';', ..]
            || artists.Split(['/', ',', '&', '、', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Contains(first, StringComparer.OrdinalIgnoreCase);
    }
    private Anchor? _anchor;
    private ElogTrack? _pendingMeta;
    private bool _pausing = true;
    private bool _ended;
    private double _lastTrackStartAt;
    private int _appPid;
    private bool _available;

    // Only the latest explicit seek in the newly appended log can acknowledge a drag.
    internal TimeSpan? ReportedSeek { get; private set; }
    internal long? ReportedSeekUptime { get; private set; }
    private long? _lastPlaybackCue;

    private void ResetSeekReceipt(long? floor)
    {
        _lastPlaybackCue = floor;
        ReportedSeek = null;
        ReportedSeekUptime = null;
    }

    // The log uses Windows boot ticks, including suspend time. .NET 9 TickCount64
    // can exclude suspend time. Never mix those two clocks for event ordering.
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    internal static extern long GetTickCount64();

    /// <summary>读日志（首次预载后只读新增的尾巴）。</summary>
    public void Poll()
    {
        ReportedSeek = null;
        ReportedSeekUptime = null;
        try
        {
            if (!_started) { Preload(); return; }
            var fi = new FileInfo(_path);
            if (!fi.Exists) { _started = _available = false; return; }
            long size = fi.Length;
            if (size < _offset || size - _offset > MaxScanBytes)
            {
                Preload();
                return;
            }
            if (size == _offset) return;
            byte[] chunk = ReadBytes(_offset, (int)(size - _offset));
            _offset += chunk.Length;
            var merged = new byte[_carry.Length + chunk.Length];
            Buffer.BlockCopy(_carry, 0, merged, 0, _carry.Length);
            Buffer.BlockCopy(chunk, 0, merged, _carry.Length, chunk.Length);
            int lastNl = -1;
            for (int i = merged.Length - 1; i >= 0; i--) if (merged[i] == EncodedNewline) { lastNl = i; break; }
            if (lastNl < 0)
            {
                _carry = merged.Length > 1024 * 1024 ? Array.Empty<byte>() : merged;
                return;
            }
            var complete = new byte[lastNl + 1];
            Buffer.BlockCopy(merged, 0, complete, 0, lastNl + 1);
            _carry = new byte[merged.Length - lastNl - 1];
            Buffer.BlockCopy(merged, lastNl + 1, _carry, 0, _carry.Length);
            Replay(Decode(complete));
            if (_track is not null) _available = true;
        }
        catch
        {
            // 读取失败（文件被占用/轮转）时下次再试
        }
    }

    private void Preload()
    {
        _started = _available = false;
        try
        {
            _offset = 0; _carry = Array.Empty<byte>(); _track = null; _anchor = null; _pendingMeta = null;
            _pausing = true; _ended = false; _lastTrackStartAt = 0; _appPid = 0;
            ResetSeekReceipt(null);
            var fi = new FileInfo(_path);
            if (!fi.Exists) { _available = false; return; }
            long size = fi.Length;
            long start = Math.Max(0, size - MaxScanBytes);
            byte[] buf = ReadBytes(start, (int)(size - start));
            // Do not parse a half-written final number as a completed seek.
            int end = Array.LastIndexOf(buf,EncodedNewline) + 1;
            _carry = buf.Length-end <= 1024*1024 ? buf[end..] : Array.Empty<byte>();
            string text = end==buf.Length ? Decode(buf) : Decode(buf[..end]);
            if (start > 0)
            {
                int nl = text.IndexOf('\n');
                text = nl >= 0 ? text[(nl + 1)..] : "";
            }
            int cut = Math.Max(text.LastIndexOf(MarkTrackPlay, StringComparison.Ordinal), text.LastIndexOf(MarkTrackPriv, StringComparison.Ordinal));
            if (cut > 0)
            {
                int ls = text.LastIndexOf('\n', cut);
                if (ls >= 0) text = text[(ls + 1)..];
            }
            _offset = start + buf.Length;
            Replay(text);
            ReportedSeek = null; // History during startup or log rotation.
            ReportedSeekUptime = null;
            _available = _track is not null;
            _started = true;
        }
        catch
        {
            _available = false;
        }
    }

    private byte[] ReadBytes(long start, int len)
    {
        if (len <= 0) return Array.Empty<byte>();
        using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        fs.Seek(start, SeekOrigin.Begin);
        var buf = new byte[len];
        int got = 0;
        while (got < len)
        {
            int n = fs.Read(buf, got, len - got);
            if (n <= 0) break;
            got += n;
        }
        if (got == len) return buf;
        var cut = new byte[got];
        Buffer.BlockCopy(buf, 0, cut, 0, got);
        return cut;
    }

    private static string Decode(byte[] raw)
    {
        var outb = new byte[raw.Length];
        for (int i = 0; i < raw.Length; i++) outb[i] = DecodeTable[raw[i]];
        return Encoding.UTF8.GetString(outb);
    }

    private void Replay(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        double nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long uptimeNow = GetTickCount64();
        int start = 0;
        while (start < text.Length)
        {
            int nl = text.IndexOf('\n', start);
            string line = nl >= 0 ? text[start..nl] : text[start..];
            start = nl >= 0 ? nl + 1 : text.Length;
            if (line.Length < 20 || line[0] != '[') continue;
            var m = HeaderRe.Match(line);
            if (!m.Success) continue;
            if (!int.TryParse(m.Groups[1].Value, out var pid) || !long.TryParse(m.Groups[5].Value, out var uptimeMs)) continue;
            double wallMs = 0;
            if (m.Groups[9].Success)
            {
                try
                {
                    var dt = new DateTime(int.Parse(m.Groups[9].Value), int.Parse(m.Groups[10].Value), int.Parse(m.Groups[11].Value),
                        int.Parse(m.Groups[12].Value), int.Parse(m.Groups[13].Value), int.Parse(m.Groups[14].Value), DateTimeKind.Local);
                    wallMs = new DateTimeOffset(dt).ToUnixTimeMilliseconds();
                }
                catch { wallMs = 0; }
            }
            long? eventTick = EventUptime(uptimeMs, uptimeNow, nowMs, wallMs);
            double t = eventTick.HasValue ? nowMs - (uptimeNow - eventTick.Value)
                : wallMs > 0 ? wallMs : nowMs;
            string rest = line[m.Length..];
            rest = TagRe.Replace(rest, "", 1);
            Apply(rest, t, pid, eventTick);
        }
    }

    internal static long? EventUptime(long stamp, long now, double wallNow, double wallStamp)
    {
        if (stamp < 0 || stamp > now) return null;
        // Older clients may report the low 32 bits after 49.7 days.
        if (stamp <= uint.MaxValue && now > uint.MaxValue)
            stamp += ((now - stamp) >> 32) << 32;
        if (wallStamp > 0 && Math.Abs(wallNow - (now - stamp) - wallStamp) > 5000) return null;
        return stamp;
    }

    private static readonly Regex TagRe = new(@"^\s*(?:【[^】]*】)?\s*", RegexOptions.Compiled);

#if CALIBRATION
    internal void ApplyTestEvent(string payload,long uptime) => Apply(payload,uptime,1,uptime);
#endif
    private void Apply(string rest, double t, int pid, long? eventTick)
    {
        if (string.IsNullOrEmpty(rest)) return;
        // A delayed pause, end, or track notification is just as dangerous as
        // a delayed seek. Keep out-of-order events behind the same watermark.
        if (eventTick < _lastPlaybackCue) return;
        if (rest.Contains(MarkTrackPlay) || rest.Contains(MarkTrackPriv))
        {
            if (pid > 0) _appPid = pid;
            var raw = ExtractTrack(SliceJson(rest));
            if (raw is null) return;
            bool same = _track is not null && _track.SongId == raw.SongId;
            bool dup = same && _lastTrackStartAt > 0 && Math.Abs(t - _lastTrackStartAt) < 1500;
            if (dup && _track != null)
            {
                if (raw.DurationMs == 0) raw.DurationMs = _track.DurationMs;
                if (raw.Artist.Length == 0) raw.Artist = _track.Artist;
                if (raw.Album.Length == 0) raw.Album = _track.Album;
            }
            _track = raw;
            if (!dup) { ResetSeekReceipt(eventTick); _anchor = new Anchor { At = t, PositionMs = 0 }; _pausing = false; _ended = false; }
            _lastTrackStartAt = t;
            return;
        }
        if (rest.Contains(MarkStarted))
        {
            if (pid > 0) _appPid = pid;
            string id = TrackId(rest, "songId");
            double dur = DurationMs(MatchOne(rest, "\"songDuration\"\\s*:\\s*\"?(\\d+)\"?"));
            var pm = _pendingMeta;
            if (id.Length > 0 && (_track is null || _track.SongId != id))
            {
                if (pm is not null && pm.SongId == id) _track = pm;
                else _track = new ElogTrack { SongId = id };
            }
            if (pm is not null && _track is not null && _track.SongId == pm.SongId)
            {
                if (_track.Title.Length == 0) _track.Title = pm.Title;
                if (_track.Artist.Length == 0) _track.Artist = pm.Artist;
                if (_track.Album.Length == 0) _track.Album = pm.Album;
                if (_track.DurationMs <= 0) _track.DurationMs = pm.DurationMs;
            }
            if (dur > 0 && _track is not null && _track.DurationMs <= 0) _track.DurationMs = dur;
            _pendingMeta = null;
            ResetSeekReceipt(eventTick);
            _anchor = new Anchor { At = t, PositionMs = 0 };
            _pausing = false;
            _ended = false;
            return;
        }
        if (rest.Contains(MarkMetaPlay) || rest.Contains(MarkMetaCur))
        {
            if (pid > 0) _appPid = pid;
            var raw = ExtractTrack(SliceJson(rest));
            if (raw is null) return;
            if (_track is not null && _track.SongId == raw.SongId)
            {
                if (_track.Title.Length == 0) _track.Title = raw.Title;
                if (_track.Artist.Length == 0) _track.Artist = raw.Artist;
                if (_track.Album.Length == 0) _track.Album = raw.Album;
                if (_track.DurationMs <= 0) _track.DurationMs = raw.DurationMs;
            }
            else _pendingMeta = raw;
            return;
        }
        if (rest.Contains(MarkState))
        {
            int pos = rest.IndexOf(MarkState, StringComparison.Ordinal);
            string after = rest[(pos + MarkState.Length)..];
            var m = Regex.Match(after, "^\\s*,\\s*(\\d+)");
            if (!m.Success) return;
            if (!int.TryParse(m.Groups[1].Value, out int flag)) return;
            double at = PositionAt(t);
            _anchor = new Anchor { At = t, PositionMs = at };
            var paused = flag == 2;
            // A routine "still playing" sample isn't a transport change. A
            // seek written just before it can still arrive one append later.
            if (_pausing != paused) _lastPlaybackCue = eventTick ?? _lastPlaybackCue;
            _pausing = paused;
            if (!_pausing) _ended = false;
            return;
        }
        if (rest.Contains(MarkSeek))
        {
            // Appends from different player threads can be out of order.
            // Never rewind a confirmed clock or apply an old track's seek.
            if (_track is null || (!eventTick.HasValue && _lastPlaybackCue.HasValue)) return;
            int pos = rest.IndexOf(MarkSeek, StringComparison.Ordinal);
            var m = Regex.Match(rest[(pos + MarkSeek.Length)..], "^\\s*,\\s*(-?\\d+(?:\\.\\d+)?)");
            if (!m.Success) return;
            if (!double.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var sec) || sec < 0) return;
            if (!double.IsFinite(sec) || sec >= TimeSpan.MaxValue.TotalSeconds) return;
            if (_track.DurationMs > 0 && sec * 1000 > _track.DurationMs + 1000) return;
            ReportedSeek = TimeSpan.FromSeconds(sec);
            ReportedSeekUptime = eventTick;
            _lastPlaybackCue = eventTick ?? _lastPlaybackCue;
            _anchor = new Anchor { At = t, PositionMs = sec * 1000 };
            _ended = false;
            return;
        }
        if (rest.Contains(MarkEnd))
        {
            ResetSeekReceipt(eventTick);
            double dur = _track?.DurationMs ?? 0;
            _anchor = new Anchor { At = t, PositionMs = dur };
            _pausing = true;
            _ended = true;
            return;
        }
        if (rest.Contains(MarkExitApp))
        {
            ResetSeekReceipt(null);
            _track = null; _anchor = null; _pendingMeta = null; _pausing = true; _ended = false; _available = false;
            return;
        }
        var pmx = ProcExitRe.Match(rest);
        if (pmx.Success && _appPid > 0 && int.TryParse(pmx.Groups[1].Value, out var pexit) && pexit == _appPid)
        {
            ResetSeekReceipt(null);
            _track = null; _anchor = null; _pendingMeta = null; _pausing = true; _ended = false; _available = false;
        }
    }

    private static string SliceJson(string rest)
    {
        int b = rest.IndexOf('{');
        if (b < 0) return "";
        return rest[b..];
    }

    private static string MatchOne(string text, string pattern)
    {
        var m = Regex.Match(text, pattern);
        return m.Success ? m.Groups[1].Value : "";
    }

    private static double DurationMs(string value) =>
        double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d)
        && d > 0 && d < TimeSpan.MaxValue.TotalMilliseconds ? d : 0;

    private static string TrackId(string text, string field) =>
        Regex.Match(text, "\"" + field + "\"\\s*:\\s*(?:\"(?<id>(?:[^\"\\\\]|\\\\.)+)\"|(?<id>-?\\d+))")
            .Groups["id"].Value;

    private static string UnescapeJson(string s)
    {
        if (string.IsNullOrEmpty(s) || !s.Contains('\\')) return s;
        try
        {
            var m = Regex.Match("\"" + s + "\"", "^\"((?:[^\"\\\\]|\\\\.)*)\"$");
            if (!m.Success) return s;
            return Regex.Unescape(m.Groups[1].Value);
        }
        catch { return s; }
    }

    private static ElogTrack? ExtractTrack(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        string head = text.Length > 6000 ? text[..6000] : text;
        string id = TrackId(head, "id");
        if (id.Length == 0) return null;
        string title = MatchJsonString(head, "name");
        if (title.Length == 0) return null;
        string artist = "";
        var am = Regex.Match(head, "\"artists\"\\s*:\\s*\\[\\s*\\{[\\s\\S]{0,400}?\"name\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        if (am.Success) artist = UnescapeJson(am.Groups[1].Value);
        string album = "";
        var bm = Regex.Match(head, "\"album\"\\s*:\\s*\\{[\\s\\S]{0,300}?\"name\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        if (bm.Success) album = UnescapeJson(bm.Groups[1].Value);
        double dur = DurationMs(MatchOne(head, "\"duration\"\\s*:\\s*\"?(\\d+(?:\\.\\d+)?)\"?"));
        return new ElogTrack { SongId = id, Title = UnescapeJson(title), Artist = artist, Album = album, DurationMs = dur };
    }

    private static string MatchJsonString(string text, string key)
    {
        var m = Regex.Match(text, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        return m.Success ? m.Groups[1].Value : "";
    }

    private double PositionAt(double nowMs)
    {
        if (_anchor is null) return 0;
        double dur = _track?.DurationMs ?? 0;
        double delta = _pausing ? 0 : Math.Max(0, nowMs - _anchor.At);
        double pos = _anchor.PositionMs + delta;
        if (dur > 0) return Math.Min(dur, Math.Max(0, pos));
        return Math.Max(0, pos);
    }

    /// <summary>返回 elog 回放出的播放位置；可用时 ok=true。</summary>
    public (bool ok, bool playing, TimeSpan position, TimeSpan duration, string songId) Playhead()
    {
        var track = _track is not null && (_track.Title.Length > 0 || _track.SongId.Length > 0) ? _track : null;
        if (!_available || track is null) return (false, false, TimeSpan.Zero, TimeSpan.Zero, "");
        double nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        double posMs = PositionAt(nowMs);
        double durMs = track.DurationMs;
        if (!double.IsFinite(posMs) || posMs >= TimeSpan.MaxValue.TotalMilliseconds)
            return (false, false, TimeSpan.Zero, TimeSpan.Zero, "");
        return (true, !_pausing && !_ended, TimeSpan.FromMilliseconds(posMs), TimeSpan.FromMilliseconds(durMs), track.SongId);
    }
}
