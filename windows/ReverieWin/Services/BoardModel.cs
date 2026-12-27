using System.Globalization;
using System.IO;
using System.Windows;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ReverieWin.Services;

// Port of Reverie/app/Sources/UI/BoardModel.swift + Settings/StudioDraftModel.swift.
// Enum member names intentionally mirror the Swift rawValues so 版式码 stays readable/portable.

public enum BoardPreset { auto, allInOne }
public enum CoverStyle { fullBleed, framed }
public enum BoardProfile { ultrawide, landscape, square, portrait }
public enum WidgetKind { statusOverview, clock, quotaProvider, musicCover, musicControls, musicLyrics, costOverview, costDetail, dshToday, dshBalance, dshTrend, dshBudget, dshModels, dshAccount, cooToday, cooWhale, cooDragon, cooHistory, cooGemini, wallpaper,
    calendar, countdown, focusTimer, tasks, performance, network, weather, photos, monthCalendar, systemStatus, resetCountdown }
public enum WidgetSurface { card, transparent }
public enum WidgetSize { S, M, L }
public enum WidgetAlignment { leading, center, trailing }
public enum WidgetLyricsMode { followGlobal, lyrics, spectrum }
public enum WidgetCostStyle { columns, ranking, trend, bars }
public enum BoardPageRole { music, quota, cost, mixed }
public enum BoardTrackMode { ultrawideClassic, grid }
public enum BoardCostPeriod { week, month }
public enum ResizeAxis { Horizontal, Vertical }

public sealed class BoardPresetConverter : JsonConverter<BoardPreset>
{
    public override BoardPreset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var s = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return s == "allInOne" ? BoardPreset.allInOne : BoardPreset.auto;
    }
    public override void Write(Utf8JsonWriter writer, BoardPreset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value == BoardPreset.allInOne ? "allInOne" : "auto");
}

public sealed class BoardWidget
{
    public string Id { get; set; } = Guid.NewGuid().ToString().ToUpperInvariant();
    public WidgetKind Kind { get; set; }
    public WidgetSurface Surface { get; set; }
    public GridSlot Slot { get; set; } = new();
    public WidgetConfig Config { get; set; } = new();

    public BoardWidget Clone() => new()
    {
        Id = Id, Kind = Kind, Surface = Surface, Slot = Slot.Clone(), Config = Config.Clone(),
    };

    public bool Same(BoardWidget o) => o is not null && Id == o.Id && Kind == o.Kind && Surface == o.Surface
        && Slot.Same(o.Slot) && Config.Same(o.Config);

    public string StudioSize => $"{Slot.ColSpan}×{Slot.RowSpan}";

    public string StudioTitle => Kind switch
    {
        WidgetKind.quotaProvider => QuotaProviders.DisplayName(Config.Provider),
        WidgetKind.costDetail => Sk.Tr("用量明细", "Usage breakdown"),
        _ => WidgetKinds.Title(Kind),
    };
}

public sealed class WidgetConfig
{
    // Omit the default values so existing layouts and share codes retain their format.
    private int _transparency, _cardTransparency;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Transparency { get => _transparency; set => _transparency = Math.Clamp(value, 0, 100); }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int CardTransparency { get => _cardTransparency; set => _cardTransparency = Math.Clamp(value, 0, 100); }
    [JsonIgnore] public double TileOpacity => (100 - Transparency) / 100d;
    [JsonIgnore] public double CardOpacity => (100 - CardTransparency) / 100d;

    public bool ShowTitle { get; set; } = true;
    public string? CustomTitle { get; set; }
    public bool ShowUpdated { get; set; } = true;
    public bool ShowFastWarn { get; set; } = true;
    public bool ShowTodayCost { get; set; } = true;
    public bool ShowCostPeriodAndDelta { get; set; }
    public bool ShowDate { get; set; } = true;
    public bool ShowWeekday { get; set; } = true;
    public WidgetAlignment Align { get; set; } = WidgetAlignment.leading;
    public string Provider { get; set; } = "claude";
    public List<string>? SelectedItems { get; set; }
    public bool ShowPlanBadge { get; set; } = true;
    public string? PlanBadge { get; set; }
    public string? PlanBadgeProvider { get; set; }
    public CoverStyle? Cover { get; set; }
    public bool ShowClock { get; set; } = true;
    public bool ShowAlbum { get; set; } = true;
    public bool ShowTranslationToggle { get; set; } = true;
    public WidgetLyricsMode DisplayMode { get; set; } = WidgetLyricsMode.followGlobal;
    public bool? ShowTranslation { get; set; }
    public bool ShowRing { get; set; } = true;
    public BoardCostPeriod? PeriodOverride { get; set; }
    public WidgetCostStyle? Style { get; set; }
    public List<string>? SpendSources { get; set; }

    /// Legacy decoding (Swift decode if-present): old "left edge" toggle off == this cover widget framed.
    public bool? FullBleedLeading
    {
        set { if (Cover is null && value == false) Cover = CoverStyle.framed; }
    }

    [JsonIgnore] public string? LegacyPlanBadge => PlanBadgeProvider == Provider ? PlanBadge : null;

    public WidgetConfig Clone() => new()
    {
        Transparency = Transparency, CardTransparency = CardTransparency,
        ShowTitle = ShowTitle, CustomTitle = CustomTitle, ShowUpdated = ShowUpdated, ShowFastWarn = ShowFastWarn,
        ShowTodayCost = ShowTodayCost, ShowCostPeriodAndDelta = ShowCostPeriodAndDelta, ShowDate = ShowDate,
        ShowWeekday = ShowWeekday, Align = Align, Provider = Provider,
        SelectedItems = SelectedItems is null ? null : new List<string>(SelectedItems), ShowPlanBadge = ShowPlanBadge,
        PlanBadge = PlanBadge, PlanBadgeProvider = PlanBadgeProvider, Cover = Cover, ShowClock = ShowClock,
        ShowAlbum = ShowAlbum, ShowTranslationToggle = ShowTranslationToggle, DisplayMode = DisplayMode,
        ShowTranslation = ShowTranslation, ShowRing = ShowRing, PeriodOverride = PeriodOverride, Style = Style,
        SpendSources = SpendSources is null ? null : new List<string>(SpendSources),
    };

    public bool Same(WidgetConfig o) => o is not null && ShowTitle == o.ShowTitle && CustomTitle == o.CustomTitle
        && Transparency == o.Transparency && CardTransparency == o.CardTransparency
        && ShowUpdated == o.ShowUpdated && ShowFastWarn == o.ShowFastWarn && ShowTodayCost == o.ShowTodayCost
        && ShowCostPeriodAndDelta == o.ShowCostPeriodAndDelta && ShowDate == o.ShowDate && ShowWeekday == o.ShowWeekday
        && Align == o.Align && Provider == o.Provider && (SelectedItems ?? new()).SequenceEqual(o.SelectedItems ?? new())
        && ShowPlanBadge == o.ShowPlanBadge && PlanBadge == o.PlanBadge && PlanBadgeProvider == o.PlanBadgeProvider
        && Cover == o.Cover && ShowClock == o.ShowClock && ShowAlbum == o.ShowAlbum
        && ShowTranslationToggle == o.ShowTranslationToggle && DisplayMode == o.DisplayMode
        && ShowTranslation == o.ShowTranslation && ShowRing == o.ShowRing && PeriodOverride == o.PeriodOverride
        && Style == o.Style && (SpendSources ?? new()).SequenceEqual(o.SpendSources ?? new());

