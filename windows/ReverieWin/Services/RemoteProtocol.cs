// RemoteProtocol.cs — Reverie for Windows 远程协议（逐条移植自 macOS 原版 Remote/RemoteProtocol.swift）。
//
// 对齐依据：Reverie/app/Sources/Remote/RemoteProtocol.swift（328 行）+ RemoteServer.swift + RemoteStateBridge.swift，
// 以及协议文档 Reverie/docs/android/protocol.md。任何行为变更都应先对照原版再改这里。
//
// 本文件只依赖 BCL（System.Text.Json / System.Security.Cryptography / System.Net），不引用 WPF 或主项目类型，
// 因此可被 _shots/remotetest 独立编译测试。

using System.Buffers;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ReverieWin.Services;

/// <summary>协议常量（端口、上限、节流、心跳、配对失败窗口等，与原版一致）。</summary>
public static class RemoteProtocol
{
    /// <summary>协议版本，所有消息固定为 1。</summary>
    public const int Version = 1;

    /// <summary>客户端 → 服务端单条消息上限：16 KiB（原版 NWProtocolWebSocket maximumMessageSize = 16*1024 与 data.count 检查）。</summary>
    public const int MaxMessageBytes = 16 * 1024;

    /// <summary>未认证 + 已认证客户端总数上限；超出的 TCP 连接在握手前直接关闭（原版 clients.count &lt; 32）。</summary>
    public const int MaxClients = 32;

    /// <summary>每个客户端未发送完的数据上限：8 MiB；超过则断开该客户端。</summary>
    public const long MaxPendingBytes = 8L * 1024 * 1024;

    /// <summary>监听端口起点 47800。</summary>
    public const int DefaultPort = 47800;

    /// <summary>端口占用时最多尝试 47800..47809 共 10 个端口。</summary>
    public const int PortAttempts = 10;

    /// <summary>同一地址在 300 秒窗口内配对失败 5 次后封禁 300 秒。</summary>
    public const int PairingMaxFailures = 5;

    /// <summary>quota.cards 最多 6 张（Windows 侧按客户端预算推导，与原版 RemoteQuota.limit 对应）。</summary>
    public const int RemoteQuotaLimit = 6;

    /// <summary>服务端心跳间隔 15 秒（发 ping；无 pong 且 60 秒无任何响应则断开）。</summary>
    public static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(15);

    /// <summary>客户端无响应（无 pong、无任何文本消息）超时 60 秒。</summary>
    public static readonly TimeSpan ClientTimeout = TimeSpan.FromSeconds(60);

    /// <summary>状态广播合并窗口 100 毫秒（原版 DispatchWorkItem asyncAfter(.now() + 0.1)）。</summary>
    public static readonly TimeSpan FlushWindow = TimeSpan.FromMilliseconds(100);

    /// <summary>配对失败计数窗口 300 秒。</summary>
    public static readonly TimeSpan PairingFailureWindow = TimeSpan.FromSeconds(300);

    /// <summary>Bonjour 服务类型（Windows 下由 RemoteMdns 用 mDNS 等价实现）。</summary>
    public const string ServiceType = "_reverie._tcp";

    /// <summary>状态广播的固定顺序（原版 flush 中的 ["appearance","music","lyrics","artwork","quota","cost"]）。</summary>
    public static readonly IReadOnlyList<string> BroadcastOrder =
        new[] { "appearance", "music", "lyrics", "artwork", "quota", "cost" };

    /// <summary>远程协议只发这两个提供方（Windows 的 dsh/coo/gemini 等不上远程）。</summary>
    public static readonly IReadOnlyList<string> RemoteProviders = new[] { "Claude", "Codex" };

    /// <summary>监听失败时允许向上递增的最大端口（含）。</summary>
    public const int MaxPort = DefaultPort + PortAttempts - 1;
}

/// <summary>reject.reason 的线上取值（与协议文档一致）。</summary>
public static class RemoteRejectReasons
{
    public const string InvalidHello = "invalidHello";
    public const string InvalidCode = "invalidCode";
    public const string InvalidToken = "invalidToken";
    public const string RateLimited = "rateLimited";
    public const string InvalidMessage = "invalidMessage";
}

/// <summary>reject.reason 的强类型集合（线上仍是字符串）。</summary>
public enum RemoteRejectReason
{
    InvalidHello,
    InvalidCode,
    InvalidToken,
    RateLimited,
    InvalidMessage,
}

/// <summary>cmd.action 的线上取值与枚举互转。</summary>
public enum RemoteCommandAction
{
    PlayPause,
    Next,
    Prev,
    Like,
    SetCostPeriod,
}

/// <summary>cost.period / cmd.period 的线上取值。</summary>
public enum RemoteCostPeriod
{
    Week,
    Month,
}

/// <summary>quota.cards[].kind 的线上取值（协议里是自由字符串，原版只发这三种）。</summary>
public static class RemoteQuotaKinds
{
    public const string Percent = "percent";
    public const string Balance = "balance";
    public const string Missing = "missing";
}

