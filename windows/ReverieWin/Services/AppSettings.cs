using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReverieWin.Services;

public sealed class ExtraCredential
{
    public string ApiKey { get; set; } = "";
    public string WebCookie { get; set; } = "";
    public string Region { get; set; } = "auto";
    public string BaseUrl { get; set; } = "";
    public string AccessKeyId { get; set; } = "";
    public string SecretAccessKey { get; set; } = "";

    public bool HasAny => !string.IsNullOrWhiteSpace(ApiKey) || !string.IsNullOrWhiteSpace(WebCookie)
        || !string.IsNullOrWhiteSpace(BaseUrl) || !string.IsNullOrWhiteSpace(AccessKeyId)
        || !string.IsNullOrWhiteSpace(SecretAccessKey);
}

/// <summary>Persisted preferences mirroring the upstream SettingsStore, in %LOCALAPPDATA%\ReverieWin\settings.json.</summary>
public static partial class AppSettings
{
    internal static bool Simulation { get; set; }
#if CALIBRATION
    internal static readonly string FolderPath = Path.Combine(
        Path.GetTempPath(), "ReverieWin-tests", "check-"+Guid.NewGuid().ToString("N"));
#else
    internal static readonly string FolderPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReverieWin");
#endif
    private static readonly string FilePath = Path.Combine(FolderPath, "settings.json");
    private static readonly string CredentialsPath = Path.Combine(FolderPath, "credentials.dat");
    private static readonly string LegacyCredentialsPath = Path.Combine(FolderPath, "credentials.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
        WriteIndented = true,
    };

    /// <summary>Appearance theme / backdrop: night, light, butter, pink, system.</summary>
    public static string Theme { get; set; } = "night";
    public static double GlowStrength { get; set; } = 1;
    public static string GlowFinish { get; set; } = "classic";
    public static int WidgetBoxTransparency { get; set; }
    internal static int TileTextPercent {get;set;}=100;
    internal static int CardRadius {get;set;}=32;
    internal static int CardShadowPercent {get;set;}=100;
    internal static DayPlan Daily { get; set; } = new();
    internal static AmbientPlan Ambient { get; set; } = new();
    // Instant preference, independent of any unapplied wallpaper/rotation draft.
    internal static bool WallpaperMuted { get; private set; } = true;
    internal static bool SaveWallpaperMuted(bool muted)
    {
        var before=WallpaperMuted;
        WallpaperMuted=muted;
        if(TrySave())return true;
        WallpaperMuted=before;
        return false;
    }
    internal static bool UsageEnabled => !Ambient.Enabled || Ambient.IncludeUsage;
    internal static bool NeedsSetup { get; set; }
    public static string Source { get; set; } = "";
    public static bool Lyrics { get; set; } = true;
    public static bool Translation { get; set; } = false;
    public static int LayoutCover { get; set; } = 528;
    public static int LayoutLyric { get; set; } = 960;

    /// <summary>Set once the bundled font has been installed into the user font folder.</summary>
    public static bool FontInstalled { get; set; }

    public static int UsageInterval { get; set; } = 60;
    public static bool MonthDefault { get; set; }

    /// <summary>Custom display names per provider (dsh/coo/gemini); empty = default label.</summary>
    public static string DshThird { get; set; } = "codex";
    public static decimal ManualRate { get; set; } = 7m;
    public static bool AutoRate { get; set; } = true;
    public static decimal CachedRate { get; set; }
    public static DateTime RateDate { get; set; }
    public static decimal YuanPerDollar
    {
        get => AutoRate && CachedRate > 0 ? CachedRate : ManualRate;
        set => ManualRate = value;
    }
    public static string PageMode { get; set; } = "both";
    public static string? DragonLedger { get; set; }
    public static string? GeminiLedger { get; set; }
    public static decimal DshDailyBudget { get; set; }
    public static decimal DshMonthlyBudget { get; set; }
    public static Dictionary<string, string> Names { get; set; } = new();