    /// Provider-scoped selected items (empty = follow global settings).
    public List<string> QuotaIds(List<string> global)
    {
        var seen = new HashSet<string>();
        var res = new List<string>();
        foreach (var id in (SelectedItems ?? global))
        {
            if (QuotaSelection.ProviderOf(id) != Provider) continue;
            if (!seen.Add(id)) continue;
            res.Add(id);
            if (res.Count >= QuotaSelection.PerProvider) break;
        }
        return res;
    }
}

public sealed class GridSlot
{
    public int Col { get; set; }
    public int Row { get; set; }
    public int ColSpan { get; set; }
    public int RowSpan { get; set; }

    public GridSlot Clone() => new() { Col = Col, Row = Row, ColSpan = ColSpan, RowSpan = RowSpan };
    public bool Same(GridSlot o) => o is not null && Col == o.Col && Row == o.Row && ColSpan == o.ColSpan && RowSpan == o.RowSpan;
    public bool Overlaps(GridSlot o) => Col < o.Col + o.ColSpan && o.Col < Col + ColSpan
        && Row < o.Row + o.RowSpan && o.Row < Row + RowSpan;
}

public static class QuotaSelection
{
    public const int PerProvider = 4;
    public static string ProviderOf(string id) => id.Split('.')[0];
}