/// <summary>线上字符串与枚举互转（原版用 Codable 枚举 rawValue）。</summary>
public static class RemoteWire
{
    public static string ToWire(RemoteCommandAction action) => action switch
    {
        RemoteCommandAction.PlayPause => "playPause",
        RemoteCommandAction.Next => "next",
        RemoteCommandAction.Prev => "prev",
        RemoteCommandAction.Like => "like",
        RemoteCommandAction.SetCostPeriod => "setCostPeriod",
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    public static bool TryParseAction(string? wire, out RemoteCommandAction action)
    {
        switch (wire)
        {
            case "playPause": action = RemoteCommandAction.PlayPause; return true;
            case "next": action = RemoteCommandAction.Next; return true;
            case "prev": action = RemoteCommandAction.Prev; return true;
            case "like": action = RemoteCommandAction.Like; return true;
            case "setCostPeriod": action = RemoteCommandAction.SetCostPeriod; return true;
            default: action = default; return false;
        }
    }

    public static string ToWire(RemoteCostPeriod period) => period switch
    {
        RemoteCostPeriod.Week => "week",
        RemoteCostPeriod.Month => "month",
        _ => throw new ArgumentOutOfRangeException(nameof(period)),
    };

    public static bool TryParsePeriod(string? wire, out RemoteCostPeriod period)
    {
        switch (wire)
        {
            case "week": period = RemoteCostPeriod.Week; return true;
            case "month": period = RemoteCostPeriod.Month; return true;
            default: period = default; return false;
        }
    }

    public static string ToWire(RemoteRejectReason reason) => reason switch
    {
        RemoteRejectReason.InvalidHello => RemoteRejectReasons.InvalidHello,
        RemoteRejectReason.InvalidCode => RemoteRejectReasons.InvalidCode,
        RemoteRejectReason.InvalidToken => RemoteRejectReasons.InvalidToken,
        RemoteRejectReason.RateLimited => RemoteRejectReasons.RateLimited,
        RemoteRejectReason.InvalidMessage => RemoteRejectReasons.InvalidMessage,
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}

// ─────────────────────────────────────────────────────────────────────────────
// 消息模型（对应原版 RemoteProtocol.swift 的 RemoteMessage enum 与各 Codable struct）
// 所有可选字段：null = 线上省略该键（解码时缺省与 JSON null 等价）。
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>所有协议消息的基类。</summary>
public abstract class RemoteMessage
{
    /// <summary>线上 type 字段。</summary>
    public abstract string Type { get; }
}

/// <summary>客户端 → 服务端。code 与 token 必须恰好给一个（解码阶段不校验，由 RemoteAuth.ValidHello 校验）。</summary>
public sealed class RemoteHello : RemoteMessage
{
    public string? Code { get; set; }
    public string? Token { get; set; }
    public string Device { get; set; } = "";
    public override string Type => "hello";
}

/// <summary>客户端 → 服务端。字段组合约束在解码阶段校验：setCostPeriod 只带 period；其余动作只带非空 trackKey。</summary>
public sealed class RemoteCommand : RemoteMessage
{
    public RemoteCommandAction Action { get; set; }
    public string? TrackKey { get; set; }
    public RemoteCostPeriod? Period { get; set; }
    public override string Type => "cmd";
}

/// <summary>服务端 → 客户端。配对时带新 token；token 登录时 token 为 null（省略）。</summary>
public sealed class RemoteWelcome : RemoteMessage
{
    public string? Token { get; set; }
    public string MacName { get; set; } = "";
    public override string Type => "welcome";
}

/// <summary>服务端 → 客户端。发送后连接即被断开（原版 reject 先移出 clients 再发帧再 cancel）。</summary>
public sealed class RemoteReject : RemoteMessage
{
    public string Reason { get; set; } = RemoteRejectReasons.InvalidMessage;
    public override string Type => "reject";

    public RemoteReject() { }
    public RemoteReject(RemoteRejectReason reason) { Reason = RemoteWire.ToWire(reason); }
    public RemoteReject(string reason) { Reason = reason; }
}

/// <summary>配色（嵌套对象 BPalette；与 Windows 的 Palette record 是两回事，字段需由 Bridge 映射）。</summary>
public sealed class RemotePalette
{
    public string Name { get; set; } = "";
    public bool IsLight { get; set; }
    public Dictionary<string, string> Colors { get; set; } = new();
    public double InkScale { get; set; }
    public double GlowWarm { get; set; }
    public double GlowCool { get; set; }
    public double AlbumGlow { get; set; }
    public double Shadow { get; set; }
    public double PanelShadow { get; set; }
}

/// <summary>外观配置（静态 + 调色板）。对应原版 RemoteAppearance。</summary>
public sealed class RemoteAppearance : RemoteMessage
{
    public RemotePalette Palette { get; set; } = new();
    public string CoverTint { get; set; } = "";
    public bool LyricsTranslation { get; set; }
    public bool LyricsMode { get; set; }
    public bool IdleShowsQuota { get; set; }
    public string MusicMiddle { get; set; } = "";
    public string FontScheme { get; set; } = "";
    public double FontWeightAdjust { get; set; }
    public double FontBevel { get; set; }
    public string JapaneseFont { get; set; } = "";
    public override string Type => "appearance";
}

/// <summary>播放状态（idle / otherApp / track 三态）。对应原版 RemoteMusic。</summary>
public sealed class RemoteMusic : RemoteMessage
{
    public string Phase { get; set; } = "idle";
    public string? OtherAppName { get; set; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public int? AlbumYear { get; set; }
    public int? TrackNo { get; set; }
    public string SourceName { get; set; } = "";
    public string SourceDot { get; set; } = "";
    public double Elapsed { get; set; }
    public double ElapsedAt { get; set; }
    public bool Playing { get; set; }
    public double PlaybackRate { get; set; }
    public double Duration { get; set; }
    public bool? Liked { get; set; }
    public string? TrackKey { get; set; }
    public Dictionary<string, string> Palette { get; set; } = new();
    public override string Type => "music";
}

/// <summary>一行歌词（原版 RemoteLyrics.Line）。</summary>
public sealed class RemoteLyricLine
{
    public double T { get; set; }
    public string Text { get; set; } = "";
    public string? Tr { get; set; }
}

/// <summary>歌词（当前曲目整份，不是逐行增量）。对应原版 RemoteLyrics。</summary>
public sealed class RemoteLyrics : RemoteMessage
{
    public string? TrackKey { get; set; }
    public List<RemoteLyricLine> Lines { get; set; } = new();
    public override string Type => "lyrics";
}

/// <summary>封面/环境背景图（base64，不含 data: 前缀；可分别省略）。对应原版 RemoteArtwork。</summary>
public sealed class RemoteArtwork : RemoteMessage
{
    public string? TrackKey { get; set; }
    public string? CoverJpeg { get; set; }
    public string? BackdropPng { get; set; }
    public double? BackdropLuminance { get; set; }
    public override string Type => "artwork";
}

/// <summary>额度卡片（原版 RemoteQuota.Card）。kind: percent / balance / missing。</summary>
public sealed class RemoteQuotaCard
{
    public string Id { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Title { get; set; } = "";
    public string Kind { get; set; } = RemoteQuotaKinds.Percent;
    public double? Used { get; set; }
    public double? WindowMinutes { get; set; }
    public double? ResetsAt { get; set; }
    public double? Amount { get; set; }
    public string? Unit { get; set; }
    public List<string> Colors { get; set; } = new();
}

/// <summary>额度（Claude / Codex 两家，最多 6 张卡）。对应原版 RemoteQuota。</summary>
public sealed class RemoteQuota : RemoteMessage
{
    public string Status { get; set; } = "ok";
    public string? Reason { get; set; }
    public List<RemoteQuotaCard> Cards { get; set; } = new();
    public int? UpdatedMinutes { get; set; }
    public double? UpdatedAt { get; set; }
    public Dictionary<string, double> ProviderUpdatedAt { get; set; } = new();
    public double StaleAfter { get; set; }
    public Dictionary<string, int> Stale { get; set; } = new();
    public Dictionary<string, string> Problems { get; set; } = new();
    public Dictionary<string, string> Plans { get; set; } = new();
    public bool ShowUsed { get; set; }
    public double Now { get; set; }
    public override string Type => "quota";
}

/// <summary>消费统计的一个模型（原版 RemoteCost.Model）。</summary>
public sealed class RemoteCostModel
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double Usd { get; set; }
    public long Tokens { get; set; }
    public List<string> Colors { get; set; } = new();
}

/// <summary>消费统计的一个提供方（原版 RemoteCost.Provider）。</summary>
public sealed class RemoteCostProvider
{
    public string Name { get; set; } = "";
    public List<RemoteCostModel> Models { get; set; } = new();
    public List<double> Daily { get; set; } = new();
    public double Total { get; set; }
}

/// <summary>消费统计。对应原版 RemoteCost；days 与 dayLabels 必须等长（Bridge 负责保证）。</summary>
public sealed class RemoteCost : RemoteMessage
{
    public List<RemoteCostProvider> Providers { get; set; } = new();
    public string Period { get; set; } = "week";
    public List<int> Days { get; set; } = new();
    public List<string> DayLabels { get; set; } = new();
    public int? UpdatedMinutes { get; set; }
    public double? UpdatedAt { get; set; }
    public bool Scanning { get; set; }
    public double Now { get; set; }
    public override string Type => "cost";
}

// ─────────────────────────────────────────────────────────────────────────────
// 编解码（对应原版 RemoteMessage.init(from:) / encode(to:)）
// 编码：键按 Unicode/ASCII 升序（JSONEncoder .sortedKeys），不转义斜杠（.withoutEscapingSlashes），
//       中文/非 ASCII 原样 UTF-8，可选 nil 省略。解码：严格类型 + 必填字段，未知字段忽略。
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>协议 JSON 编解码。线上与 Swift JSONEncoder(sortedKeys, withoutEscapingSlashes) 对齐。</summary>
public static class RemoteCodec
{
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
        SkipValidation = false,
    };

    private static readonly JsonDocumentOptions DocOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 64,
    };

    // ── 编码 ────────────────────────────────────────────────────────────────

    /// <summary>把一条消息编码成 UTF-8 JSON 字节（无 BOM、无换行）。</summary>
    public static byte[] Encode(RemoteMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var w = new Utf8JsonWriter(buffer, WriterOptions))
        {
            w.WriteStartObject();
            switch (message)
            {
                case RemoteHello hello: WriteHello(w, hello); break;
                case RemoteCommand cmd: WriteCommand(w, cmd); break;
                case RemoteWelcome welcome: WriteWelcome(w, welcome); break;
                case RemoteReject reject: WriteReject(w, reject); break;
                case RemoteAppearance appearance: WriteAppearance(w, appearance); break;
                case RemoteMusic music: WriteMusic(w, music); break;
                case RemoteLyrics lyrics: WriteLyrics(w, lyrics); break;
                case RemoteArtwork artwork: WriteArtwork(w, artwork); break;
                case RemoteQuota quota: WriteQuota(w, quota); break;
                case RemoteCost cost: WriteCost(w, cost); break;
                default: throw new ArgumentException("unknown RemoteMessage type: " + message.GetType().Name, nameof(message));
            }
            w.WriteEndObject();
            w.Flush();
        }
        return buffer.WrittenSpan.ToArray();
    }