    /// <summary>Legacy credential identifier. Kept for protected migration and removal only.</summary>
    private const string MusicId = "netease-music";
    private static string _legacyMusic = "";
    public static string NeteaseCookie =>
        ExtraCredentials.GetValueOrDefault(MusicId)?.WebCookie ?? _legacyMusic;

    internal static bool SaveMusicCookie(string? input)
    {
        if (input != null && (string.IsNullOrWhiteSpace(input) || input.Any(char.IsControl))) return false;
        if (_readFailed || (_legacyMusic.Length>0 && !TrySave())) return false;
        return UpdateCredential(MusicId,input==null ? null : new ExtraCredential { WebCookie=input.Trim() });
    }

    /// <summary>Per-provider billing mode: "paygo" (per-token) or "subscription" (quota plan).</summary>
    public static Dictionary<string, string> Billing { get; set; } = new();

    // ---- appearance / typeface
    public static string Language { get; set; } = "zh";
    public static string FontScheme { get; set; } = "alimama";
    public static double FontWeightAdjust { get; set; } = 0;
    public static double FontBevel { get; set; } = 60;
    public static string JapaneseFont { get; set; } = "Rounded Mplus 1c";
    public static string TextColor { get; set; } = "#F5F5F7";

    // ---- music
    public static string CoverStyle { get; set; } = "fullBleed";
    public static string CoverTint { get; set; } = "normal";
    public static string MusicRight { get; set; } = "lyrics";
    public static bool IdleShowsQuota { get; set; }
    public static List<string> AllowedSources { get; set; } = new();

    // ---- quota
    public static bool QuotaShowUsed { get; set; }
    public static bool CheckWindowsUpdates { get; set; }
    public static int QuotaRefreshMinutes { get; set; } = 5;
    public static List<string> QuotaSelected { get; set; } = new();
    public static Dictionary<string, string> QuotaTitles { get; set; } = new();
    public static List<string> EnabledExtraProviders { get; set; } = new();
    public static Dictionary<string, string> ExtraPlanLabels { get; set; } = new();
    public static string ClaudePlanLabel { get; set; } = "";
    public static string CodexPlanLabel { get; set; } = "";
    public static string AntigravityPlanLabel { get; set; } = "";

    // ---- spend
    public static string CostStyle { get; set; } = "ring";

    /// <summary>When the local spend ledger was last scanned (settings "Local records").</summary>
    public static DateTime? CostScanAt { get; set; }
    public static bool CostScanning { get; set; }

    // ---- display
    public static string TargetDisplay { get; set; } = "";
    private static readonly Dictionary<string, PanelTone> PanelTones = new(StringComparer.OrdinalIgnoreCase);
    // Only keep a second entry while this screen is showing original colors.
    private static readonly Dictionary<string, PanelTone> PausedPanelTones = new(StringComparer.OrdinalIgnoreCase);

    internal static PanelTone ToneFor(PanelMonitor? display) =>
        display is { Primary: false } m && !string.IsNullOrWhiteSpace(m.Uuid)
            ? PanelTones.GetValueOrDefault(m.Uuid) : default;

    internal static PanelTone CustomToneFor(PanelMonitor display) =>
        display.Primary || string.IsNullOrWhiteSpace(display.Uuid) ? default :
        PanelTones.GetValueOrDefault(display.Uuid, PausedPanelTones.GetValueOrDefault(display.Uuid));