public static class WidgetKinds
{
    // Slot names are stable even when the detected model or ledger changes.
    internal static string PetName(this WidgetKind kind) => kind switch
    {
        WidgetKind.cooWhale => Sk.Tr("桌宠一","Pet 1"),
        WidgetKind.cooDragon => Sk.Tr("桌宠二","Pet 2"),
        WidgetKind.cooGemini => Sk.Tr("桌宠三","Pet 3"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static WidgetSurface DefaultSurface(this WidgetKind k) =>
        k is WidgetKind.quotaProvider or WidgetKind.costOverview or WidgetKind.costDetail or WidgetKind.resetCountdown || k.IsDsh() || k.IsCoo() || k.IsDaily() ? WidgetSurface.card : WidgetSurface.transparent;

    public static bool IsDaily(this WidgetKind k) => k is >= WidgetKind.calendar and <= WidgetKind.systemStatus;
    public static bool IsDesk(this WidgetKind k) => k is WidgetKind.monthCalendar or WidgetKind.systemStatus
        or WidgetKind.resetCountdown or WidgetKind.weather or WidgetKind.focusTimer;

    public static bool IsDsh(this WidgetKind k) => k is WidgetKind.dshToday or WidgetKind.dshBalance
        or WidgetKind.dshTrend or WidgetKind.dshBudget or WidgetKind.dshModels or WidgetKind.dshAccount;

    public static bool IsCoo(this WidgetKind k) => k is WidgetKind.cooToday or WidgetKind.cooWhale
        or WidgetKind.cooDragon or WidgetKind.cooGemini or WidgetKind.cooHistory;

    public static bool IsMusic(this WidgetKind k) =>
        k is WidgetKind.musicCover or WidgetKind.musicControls or WidgetKind.musicLyrics;

    public static string Title(WidgetKind k) => k switch
    {
        WidgetKind.calendar => Sk.Tr("日历","Calendar"),
        WidgetKind.monthCalendar => Sk.Tr("月历","Month"),
        WidgetKind.resetCountdown => Sk.Tr("重置倒计时","Next resets"),
        WidgetKind.systemStatus => Sk.Tr("电脑状态","System status"),
        WidgetKind.countdown => Sk.Tr("倒计时","Countdown"),
        WidgetKind.focusTimer => Sk.Tr("专注计时","Focus"),
        WidgetKind.tasks => Sk.Tr("待办","Tasks"),
        WidgetKind.performance => Sk.Tr("硬件状态","Performance"),
        WidgetKind.network => Sk.Tr("网络与电量","Network & power"),
        WidgetKind.weather => Sk.Tr("天气","Weather"),
        WidgetKind.photos => Sk.Tr("本地相册","Photos"),
        WidgetKind.wallpaper => Sk.Tr("动态壁纸","Wallpaper"),
        WidgetKind.cooToday => Sk.Tr("Coo 今日","Coo today"),
        WidgetKind.cooWhale or WidgetKind.cooDragon or WidgetKind.cooGemini => k.PetName()+Sk.Tr("开销"," spend"),
        WidgetKind.cooHistory => Sk.Tr("Coo 日账","Coo history"),
        WidgetKind.dshAccount => Sk.Tr("账户扣减","Debits"),
        WidgetKind.dshToday => Sk.Tr("DeepSeek 今日", "DeepSeek today"),
        WidgetKind.dshBalance => Sk.Tr("DeepSeek 余额", "DeepSeek balance"),
        WidgetKind.dshTrend => Sk.Tr("DeepSeek 趋势", "DeepSeek trend"),
        WidgetKind.dshBudget => Sk.Tr("DeepSeek 预算", "DeepSeek budget"),
        WidgetKind.dshModels => Sk.Tr("DeepSeek 模型", "DeepSeek models"),
        WidgetKind.statusOverview => Sk.Tr("今日速览", "Today"),
        WidgetKind.clock => Sk.Tr("时钟", "Clock"),
        WidgetKind.quotaProvider => Sk.Tr("额度卡", "Provider limits"),
        WidgetKind.musicCover => Sk.Tr("专辑封面", "Album cover"),
        WidgetKind.musicControls => Sk.Tr("音乐控制", "Music controls"),
        WidgetKind.musicLyrics => Sk.Tr("歌词与频谱", "Lyrics & spectrum"),
        WidgetKind.costOverview => Sk.Tr("用量总计", "Usage total"),
        WidgetKind.costDetail => Sk.Tr("用量明细", "Usage breakdown"),
        _ => "",
    };

    public static readonly WidgetKind[] All =
    {
        WidgetKind.monthCalendar, WidgetKind.systemStatus, WidgetKind.weather, WidgetKind.focusTimer, WidgetKind.calendar,
        WidgetKind.countdown, WidgetKind.tasks, WidgetKind.performance, WidgetKind.network, WidgetKind.photos, WidgetKind.resetCountdown,
        WidgetKind.statusOverview, WidgetKind.clock, WidgetKind.wallpaper, WidgetKind.quotaProvider, WidgetKind.musicCover,
        WidgetKind.musicControls, WidgetKind.musicLyrics, WidgetKind.costOverview, WidgetKind.costDetail,
        WidgetKind.dshToday, WidgetKind.dshBalance, WidgetKind.dshTrend, WidgetKind.dshBudget, WidgetKind.dshModels, WidgetKind.dshAccount,
        WidgetKind.cooToday, WidgetKind.cooWhale, WidgetKind.cooDragon, WidgetKind.cooGemini, WidgetKind.cooHistory,
    };
}

public sealed class BoardPage
{
    public string Id { get; set; } = Guid.NewGuid().ToString().ToUpperInvariant();
    public BoardPageRole Role { get; set; } = BoardPageRole.mixed;
    public BoardTrackMode TrackMode { get; set; } = BoardTrackMode.grid;
    public List<BoardWidget> Widgets { get; set; } = new();

    public string? Source { get; set; }
    public BoardPage Clone() => new()
    {
        Id = Id, Source = Source, Role = Role, TrackMode = TrackMode, Widgets = Widgets.Select(w => w.Clone()).ToList(),
    };

    public bool Same(BoardPage o) => o is not null && Id == o.Id && Source == o.Source && Role == o.Role && TrackMode == o.TrackMode
        && Widgets.Count == o.Widgets.Count && Widgets.Zip(o.Widgets).All(p => p.First.Same(p.Second));

    [JsonIgnore] public bool HasMusic => Role == BoardPageRole.music || Widgets.Any(w => w.Kind.IsMusic());
    [JsonIgnore] public bool OnlyMusic => Widgets.Count > 0 && Widgets.All(w => w.Kind.IsMusic());

    public bool RendersClassic(BoardCanvas canvas) => TrackMode == BoardTrackMode.ultrawideClassic && canvas.IsClassicSize;

    public string TabTitle(int index) => Id switch
    {
        AmbientPlan.Wall => Sk.Tr("壁纸","Wallpaper"),
        DayPlan.Key => Sk.Tr("日常","Today"),
        AmbientPlan.Clock => Sk.Tr("时钟","Clock"),
        WindowsPages.MeterId => "DeepSeek",
        WindowsPages.CooId => "Coo",
        "original-quota" => "Usage",
        "original-cost" => "Spend",
        _ => TitleAt(index)
    };

    public string TitleAt(int index)
    {
        if (Role == BoardPageRole.music) return "Music";
        if (Id == WindowsPages.MeterId) return Sk.Tr("DeepSeek 总账", "DeepSeek account");
        if (Id == WindowsPages.CooId) return Sk.Tr("Coo 桌宠", "Coo pets");
        var prefix = Source == "original" ? Sk.Tr("订阅", "Plan ") : Source == "dsh" ? "DeepSeek " : "";
        if (Role == BoardPageRole.quota) return prefix + Sk.Tr("用量", "Usage");
        if (Role == BoardPageRole.cost) return Source=="original" ? Sk.Tr("本机 Token", "Local tokens") : prefix + Sk.Tr("花费", "Spend");
        if (Id == "mixed") return Sk.Tr("一屏混搭", "Dashboard");
        return prefix + Sk.Tr($"第 {index + 1} 页", $"Page {index + 1}");
    }
}

public sealed class GridSlotEqualityComparer : IEqualityComparer<GridSlot>
{
    public bool Equals(GridSlot? x, GridSlot? y) => x is not null && x.Same(y!);
    public int GetHashCode(GridSlot obj) => HashCode.Combine(obj.Col, obj.Row, obj.ColSpan, obj.RowSpan);
}

public sealed class MagneticGrid
{
    public int Columns { get; set; }
    public int Rows { get; set; }
    public double Margin { get; set; }
    public double Gap { get; set; }

    public static MagneticGrid Standard(BoardProfile p) => MacUI.Grid(p);

    public bool Same(MagneticGrid? o) => o is not null && Columns == o.Columns && Rows == o.Rows
        && Math.Abs(Margin - o.Margin) < 1e-6 && Math.Abs(Gap - o.Gap) < 1e-6;

    public MagneticGrid Clone() => new() { Columns = Columns, Rows = Rows, Margin = Margin, Gap = Gap };

    public bool Contains(GridSlot s) => s.ColSpan > 0 && s.ColSpan <= Columns && s.RowSpan > 0 && s.RowSpan <= Rows
        && s.Col >= 0 && s.Col <= Columns - s.ColSpan && s.Row >= 0 && s.Row <= Rows - s.RowSpan;

    public bool CanPlace(GridSlot slot, IList<BoardWidget> widgets, string? ignoring = null) =>
        Contains(slot) && widgets.All(w => w.Id == ignoring || (Contains(w.Slot) && !slot.Overlaps(w.Slot)));

    public GridSlot? Nearest(GridSlot slot, IList<BoardWidget> widgets, string? ignoring = null)
    {
        if (slot.ColSpan < 1 || slot.ColSpan > Columns || slot.RowSpan < 1 || slot.RowSpan > Rows) return null;
        int x = Math.Min(Columns - slot.ColSpan, Math.Max(0, slot.Col));
        int y = Math.Min(Rows - slot.RowSpan, Math.Max(0, slot.Row));
        GridSlot? best = null;
        int distance = int.MaxValue;
        for (int row = 0; row <= Rows - slot.RowSpan; row++)
        for (int col = 0; col <= Columns - slot.ColSpan; col++)
        {
            int dx = col - x, dy = row - y;
            int score = dx * dx + dy * dy;
            var cand = new GridSlot { Col = col, Row = row, ColSpan = slot.ColSpan, RowSpan = slot.RowSpan };
            if (score < distance && CanPlace(cand, widgets, ignoring)) { best = cand; distance = score; }
        }
        return best;
    }

    public sealed class DropResult
    {
        public bool IsSwap;
        public string? SwappedId;
        public GridSlot NewSlot = new();
        public GridSlot? OtherNewSlot;
        public static DropResult Place(GridSlot s) => new() { IsSwap = false, NewSlot = s };
        public static DropResult Swap(string id, GridSlot mine, GridSlot theirs) =>
            new() { IsSwap = true, SwappedId = id, NewSlot = mine, OtherNewSlot = theirs };
    }

    public DropResult? Drop(BoardWidget widget, GridSlot slot, IList<BoardWidget> widgets)
    {
        if (CanPlace(slot, widgets, widget.Id)) return DropResult.Place(slot);
        var hit = widgets.Where(w => w.Id != widget.Id && w.Slot.Overlaps(slot)).ToList();
        if (hit.Count == 1)
        {
            var other = hit[0];
            var pair = Swapped(widget.Slot, other.Slot);
            if (pair is not null)
            {
                var rest = widgets.Where(w => w.Id != widget.Id && w.Id != other.Id).ToList();
                if (CanPlace(pair[0], rest) && CanPlace(pair[1], rest) && !pair[0].Overlaps(pair[1]))
                    return DropResult.Swap(other.Id!, pair[0], pair[1]);
            }
        }
        var near = Nearest(slot, widgets, widget.Id);
        if (near is null) return null;
        int ddx = near.Col - slot.Col, ddy = near.Row - slot.Row;
        return ddx * ddx + ddy * ddy <= 4 ? DropResult.Place(near) : null;
    }

    private static GridSlot[]? Swapped(GridSlot a, GridSlot b)
    {
        if (a.ColSpan == b.ColSpan && a.RowSpan == b.RowSpan)
            return new[]
            {
                new GridSlot { Col = b.Col, Row = b.Row, ColSpan = a.ColSpan, RowSpan = a.RowSpan },
                new GridSlot { Col = a.Col, Row = a.Row, ColSpan = b.ColSpan, RowSpan = b.RowSpan },
            };
        if (a.Row == b.Row && a.RowSpan == b.RowSpan)
        {
            int start = Math.Min(a.Col, b.Col), end = Math.Max(a.Col + a.ColSpan, b.Col + b.ColSpan);
            return a.Col < b.Col
                ? new[]
                {
                    new GridSlot { Col = end - a.ColSpan, Row = a.Row, ColSpan = a.ColSpan, RowSpan = a.RowSpan },
                    new GridSlot { Col = start, Row = b.Row, ColSpan = b.ColSpan, RowSpan = b.RowSpan },
                }
                : new[]
                {
                    new GridSlot { Col = start, Row = a.Row, ColSpan = a.ColSpan, RowSpan = a.RowSpan },
                    new GridSlot { Col = end - b.ColSpan, Row = b.Row, ColSpan = b.ColSpan, RowSpan = b.RowSpan },
                };
        }
        if (a.Col == b.Col && a.ColSpan == b.ColSpan)
        {
            int start = Math.Min(a.Row, b.Row), end = Math.Max(a.Row + a.RowSpan, b.Row + b.RowSpan);
            return a.Row < b.Row
                ? new[]
                {
                    new GridSlot { Col = a.Col, Row = end - a.RowSpan, ColSpan = a.ColSpan, RowSpan = a.RowSpan },
                    new GridSlot { Col = b.Col, Row = start, ColSpan = b.ColSpan, RowSpan = b.RowSpan },
                }
                : new[]
                {
                    new GridSlot { Col = a.Col, Row = start, ColSpan = a.ColSpan, RowSpan = a.RowSpan },
                    new GridSlot { Col = b.Col, Row = end - b.RowSpan, ColSpan = b.ColSpan, RowSpan = b.RowSpan },
                };
        }
        return null;
    }

    public (int Columns, int Rows) SpanFor(WidgetSize size, WidgetKind kind) =>
        kind.IsDesk() ? StudioPlacement.TierSpan(this,size) : size switch
    {
        WidgetSize.S => (kind == WidgetKind.musicCover ? (Columns >= 12 ? 2 : 1) : Math.Min(Columns, Columns >= 6 ? 2 : 1), 1),
        WidgetSize.M => (Math.Min(Columns, Columns >= 12 ? 4 : Columns >= 6 ? 3 : 2), Math.Min(Rows, 2)),
        _ => (Math.Min(Columns, Columns >= 12 ? 5 : Columns >= 6 ? 4 : 3), Math.Min(Rows, Rows == 2 ? 2 : 3)),
    };
}

public sealed class MagneticGridEngine
{
    public readonly MagneticGrid Grid;
    public readonly double CanvasW, CanvasH;
    public MagneticGridEngine(MagneticGrid grid, double canvasW, double canvasH) { Grid = grid; CanvasW = canvasW; CanvasH = canvasH; }

    public (double W, double H) Cell => (
        (CanvasW - 2 * Grid.Margin - (Grid.Columns - 1) * Grid.Gap) / Grid.Columns,
        (CanvasH - 2 * Grid.Margin - (Grid.Rows - 1) * Grid.Gap) / Grid.Rows);

    public Rect Frame(GridSlot slot)
    {
        var cell = Cell;
        double x = Grid.Margin + slot.Col * (cell.W + Grid.Gap);
        double y = Grid.Margin + slot.Row * (cell.H + Grid.Gap);
        double right = slot.Col + slot.ColSpan >= Grid.Columns ? CanvasW - Grid.Margin
            : x + slot.ColSpan * (cell.W + Grid.Gap) - Grid.Gap;
        double bottom = slot.Row + slot.RowSpan >= Grid.Rows ? CanvasH - Grid.Margin
            : y + slot.RowSpan * (cell.H + Grid.Gap) - Grid.Gap;
        return new Rect(x, y, right - x, bottom - y);
    }

    public GridSlot Snap(Point origin, GridSlot keeping)
    {
        var cell = Cell;
        return new GridSlot
        {
            Col = (int)Math.Round((origin.X - Grid.Margin) / (cell.W + Grid.Gap), MidpointRounding.AwayFromZero),
            Row = (int)Math.Round((origin.Y - Grid.Margin) / (cell.H + Grid.Gap), MidpointRounding.AwayFromZero),
            ColSpan = keeping.ColSpan, RowSpan = keeping.RowSpan,
        };
    }

    public Rect WidgetFrame(BoardWidget widget, CoverStyle globalCover = CoverStyle.fullBleed)
    {
        var rect = Frame(widget.Slot);
        if (widget.Kind == WidgetKind.musicCover && (widget.Config.Cover ?? globalCover) == CoverStyle.fullBleed
            && widget.Slot.Col == 0 && widget.Slot.Row == 0 && widget.Slot.RowSpan == Grid.Rows)
            rect = new Rect(0, 0, rect.Right, CanvasH);
        return rect;
    }
}

public sealed class BoardLayout
{
    public MagneticGrid Grid { get; set; } = MagneticGrid.Standard(BoardProfile.ultrawide);
    public List<BoardPage> Pages { get; set; } = new();

    public static readonly MagneticGrid LegacyUltrawideGrid = new() { Columns = 12, Rows = 2, Margin = 24, Gap = 16 };

    public BoardLayout Clone() => new() { Grid = Grid.Clone(), Pages = Pages.Select(p => p.Clone()).ToList() };

    public bool Same(BoardLayout? o) => o is not null && Grid.Same(o.Grid)
        && Pages.Count == o.Pages.Count && Pages.Zip(o.Pages).All(p => p.First.Same(p.Second));

    public int Index(string? id, BoardPageRole fallback)
    {
        int i = Pages.FindIndex(p => p.Id == id);
        if (i >= 0) return i;
        i = Pages.FindIndex(p => p.Role == fallback);
        return i >= 0 ? i : 0;
    }

    public int Turned(int index, int step)
    {
        int n = Pages.Count;
        if (n == 0) return 0;
        return ((index + step % n) % n + n) % n;
    }

    public void ChangePage(BoardPage page)
    {
        int index = Pages.FindIndex(p => p.Id == page.Id);
        if (index < 0 || page.Same(Pages[index])) return;
        var classic = page.Clone();
        classic.TrackMode = BoardTrackMode.ultrawideClassic;
        Pages[index] = page.Clone();
        bool isClassic = Grid.Same(MagneticGrid.Standard(BoardProfile.ultrawide)) && ContainsClassicPage(classic);
        Pages[index].TrackMode = isClassic ? BoardTrackMode.ultrawideClassic : BoardTrackMode.grid;
    }

    public bool Valid(BoardProfile profile)
    {
        if (!Grid.Same(MagneticGrid.Standard(profile)) || Pages.Count == 0) return false;
        if (Pages.Select(p => p.Id).Distinct().Count() != Pages.Count) return false;
        foreach (var page in Pages)
        {
            var widgets = page.Widgets;
            if (string.IsNullOrEmpty(page.Id) || widgets.Count > Grid.Rows * Grid.Columns) return false;
            if (widgets.Select(w => w.Id).Distinct().Count() != widgets.Count) return false;
            if (widgets.Any(w => string.IsNullOrEmpty(w.Id) || !Grid.Contains(w.Slot))) return false;
            if (page.TrackMode == BoardTrackMode.ultrawideClassic)
            {
                if (profile != BoardProfile.ultrawide || !ContainsClassicPage(page)) return false;
            }
            if (widgets.Any(w => !Grid.CanPlace(w.Slot, widgets, w.Id))) return false;
        }
        return true;
    }

    // ---- official presets

    private static List<BoardPage>? _classicPages;
    private static List<BoardPage> ClassicPages => _classicPages ??= Templates(BoardProfile.ultrawide, BoardTrackMode.ultrawideClassic);

    private static bool ContainsClassicPage(BoardLayout layout, BoardPage page) =>
        layout.Grid.Same(MagneticGrid.Standard(BoardProfile.ultrawide)) && ContainsClassicPage(page);

    public static bool ContainsClassicPage(BoardPage page)
    {
        var bare = page.Clone();
        bare.TrackMode = BoardTrackMode.ultrawideClassic;
        var trimmed = bare.Clone();
        trimmed.TrackMode = BoardTrackMode.ultrawideClassic;
        return ClassicPages.Any(c => c.Same(trimmed)) || WindowsPages.Classic.Any(c => c.Same(trimmed));
    }

    public static BoardLayout Official(BoardPreset preset, BoardProfile profile)
    {
        var grid = MagneticGrid.Standard(profile);
        if (preset == BoardPreset.allInOne) return new BoardLayout { Grid = grid, Pages = new() { Mixed(profile) } };
        var track = profile == BoardProfile.ultrawide ? BoardTrackMode.ultrawideClassic : BoardTrackMode.grid;
        return new BoardLayout { Grid = grid, Pages = Templates(profile, track) };
    }

    internal static BoardWidget Widget(WidgetKind kind, int x, int y, int w, int h, string provider = "claude")
    {
        var config = new WidgetConfig { Provider = provider };
        return new BoardWidget
        {
            Id = $"{kind.ToString()}-{x}-{y}", Kind = kind, Surface = kind.DefaultSurface(),
            Slot = new GridSlot { Col = x, Row = y, ColSpan = w, RowSpan = h }, Config = config,
        };
    }

    private static List<BoardPage> Templates(BoardProfile profile, BoardTrackMode track)
    {
        var status = WidgetKind.statusOverview; var cover = WidgetKind.musicCover; var controls = WidgetKind.musicControls;
        var lyrics = WidgetKind.musicLyrics; var quota = WidgetKind.quotaProvider;
        var overview = WidgetKind.costOverview; var detail = WidgetKind.costDetail;
        var clock = WidgetKind.clock;
        List<BoardWidget> music, quotaW, cost;
        switch (profile)
        {
            case BoardProfile.ultrawide:
                music = new() { Widget(cover, 0, 0, 4, 2), Widget(controls, 4, 0, 5, 2), Widget(lyrics, 9, 0, 8, 2) };
                quotaW = new() { Widget(status, 0, 0, 2, 1), Widget(clock, 0, 1, 2, 1), Widget(quota, 2, 0, 5, 2), Widget(quota, 7, 0, 5, 2, "codex"), Widget(quota, 12, 0, 5, 2, "antigravity") };
                cost = new() { Widget(status, 0, 0, 2, 1), Widget(clock, 0, 1, 2, 1), Widget(overview, 2, 0, 4, 2), Widget(detail, 6, 0, 11, 2) };
                break;
            case BoardProfile.landscape:
                music = new() { Widget(cover, 0, 0, 2, 3), Widget(controls, 0, 3, 2, 1), Widget(lyrics, 2, 0, 4, 4) };
                quotaW = new() { Widget(status, 0, 0, 5, 1), Widget(clock, 5, 0, 1, 1), Widget(quota, 0, 1, 2, 3), Widget(quota, 2, 1, 2, 3, "codex"), Widget(quota, 4, 1, 2, 3, "antigravity") };
                cost = new() { Widget(status, 0, 0, 5, 1), Widget(clock, 5, 0, 1, 1), Widget(overview, 0, 1, 2, 3), Widget(detail, 2, 1, 4, 3) };
                break;
            case BoardProfile.square:
                music = new() { Widget(cover, 0, 0, 2, 2), Widget(controls, 2, 0, 2, 2), Widget(lyrics, 0, 2, 4, 2) };
                quotaW = new() { Widget(status, 0, 0, 3, 1), Widget(clock, 3, 0, 1, 1), Widget(quota, 0, 1, 2, 2), Widget(quota, 2, 1, 2, 2, "codex"), Widget(quota, 0, 3, 4, 1, "antigravity") };
                cost = new() { Widget(status, 0, 0, 3, 1), Widget(clock, 3, 0, 1, 1), Widget(overview, 0, 1, 1, 3), Widget(detail, 1, 1, 3, 3) };
                break;
            default:
                music = new() { Widget(cover, 0, 0, 2, 2), Widget(controls, 0, 2, 2, 1), Widget(lyrics, 0, 3, 2, 2) };
                quotaW = new() { Widget(status, 0, 0, 1, 1), Widget(clock, 1, 0, 1, 1), Widget(quota, 0, 1, 1, 2), Widget(quota, 1, 1, 1, 2, "codex"), Widget(quota, 0, 3, 2, 2, "antigravity") };
                cost = new() { Widget(status, 0, 0, 1, 1), Widget(clock, 1, 0, 1, 1), Widget(overview, 0, 1, 2, 1), Widget(detail, 0, 2, 2, 3) };
                break;
        }
        cost[0].Config.ShowUpdated = false;
        cost[0].Config.ShowFastWarn = false;
        cost[0].Config.ShowCostPeriodAndDelta = true;
        return new()
        {
            new BoardPage { Id = "music", Role = BoardPageRole.music, TrackMode = track, Widgets = music },
            new BoardPage { Id = "quota", Role = BoardPageRole.quota, TrackMode = track, Widgets = quotaW },
            new BoardPage { Id = "cost", Role = BoardPageRole.cost, TrackMode = track, Widgets = cost },
        };
    }

    private static BoardPage Mixed(BoardProfile profile)
    {
        var clock = WidgetKind.clock;
        List<BoardWidget> widgets = profile switch
        {
            BoardProfile.ultrawide => new()
            {
                Widget(WidgetKind.musicCover, 0, 0, 4, 2), Widget(WidgetKind.musicControls, 4, 0, 4, 1),
                Widget(WidgetKind.musicLyrics, 4, 1, 4, 1), Widget(WidgetKind.quotaProvider, 8, 0, 5, 2),
                Widget(WidgetKind.quotaProvider, 13, 0, 4, 1, "deepseek"), Widget(WidgetKind.statusOverview, 13, 1, 2, 1),
                Widget(clock, 15, 1, 2, 1),
            },
            BoardProfile.landscape => new()
            {
                Widget(WidgetKind.musicCover, 0, 0, 2, 2), Widget(WidgetKind.musicControls, 0, 2, 2, 1),
                Widget(WidgetKind.musicLyrics, 0, 3, 4, 1), Widget(WidgetKind.quotaProvider, 2, 0, 2, 3),
                Widget(WidgetKind.quotaProvider, 4, 0, 2, 2, "deepseek"), Widget(WidgetKind.statusOverview, 4, 2, 2, 1),
                Widget(clock, 4, 3, 2, 1),
            },
            BoardProfile.square => new()
            {
                Widget(WidgetKind.musicCover, 0, 0, 2, 2), Widget(WidgetKind.musicControls, 2, 0, 2, 1),
                Widget(WidgetKind.musicLyrics, 2, 1, 2, 1), Widget(WidgetKind.quotaProvider, 0, 2, 2, 2),
                Widget(WidgetKind.quotaProvider, 2, 2, 2, 1, "deepseek"), Widget(WidgetKind.statusOverview, 2, 3, 1, 1),
                Widget(clock, 3, 3, 1, 1),
            },
            _ => new()
            {
                Widget(WidgetKind.musicCover, 0, 0, 1, 2), Widget(WidgetKind.musicControls, 1, 0, 1, 1),
                Widget(WidgetKind.musicLyrics, 1, 1, 1, 1), Widget(WidgetKind.quotaProvider, 0, 2, 1, 2),
                Widget(WidgetKind.quotaProvider, 1, 2, 1, 2, "deepseek"), Widget(WidgetKind.statusOverview, 0, 4, 1, 1),
                Widget(clock, 1, 4, 1, 1),
            },
        };
        // Only set up a fresh default. Custom drafts take precedence over this template.
        if (!AppSettings.EnabledExtraProviders.Contains("deepseek"))
            foreach (var card in widgets.Where(x=>x.Kind==WidgetKind.quotaProvider && x.Config.Provider=="deepseek"))
                card.Config.Provider="codex";
        return new BoardPage { Id = "mixed", Role = BoardPageRole.mixed, TrackMode = BoardTrackMode.grid, Widgets = widgets };
    }

    // ---- legacy 12-column conversion (Swift init(from:))
    public static BoardLayout? ParseLegacy(JsonElement el, List<BoardWidget> pagesRaw)
    {
        throw new NotSupportedException();
    }
}

public sealed class BoardCanvas
{
    public BoardProfile Profile { get; private set; }
    public double Width { get; private set; }
    public double Height { get; private set; }
    public bool IsClassicSize => Math.Abs(Width - 2304) < 0.01 && Math.Abs(Height - 528) < 0.01;
    public static readonly Size ClassicSize = new(2304, 528);

    internal static BoardCanvas Thumbnail(double w, double h) => new() { Profile=BoardProfile.ultrawide, Width=w, Height=h };

    public static BoardCanvas FromScreen(double w, double h)
    {
        double ratio = double.IsFinite(w) && double.IsFinite(h) ? Math.Max(0, w) / Math.Max(h, 1) : 2304.0 / 528;
        var c = new BoardCanvas();
        if (ratio >= MacUI.UltrawideRatio) { c.Profile = BoardProfile.ultrawide; c.Height = MacUI.UltrawideHeight; }
        else if (ratio >= MacUI.LandscapeRatio) { c.Profile = BoardProfile.landscape; c.Height = MacUI.LandscapeHeight; }
        else if (ratio >= MacUI.SquareRatio) { c.Profile = BoardProfile.square; c.Height = MacUI.SquareHeight; }
        else
        {
            c.Profile = BoardProfile.portrait;
            c.Width = MacUI.PortraitWidth;
            c.Height = Math.Round(c.Width / Math.Max(ratio, MacUI.PortraitMinRatio), MidpointRounding.AwayFromZero);
            return c;
        }
        c.Width = Math.Round(c.Height * ratio, MidpointRounding.AwayFromZero);
        return c;
    }

    public static (double W, double H) SnapshotSize(string? value)
    {
        var parts = (value ?? "").Split('x');
        if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h)
            && w is >= 1 and <= 7680 && h is >= 1 and <= 7680) return (w, h);
        return (2304, 528);
    }
}