    // 每个 Write* 按字段名字典序手工写键（比反射/字典分配更省，且顺序可被测试逐字节锁定）。
    // 注意：'type' 与 'v' 也必须参与排序，不能简单放头部。

    private static void WriteHeader(Utf8JsonWriter w, string type)
    {
        w.WriteString("type", type);
        w.WriteNumber("v", RemoteProtocol.Version);
    }

    private static void WriteHello(Utf8JsonWriter w, RemoteHello m)
    {
        // code, device, token, type, v
        if (m.Code is not null) w.WriteString("code", m.Code);
        w.WriteString("device", m.Device);
        if (m.Token is not null) w.WriteString("token", m.Token);
        WriteHeader(w, m.Type);
    }

    private static void WriteCommand(Utf8JsonWriter w, RemoteCommand m)
    {
        // action, period, trackKey, type, v
        w.WriteString("action", RemoteWire.ToWire(m.Action));
        if (m.Period is { } p) w.WriteString("period", RemoteWire.ToWire(p));
        if (m.TrackKey is not null) w.WriteString("trackKey", m.TrackKey);
        WriteHeader(w, m.Type);
    }

    private static void WriteWelcome(Utf8JsonWriter w, RemoteWelcome m)
    {
        // macName, token, type, v
        w.WriteString("macName", m.MacName);
        if (m.Token is not null) w.WriteString("token", m.Token);
        WriteHeader(w, m.Type);
    }

    private static void WriteReject(Utf8JsonWriter w, RemoteReject m)
    {
        // reason, type, v
        w.WriteString("reason", m.Reason);
        WriteHeader(w, m.Type);
    }

    private static void WriteAppearance(Utf8JsonWriter w, RemoteAppearance m)
    {
        // 原版 RemoteAppearance 只有 10 个字段（强度系数都在 palette 里，顶层没有冗余副本；
        // 与 RemoteProtocol.swift / Android Protocol.kt / docs/android/protocol.md 一致）。
        // 排序后：coverTint, fontBevel, fontScheme, fontWeightAdjust, idleShowsQuota, japaneseFont,
        // lyricsMode, lyricsTranslation, musicMiddle, palette, type, v
        w.WriteString("coverTint", m.CoverTint);
        w.WriteNumber("fontBevel", Finite(m.FontBevel, "fontBevel"));
        w.WriteString("fontScheme", m.FontScheme);
        w.WriteNumber("fontWeightAdjust", Finite(m.FontWeightAdjust, "fontWeightAdjust"));
        w.WriteBoolean("idleShowsQuota", m.IdleShowsQuota);
        w.WriteString("japaneseFont", m.JapaneseFont);
        w.WriteBoolean("lyricsMode", m.LyricsMode);
        w.WriteBoolean("lyricsTranslation", m.LyricsTranslation);
        w.WriteString("musicMiddle", m.MusicMiddle);
        WritePalette(w, "palette", m.Palette);
        WriteHeader(w, m.Type);
    }

    private static void WritePalette(Utf8JsonWriter w, string name, RemotePalette p)
    {
        // albumGlow, colors, glowCool, glowWarm, inkScale, isLight, name, panelShadow, shadow
        w.WriteStartObject(name);
        w.WriteNumber("albumGlow", Finite(p.AlbumGlow, "palette.albumGlow"));
        WriteStringDict(w, "colors", p.Colors);
        w.WriteNumber("glowCool", Finite(p.GlowCool, "palette.glowCool"));
        w.WriteNumber("glowWarm", Finite(p.GlowWarm, "palette.glowWarm"));
        w.WriteNumber("inkScale", Finite(p.InkScale, "palette.inkScale"));
        w.WriteBoolean("isLight", p.IsLight);
        w.WriteString("name", p.Name);
        w.WriteNumber("panelShadow", Finite(p.PanelShadow, "palette.panelShadow"));
        w.WriteNumber("shadow", Finite(p.Shadow, "palette.shadow"));
        w.WriteEndObject();
    }