    internal static bool SaveTone(PanelMonitor display, PanelTone tone, bool original = false)
    {
        if (display.Primary || string.IsNullOrWhiteSpace(display.Uuid)) return false;
        var previous = ToneFor(display);
        var paused = PausedPanelTones.GetValueOrDefault(display.Uuid);
        void Set(Dictionary<string, PanelTone> tones, PanelTone value)
        {
            if (value == default) tones.Remove(display.Uuid);
            else tones[display.Uuid] = value;
        }
        Set(PausedPanelTones, original ? CustomToneFor(display) : default);
        Set(PanelTones, original ? default : tone.Normalized());
        if (TrySave()) return true;
        Set(PanelTones, previous);
        Set(PausedPanelTones, paused);
        return false;
    }
    /// <summary>One-shot ultrawide migration (ScreenModel.swift UltrawideMigration) already handled.</summary>
    public static bool UltrawideMigrationDone { get; set; }
    public static bool EvictorEnabled { get; set; } = true;
    /// <summary>光标锁（鼠标进不了副屏）。原版 macOS 常开；Windows 上面板靠鼠标操作（悬停导航/点歌词/进度条/滚轮），
    /// 所以默认关，设置「屏幕与通用」里可以打开。</summary>
    public static bool CursorFenceEnabled { get; set; }

    /// <summary>Board settings code (版式工作台 BoardSettings JSON); null = official layout.</summary>
    public static string? BoardLayout { get; set; }

    /// <summary>Extra provider credentials (stored in a separate local file, never logged).</summary>
    public static Dictionary<string, ExtraCredential> ExtraCredentials { get; private set; } = new();

    public static string NameOf(string provider, string fallback) =>
        Names.TryGetValue(provider, out var name) && !string.IsNullOrWhiteSpace(name) ? name : fallback;

    public static string Mode(string provider) =>
        provider != "dsh" && Billing.TryGetValue(provider, out var mode) && mode == "subscription" ? "subscription" : "paygo";

    public static string BillingLabel(string provider) =>
        Mode(provider) == "subscription" ? Sk.Tr("订阅", "Subscription") : Sk.Tr("按量", "Metered");

    public static void ToggleMode(string provider) =>
        Billing[provider] = Mode(provider) == "subscription" ? "paygo" : "subscription";

    private sealed class SettingsDto
    {
        public double GlowStrength { get; set; } = 1;
        public string GlowFinish { get; set; } = "classic";
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int WidgetBoxTransparency { get; set; }
        public int TileTextPercent {get;set;}=100;
        public int CardRadius {get;set;}=32;
        public int CardShadowPercent {get;set;}=100;
        public DayPlan? Daily { get; set; }
        public AmbientPlan? Ambient { get; set; }
        public bool WallpaperMuted { get; set; } = true;
        public bool SetupPending { get; set; }
        public string Theme { get; set; } = "night";
        public string Source { get; set; } = "";
        public bool Lyrics { get; set; } = true;
        public bool Translation { get; set; } = false;
        public int UsageInterval { get; set; } = 60;
        public bool MonthDefault { get; set; }
        public bool FontInstalled { get; set; }
        public int LayoutCover { get; set; } = 528;
        public int LayoutLyric { get; set; } = 960;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? NeteaseCookie { get; set; }
        public string DshThird { get; set; } = "codex";
        public decimal YuanPerDollar { get; set; } = 7m;
        public bool? AutoRate { get; set; }
        public decimal CachedRate { get; set; }
        public DateTime RateDate { get; set; }
        public string PageMode { get; set; } = "both";
        public string? DragonLedger { get; set; }
        public string? GeminiLedger { get; set; }
        public decimal DshDailyBudget { get; set; }
        public decimal DshMonthlyBudget { get; set; }
        public Dictionary<string, string> Names { get; set; } = new();
        public Dictionary<string, string> Billing { get; set; } = new();
        public string Language { get; set; } = "zh";
        public string FontScheme { get; set; } = "alimama";
        public double FontWeightAdjust { get; set; }
        public double FontBevel { get; set; } = 60;
        public string JapaneseFont { get; set; } = "Rounded Mplus 1c";
        public string TextColor { get; set; } = "#F5F5F7";
        public string CoverStyle { get; set; } = "fullBleed";
        public string CoverTint { get; set; } = "normal";
        public string MusicRight { get; set; } = "lyrics";
        public bool IdleShowsQuota { get; set; }
        public List<string> AllowedSources { get; set; } = new();
        public bool QuotaShowUsed { get; set; }
        public bool CheckWindowsUpdates { get; set; }
        public int QuotaRefreshMinutes { get; set; } = 5;
        public List<string> QuotaSelected { get; set; } = new();
        public Dictionary<string, string> QuotaTitles { get; set; } = new();
        public List<string> EnabledExtraProviders { get; set; } = new();
        public Dictionary<string, string> ExtraPlanLabels { get; set; } = new();
        public string ClaudePlanLabel { get; set; } = "";
        public string CodexPlanLabel { get; set; } = "";
        public string AntigravityPlanLabel { get; set; } = "";
        public string CostStyle { get; set; } = "ring";
        public DateTime? CostScanAt { get; set; }
        public string TargetDisplay { get; set; } = "";
        public Dictionary<string, PanelTone>? PanelTones { get; set; }
        public Dictionary<string, PanelTone>? PausedPanelTones { get; set; }
        public bool UltrawideMigrationDone { get; set; }
        public bool EvictorEnabled { get; set; } = true;
        public bool CursorFenceEnabled { get; set; }
        public string? BoardLayout { get; set; }
    }