public sealed class BoardSettings
{
    public int Version { get; set; } = 1;
    public string Preset { get; set; } = "auto";
    public Dictionary<string, BoardLayout> Custom { get; set; } = new();
    public Dictionary<string, Dictionary<string, BoardLayout>>? PresetDrafts { get; set; }
    public Dictionary<string, List<BoardLayout>>? Shelved { get; set; }

    [JsonIgnore] public BoardPreset PresetValue
    {
        get => Preset == "allInOne" ? BoardPreset.allInOne : BoardPreset.auto;
        set => Preset = value == BoardPreset.allInOne ? "allInOne" : "auto";
    }

    public BoardSettings Clone() => new()
    {
        Version = Version, Preset = Preset,
        Custom = Custom.ToDictionary(kv => kv.Key, kv => kv.Value.Clone()),
        PresetDrafts = PresetDrafts?.ToDictionary(kv => kv.Key, kv => kv.Value.ToDictionary(p => p.Key, p => p.Value.Clone())),
        Shelved = Shelved?.ToDictionary(kv => kv.Key, kv => kv.Value.Select(l => l.Clone()).ToList()),
    };

    public bool Same(BoardSettings? o)
    {
        if (o is null || Preset != o.Preset) return false;
        return DictSame(Custom, o.Custom)
            && DictNestedSame(PresetDrafts, o.PresetDrafts)
            && ShelvedSame(Shelved, o.Shelved);
    }