    private static void WriteMusic(Utf8JsonWriter w, RemoteMusic m)
    {
        // album, albumYear, artist, duration, elapsed, elapsedAt, liked, otherAppName, palette,
        // playbackRate, playing, sourceDot, sourceName, title, trackKey, trackNo, type, v
        w.WriteString("album", m.Album);
        if (m.AlbumYear is { } albumYear) w.WriteNumber("albumYear", albumYear);
        w.WriteString("artist", m.Artist);
        w.WriteNumber("duration", Finite(m.Duration, "duration"));
        w.WriteNumber("elapsed", Finite(m.Elapsed, "elapsed"));
        w.WriteNumber("elapsedAt", Finite(m.ElapsedAt, "elapsedAt"));
        if (m.Liked is { } liked) w.WriteBoolean("liked", liked);
        if (m.OtherAppName is not null) w.WriteString("otherAppName", m.OtherAppName);
        WriteStringDict(w, "palette", m.Palette);
        w.WriteString("phase", m.Phase);
        w.WriteNumber("playbackRate", Finite(m.PlaybackRate, "playbackRate"));
        w.WriteBoolean("playing", m.Playing);
        w.WriteString("sourceDot", m.SourceDot);
        w.WriteString("sourceName", m.SourceName);
        w.WriteString("title", m.Title);
        if (m.TrackKey is not null) w.WriteString("trackKey", m.TrackKey);
        if (m.TrackNo is { } trackNo) w.WriteNumber("trackNo", trackNo);
        WriteHeader(w, m.Type);
    }