    private static bool _readFailed;

    public static void Load() => Load(null);

    private static void Load(SettingsDto? supplied)
    {
        NeedsSetup = supplied == null && !File.Exists(FilePath);
        try
        {
            if (!NeedsSetup)
            {
                var dto = supplied ?? JsonSerializer.Deserialize<SettingsDto>(File.ReadAllBytes(FilePath), JsonOpts);
                if (dto is null) throw new JsonException();
                {
                    TileTextPercent=dto.TileTextPercent is 90 or 110 ? dto.TileTextPercent:100;
                    CardRadius=Math.Clamp(dto.CardRadius,0,56);
                    CardShadowPercent=Math.Clamp(dto.CardShadowPercent,0,100);
                    Daily = dto.Daily?.Clean() ?? new();
                    Theme = dto.Theme;
                    GlowStrength = Math.Clamp(dto.GlowStrength,0,1);
                    WidgetBoxTransparency = Math.Clamp(dto.WidgetBoxTransparency,0,100);
                    GlowFinish = dto.GlowFinish is "frost" or "velvet" or "aurora" ? dto.GlowFinish : "classic";
                    Ambient = dto.Ambient?.Normalized() ?? new();
                    WallpaperMuted = dto.WallpaperMuted;
                    Ambient.ResolveSavedProject();
                    NeedsSetup = dto.SetupPending;
                    Source = dto.Source;
                    Lyrics = dto.Lyrics;
                    Translation = dto.Translation;
                    UsageInterval = Math.Max(15, dto.UsageInterval);
                    MonthDefault = dto.MonthDefault;
                    FontInstalled = dto.FontInstalled;
                    LayoutCover = Math.Clamp(dto.LayoutCover, 240, 640);
                    LayoutLyric = Math.Clamp(dto.LayoutLyric, 560, 1400);
                    _legacyMusic = dto.NeteaseCookie?.Trim() ?? "";
                    DshThird = dto.DshThird is "claude" or "antigravity" ? dto.DshThird : "codex";
                    ManualRate = dto.YuanPerDollar is >= 0.0001m and <= 1000m ? dto.YuanPerDollar : 7m;
                    AutoRate = dto.AutoRate ?? ManualRate == 7m;
                    if (dto.CachedRate is > 1m and < 30m && dto.RateDate > DateTime.MinValue && dto.RateDate <= DateTime.Today)
                    {
                        CachedRate = dto.CachedRate;
                        RateDate = dto.RateDate.Date;
                    }
                    DragonLedger = dto.DragonLedger;
                    GeminiLedger = dto.GeminiLedger;
                    PageMode = dto.PageMode is "original" or "dsh" ? dto.PageMode : "both";
                    DshDailyBudget = Math.Max(0, dto.DshDailyBudget);
                    DshMonthlyBudget = Math.Max(0, dto.DshMonthlyBudget);
                    Names = dto.Names ?? new();
                    Billing = dto.Billing ?? new();
                    Language = dto.Language is "en" ? "en" : "zh";
                    FontScheme = dto.FontScheme ?? "alimama";
                    FontWeightAdjust = Math.Clamp(dto.FontWeightAdjust, -3, 3);
                    FontBevel = Math.Clamp(dto.FontBevel, 1, 100);
                    JapaneseFont = string.IsNullOrWhiteSpace(dto.JapaneseFont) ? "Rounded Mplus 1c" : dto.JapaneseFont;
                    TextColor = string.IsNullOrWhiteSpace(dto.TextColor) ? "#F5F5F7" : dto.TextColor;
                    CoverStyle = dto.CoverStyle ?? "fullBleed";
                    CoverTint = dto.CoverTint ?? "normal";
                    MusicRight = dto.MusicRight ?? "lyrics";
                    IdleShowsQuota = dto.IdleShowsQuota;
                    AllowedSources = dto.AllowedSources ?? new();
                    QuotaShowUsed = dto.QuotaShowUsed;
                    CheckWindowsUpdates = dto.CheckWindowsUpdates;
                    QuotaRefreshMinutes = dto.QuotaRefreshMinutes is 2 or 5 or 10 or 15 ? dto.QuotaRefreshMinutes : 5;
                    QuotaSelected = dto.QuotaSelected ?? new();
                    QuotaTitles = dto.QuotaTitles ?? new();
                    EnabledExtraProviders = dto.EnabledExtraProviders ?? new();
                    ExtraPlanLabels = dto.ExtraPlanLabels ?? new();
                    ClaudePlanLabel = dto.ClaudePlanLabel ?? "";
                    CodexPlanLabel = dto.CodexPlanLabel ?? "";
                    AntigravityPlanLabel = dto.AntigravityPlanLabel ?? "";
                    CostStyle = dto.CostStyle ?? "ring";
                    CostScanAt = dto.CostScanAt;
                    TargetDisplay = dto.TargetDisplay ?? "";
                    PanelTones.Clear();
                    if (dto.PanelTones != null)
                        foreach (var (id, tone) in dto.PanelTones)
                            if (!string.IsNullOrWhiteSpace(id) && tone != default)
                                PanelTones[id] = tone.Normalized();
                    PausedPanelTones.Clear();
                    if (dto.PausedPanelTones != null)
                        foreach (var (id, tone) in dto.PausedPanelTones)
                            if (!string.IsNullOrWhiteSpace(id) && tone != default && !PanelTones.ContainsKey(id))
                                PausedPanelTones[id] = tone.Normalized();
                    UltrawideMigrationDone = dto.UltrawideMigrationDone;
                    EvictorEnabled = dto.EvictorEnabled;
                    CursorFenceEnabled = dto.CursorFenceEnabled;
                    BoardLayout = dto.BoardLayout;
                }
            }
            _readFailed = false;
        }
        catch { _readFailed = true; NeedsSetup = false; }
        LoadCredentials();
    }