    private static bool DictSame(Dictionary<string, BoardLayout> a, Dictionary<string, BoardLayout> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && kv.Value.Same(v));

    private static bool DictNestedSame(Dictionary<string, Dictionary<string, BoardLayout>>? a,
        Dictionary<string, Dictionary<string, BoardLayout>>? b)
    {
        int ac = a?.Count ?? 0, bc = b?.Count ?? 0;
        if (ac != bc) return false;
        if (a is null || b is null) return true;
        return a.All(kv => b.TryGetValue(kv.Key, out var bv) && DictSame(kv.Value, bv));
    }

    private static bool ShelvedSame(Dictionary<string, List<BoardLayout>>? a, Dictionary<string, List<BoardLayout>>? b)
    {
        int ac = a?.Count ?? 0, bc = b?.Count ?? 0;
        if (ac != bc) return false;
        if (a is null || b is null) return true;
        return a.All(kv => b.TryGetValue(kv.Key, out var bv) && kv.Value.Count == bv.Count
            && kv.Value.Zip(bv).All(p => p.First.Same(p.Second)));
    }

    public static string Key(BoardProfile p) => p.ToString();
    public static string Key(BoardPreset p) => p == BoardPreset.allInOne ? "allInOne" : "auto";

    public IEnumerable<BoardLayout> SavedLayouts()
    {
        foreach (var l in Custom.Values) yield return l;
        if (PresetDrafts is not null)
            foreach (var d in PresetDrafts.Values)
                foreach (var l in d.Values) yield return l;
        if (Shelved is not null)
            foreach (var list in Shelved.Values)
                foreach (var l in list) yield return l;
    }