    private static void WriteLyrics(Utf8JsonWriter w, RemoteLyrics m)
    {
        // lines, trackKey, type, v
        w.WriteStartArray("lines");
        foreach (var line in m.Lines)
        {
            w.WriteStartObject();
            w.WriteNumber("t", Finite(line.T, "lines[].t"));
            w.WriteString("text", line.Text);
            if (line.Tr is not null) w.WriteString("tr", line.Tr);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        if (m.TrackKey is not null) w.WriteString("trackKey", m.TrackKey);
        WriteHeader(w, m.Type);
    }

    private static void WriteArtwork(Utf8JsonWriter w, RemoteArtwork m)
    {
        // backdropLuminance, backdropPNG, coverJPEG, trackKey, type, v
        if (m.BackdropLuminance is { } lum) w.WriteNumber("backdropLuminance", Finite(lum, "backdropLuminance"));
        if (m.BackdropPng is not null) w.WriteString("backdropPNG", m.BackdropPng);
        if (m.CoverJpeg is not null) w.WriteString("coverJPEG", m.CoverJpeg);
        if (m.TrackKey is not null) w.WriteString("trackKey", m.TrackKey);
        WriteHeader(w, m.Type);
    }

    private static void WriteQuota(Utf8JsonWriter w, RemoteQuota m)
    {
        // cards, now, plans, problems, providerUpdatedAt, reason, showUsed, stale, staleAfter, status,
        // type, updatedAt, updatedMinutes, v
        w.WriteStartArray("cards");
        foreach (var card in m.Cards)
        {
            w.WriteStartObject();
            if (card.Amount is { } amount) w.WriteNumber("amount", Finite(amount, "cards[].amount"));
            w.WriteStartArray("colors");
            foreach (var c in card.Colors) w.WriteStringValue(c);
            w.WriteEndArray();
            w.WriteString("id", card.Id);
            w.WriteString("kind", card.Kind);
            w.WriteString("provider", card.Provider);
            if (card.ResetsAt is { } resetsAt) w.WriteNumber("resetsAt", Finite(resetsAt, "cards[].resetsAt"));
            w.WriteString("title", card.Title);
            if (card.Unit is not null) w.WriteString("unit", card.Unit);
            if (card.Used is { } used) w.WriteNumber("used", Finite(used, "cards[].used"));
            if (card.WindowMinutes is { } window) w.WriteNumber("windowMinutes", Finite(window, "cards[].windowMinutes"));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteNumber("now", Finite(m.Now, "now"));
        WriteStringDict(w, "plans", m.Plans);
        WriteStringDict(w, "problems", m.Problems);
        WriteDoubleDict(w, "providerUpdatedAt", m.ProviderUpdatedAt);
        if (m.Reason is not null) w.WriteString("reason", m.Reason);
        w.WriteBoolean("showUsed", m.ShowUsed);
        WriteIntDict(w, "stale", m.Stale);
        w.WriteNumber("staleAfter", Finite(m.StaleAfter, "staleAfter"));
        w.WriteString("status", m.Status);
        WriteHeader(w, m.Type);
        if (m.UpdatedAt is { } updatedAt) w.WriteNumber("updatedAt", Finite(updatedAt, "updatedAt"));
        if (m.UpdatedMinutes is { } updatedMinutes) w.WriteNumber("updatedMinutes", updatedMinutes);
    }

    private static void WriteCost(Utf8JsonWriter w, RemoteCost m)
    {
        // dayLabels, days, now, period, providers, scanning, type, updatedAt, updatedMinutes, v
        w.WriteStartArray("dayLabels");
        foreach (var label in m.DayLabels) w.WriteStringValue(label);
        w.WriteEndArray();
        w.WriteStartArray("days");
        foreach (var day in m.Days) w.WriteNumberValue(day);
        w.WriteEndArray();
        w.WriteNumber("now", Finite(m.Now, "now"));
        w.WriteString("period", m.Period);
        w.WriteStartArray("providers");
        foreach (var provider in m.Providers)
        {
            w.WriteStartObject();
            w.WriteStartArray("daily");
            foreach (var v in provider.Daily) w.WriteNumberValue(Finite(v, "providers[].daily"));
            w.WriteEndArray();
            w.WriteStartArray("models");
            foreach (var model in provider.Models)
            {
                w.WriteStartObject();
                w.WriteStartArray("colors");
                foreach (var c in model.Colors) w.WriteStringValue(c);
                w.WriteEndArray();
                w.WriteString("id", model.Id);
                w.WriteString("name", model.Name);
                w.WriteNumber("tokens", model.Tokens);
                w.WriteNumber("usd", Finite(model.Usd, "models[].usd"));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteString("name", provider.Name);
            w.WriteNumber("total", Finite(provider.Total, "providers[].total"));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteBoolean("scanning", m.Scanning);
        WriteHeader(w, m.Type);
        if (m.UpdatedAt is { } updatedAt) w.WriteNumber("updatedAt", Finite(updatedAt, "updatedAt"));
        if (m.UpdatedMinutes is { } updatedMinutes) w.WriteNumber("updatedMinutes", updatedMinutes);
    }

    private static void WriteStringDict(Utf8JsonWriter w, string name, Dictionary<string, string> dict)
    {
        w.WriteStartObject(name);
        foreach (var key in SortedKeys(dict.Keys)) w.WriteString(key, dict[key]);
        w.WriteEndObject();
    }

    private static void WriteDoubleDict(Utf8JsonWriter w, string name, Dictionary<string, double> dict)
    {
        w.WriteStartObject(name);
        foreach (var key in SortedKeys(dict.Keys)) w.WriteNumber(key, Finite(dict[key], name + "." + key));
        w.WriteEndObject();
    }

    private static void WriteIntDict(Utf8JsonWriter w, string name, Dictionary<string, int> dict)
    {
        w.WriteStartObject(name);
        foreach (var key in SortedKeys(dict.Keys)) w.WriteNumber(key, dict[key]);
        w.WriteEndObject();
    }

    private static List<string> SortedKeys(IEnumerable<string> keys)
    {
        var list = new List<string>(keys);
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    private static double Finite(double value, string field)
    {
        if (!double.IsFinite(value)) throw new ArgumentException($"field '{field}' must be a finite number (got {value})");
        return value;
    }

    // ── 解码 ────────────────────────────────────────────────────────────────

    private sealed class DecodeFail : Exception
    {
        public DecodeFail(string message) : base(message) { }
    }

    /// <summary>
    /// 解析一条客户端消息（hello / cmd；其余类型也能解出来，但服务端只接受 hello/cmd）。
    /// 失败时 error 为便于排查的说明；服务端统一映射为 reject("invalidMessage")。
    /// </summary>
    public static bool TryDecode(byte[] utf8, out RemoteMessage? message, out string? error)
    {
        message = null;
        error = null;
        if (utf8 is null) { error = "payload is null"; return false; }
        if (utf8.Length > RemoteProtocol.MaxMessageBytes)
        {
            error = $"payload is {utf8.Length} bytes, exceeds {RemoteProtocol.MaxMessageBytes}";
            return false;
        }
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(utf8, DocOptions);
        }
        catch (JsonException ex)
        {
            error = "invalid JSON: " + ex.Message;
            return false;
        }
        using (doc)
        {
            try
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new DecodeFail("root must be a JSON object");
                var version = RequiredInt(root, "v");
                if (version != RemoteProtocol.Version) throw new DecodeFail($"unsupported version {version}");
                var type = RequiredString(root, "type");
                message = type switch
                {
                    "hello" => DecodeHello(root),
                    "cmd" => DecodeCommand(root),
                    "welcome" => DecodeWelcome(root),
                    "reject" => DecodeReject(root),
                    "appearance" => DecodeAppearance(root),
                    "music" => DecodeMusic(root),
                    "lyrics" => DecodeLyrics(root),
                    "artwork" => DecodeArtwork(root),
                    "quota" => DecodeQuota(root),
                    "cost" => DecodeCost(root),
                    _ => throw new DecodeFail($"unknown type '{type}'"),
                };
                return true;
            }
            catch (DecodeFail ex)
            {
                error = ex.Message;
                message = null;
                return false;
            }
        }
    }

    private static RemoteHello DecodeHello(JsonElement o) => new()
    {
        Code = OptionalString(o, "code"),
        Token = OptionalString(o, "token"),
        Device = RequiredString(o, "device"),
    };

    private static RemoteCommand DecodeCommand(JsonElement o)
    {
        var actionWire = RequiredString(o, "action");
        if (!RemoteWire.TryParseAction(actionWire, out var action)) throw new DecodeFail($"unknown action '{actionWire}'");
        var trackKey = OptionalString(o, "trackKey");
        RemoteCostPeriod? period = null;
        var periodWire = OptionalString(o, "period");
        if (periodWire is not null)
        {
            if (!RemoteWire.TryParsePeriod(periodWire, out var p)) throw new DecodeFail($"unknown period '{periodWire}'");
            period = p;
        }
        if (action == RemoteCommandAction.SetCostPeriod)
        {
            if (period is null || trackKey is not null) throw new DecodeFail("setCostPeriod requires period and forbids trackKey");
        }
        else
        {
            if (string.IsNullOrEmpty(trackKey) || period is not null) throw new DecodeFail($"{actionWire} requires non-empty trackKey and forbids period");
        }
        return new RemoteCommand { Action = action, TrackKey = trackKey, Period = period };
    }

    private static RemoteWelcome DecodeWelcome(JsonElement o) => new()
    {
        Token = OptionalString(o, "token"),
        MacName = RequiredString(o, "macName"),
    };

    private static RemoteReject DecodeReject(JsonElement o) => new()
    {
        Reason = RequiredString(o, "reason"),
    };

    private static RemotePalette DecodePalette(JsonElement o) => new()
    {
        Name = RequiredString(o, "name"),
        IsLight = RequiredBool(o, "isLight"),
        Colors = RequiredStringDict(o, "colors"),
        InkScale = RequiredDouble(o, "inkScale"),
        GlowWarm = RequiredDouble(o, "glowWarm"),
        GlowCool = RequiredDouble(o, "glowCool"),
        AlbumGlow = RequiredDouble(o, "albumGlow"),
        Shadow = RequiredDouble(o, "shadow"),
        PanelShadow = RequiredDouble(o, "panelShadow"),
    };

    private static RemoteAppearance DecodeAppearance(JsonElement o) => new()
    {
        Palette = DecodePalette(RequiredObject(o, "palette")),
        CoverTint = RequiredString(o, "coverTint"),
        LyricsTranslation = RequiredBool(o, "lyricsTranslation"),
        LyricsMode = RequiredBool(o, "lyricsMode"),
        IdleShowsQuota = RequiredBool(o, "idleShowsQuota"),
        MusicMiddle = RequiredString(o, "musicMiddle"),
        FontScheme = RequiredString(o, "fontScheme"),
        FontWeightAdjust = RequiredDouble(o, "fontWeightAdjust"),
        FontBevel = RequiredDouble(o, "fontBevel"),
        JapaneseFont = RequiredString(o, "japaneseFont"),
    };

    private static RemoteMusic DecodeMusic(JsonElement o) => new()
    {
        Phase = RequiredString(o, "phase"),
        OtherAppName = OptionalString(o, "otherAppName"),
        Title = RequiredString(o, "title"),
        Artist = RequiredString(o, "artist"),
        Album = RequiredString(o, "album"),
        AlbumYear = OptionalInt(o, "albumYear"),
        TrackNo = OptionalInt(o, "trackNo"),
        SourceName = RequiredString(o, "sourceName"),
        SourceDot = RequiredString(o, "sourceDot"),
        Elapsed = RequiredDouble(o, "elapsed"),
        ElapsedAt = RequiredDouble(o, "elapsedAt"),
        Playing = RequiredBool(o, "playing"),
        PlaybackRate = RequiredDouble(o, "playbackRate"),
        Duration = RequiredDouble(o, "duration"),
        Liked = OptionalBool(o, "liked"),
        TrackKey = OptionalString(o, "trackKey"),
        Palette = RequiredStringDict(o, "palette"),
    };

    private static RemoteLyrics DecodeLyrics(JsonElement o)
    {
        var lines = new List<RemoteLyricLine>();
        foreach (var item in RequiredArray(o, "lines"))
        {
            if (item.ValueKind != JsonValueKind.Object) throw new DecodeFail("lyrics.lines[] must be objects");
            lines.Add(new RemoteLyricLine
            {
                T = RequiredDouble(item, "t"),
                Text = RequiredString(item, "text"),
                Tr = OptionalString(item, "tr"),
            });
        }
        return new RemoteLyrics { TrackKey = OptionalString(o, "trackKey"), Lines = lines };
    }

    private static RemoteArtwork DecodeArtwork(JsonElement o) => new()
    {
        TrackKey = OptionalString(o, "trackKey"),
        CoverJpeg = OptionalString(o, "coverJPEG"),
        BackdropPng = OptionalString(o, "backdropPNG"),
        BackdropLuminance = OptionalDouble(o, "backdropLuminance"),
    };

    private static RemoteQuota DecodeQuota(JsonElement o)
    {
        var cards = new List<RemoteQuotaCard>();
        foreach (var item in RequiredArray(o, "cards"))
        {
            if (item.ValueKind != JsonValueKind.Object) throw new DecodeFail("quota.cards[] must be objects");
            cards.Add(new RemoteQuotaCard
            {
                Id = RequiredString(item, "id"),
                Provider = RequiredString(item, "provider"),
                Title = RequiredString(item, "title"),
                Kind = RequiredString(item, "kind"),
                Used = OptionalDouble(item, "used"),
                WindowMinutes = OptionalDouble(item, "windowMinutes"),
                ResetsAt = OptionalDouble(item, "resetsAt"),
                Amount = OptionalDouble(item, "amount"),
                Unit = OptionalString(item, "unit"),
                Colors = RequiredStringArray(item, "colors"),
            });
        }
        return new RemoteQuota
        {
            Status = RequiredString(o, "status"),
            Reason = OptionalString(o, "reason"),
            Cards = cards,
            UpdatedMinutes = OptionalInt(o, "updatedMinutes"),
            UpdatedAt = OptionalDouble(o, "updatedAt"),
            ProviderUpdatedAt = RequiredDoubleDict(o, "providerUpdatedAt"),
            StaleAfter = RequiredDouble(o, "staleAfter"),
            Stale = RequiredIntDict(o, "stale"),
            Problems = RequiredStringDict(o, "problems"),
            Plans = RequiredStringDict(o, "plans"),
            ShowUsed = RequiredBool(o, "showUsed"),
            Now = RequiredDouble(o, "now"),
        };
    }

    private static RemoteCost DecodeCost(JsonElement o)
    {
        var providers = new List<RemoteCostProvider>();
        foreach (var item in RequiredArray(o, "providers"))
        {
            if (item.ValueKind != JsonValueKind.Object) throw new DecodeFail("cost.providers[] must be objects");
            var models = new List<RemoteCostModel>();
            foreach (var m in RequiredArray(item, "models"))
            {
                if (m.ValueKind != JsonValueKind.Object) throw new DecodeFail("cost.providers[].models[] must be objects");
                models.Add(new RemoteCostModel
                {
                    Id = RequiredString(m, "id"),
                    Name = RequiredString(m, "name"),
                    Usd = RequiredDouble(m, "usd"),
                    Tokens = RequiredLong(m, "tokens"),
                    Colors = RequiredStringArray(m, "colors"),
                });
            }
            var daily = new List<double>();
            foreach (var d in RequiredArray(item, "daily"))
            {
                if (d.ValueKind != JsonValueKind.Number || !d.TryGetDouble(out var v) || !double.IsFinite(v))
                    throw new DecodeFail("cost.providers[].daily[] must be finite numbers");
                daily.Add(v);
            }
            providers.Add(new RemoteCostProvider
            {
                Name = RequiredString(item, "name"),
                Models = models,
                Daily = daily,
                Total = RequiredDouble(item, "total"),
            });
        }
        var days = new List<int>();
        foreach (var d in RequiredArray(o, "days"))
        {
            if (d.ValueKind != JsonValueKind.Number || !d.TryGetInt32(out var day)) throw new DecodeFail("cost.days[] must be 32-bit integers");
            days.Add(day);
        }
        var dayLabels = new List<string>();
        foreach (var s in RequiredArray(o, "dayLabels"))
        {
            if (s.ValueKind != JsonValueKind.String) throw new DecodeFail("cost.dayLabels[] must be strings");
            dayLabels.Add(s.GetString()!);
        }
        return new RemoteCost
        {
            Providers = providers,
            Period = RequiredString(o, "period"),
            Days = days,
            DayLabels = dayLabels,
            UpdatedMinutes = OptionalInt(o, "updatedMinutes"),
            UpdatedAt = OptionalDouble(o, "updatedAt"),
            Scanning = RequiredBool(o, "scanning"),
            Now = RequiredDouble(o, "now"),
        };
    }

    // ── 严格取值辅助 ────────────────────────────────────────────────────────

    // 同名键重复时以最后一次为准（与 Swift JSONDecoder 行为一致）。
    private static bool TryGet(JsonElement obj, string name, out JsonElement value)
    {
        var found = false;
        value = default;
        foreach (var p in obj.EnumerateObject())
        {
            if (p.Name == name)
            {
                value = p.Value;
                found = true;
            }
        }
        return found;
    }

    private static JsonElement RequiredObject(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind != JsonValueKind.Object)
            throw new DecodeFail($"field '{name}' must be an object");
        return e;
    }

    private static string RequiredString(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind != JsonValueKind.String)
            throw new DecodeFail($"field '{name}' must be a string");
        return e.GetString()!;
    }

    private static string? OptionalString(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind == JsonValueKind.Null) return null;
        if (e.ValueKind != JsonValueKind.String) throw new DecodeFail($"field '{name}' must be a string or null");
        return e.GetString()!;
    }