    /// <summary>
    /// Called once, after the optional font-install restart. Only the initial session
    /// owns setupPending. Persist a clock-only fallback before any draft is edited.
    /// </summary>
    internal static bool TryBeginFirstRun(IReadOnlyList<PanelMonitor> screens)
    {
        if (!NeedsSetup || _readFailed) return false;
        var previous = Ambient;
        Ambient = new AmbientPlan
        {
            Enabled = true, IncludeUsage = false, Auto = false, MusicFirst = false,
            Order = [AmbientPlan.Clock],
            Windowed = ScreenTarget.Resolve(screens, "", "") is null
        };
        NeedsSetup = false;
        if (TrySave()) return true;
        Ambient = previous;
        NeedsSetup = true;
        return false;
    }

    public static void Save() => TrySave();

    public static bool TrySave()
    {
        if (Simulation) return true; // Shared UI actions only edit the in-memory sample.
        if (_readFailed) return false; // Keep a malformed file intact for recovery.
        try
        {
            Directory.CreateDirectory(FolderPath);
            // Verify the protected copy before allowing any settings write to
            // drop the original. A failed settings replace is safe to retry.
            if (_legacyMusic.Length>0)
            {
                if (!TryReadCredentials(out var current,out _,out _)) return false;
                if (!current.ContainsKey(MusicId) &&
                    !UpdateCredential(MusicId,new ExtraCredential { WebCookie=_legacyMusic })) return false;
            }
            var dto = new SettingsDto
            {
                GlowStrength=GlowStrength, GlowFinish=GlowFinish, TileTextPercent=TileTextPercent, CardRadius=CardRadius, CardShadowPercent=CardShadowPercent, Daily=Daily, Ambient=Ambient, WallpaperMuted=WallpaperMuted, SetupPending=NeedsSetup,
                WidgetBoxTransparency=WidgetBoxTransparency,
                Theme = Theme, Source = Source, Lyrics = Lyrics, Translation = Translation,
                UsageInterval = UsageInterval, MonthDefault = MonthDefault, FontInstalled = FontInstalled,
                LayoutCover = LayoutCover, LayoutLyric = LayoutLyric,
                DragonLedger = DragonLedger, GeminiLedger = GeminiLedger, DshThird = DshThird, PageMode = PageMode, YuanPerDollar = ManualRate, AutoRate = AutoRate, CachedRate = CachedRate, RateDate = RateDate,
                DshDailyBudget = DshDailyBudget, DshMonthlyBudget = DshMonthlyBudget,
                Names = Names, Billing = Billing, Language = Language, FontScheme = FontScheme,
                FontWeightAdjust = FontWeightAdjust, FontBevel = FontBevel, JapaneseFont = JapaneseFont,
                TextColor = TextColor, CoverStyle = CoverStyle, CoverTint = CoverTint, MusicRight = MusicRight,
                IdleShowsQuota = IdleShowsQuota, AllowedSources = AllowedSources, QuotaShowUsed = QuotaShowUsed,
                CheckWindowsUpdates = CheckWindowsUpdates,
                QuotaRefreshMinutes = QuotaRefreshMinutes, QuotaSelected = QuotaSelected, QuotaTitles = QuotaTitles,
                EnabledExtraProviders = EnabledExtraProviders, ExtraPlanLabels = ExtraPlanLabels,
                ClaudePlanLabel = ClaudePlanLabel, CodexPlanLabel = CodexPlanLabel,
                AntigravityPlanLabel = AntigravityPlanLabel, CostStyle = CostStyle,
                CostScanAt = CostScanAt,
                TargetDisplay = TargetDisplay, UltrawideMigrationDone = UltrawideMigrationDone, EvictorEnabled = EvictorEnabled,
                PanelTones = PanelTones.Count == 0 ? null : PanelTones,
                PausedPanelTones = PausedPanelTones.Count == 0 ? null : PausedPanelTones,
                CursorFenceEnabled = CursorFenceEnabled, BoardLayout = BoardLayout,
            };
            WriteSettings(FilePath, JsonSerializer.SerializeToUtf8Bytes(dto, JsonOpts));
            _legacyMusic = "";
            return true;
        }
        catch { return false; }
    }