    public bool HasShelved(BoardProfile profile) =>
        PresetValue == BoardPreset.auto && Shelved is not null && Shelved.TryGetValue(Key(profile), out var l) && l.Count > 0;

    public bool SwapShelved(BoardProfile profile)
    {
        if (!HasShelved(profile)) return false;
        var key = Key(profile);
        var list = Shelved![key];
        var next = list[0];
        list.RemoveAt(0);
        if (Custom.TryGetValue(key, out var current)) list.Add(current);
        Custom[key] = next;
        if (list.Count == 0) Shelved.Remove(key);
        if (Shelved.Count == 0) Shelved = null;
        return true;
    }

    public BoardLayout LayoutFor(BoardProfile profile)
    {
        string key = Key(profile);
        BoardLayout? draft = null;
        if (PresetValue == BoardPreset.auto) Custom.TryGetValue(key, out draft);
        else if (PresetDrafts is not null && PresetDrafts.TryGetValue(Preset, out var drafts)) drafts.TryGetValue(key, out draft);
        return (draft ?? BoardLayout.Official(PresetValue, profile)).Clone();
    }

    public void Save(BoardLayout? layout, BoardProfile profile)
    {
        string key = Key(profile);
        if (layout != null)
            foreach (var pg in layout.Pages)
                if (pg.TrackMode == BoardTrackMode.ultrawideClassic && !BoardLayout.ContainsClassicPage(pg))
                    pg.TrackMode = BoardTrackMode.grid;
        var draft = layout is not null && !layout.Same(BoardLayout.Official(PresetValue, profile))
            && !layout.Same(WindowsPages.DefaultLayout(PresetValue, profile)) ? layout : null;
        if (PresetValue == BoardPreset.auto)
        {
            if (draft is null) Custom.Remove(key); else Custom[key] = draft;
        }
        else
        {
            PresetDrafts ??= new();
            if (!PresetDrafts.TryGetValue(Preset, out var current)) { current = new(); PresetDrafts[Preset] = current; }
            if (draft is null) current.Remove(key); else current[key] = draft;
            if (current.Count == 0) PresetDrafts.Remove(Preset);
            if (PresetDrafts.Count == 0) PresetDrafts = null;
        }
    }