    private static bool RequiredBool(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e)) throw new DecodeFail($"field '{name}' is required");
        return e.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new DecodeFail($"field '{name}' must be a boolean"),
        };
    }

    private static bool? OptionalBool(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind == JsonValueKind.Null) return null;
        return e.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new DecodeFail($"field '{name}' must be a boolean or null"),
        };
    }

    private static double RequiredDouble(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind != JsonValueKind.Number || !e.TryGetDouble(out var v) || !double.IsFinite(v))
            throw new DecodeFail($"field '{name}' must be a finite number");
        return v;
    }

    private static double? OptionalDouble(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind == JsonValueKind.Null) return null;
        if (e.ValueKind != JsonValueKind.Number || !e.TryGetDouble(out var v) || !double.IsFinite(v))
            throw new DecodeFail($"field '{name}' must be a finite number or null");
        return v;
    }

    private static int RequiredInt(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind != JsonValueKind.Number) throw new DecodeFail($"field '{name}' must be an integer");
        if (e.TryGetInt64(out var l))
        {
            if (l < int.MinValue || l > int.MaxValue) throw new DecodeFail($"field '{name}' is out of 32-bit range");
            return (int)l;
        }
        // 也接受 1.0 / 1e3 这类数学上为整数的 JSON 数字吗？协议文档要求 “Int 是 JSON 整数”，这里严格要求整数字面量。
        throw new DecodeFail($"field '{name}' must be an integer");
    }

    private static int? OptionalInt(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind == JsonValueKind.Null) return null;
        if (e.ValueKind != JsonValueKind.Number) throw new DecodeFail($"field '{name}' must be an integer or null");
        if (e.TryGetInt64(out var l))
        {
            if (l < int.MinValue || l > int.MaxValue) throw new DecodeFail($"field '{name}' is out of 32-bit range");
            return (int)l;
        }
        throw new DecodeFail($"field '{name}' must be an integer");
    }

    private static long RequiredLong(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind != JsonValueKind.Number || !e.TryGetInt64(out var l))
            throw new DecodeFail($"field '{name}' must be an integer");
        return l;
    }

    private static List<string> RequiredStringArray(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind != JsonValueKind.Array) throw new DecodeFail($"field '{name}' must be an array");
        var list = new List<string>();
        foreach (var item in e.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) throw new DecodeFail($"field '{name}[]' must contain strings");
            list.Add(item.GetString()!);
        }
        return list;
    }

    private static JsonElement.ArrayEnumerator RequiredArray(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind != JsonValueKind.Array) throw new DecodeFail($"field '{name}' must be an array");
        return e.EnumerateArray();
    }

    private static Dictionary<string, string> RequiredStringDict(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind != JsonValueKind.Object) throw new DecodeFail($"field '{name}' must be an object");
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in e.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.String) throw new DecodeFail($"field '{name}.{p.Name}' must be a string");
            dict[p.Name] = p.Value.GetString()!;
        }
        return dict;
    }

    private static Dictionary<string, double> RequiredDoubleDict(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind != JsonValueKind.Object) throw new DecodeFail($"field '{name}' must be an object");
        var dict = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var p in e.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetDouble(out var v) || !double.IsFinite(v))
                throw new DecodeFail($"field '{name}.{p.Name}' must be a finite number");
            dict[p.Name] = v;
        }
        return dict;
    }

    private static Dictionary<string, int> RequiredIntDict(JsonElement o, string name)
    {
        if (!TryGet(o, name, out var e) || e.ValueKind != JsonValueKind.Object) throw new DecodeFail($"field '{name}' must be an object");
        var dict = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in e.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out var v))
                throw new DecodeFail($"field '{name}.{p.Name}' must be a 32-bit integer");
            dict[p.Name] = v;
        }
        return dict;
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// 鉴权 / 配对 / 地址判断（对应原版 RemoteProtocol.swift 的 RemoteAuth、RemotePairingLimiter、TrackIdentity）
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>配对码、设备 token、hello 校验、私网地址判断。与 Swift 原版逐行对齐。</summary>
public static class RemoteAuth
{
    private const string TokenAlphabet = "0123456789abcdef";