    internal static void WriteSettings(string path, byte[] bytes)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal enum SaveStage { Read, Prepare, Encrypt, Write, Verify, Commit }
    internal readonly record struct SaveIssue(SaveStage Stage, int Code);
    internal static SaveIssue? CredentialIssue { get; private set; }

    internal static byte[] ProtectCredentials(Dictionary<string, ExtraCredential> credentials)
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(credentials, JsonOpts);
        try { return ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    internal static Dictionary<string, ExtraCredential> DecodeCredentials(byte[] bytes)
    {
        // Older versions used JSON. Upgrade it in place only after a successful explicit save.
        int offset = bytes.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
        int first = offset;
        while (first<bytes.Length && bytes[first] is 9 or 10 or 13 or 32) first++;
        bool json = first<bytes.Length && bytes[first]=='{';
        byte[] plain = json ? bytes : ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
        try
        {
            var result = JsonSerializer.Deserialize<Dictionary<string,ExtraCredential>>(plain.AsSpan(json ? offset : 0), JsonOpts);
            if (result == null || result.Values.Any(c=>c==null)) throw new JsonException();
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static bool TryReadCredentials(out Dictionary<string,ExtraCredential> items, out string target, out bool exists)
    {
        CredentialIssue = null;
        items = new();
        exists = false;
        target = CredentialsPath;
        // Never interpret access denied, corruption or a sharing violation as "empty".
        foreach (var path in new[]{CredentialsPath,LegacyCredentialsPath})
        {
            byte[] data;
            try { data = File.ReadAllBytes(path); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            catch (Exception ex) { CredentialIssue = new(SaveStage.Read,ex.HResult); return false; }
            try
            {
                items = DecodeCredentials(data);
                target = path;
                exists = true;
                return true;
            }
            catch (Exception ex) { CredentialIssue = new(SaveStage.Read,ex.HResult); return false; }
        }
        return true;
    }

    private static void LoadCredentials()
    {
        if (TryReadCredentials(out var items,out _,out _)) ExtraCredentials = items;
    }

    public static bool UpdateCredential(string id, ExtraCredential? value)
    {
        if (Simulation) return false;
        // A temporary startup failure must not permanently block later saves.
        for(int attempt=0;attempt<3;attempt++)
        {
            if (TryUpdateCredential(id,value)) return true;
            if (CredentialIssue?.Code is not (unchecked((int)0x80070020) or unchecked((int)0x80070021))) break;
            if (attempt<2) System.Threading.Thread.Sleep(35*(attempt+1));
        }
        return false;
    }

    private static bool TryUpdateCredential(string id, ExtraCredential? value)
    {
        if (!TryReadCredentials(out var next,out var target,out var exists)) return false;
        if (value is null) next.Remove(id); else next[id] = value;
        var stage = SaveStage.Prepare;
        string? pending = null;
        try
        {
            Directory.CreateDirectory(FolderPath);
            stage = SaveStage.Encrypt;
            byte[] data = ProtectCredentials(next);
            stage = SaveStage.Write;
            // A first save only needs permission to create a file. Never truncate an
            // existing store, even if a different writer created it after our read.
            var output = exists ? Path.Combine(FolderPath,"rv-"+Guid.NewGuid().ToString("N")+".tmp") : target;
            Dictionary<string,ExtraCredential> verified;
            using (var stream = new FileStream(output,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
            {
                pending=output;
                stream.Write(data);
                stream.Flush(flushToDisk:true);
                stage = SaveStage.Verify;
                stream.Position=0;
                var stored = new byte[data.Length];
                stream.ReadExactly(stored);
                if (stream.Length!=data.Length || !stored.AsSpan().SequenceEqual(data)) throw new IOException();
                verified = DecodeCredentials(stored);
                if (verified.Count!=next.Count || !verified.Keys.All(next.ContainsKey)) throw new InvalidDataException();
            }
            if (exists)
            {
                stage = SaveStage.Commit;
                File.Move(output,target,overwrite:true);
            }
            pending=null;
            ExtraCredentials=verified;
            return true;
        }
        catch (Exception ex)
        {
            CredentialIssue = new(stage,ex.HResult);
            return false;
        }
        finally
        {
            if (pending!=null)
                try { File.Delete(pending); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Resolve "system" against the Windows app theme.</summary>
    public static string Resolve(string theme)
    {
        if (theme != "system") return theme;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int v) return v == 0 ? "night" : "light";
        }
        catch { }
        return "night";
    }
}