    // ---- code serialization / parsing

    private static readonly JsonSerializerOptions Opts = BoardJson.Options;

    public string? Code()
    {
        try { return JsonSerializer.Serialize(this, Opts); }
        catch { return null; }
    }

    public static BoardSettings? Parse(string? code, int maxBytes = BoardDocument.ImportMaxBytes)
    {
        if (string.IsNullOrEmpty(code) || Encoding.UTF8.GetByteCount(code) > maxBytes) return null;
        try
        {
            using var doc = JsonDocument.Parse(code);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            int version = root.TryGetProperty("version", out var v) && v.TryGetInt32(out var vv) ? vv : -1;
            if (version != 1) return null;
            string storedPreset = root.TryGetProperty("preset", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "auto" : "auto";
            var auto = new BoardSettings();

            var custom = new Dictionary<string, BoardLayout>();
            var drafts = new Dictionary<string, Dictionary<string, BoardLayout>>();
            var shelved = new Dictionary<string, List<BoardLayout>>();
            bool hasDrafts = root.TryGetProperty("presetDrafts", out var pdEl) && pdEl.ValueKind == JsonValueKind.Object;
            if (root.TryGetProperty("custom", out var cEl) && cEl.ValueKind == JsonValueKind.Object)
                foreach (var prop in cEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                    var layout = ParseLayout(prop.Value);
                    if (layout is not null) custom[prop.Name] = layout;
                }
            if (hasDrafts)
            {
                foreach (var prop in pdEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                    var sub = new Dictionary<string, BoardLayout>();
                    foreach (var lp in prop.Value.EnumerateObject())
                    {
                        if (lp.Value.ValueKind != JsonValueKind.Object) continue;
                        var layout = ParseLayout(lp.Value);
                        if (layout is not null) sub[lp.Name] = layout;
                    }
                    drafts[prop.Name] = sub;
                }
            }
            if (root.TryGetProperty("shelved", out var sEl) && sEl.ValueKind == JsonValueKind.Object)
                foreach (var prop in sEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Array) continue;
                    var list = new List<BoardLayout>();
                    foreach (var item in prop.Value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        var layout = ParseLayout(item);
                        if (layout is not null) list.Add(layout);
                    }
                    if (list.Count > 0) shelved[prop.Name] = list;
                }

            var result = new BoardSettings { Version = 1 };
            bool storedAllInOne = storedPreset == "allInOne";
            if (!hasDrafts && storedAllInOne)
            {
                // old all-in-one preset stored layouts inside custom
                result.Preset = "allInOne";
                if (custom.Count > 0) result.PresetDrafts = new() { ["allInOne"] = custom };
                result.Shelved = shelved.Count > 0 ? shelved : null;
                return result;
            }
            // merge three-page drafts: active preset first
            var mixed = new Dictionary<string, BoardLayout>();
            var threePages = new List<(string, Dictionary<string, BoardLayout>)> { ("auto", custom) };
            if (hasDrafts)
            {
                foreach (var kv in drafts.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    if (kv.Key == "allInOne") mixed = kv.Value;
                    else if (kv.Key != "auto") threePages.Add((kv.Key, kv.Value));
                }
            }
            else
            {
                // old比例命名预设：直接把 custom 当作那份预设
                threePages = new() { (storedPreset, custom) };
            }
            string active = storedAllInOne ? "auto" : storedPreset;
            threePages = threePages.Where(t => t.Item1 == active).Concat(threePages.Where(t => t.Item1 != active)).ToList();
            var merged = new Dictionary<string, BoardLayout>();
            foreach (var (_, layouts) in threePages)
                foreach (var profile in new[] { "ultrawide", "landscape", "square", "portrait" })
                {
                    if (!layouts.TryGetValue(profile, out var layout)) continue;
                    if (!merged.ContainsKey(profile)) merged[profile] = layout;
                    else if (!merged[profile].Same(layout))
                    {
                        var key = profile;
                        if (!shelved.TryGetValue(key, out var list)) { list = new(); shelved[key] = list; }
                        if (!list.Any(l => l.Same(layout))) list.Add(layout);
                    }
                }
            result.Preset = storedAllInOne ? "allInOne" : "auto";
            result.Custom = merged;
            result.PresetDrafts = mixed.Count > 0 ? new() { ["allInOne"] = mixed } : null;
            result.Shelved = shelved.Count > 0 ? shelved : null;
            return result;
        }
        catch { return null; }
    }

    private static BoardLayout? ParseLayout(JsonElement el)
    {
        try
        {
            MagneticGrid? grid = el.TryGetProperty("grid", out var gEl) ? JsonSerializer.Deserialize<MagneticGrid>(gEl.GetRawText(), Opts) : null;
            if (grid is null) return null;
            if (el.TryGetProperty("pages", out var pEl) && pEl.ValueKind == JsonValueKind.Array)
            {
                var pages = new List<BoardPage>();
                foreach (var pageEl in pEl.EnumerateArray())
                {
                    var page = JsonSerializer.Deserialize<BoardPage>(pageEl.GetRawText(), Opts);
                    if (page is not null) pages.Add(page);
                }
                if (grid.Same(BoardLayout.LegacyUltrawideGrid))
                {
                    // validate against legacy 12-column grid
                    bool legal = pages.All(pg => pg.Widgets.All(w => grid.Contains(w.Slot) && grid.CanPlace(w.Slot, pg.Widgets, w.Id)));
                    if (!legal) return null;
                    var newGrid = MagneticGrid.Standard(BoardProfile.ultrawide);
                    int Edge(int x) => (int)Math.Round((double)x * newGrid.Columns / grid.Columns, MidpointRounding.AwayFromZero);
                    var converted = new List<BoardPage>();
                    var freshClassic = BoardLayout.Official(BoardPreset.auto, BoardProfile.ultrawide).Pages;
                    foreach (var pg in pages)
                    {
                        if (pg.TrackMode == BoardTrackMode.ultrawideClassic && IsLegacyClassicPage(pg))
                        {
                            var fresh = freshClassic.FirstOrDefault(f => f.Role == pg.Role);
                            converted.Add(fresh is not null ? fresh.Clone() : pg);
                            continue;
                        }
                        var moved = pg.Clone();
                        moved.TrackMode = BoardTrackMode.grid;
                        foreach (var w in moved.Widgets)
                        {
                            int start = Edge(w.Slot.Col), end = Edge(w.Slot.Col + w.Slot.ColSpan);
                            w.Slot.Col = start;
                            w.Slot.ColSpan = Math.Max(1, end - start);
                        }
                        converted.Add(moved);
                    }
                    return new BoardLayout { Grid = newGrid, Pages = converted };
                }
                return new BoardLayout { Grid = grid, Pages = pages };
            }
            return null;
        }
        catch { return null; }
    }