    /// <summary>随机 6 位数字配对码（0..999999，前导零补齐；原版 Int.random(in: 0..&lt;1_000_000) + %06d）。</summary>
    public static string NewPairingCode()
    {
        return RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>随机设备 token：32 字节 → 64 位小写十六进制（原版 32 随机字节 hex）。</summary>
    public static string NewToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>配对码必须恰好 6 个 ASCII 数字。</summary>
    public static bool ValidCode(string? code)
    {
        if (code is null || code.Length != 6) return false;
        foreach (var c in code) if (c < '0' || c > '9') return false;
        return true;
    }

    /// <summary>token 必须恰好 64 位小写十六进制（0-9a-f）。</summary>
    public static bool ValidToken(string? token)
    {
        if (token is null || token.Length != 64) return false;
        foreach (var c in token)
        {
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
        }
        return true;
    }

    /// <summary>
    /// hello 合法性（原版 RemoteAuth.validHello）：
    /// device trim 后非空、字素 ≤100、无控制字符；code 与 token 恰好给一个且格式合法。
    /// </summary>
    public static bool ValidHello(RemoteHello hello)
    {
        if (hello is null) return false;
        var name = (hello.Device ?? "").Trim();
        if (name.Length == 0) return false;
        // Swift String.count 是字素簇数量；用 StringInfo 近似对齐（对中文/emoji 与 Swift 一致）。
        if (new StringInfo(name).LengthInTextElements > 100) return false;
        // Swift CharacterSet.controlCharacters（C0 + C1）；char.IsControl 覆盖同样范围。
        foreach (var c in name) if (char.IsControl(c)) return false;

        var hasCode = hello.Code is not null;
        var hasToken = hello.Token is not null;
        if (!hasCode && !hasToken) return false;
        if (hasCode && hasToken) return false;
        return hasCode ? ValidCode(hello.Code) : ValidToken(hello.Token);
    }

    /// <summary>常量时间字符串比较（UTF-8 字节；长度不同直接 false，与原版一致）。</summary>
    public static bool Equal(string a, string b)
    {
        var x = Encoding.UTF8.GetBytes(a);
        var y = Encoding.UTF8.GetBytes(b);
        if (x.Length != y.Length) return false;
        return CryptographicOperations.FixedTimeEquals(x, y);
    }

    /// <summary>token 的 SHA-256 小写十六进制（设备表只存摘要，不存 token 明文）。</summary>
    public static string TokenSha256(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    }

    /// <summary>按 token 找已配对设备；token 格式非法或未命中返回 null。</summary>
    public static RemoteDeviceInfo? DeviceFor(string token, IEnumerable<RemoteDeviceInfo> devices)
    {
        if (!ValidToken(token)) return null;
        var digest = TokenSha256(token);
        foreach (var d in devices)
        {
            if (Equal(d.TokenSha256 ?? "", digest)) return d;
        }
        return null;
    }

    /// <summary>
    /// 私网/本机地址判断（原版 RemoteAuth.isPrivateAddress）：
    /// IPv4 10/8、127/8、172.16/12、192.168/16、169.254/16；IPv6 ::1、fe80::/10、fc00::/7（fd 开头）、
    /// ::ffff:a.b.c.d 映射的私网 IPv4。带 %zone 的 IPv6 允许（跳过 zone），IPv4 带 % 直接拒绝。
    /// </summary>
    public static bool IsPrivateAddress(string? address)
    {
        if (address is null) return false;
        // 原版：address.lowercased().split(separator: "%").first
        var lowered = address.ToLowerInvariant();
        var s = lowered.Split('%')[0];
        if (s.Contains(':'))
        {
            var b = ParseIpv6(s);
            if (b is null) return false;
            var allZero15 = true;
            for (var i = 0; i < 15; i++) if (b[i] != 0) { allZero15 = false; break; }
            if (allZero15 && b[15] == 1) return true; // ::1
            var allZero10 = true;
            for (var i = 0; i < 10; i++) if (b[i] != 0) { allZero10 = false; break; }
            if (allZero10 && b[10] == 0xff && b[11] == 0xff)
                return PrivateV4(b[12], b[13], b[14], b[15]); // ::ffff:a.b.c.d
            if (b[0] == 0xfd) return true; // fd00::/8（原版只认 0xfd，不是完整 fc00::/7）
            if (b[0] == 0xfe && (b[1] & 0xc0) == 0x80) return true; // fe80::/10
            return false;
        }
        if (address.Contains('%')) return false;
        var v4 = ParseIpv4(s);
        return v4 is not null && PrivateV4(v4[0], v4[1], v4[2], v4[3]);
    }

    private static bool PrivateV4(byte a, byte b, byte c, byte d)
    {
        _ = c;
        _ = d;
        // 原版 RemoteAuth.privateV4：10/8、127/8、172.16/12、192.168/16、169.254/16。
        if (a == 10 || a == 127) return true;
        if (a == 172 && b >= 16 && b <= 31) return true;
        if (a == 192 && b == 168) return true;
        if (a == 169 && b == 254) return true;
        return false;
    }

    // 对应 Swift `s.split(separator: ".", omittingEmptySubsequences: false)` + `UInt8(part)`。
    private static byte[]? ParseIpv4(string s)
    {
        var parts = s.Split('.');
        if (parts.Length != 4) return null;
        var bytes = new byte[4];
        for (var i = 0; i < 4; i++)
        {
            var part = parts[i];
            if (part.Length == 0) return null;
            foreach (var c in part) if (c < '0' || c > '9') return null;
            if (!byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return null;
            bytes[i] = value;
        }
        return bytes;
    }

    // 对应 Swift RemoteAuth.ipv6(_:)（支持 "::" 缩写与末段内嵌 IPv4）。
    private static byte[]? ParseIpv6(string s)
    {
        if (s.Contains('.'))
        {
            var colon = s.LastIndexOf(':');
            if (colon < 0) return null;
            var v4 = ParseIpv4(s[(colon + 1)..]);
            if (v4 is null) return null;
            var hi = ((v4[0] << 8) | v4[1]).ToString("x", CultureInfo.InvariantCulture);
            var lo = ((v4[2] << 8) | v4[3]).ToString("x", CultureInfo.InvariantCulture);
            s = s[..(colon + 1)] + hi + ":" + lo;
        }

        var halves = s.Split("::");
        if (halves.Length > 2) return null;
        var a = ParseIpv6Words(halves[0]);
        if (a is null) return null;
        var b = halves.Length == 2 ? ParseIpv6Words(halves[1]) : new List<ushort>();
        if (b is null) return null;

        var n = a.Count + b.Count;
        if (halves.Length == 2 ? n >= 8 : n != 8) return null;

        var words = new ushort[8];
        var index = 0;
        foreach (var w in a) words[index++] = w;
        index = 8 - b.Count;
        foreach (var w in b) words[index++] = w;

        var result = new byte[16];
        for (var i = 0; i < 8; i++)
        {
            result[i * 2] = (byte)(words[i] >> 8);
            result[i * 2 + 1] = (byte)(words[i] & 0xff);
        }
        return result;
    }

    private static List<ushort>? ParseIpv6Words(string half)
    {
        var words = new List<ushort>();
        if (half.Length == 0) return words;
        var parts = half.Split(':');
        foreach (var part in parts)
        {
            if (part.Length == 0 || part.Length > 4) return null;
            foreach (var c in part)
            {
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return null;
            }
            words.Add(ushort.Parse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        }
        return words;
    }
}

/// <summary>
/// 配对失败限流（原版 RemotePairingLimiter）：同一地址 300 秒窗口内失败 5 次 → 封禁 300 秒。
/// 服务端在锁内调用；本身不额外加锁（也可单独使用，但调用方需自行串行化）。
/// </summary>
public sealed class RemotePairingLimiter
{
    private sealed class Entry
    {
        public int Failures;
        public double Touched;
        public double BlockedUntil;
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>该地址当前是否处于封禁中（顺带清理 300 秒内未触达的旧记录）。</summary>
    public bool Blocked(string address, double now)
    {
        Prune(now);
        if (!_entries.TryGetValue(address, out var e)) return false;
        return e.BlockedUntil > 0 && now < e.BlockedUntil;
    }

    /// <summary>记录一次配对失败；达到 5 次时封禁 300 秒。</summary>
    public void Failed(string address, double now)
    {
        if (!_entries.TryGetValue(address, out var e))
        {
            e = new Entry();
            _entries[address] = e;
        }
        if (e.BlockedUntil > 0 && now >= e.BlockedUntil)
        {
            e.Failures = 0;
            e.BlockedUntil = 0;
        }
        e.Failures++;
        e.Touched = now;
        if (e.Failures >= RemoteProtocol.PairingMaxFailures)
            e.BlockedUntil = now + RemoteProtocol.PairingFailureWindow.TotalSeconds;
    }

    /// <summary>配对成功：清除该地址的失败记录（原版 entries[address] = nil）。</summary>
    public void Succeeded(string address)
    {
        _entries.Remove(address);
    }

    private void Prune(double now)
    {
        List<string>? stale = null;
        foreach (var (address, e) in _entries)
        {
            if (now - e.Touched >= RemoteProtocol.PairingFailureWindow.TotalSeconds)
            {
                stale ??= new List<string>();
                stale.Add(address);
            }
        }
        if (stale is null) return;
        foreach (var address in stale) _entries.Remove(address);
    }
}

/// <summary>当前曲目身份：source（来源名/包名）+ key（曲目唯一键）。</summary>
public readonly record struct RemoteTrackIdentity(string Source, string Key);

/// <summary>
/// 曲目身份 → 线上 trackKey（原版 RemoteStateBridge.trackKey：
/// JSONEncoder 默认参数编码 [source, key] → UTF-8 → base64；斜杠会被转义为 \/）。
/// </summary>
public static class RemoteTrack
{
    /// <summary>null 身份 → null；否则 base64(JSON([source, key]))。</summary>
    public static string? Key(RemoteTrackIdentity? identity)
    {
        if (identity is not { } id) return null;
        return Key(id.Source, id.Key);
    }

    public static string Key(string source, string key)
    {
        // Swift JSONEncoder 默认：["a","b"]；转义规则见 SwiftJsonString。
        var json = "[" + SwiftJsonString(source) + "," + SwiftJsonString(key) + "]";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    // Swift JSONEncoder 默认转义：引号、反斜杠、斜杠、控制字符；中文等非 ASCII 原样。
    private static string SwiftJsonString(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '/': sb.Append("\\/"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u");
                        sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }
}