    private static bool IsLegacyClassicPage(BoardPage page)
    {
        var slots = page.Role switch
        {
            BoardPageRole.music => new[] { (0, 0, 3, 2), (3, 0, 4, 2), (7, 0, 5, 2) },
            BoardPageRole.quota => new[] { (0, 0, 1, 1), (0, 1, 1, 1), (1, 0, 4, 2), (5, 0, 3, 2), (8, 0, 4, 2) },
            BoardPageRole.cost => new[] { (0, 0, 1, 1), (0, 1, 1, 1), (1, 0, 3, 2), (4, 0, 8, 2) },
            _ => Array.Empty<(int, int, int, int)>(),
        };
        if (slots.Length != page.Widgets.Count) return false;
        var basePages = BoardLayout.Official(BoardPreset.auto, BoardProfile.ultrawide).Pages;
        var basePage = basePages.FirstOrDefault(p => p.Role == page.Role);
        if (basePage is null || basePage.Widgets.Count != page.Widgets.Count) return false;
        for (int i = 0; i < page.Widgets.Count; i++)
        {
            var w = page.Widgets[i]; var b = basePage.Widgets[i];
            var s = slots[i];
            if (w.Kind != b.Kind) return false;
            if (w.Id != $"{w.Kind}-{s.Item1}-{s.Item2}") return false;
            if (w.Slot.Col != s.Item1 || w.Slot.Row != s.Item2 || w.Slot.ColSpan != s.Item3 || w.Slot.RowSpan != s.Item4) return false;
            if (!w.Config.Same(b.Config)) return false;
        }
        return true;
    }
}

public static class BoardDocument
{
    public const int MaxPages = 16;
    public const int MaxTitleCharacters = 120;
    public const int ImportMaxBytes = 1 << 20;
    public const int StorageMaxBytes = 8 << 20;

    public static BoardSettings? Restore()
    {
        var code = AppSettings.BoardLayout;
        if (string.IsNullOrEmpty(code)) return null;
        var s = BoardSettings.Parse(code, StorageMaxBytes);
        return s is not null && ValidateAll(s) ? s : null;
    }

    public static bool Save(BoardSettings settings)
    {
        var code = settings.Code();
        if (code is null) return false;
        var back = BoardSettings.Parse(code, StorageMaxBytes);
        if (back is null || !back.Same(settings)) return false;
        if (!ValidateAll(back)) return false;
        var previous = AppSettings.BoardLayout;
        AppSettings.BoardLayout = code;
        if (AppSettings.TrySave()) return true;
        AppSettings.BoardLayout = previous;
        return false;
    }

    public static bool ValidateAll(BoardSettings s)
    {
        foreach (var kv in s.Custom)
        {
            if (!TryProfile(kv.Key, out var p) || !kv.Value.Valid(p)) return false;
        }
        if (s.PresetDrafts is not null)
            foreach (var d in s.PresetDrafts.Values)
                foreach (var kv in d)
                {
                    if (!TryProfile(kv.Key, out var p) || !kv.Value.Valid(p)) return false;
                }
        if (s.Shelved is not null)
            foreach (var kv in s.Shelved)
            {
                if (!TryProfile(kv.Key, out var p) || kv.Value.Any(l => !l.Valid(p))) return false;
            }
        return true;
    }

    private static bool TryProfile(string key, out BoardProfile p) =>
        Enum.TryParse<BoardProfile>(key, true, out p);

    /// Share-code check (Swift init?(code:) checks page/title limits too).
    public static BoardSettings? ParseShareCode(string code)
    {
        var s = BoardSettings.Parse(code, ImportMaxBytes);
        if (s is null) return null;
        bool ok = s.SavedLayouts().All(l => l.Pages.Count <= MaxPages
            && l.Pages.All(pg => pg.Widgets.All(w => (w.Config.CustomTitle?.Length ?? 0) <= MaxTitleCharacters)));
        if (!ok) return null;
        return s;
    }
}

public static class BoardJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(), new BoardPresetConverter() },
        WriteIndented = false,
    };
}

public sealed class StudioDraftModel
{
    public const int HistoryLimit = 40;
    public BoardSettings Draft { get; private set; }
    public List<BoardSettings> UndoStack { get; } = new();
    public List<BoardSettings> RedoStack { get; } = new();
    private string? _lastCoalesce;

    public StudioDraftModel(BoardSettings applied, BoardSettings? preview = null)
    {
        Draft = applied.Clone();
        if (preview is not null) Edit(preview);
    }

    public void Reset(BoardSettings applied) { Draft = applied.Clone(); UndoStack.Clear(); RedoStack.Clear(); _lastCoalesce = null; }

    public bool Edit(BoardSettings next, string? coalesce = null)
    {
        if (next.Same(Draft)) return false;
        if (coalesce is null || coalesce != _lastCoalesce || UndoStack.Count == 0)
        {
            UndoStack.Add(Draft.Clone());
            if (UndoStack.Count > HistoryLimit) UndoStack.RemoveAt(0);
        }
        _lastCoalesce = coalesce;
        Draft = next.Clone();
        RedoStack.Clear();
        return true;
    }

    public bool Undo()
    {
        _lastCoalesce = null;
        if (UndoStack.Count == 0) return false;
        var prev = UndoStack[^1]; UndoStack.RemoveAt(UndoStack.Count - 1);
        RedoStack.Add(Draft.Clone());
        Draft = prev;
        return true;
    }

    public bool Redo()
    {
        _lastCoalesce = null;
        if (RedoStack.Count == 0) return false;
        var next = RedoStack[^1]; RedoStack.RemoveAt(RedoStack.Count - 1);
        UndoStack.Add(Draft.Clone());
        Draft = next;
        return true;
    }

    public void Discard(BoardSettings applied) => Edit(applied);

    public bool Apply(Func<BoardSettings, bool> publish)
    {
        if (!publish(Draft.Clone())) return false;
        _lastCoalesce = null;
        return true;
    }

    public void SwapShelved(BoardProfile profile)
    {
        var next = Draft.Clone();
        if (!next.SwapShelved(profile)) return;
        Edit(next);
    }

    public void SaveLayout(BoardLayout layout, BoardProfile profile, string? coalesce = null)
    {
        var next = Draft.Clone();
        next.Save(layout, profile);
        Edit(next, coalesce);
    }

    public void Restore(BoardProfile profile)
    {
        var next = Draft.Clone();
        if (!next.LayoutFor(profile).Same(BoardLayout.Official(next.PresetValue, profile))) next.Save(null, profile);
        Edit(next);
    }

    public void SelectPreset(BoardPreset preset)
    {
        var next = Draft.Clone();
        next.PresetValue = preset;
        Edit(next);
    }

    public static GridSlot ResizedSlot(BoardWidget widget, int requested, ResizeAxis axis, bool fromLeading,
        MagneticGrid grid, IList<BoardWidget> widgets)
    {
        int span = axis == ResizeAxis.Horizontal ? widget.Slot.ColSpan : widget.Slot.RowSpan;
        int start = axis == ResizeAxis.Horizontal ? widget.Slot.Col : widget.Slot.Row;
        int end = start + span;
        int limit = fromLeading ? end : (axis == ResizeAxis.Horizontal ? grid.Columns : grid.Rows) - start;
        var slot = widget.Slot.Clone();
        void Set(int value)
        {
            if (axis == ResizeAxis.Horizontal)
            {
                slot.ColSpan = value;
                if (fromLeading) slot.Col = end - value;
            }
            else
            {
                slot.RowSpan = value;
                if (fromLeading) slot.Row = end - value;
            }
        }
        Set(Math.Max(1, Math.Min(limit, requested)));
        while (!grid.CanPlace(slot, widgets, widget.Id) && (axis == ResizeAxis.Horizontal ? slot.ColSpan : slot.RowSpan) > 1)
            Set((axis == ResizeAxis.Horizontal ? slot.ColSpan : slot.RowSpan) - 1);
        return grid.CanPlace(slot, widgets, widget.Id) ? slot : widget.Slot.Clone();
    }
}
