using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using ReverieWin.Services;

namespace ReverieWin;

/// <summary>1:1 port of upstream BoardPageView.swift / MusicPage.swift board widgets:
/// status, clock, player, lyrics, beat, cover, idle clock, plus the layout helpers (roomBelow / underStatus).</summary>
public partial class MainWindow
{
    private sealed class BdCtx
    {
        public BoardPage Page = null!;
        public MagneticGridEngine Engine = null!;
        public BoardCanvas Canvas = null!;
        public Palette P = null!;
        public CoverStyle Cover = CoverStyle.fullBleed;
        private readonly Dictionary<string, Rect> _frames = new();

        public Rect FrameOf(BoardWidget w)
        {
            if (_frames.TryGetValue(w.Id, out var r)) return r;
            try { r = Engine.WidgetFrame(w, Cover); } catch { r = Rect.Empty; }
            _frames[w.Id] = r;
            return r;
        }

        public double RoomBelow(BoardWidget w, Rect rect)
        {
            const double clockText = 110;
            double? best = null;
            foreach (var o in Page.Widgets)
            {
                if (ReferenceEquals(o, w) || o.Id == w.Id) continue;
                var f = FrameOf(o);
                if (f.Width <= 0 || f.Height <= 0) continue;
                if (!(f.Top >= rect.Bottom - 1 && f.Left < rect.Right && f.Right > rect.Left)) continue;
                bool sharedClock = o.Kind == WidgetKind.clock && o.Surface == WidgetSurface.transparent
                    && Math.Abs(f.Left - rect.Left) < 1 && Math.Abs(f.Right - rect.Right) < 1;
                double limit = sharedClock ? f.Bottom - clockText : f.Top;
                if (best is null || limit < best) best = limit;
            }
            return Math.Max(0, (best ?? Canvas.Height) - rect.Bottom);
        }

        public bool UnderStatus(BoardWidget w, Rect rect)
        {
            foreach (var o in Page.Widgets)
            {
                if (o.Kind is not (WidgetKind.statusOverview or WidgetKind.dshToday or WidgetKind.cooToday)) continue;
                var f = FrameOf(o);
                if (f.Width <= 0 || f.Height <= 0) continue;
                if (f.Bottom <= rect.Top + 1 && rect.Top - f.Bottom < 40 && f.Left < rect.Right && f.Right > rect.Left) return true;
            }
            return false;
        }
    }

    private sealed class CardLayers : Grid
    {
        internal readonly Border Surface;

        internal CardLayers(Border card, Rect frame)
        {
            // Only the surface casts a shadow. Keep text, controls and charts on
            // a separate layer so fading the card never rasterizes their labels.
            Width = frame.Width;
            Height = frame.Height;
            Surface = card;
            var content = card.Child;
            card.Child = null;
            Children.Add(card);
            Children.Add(new Border { Padding=card.Padding, BorderThickness=card.BorderThickness, Child=content });
        }
    }

    internal static void SetWidgetOpacity(UIElement visual, WidgetConfig config)
    {
        visual.Opacity = config.TileOpacity;
        if (visual is CardLayers layers) layers.Surface.Opacity = config.CardOpacity;
    }

    private UIElement Bd2BuildWidget(BoardWidget w, Rect frame, Palette p, BdCtx c)
    {
        var widget = BuildTileContent(w,frame,p,c);
        if (widget is Border card && card.Style == FindResource("Card") && card.Child!=null)
            widget = new CardLayers(card,frame);
        SetWidgetOpacity(widget,w.Config);
        if (w.Config.Transparency==100) widget.IsHitTestVisible=false;
        return widget;
    }

    private UIElement BuildTileContent(BoardWidget w, Rect frame, Palette p, BdCtx c)
    {
        double W = frame.Width, H = frame.Height;
        if (w.Kind.IsDaily() || w.Kind==WidgetKind.resetCountdown) return Bd2Shell(w,W,H,DayWidget(w,W,H,p));
        bool cardSurface = w.Surface == WidgetSurface.card || (w.Kind is WidgetKind.quotaProvider or WidgetKind.costOverview or WidgetKind.costDetail && w.Surface != WidgetSurface.transparent);
        if (w.Kind.IsDsh() || w.Kind.IsCoo())
        {
            bool joined = DshPair(w,c.Page) != null;
            var content = DshWidget(w,W,H,p,joined);
            return joined ? content : Bd2Shell(w,W,H,content);
        }
        switch (w.Kind)
        {
            case WidgetKind.wallpaper:
                return AmbientTile(W,H,_studioFixture);
            case WidgetKind.statusOverview:
                // A transparent rail may extend into the free space above the clock.
                // Wrapping it in a one-row Grid adds an implicit WPF layout clip.
                var status = Bd2Status(w, W, H, p, c, cardSurface ? 0 : c.RoomBelow(w, frame), w.Slot.ColSpan >= 3 && w.Slot.RowSpan == 1);
                return cardSurface ? Bd2Shell(w, W, H, status) : status;
            case WidgetKind.clock:
                return Bd2Shell(w, W, H, Bd2Clock(w, W, H, p, c, c.UnderStatus(w, frame)));
            case WidgetKind.musicCover:
                return Bd2Cover(w, W, H, p, c, frame);
            case WidgetKind.musicControls:
                return Bd2Shell(w, W, H, Bd2Player(w, W, H, p, c, w.Slot.RowSpan == 1));
            case WidgetKind.musicLyrics:
                return Bd2Shell(w, W, H, Bd2Lyrics(w, W, H, p, c, w.Slot.RowSpan == 1));
            case WidgetKind.quotaProvider:
                return BdQuotaWidget(w, W, H, p, cardSurface);
            case WidgetKind.costOverview:
                return BdCostOverview(w, W, H, p, cardSurface);
            case WidgetKind.costDetail:
                return BdCostDetail(w, W, H, p, cardSurface);
            default:
                return BdPlaceholder(w, W, H, p, "");
        }
    }

    private UIElement Bd2Shell(BoardWidget w, double W, double H, UIElement content)
    {
        if (w.Surface == WidgetSurface.card)
            return new PanelSurface { Width = W, Height = H, Style = (Style)FindResource("Card"), Padding = new Thickness(0), Child = content };
        return new Grid { Width = W, Height = H, Children = { content } };
    }

    // ------------------------------------------------------------ helpers

    private static Color BdGood(Palette p) => p.IsLight ? Color.FromRgb(0x12, 0xA8, 0x77) : Color.FromRgb(0x1F, 0xCF, 0x94);
    private static Color BdOnCover(Palette p) => Color.FromArgb(p.IsLight ? (byte)158 : (byte)173, p.Text.R, p.Text.G, p.Text.B);
    private SolidColorBrush Bd2Ink(Palette p, double opacity) =>
        new(Color.FromArgb((byte)Math.Round(255 * Math.Clamp(opacity * p.InkScale, 0, 1)), p.Ink.R, p.Ink.G, p.Ink.B));

    private TextBlock Bd2Txt(string text, double size, FontWeight weight, Color c, FontFamily font) => new()
    {
        Text = text, FontSize = size, FontWeight = weight, Foreground = new SolidColorBrush(c), FontFamily = font,
        TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private TextBlock Bd2Fit(string text, double size, double minSize, double maxWidth, FontWeight weight, Color c, FontFamily font)
    {
        var tb = Bd2Txt(text, size, weight, c, font);
        if (maxWidth > 0) BdShrinkToFit(tb, maxWidth, minSize);
        return tb;
    }

    private static string Bd2Ago(int minutes) => QuotaTime.Ago(minutes);
    private static string Bd2AgoBare(int minutes) => QuotaTime.AgoBare(minutes);

    private static string PanelDate(DateTime n, bool showDate = true, bool showWeekday = true, bool compact = true)
    {
        if (!showDate && !showWeekday) return "";
        string pattern = !showDate ? "ddd" : !showWeekday ? "M月d日" : compact ? "M月d日 ddd" : "M月d日  ddd";
        return Sk.Tr(n.ToString(pattern, CultureInfo.GetCultureInfo("zh-CN")),
            n.ToString(!showDate ? "ddd" : !showWeekday ? "MMM d" : "ddd, MMM d", CultureInfo.InvariantCulture));
    }

    private static string Bd2Date(DateTime n, WidgetConfig cfg, bool rail) =>
        PanelDate(n, cfg.ShowDate, cfg.ShowWeekday, rail);

    private FontFamily BdUsageFont => (FontFamily)FindResource("UsageFont");

    // ------------------------------------------------------------ data derived from the shared snapshot

    private string BdStatusTitle(WidgetConfig cfg, BoardPageRole role)
    {
        if (!string.IsNullOrWhiteSpace(cfg.CustomTitle)) return cfg.CustomTitle!;
        if (role == BoardPageRole.quota) return "Usage";
        if (role == BoardPageRole.cost) return "Spend";
        return Sk.Tr("今日速览", "Today");
    }

    private int? BdStaleMax()
    {
        int? m = null;
        foreach (var g in _usageGroups)
            if (g.StaleMinutes >= 0) m = m is null ? g.StaleMinutes : Math.Max(m.Value, g.StaleMinutes);
        return m;
    }

    private int? BdUpdatedMinutes()
    {
        if (_lastUsage.At <= DateTime.MinValue) return null;
        return Math.Max(0, (int)Math.Floor((DateTime.Now - _lastUsage.At).TotalMinutes));
    }

    private int BdFastCount()
    {
        var now = DateTime.Now;
        return _usageCards.Count(c => c.Fast(now) == true);
    }

    private SpendSummary? BdTodayOrNull() => SpendBuckets().Any(b => b.Available) ? TodaySpend() : null;

    private double? BdWeekChange() => SpendSummary.WeekChange(SpendBuckets());

    private string TodayCostLabel() => SpendBuckets().Any(b=>b.IsEstimate && b.Available)
        ? Sk.Tr("今天 · 估算","Today · est.") : Sk.Tr("今天","Today");

    private TextBlock Bd2CostMoney(SpendSummary value, double size, Color c, FontFamily font)
    {
        if (value.Mixed) return Bd2Fit(TodayText(value), size * 0.6, 16, 200, FontWeights.Bold, c, font);
        var tb = new TextBlock { FontFamily = font, Foreground = new SolidColorBrush(c), TextWrapping = TextWrapping.NoWrap };
        tb.Inlines.Add(new Run(value.Symbol) { FontSize = Math.Max(1, Math.Round(size * 0.6)), FontWeight = FontWeights.SemiBold });
        tb.Inlines.Add(new Run(SpendDigits(value.Primary,value.Symbol)) { FontSize = size, FontWeight = FontWeights.Bold });
        if (value.CountsTokens) tb.ToolTip = TokenHint(value.Primary);
        return tb;
    }

    // ------------------------------------------------------------ status widget

    private bool BdActivePeriod(WidgetConfig cfg) => cfg.PeriodOverride switch
    {
        BoardCostPeriod.month => true,
        BoardCostPeriod.week => false,
        _ => _spendMonth,
    };

    private void BdSetCostPeriod(bool month)
    {
        _spendMonth = month;
        try { ApplySpend(); } catch { }
        RenderBoardCurrent();
    }

    private Border Bd2PeriodSwitch(bool month, bool compact)
    {
        var p = Palette.For(_theme);
        var font = BdUsageFont;
        var text = p.Text;
        var text2 = p.Text2;
        Color InkCol(double a) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(a * p.InkScale, 0, 1)), p.Ink.R, p.Ink.G, p.Ink.B);
        var buttons = new List<Button>();
        foreach (var (label, m) in new[] { (Sk.Tr("7 天", "7 days"), false), (Sk.Tr("本月", "Month"), true) })
        {
            bool on = m == month;
            var tb = Bd2Txt(label, 24, on ? FontWeights.Bold : FontWeights.Normal, on ? text : text2, font);
            tb.VerticalAlignment = VerticalAlignment.Center;
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            if (compact) tb.TextAlignment = TextAlignment.Center;
            var b = new Border
            {
                CornerRadius = new CornerRadius(compact ? 999 : 17),
                Padding = compact ? new Thickness(6, 5, 6, 5) : new Thickness(18, 6, 18, 6),
                Background = on ? Bd2Ink(p, 0.14) : Brushes.Transparent,
                Child = tb,
                Cursor = Cursors.Hand,
            };
            var button = new Button
            {
                Content = b,
                Template = (ControlTemplate)FindResource("PeriodButtonTemplate"),
                Cursor = Cursors.Hand
            };
            System.Windows.Automation.AutomationProperties.SetName(button, label);
            System.Windows.Automation.AutomationProperties.SetAutomationId(button, m ? "BoardMonth" : "BoardWeek");
            button.Click += (_,e) => { e.Handled = true; BdSetCostPeriod(m); };
            buttons.Add(button);
        }
        Panel sp;
        if (compact)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 2; i++)
            {
                buttons[i].Margin = new Thickness(i == 0 ? 0 : 2, 0, i == 0 ? 2 : 0, 0);
                Grid.SetColumn(buttons[i], i);
                g.Children.Add(buttons[i]);
            }
            sp = g;
        }
        else
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < 2; i++)
            {
                if (i == 1) buttons[i].Margin = new Thickness(4, 0, 0, 0);
                s.Children.Add(buttons[i]);
            }
            sp = s;
        }
        return new Border
        {
            CornerRadius = new CornerRadius(compact ? 999 : 27),
            Background = new LinearGradientBrush(p.CapsuleTop, p.CapsuleBottom, 90),
            BorderBrush = new LinearGradientBrush(
                new GradientStopCollection { new GradientStop(InkCol(0.14), 0), new GradientStop(InkCol(0.03), 1) },
                new Point(0.5, 0), new Point(0.5, 1)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(compact ? 3 : 4),
            Child = sp,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
    }

    private UIElement Bd2WarnLine(string text, Palette p, FontFamily font)
    {
        var warn = p.Warn;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = new TextBlock
        {
            Text = "\u26A0",
            FontSize = 21,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(warn),
            FontFamily = new FontFamily("Segoe UI Symbol"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        };
        row.Children.Add(icon);
        var tb = Bd2Txt(text, 24, FontWeights.SemiBold, warn, font);
        tb.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(tb);
        return row;
    }

    private Rectangle Bd2RailDivider(Palette p, double W) => new()
    {
        Width = Math.Max(0, Math.Min(204, W - 12)), Height = 1, Fill = Bd2Ink(p, 0.10),
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    private UIElement Bd2Status(BoardWidget w, double W, double H, Palette p, BdCtx c, double room, bool horizontal)
    {
        bool rail = !horizontal && W >= 220 && W < 320 && H >= 200 && H < 300;
        FrameworkElement chosen;
        double contentH = H;
        if (rail)
        {
            var railBody = (FrameworkElement)Bd2StatusRail(w, W, H, p, c);
            railBody.Measure(new Size(W, double.PositiveInfinity));
            if (railBody.DesiredSize.Height <= H + room + 0.5)
            {
                railBody.HorizontalAlignment = HorizontalAlignment.Left;
                railBody.VerticalAlignment = VerticalAlignment.Top;
                contentH = H + room;
                chosen = railBody;
            }
            else chosen = (FrameworkElement)Bd2StatusStack(w, W, H, p, c, false);
        }
        else chosen = (FrameworkElement)Bd2StatusStack(w, W, H, p, c, horizontal);

        var host = new Grid { Width = W, Height = contentH, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, ClipToBounds = false };
        host.Children.Add(chosen);
        return host;
    }

    private UIElement Bd2StatusRail(BoardWidget w, double W, double H, Palette p, BdCtx c)
    {
        var cfg = w.Config;
        var role = c.Page.Role;
        var font = BdUsageFont;
        var ink = p.Text;
        var text2 = p.Text2;
        var text3 = p.Text3;
        bool spend = role == BoardPageRole.cost;
        var stale = BdStaleMax();
        var updated = BdUpdatedMinutes();
        var fast = BdFastCount();
        var today = BdTodayOrNull();
        double maxW = Math.Max(0, W - 12);

        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
        void Add(UIElement el, double top = 0)
        {
            if (el is FrameworkElement fe)
            {
                fe.Margin = new Thickness(0, top, 0, 0);
                fe.HorizontalAlignment = HorizontalAlignment.Left;
            }
            sp.Children.Add(el);
        }

        if (cfg.ShowTitle)
            Add(Bd2Fit(BdStatusTitle(cfg, role), 46, 46 * 0.68, maxW, FontWeights.SemiBold, ink, font));
        if (cfg.ShowUpdated)
        {
            if (stale is not null)
            {
                Add(Bd2WarnLine(Sk.Tr("刷新失败", "Refresh failed"), p, font), 8);
                Add(Bd2Fit(stale.Value < 0 ? Sk.Tr("更新时间未知", "Update time unknown") : Sk.Tr("已过期 ", "Stale ") + Bd2AgoBare(stale.Value), 24, 18, maxW, FontWeights.Normal, text2, font), 2);
            }
            else if (updated is int m)
                Add(Bd2Fit(Sk.Tr("更新于 ", "Updated ") + Bd2Ago(m), 24, 18, maxW, FontWeights.Normal, text2, font), 8);
        }
        if (cfg.ShowFastWarn && stale is null && fast > 0)
            Add(Bd2WarnLine(fast.ToString(CultureInfo.InvariantCulture) + Sk.Tr(" 项偏快", " running fast"), p, font), 10);
        if (cfg.ShowCostPeriodAndDelta)
            Add(Bd2PeriodSwitch(BdActivePeriod(cfg), compact: false), 10);

        Add(Bd2RailDivider(p, W), 16);

        if (cfg.ShowTodayCost && today is SpendSummary t)
        {
            if (spend)
            {
                Add(Bd2Txt(TodayCostLabel(), 26, FontWeights.Normal, text2, font));
                var money = Bd2CostMoney(t, 44, ink, font);
                money.MaxWidth = maxW;
                Add(money);
            }
            else
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 48, Cursor = Cursors.Hand };
                var lbl = Bd2Txt(Sk.Tr("今天", "Today"), 26, FontWeights.Normal, text2, font);
                lbl.VerticalAlignment = VerticalAlignment.Bottom;
                lbl.Margin = new Thickness(0, 0, 10, 6);
                row.Children.Add(lbl);
                var val = Bd2Fit(TodayText(t), 34, 15, maxW - 87, FontWeights.Bold, ink, font);
                val.VerticalAlignment = VerticalAlignment.Bottom;
                val.Margin = new Thickness(0, 0, 0, 4);
                row.Children.Add(val);
                var chev = Bd2Txt("›", 20, FontWeights.Bold, text3, font);
                chev.VerticalAlignment = VerticalAlignment.Bottom;
                chev.Margin = new Thickness(8, 0, 0, 6);
                row.Children.Add(chev);
                row.MouseLeftButtonDown += (_, e) => { e.Handled = true; GotoRole(BoardPageRole.cost, 2); };
                Add(row);
            }
        }
        if (cfg.ShowCostPeriodAndDelta && BdWeekChange() is double change)
        {
            Add(Bd2Fit(Sk.Tr("本周比上周", "vs last week"), 26, 18, maxW, FontWeights.Normal, text2, font), 18);
            int pct = (int)Math.Round(change * 100, MidpointRounding.AwayFromZero);
            Add(Bd2Txt((pct > 0 ? "+" : "") + pct.ToString(CultureInfo.InvariantCulture) + "%", 34, FontWeights.Bold, pct > 0 ? p.Warn : BdGood(p), font), 4);
        }
        return sp;
    }

    private UIElement Bd2StatusStack(BoardWidget w, double W, double H, Palette p, BdCtx c, bool horizontal)
    {
        var cfg = w.Config;
        var role = c.Page.Role;
        var font = BdUsageFont;
        var ink = p.Text;
        var text2 = p.Text2;
        var stale = BdStaleMax();
        var updated = BdUpdatedMinutes();
        var fast = BdFastCount();
        var today = BdTodayOrNull();
        double gap = horizontal ? 24 : 8;

        var items = new List<(UIElement El, bool Star)>();
        if (cfg.ShowTitle)
        {
            double size = horizontal ? 46 : Math.Min(46, 36);
            items.Add((Bd2Fit(BdStatusTitle(cfg, role), size, size * 0.68, W - 32, FontWeights.SemiBold, ink, font), false));
        }
        if (horizontal) items.Add((new Border { Width = 0 }, true));
        if (cfg.ShowUpdated)
        {
            if (stale is not null)
                items.Add((Bd2WarnLine(Sk.Tr("刷新失败", "Refresh failed"), p, font), false));
            else if (updated is int m && (horizontal || W > 210))
                items.Add((Bd2Fit(Sk.Tr("更新于 ", "Updated ") + Bd2Ago(m), 24, 24 * 0.85, 300, FontWeights.Normal, text2, font), false));
        }
        if (cfg.ShowFastWarn && stale is null && fast > 0)
            items.Add((Bd2Fit(fast.ToString(CultureInfo.InvariantCulture) + Sk.Tr(" 项偏快", " running fast"), 24, 24 * 0.85, 300, FontWeights.SemiBold, p.Warn, font), false));
        if (cfg.ShowCostPeriodAndDelta)
        {
            bool month = BdActivePeriod(cfg);
            items.Add((Bd2PeriodSwitch(month, compact: horizontal && W < 300), false));
            if (BdWeekChange() is double change)
            {
                int pct = (int)Math.Round(change * 100, MidpointRounding.AwayFromZero);
                items.Add((Bd2Txt((pct > 0 ? "+" : "") + pct.ToString(CultureInfo.InvariantCulture) + "%", 24, FontWeights.Bold, pct > 0 ? p.Warn : text2, font), false));
            }
        }
        if (cfg.ShowTodayCost && today is SpendSummary t)
        {
            double scale = horizontal ? 1 : Math.Min(1, Math.Max(0.62, W / 235.0));
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            var lbl = Bd2Txt(Sk.Tr("今天", "Today"), 24 * scale, FontWeights.Normal, text2, font);
            lbl.VerticalAlignment = VerticalAlignment.Bottom;
            lbl.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(lbl);
            var money = Bd2CostMoney(t, 44 * scale, ink, font);
            money.VerticalAlignment = VerticalAlignment.Bottom;
            row.Children.Add(money);
            items.Add((row, false));
        }

        if (horizontal)
        {
            var grid = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
            int col = 0;
            bool first = true;
            foreach (var (el, star) in items)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = star ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                if (el is FrameworkElement fe)
                {
                    fe.VerticalAlignment = VerticalAlignment.Center;
                    if (!star && !first) fe.Margin = new Thickness(gap, 0, 0, 0);
                    if (!star) first = false;
                }
                Grid.SetColumn(el, col++);
                grid.Children.Add(el);
            }
            return new Border { Width = W, Height = H, Padding = new Thickness(16, 0, 16, 0), Child = grid };
        }
        else
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            bool first = true;
            foreach (var (el, star) in items)
            {
                if (star) continue;
                if (el is FrameworkElement fe)
                {
                    fe.HorizontalAlignment = HorizontalAlignment.Left;
                    if (!first) fe.Margin = new Thickness(0, gap, 0, 0);
                }
                sp.Children.Add(el);
                first = false;
            }
            return new Border { Width = W, Height = H, Padding = new Thickness(16, 0, 16, 0), Child = sp };
        }
    }

    // ------------------------------------------------------------ clock widget

    private FrameworkElement Bd2ClockLabel(Palette p, FontFamily font)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var t = Bd2Txt("", 40, FontWeights.Bold, p.Text, font);
        var d = Bd2Txt("", 26, FontWeights.Normal, BdOnCover(p), font);
        d.Margin = new Thickness(14, 7, 0, 0);
        row.Children.Add(t);
        row.Children.Add(d);
        var culture = CultureInfo.GetCultureInfo("zh-CN");
        void Update()
        {
            var n = DateTime.Now;
            t.Text = n.ToString("HH:mm", culture);
            d.Text = PanelDate(n);
        }
        Update();
        _boardTickers.Add(Update);
        return row;
    }

    private UIElement Bd2Clock(BoardWidget w, double W, double H, Palette p, BdCtx c, bool underStatus)
    {
        var cfg = w.Config;
        var font = FontFamily;
        var ink = p.Text;
        var text2 = p.Text2;
        var align = cfg.Align;
        var hAlign = align == WidgetAlignment.leading ? HorizontalAlignment.Left : align == WidgetAlignment.center ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        var tAlign = align == WidgetAlignment.leading ? TextAlignment.Left : align == WidgetAlignment.center ? TextAlignment.Center : TextAlignment.Right;
        double clockSize = H < 250 ? 46 : Math.Min(220, Math.Max(64, H * 0.32));
        bool rail = underStatus && W >= 220 && W < 320 && H >= 200 && H < 300;
        var culture = CultureInfo.GetCultureInfo("zh-CN");
        var now = DateTime.Now;
        var timeTb = Bd2Txt(now.ToString("HH:mm", culture), rail ? 46 : clockSize, FontWeights.Bold, ink, font);
        timeTb.TextAlignment = tAlign;
        timeTb.HorizontalAlignment = HorizontalAlignment.Stretch;
        var dateTb = Bd2Txt(Bd2Date(now, cfg, rail), 24, FontWeights.Normal, text2, font);
        BdShrinkToFit(dateTb, W - 32, 24 * 0.8);
        dateTb.TextAlignment = tAlign;
        dateTb.HorizontalAlignment = HorizontalAlignment.Stretch;
        dateTb.Margin = new Thickness(0, rail ? 2 : 6, 0, 0);

        var sp = new StackPanel();
        var host = new Grid { Width = W, Height = H };
        if (rail)
        {
            sp.Children.Add(timeTb);
            if (dateTb.Text.Length > 0) sp.Children.Add(dateTb);
            sp.HorizontalAlignment = hAlign;
            sp.VerticalAlignment = VerticalAlignment.Bottom;
            sp.Margin = new Thickness(align == WidgetAlignment.leading ? 12 : 0, 0, 0, 4);
            host.Children.Add(sp);
        }
        else
        {
            BdShrinkToFit(timeTb, W - 32, clockSize * 0.52);
            sp.Children.Add(timeTb);
            if (dateTb.Text.Length > 0) sp.Children.Add(dateTb);
            sp.HorizontalAlignment = hAlign;
            var wrap = new Border { Padding = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, Child = sp };
            host.Children.Add(wrap);
        }
        void Update()
        {
            var n = DateTime.Now;
            timeTb.Text = n.ToString("HH:mm", culture);
            dateTb.Text = Bd2Date(n, cfg, rail);
            dateTb.Visibility = dateTb.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        _boardTickers.Add(Update);
        return host;
    }

    // ------------------------------------------------------------ player widget

    private bool BdHasTranslation() => _lyrics is not null && _lyrics.Any(l => !string.IsNullOrWhiteSpace(l.Tr));

    private static FrameworkElement Bd2SkipGlyph(bool forward, double size, Color c)
    {
        string data = forward ? "M5,3 L24,15.5 L5,28 Z M27,3 L46,15.5 L27,28 Z" : "M25,3 L6,15.5 L25,28 Z M47,3 L28,15.5 L47,28 Z";
        var fg = new SolidColorBrush(c);
        var path = new Path { Data = Geometry.Parse(data), Fill = fg, Stroke = fg, StrokeThickness = 4.6, StrokeLineJoin = PenLineJoin.Round };
        var canvas = new Canvas { Width = 52, Height = 31 };
        canvas.Children.Add(path);
        return new Viewbox { Width = size * 0.58, Height = size * 0.35, Child = canvas, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }

    private static FrameworkElement Bd2PlayGlyph(bool playing, double side, Color c, double offsetX)
    {
        var fg = new SolidColorBrush(c);
        if (playing)
        {
            var canvas = new Canvas { Width = 21, Height = 29 };
            var r1 = new Rectangle { Width = 8, Height = 29, RadiusX = 3, RadiusY = 3, Fill = fg };
            var r2 = new Rectangle { Width = 8, Height = 29, RadiusX = 3, RadiusY = 3, Fill = fg };
            Canvas.SetLeft(r2, 13);
            canvas.Children.Add(r1);
            canvas.Children.Add(r2);
            return new Viewbox { Width = side * 0.24, Height = side * 0.33, Child = canvas, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        var c2 = new Canvas { Width = 27, Height = 30 };
        c2.Children.Add(new Path { Data = Geometry.Parse("M4,3 L24,15 L4,27 Z"), Fill = fg, Stroke = fg, StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round });
        var vb = new Viewbox { Width = side * 0.31, Height = side * 0.34, Child = c2, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        vb.RenderTransform = new TranslateTransform(offsetX, 0);
        return vb;
    }

    private static FrameworkElement Bd2IconButton(FrameworkElement icon, double size, bool enabled, Action onClick)
    {
        var host = new Border
        {
            Width = size, Height = size, Background = Brushes.Transparent, CornerRadius = new CornerRadius(size / 2),
            Child = new Grid { Children = { icon } },
            Opacity = enabled ? 0.92 : 0.28,
            Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
        };
        if (enabled) host.MouseLeftButtonDown += (_, e) => { e.Handled = true; onClick(); };
        return host;
    }

    private FrameworkElement Bd2PlayButton(double side, bool enabled, Palette p, Action onClick)
    {
        var iconColor = p.IsLight ? p.PlayIcon : Deep(_accent);
        var glyph = Bd2PlayGlyph(_playing, side, iconColor, _playing ? 0 : side * 0.035);
        if (enabled) FadeToggle(glyph,.25,1);
        var b = new Border
        {
            Width = side, Height = side, CornerRadius = new CornerRadius(side / 2),
            Background = new SolidColorBrush(p.PlayFill),
            Child = new Grid { Children = { glyph } },
            Opacity = enabled ? 1 : 0.35,
            Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
        };
        double shadowScale = Math.Min(1, side / 88);
        b.Effect = new DropShadowEffect { Color = Colors.Black, Opacity = 0.35,
            BlurRadius = 14 * shadowScale, ShadowDepth = 6 * shadowScale, Direction = 270 };
        if (enabled) b.MouseLeftButtonDown += (_, e) => { e.Handled = true; onClick(); };
        return new Grid { Width = side, Height = side, Children = { b } };
    }

    private FrameworkElement Bd2QuoteIcon(double size, Color c, bool active)
    {
        const string data = "M5.6,3.0 C3.4,3.6 1.8,5.4 1.8,7.8 C1.8,9.6 3.0,10.8 4.7,10.8 C6.2,10.8 7.3,9.7 7.3,8.2 C7.3,6.9 6.3,6.0 4.9,6.0 C4.6,6.0 4.3,6.1 4.1,6.2 C4.3,5.2 5.0,4.4 6.0,4.0 Z M10.8,3.0 C8.6,3.6 7.0,5.4 7.0,7.8 C7.0,9.6 8.2,10.8 9.9,10.8 C11.4,10.8 12.5,9.7 12.5,8.2 C12.5,6.9 11.5,6.0 10.1,6.0 C9.8,6.0 9.5,6.1 9.3,6.2 C9.5,5.2 10.2,4.4 11.2,4.0 Z M13.0,3.6 H21.6 V5.2 H13.0 Z M14.2,8.0 H21.6 V9.6 H14.2 Z M2.0,13.2 H21.6 V14.8 H2.0 Z M2.0,18.4 H21.6 V20.0 H2.0 Z";
        var path = new Path { Data = Geometry.Parse(data), Fill = new SolidColorBrush(c), Stretch = Stretch.Uniform };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = canvas, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }

    private FrameworkElement Bd2Progress(Palette p, FontFamily font, double height, bool compact = false)
    {
        double knob = height + 10;
        var trackBrush = Bd2Ink(p, 0.22);
        var fillBrush = new SolidColorBrush(p.PlayFill);
        var onCover = BdOnCover(p);
        var grid = new Grid { Height = knob, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        var track = new Border { Height = height, CornerRadius = new CornerRadius(height / 2), Background = trackBrush, VerticalAlignment = VerticalAlignment.Center };
        var fill = new Border
        {
            Height = height, CornerRadius = new CornerRadius(height / 2), Background = fillBrush, Opacity = 0.95,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = height,
        };
        var knobEl = new Ellipse
        {
            Width = knob, Height = knob, Fill = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-knob / 2, 0, 0, 0),
            Effect = new DropShadowEffect { Color = Colors.Black, Opacity = 0.5, BlurRadius = 4, ShadowDepth = 2, Direction = 270 },
        };
        grid.Children.Add(track);
        grid.Children.Add(fill);
        grid.Children.Add(knobEl);
        var times = new Grid { Margin = new Thickness(0, compact ? 3 : 10, 0, 0) };
        var elapsed = Bd2Txt("0:00", compact ? 19 : 24, FontWeights.SemiBold, onCover, font);
        var remain = Bd2Txt("-0:00", compact ? 19 : 24, FontWeights.SemiBold, onCover, font);
        remain.HorizontalAlignment = HorizontalAlignment.Right;
        times.Children.Add(elapsed);
        times.Children.Add(remain);
        bool sample = _studioFixture && !_simulator;

        void Update()
        {
            var pos = sample ? TimeSpan.FromSeconds(94) : BdPosition();
            var total = sample ? TimeSpan.FromSeconds(246) : BdDuration();
            double ratio = Math.Clamp(pos.TotalSeconds / Math.Max(1, total.TotalSeconds), 0, 1);
            double tw = grid.ActualWidth;
            if (tw <= 0) return;
            fill.Width = Math.Max(height, tw * ratio);
            knobEl.Margin = new Thickness(tw * ratio - knob / 2, 0, 0, 0);
            elapsed.Text = FormatTime(pos);
            var rem = total - pos;
            if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
            remain.Text = "-" + FormatTime(rem);
        }
        grid.SizeChanged += (_, _) => Update();
        _boardTickers.Add(Update);
        if (!sample) AttachProgress(grid, Update);
        var sp = new StackPanel();
        sp.Children.Add(grid);
        sp.Children.Add(times);
        return sp;
    }

    private UIElement Bd2Player(BoardWidget w, double W, double H, Palette p, BdCtx c, bool compact)
    {
        var cfg = w.Config;
        var font = FontFamily;
        bool active = BdTrackPhase();
        string title = _studioFixture ? (_simulation?.Alternative==true ? "潮汐来信" : "海边的第七个夏天") : _smtc.Title ?? "";
        string artist = _studioFixture ? "林间 Lin Jian" : _smtc.Artist ?? "";
        string album = _studioFixture ? "Slow Tide" : _smtc.Album ?? "";
        var ink = p.Text;
        var text2 = p.Text2;
        var onCover = BdOnCover(p);
        bool hasTr = BdHasTranslation();

        // classic = MusicInfoColumn
        if (!compact && active && W >= 560 && H >= 444)
        {
            double cw = Math.Max(0, Math.Min(666, W - 26));
            var host = new Grid { Width = W, Height = H };
            var col = new Grid
            {
                Width = cw, Height = Math.Max(0, H - 36), Margin = new Thickness(26, 20, 0, 16),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            };
            col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var top = new StackPanel { Width = cw };
            if (cfg.ShowClock) top.Children.Add(Bd2ClockLabel(p, font));
            var meta = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
            meta.Children.Add(Bd2Fit(title, 72, 72 * 0.5, cw, FontWeights.Bold, ink, font));
            var art = Bd2Fit(artist, 36, 36 * 0.7, cw, FontWeights.Normal, onCover, font);
            art.Margin = new Thickness(0, 4, 0, 0);
            meta.Children.Add(art);
            if (cfg.ShowAlbum && !string.IsNullOrWhiteSpace(album))
            {
                var al = Bd2Fit(album, 26, 18, cw, FontWeights.Normal, onCover, font);
                al.Opacity = 0.8;
                al.Margin = new Thickness(0, 4, 0, 0);
                meta.Children.Add(al);
            }
            IntroduceLabel(meta);
            top.Children.Add(meta);
            col.Children.Add(new Viewbox { StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = top });

            var prog = Bd2Progress(p, font, 10);
            Grid.SetRow(prog, 1);
            col.Children.Add(prog);

            const double side = 88;
            var trans = new Grid { Margin = new Thickness(0, 10, 0, 0), Height = side };
            for (int i = 0; i < 7; i++)
                trans.ColumnDefinitions.Add(new ColumnDefinition { Width = i % 2 == 1 ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
            var prev = Bd2IconButton(Bd2SkipGlyph(false, side, ink), side, true, () => _ = MusicButtonAsync(MusicCommand.Previous));
            var play = Bd2PlayButton(side, true, p, () => _ = MusicButtonAsync(MusicCommand.Play));
            var next = Bd2IconButton(Bd2SkipGlyph(true, side, ink), side, true, () => _ = MusicButtonAsync(MusicCommand.Next));
            Grid.SetColumn(prev, 1);
            Grid.SetColumn(play, 3);
            Grid.SetColumn(next, 5);
            trans.Children.Add(prev);
            trans.Children.Add(play);
            trans.Children.Add(next);

            var transHost = new Grid { Height = side + 10 };
            transHost.Children.Add(trans);
            if (cfg.ShowTranslationToggle && hasTr)
            {
                var tint = _showTranslation ? Readable(_album?.ProgressStart ?? _accent) : ink;
                var q = Bd2IconButton(Bd2QuoteIcon(32, tint, _showTranslation), 72, true, BdToggleTranslation);
                q.HorizontalAlignment = HorizontalAlignment.Left;
                q.VerticalAlignment = VerticalAlignment.Center;
                q.Margin = new Thickness(-16, 0, 0, 0);
                transHost.Children.Add(q);
            }
            Grid.SetRow(transHost, 2);
            col.Children.Add(transHost);
            host.Children.Add(col);
            return host;
        }

        // Reserve the transport and scrubber before measuring text. A single short
        // row in the portrait/square presets can fit both groups side by side.
        compact |= H < 330;
        bool split = H < 262 && W >= 520;
        double room = Math.Max(1, W - 32);
        double controlsWidth = split ? Math.Min(385, room * .44) : room;
        double metaWidth = split ? room - controlsWidth - 20 : room;
        var host2 = new Grid { Width = W, Height = H };
        // A single row of the 17×2 soundbar grid is only 232 design units tall.
        // Allow the play button's shadow to finish before the lyrics below it.
        bool stacked = compact && !split;
        var body = new Grid { Margin = new Thickness(16, compact ? 3 : 16, 16, stacked ? 11 : compact ? 3 : 16) };
        if (split)
        {
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(controlsWidth) });
        }
        else
        {
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        double gap = compact ? 5 : 12;
        var topStack = new StackPanel { Width = metaWidth };
        bool first = true;
        void AddTop(UIElement el)
        {
            if (el is FrameworkElement fe)
            {
                if (!first) fe.Margin = new Thickness(0, gap, 0, 0);
                else fe.Margin = new Thickness(0);
            }
            topStack.Children.Add(el);
            first = false;
        }

        if (cfg.ShowClock)
        {
            if (compact && (H < 185 || stacked && H < 262))
            {
                var clockRow = new StackPanel { Orientation = Orientation.Horizontal };
                var t = Bd2Txt("", H < 185 ? 24 : 32, FontWeights.Bold, ink, font);
                var d = Bd2Txt("", 24, FontWeights.Normal, onCover, font);
                d.Margin = new Thickness(10, 0, 0, 0);
                d.VerticalAlignment = VerticalAlignment.Center;
                clockRow.Children.Add(t);
                clockRow.Children.Add(d);
                var culture = CultureInfo.GetCultureInfo("zh-CN");
                void UpdateClock()
                {
                    var n = DateTime.Now;
                    t.Text = n.ToString("HH:mm", culture);
                    d.Text = PanelDate(n);
                }
                UpdateClock();
                _boardTickers.Add(UpdateClock);
                AddTop(new Viewbox { Child = clockRow, StretchDirection = StretchDirection.DownOnly,
                    HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = metaWidth });
            }
            else AddTop(Bd2ClockLabel(p, font));
        }

        if (active)
        {
            double titleSize = compact ? (H < 185 && cfg.ShowClock ? 34 : 40) : Math.Min(72, W * 0.15);
            AddTop(Bd2Fit(title, titleSize, titleSize * 0.6, metaWidth, FontWeights.Bold, ink, font));
            if (compact && cfg.ShowAlbum && !string.IsNullOrWhiteSpace(album))
                artist = string.IsNullOrEmpty(artist) ? album : artist + "  ·  " + album;
            AddTop(Bd2Fit(artist, compact ? 24 : 36, compact ? 18 : 26, metaWidth, FontWeights.Normal, onCover, font));
            if (!compact && cfg.ShowAlbum && !string.IsNullOrWhiteSpace(album))
                AddTop(Bd2Fit(album, 26, 18, metaWidth, FontWeights.Normal, onCover, font));
            foreach (var label in topStack.Children.OfType<TextBlock>()) IntroduceLabel(label);
        }
        else AddTop(Bd2Txt(Sk.Tr("未在播放", "Nothing playing"), 28, FontWeights.Normal, text2, font));

        body.Children.Add(new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = topStack,
            Margin = new Thickness(0, 0, 0, stacked && active ? 4 : 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = compact ? VerticalAlignment.Center : VerticalAlignment.Top });

        var controls = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (split) Grid.SetColumn(controls, 1);
        else Grid.SetRow(controls, 1);
        body.Children.Add(controls);
        bool showToggle = cfg.ShowTranslationToggle && hasTr;
        double side2 = Math.Min(controlsWidth / (showToggle ? 5 : 4), compact ? Math.Min(60, H * .39) : 88);
        if (active && (H >= 185 || (split && H >= 105)))
        {
            var prog = Bd2Progress(p, font, compact ? 5 : 8, compact);
            controls.Children.Add(prog);
        }
        var trans2 = new Grid { Margin = new Thickness(0, gap, 0, 0) };
        for (int i = 0; i < 7; i++)
            trans2.ColumnDefinitions.Add(new ColumnDefinition { Width = i % 2 == 1 ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        if (showToggle)
            trans2.ColumnDefinitions[0].Width = trans2.ColumnDefinitions[6].Width = new GridLength(side2);
        var prev2 = Bd2IconButton(Bd2SkipGlyph(false, side2, ink), side2, true, () => _ = MusicButtonAsync(MusicCommand.Previous));
        var play2 = Bd2PlayButton(side2, true, p, () => _ = MusicButtonAsync(MusicCommand.Play));
        var next2 = Bd2IconButton(Bd2SkipGlyph(true, side2, ink), side2, true, () => _ = MusicButtonAsync(MusicCommand.Next));
        Grid.SetColumn(prev2, 1);
        Grid.SetColumn(play2, 3);
        Grid.SetColumn(next2, 5);
        trans2.Children.Add(prev2);
        trans2.Children.Add(play2);
        trans2.Children.Add(next2);
        if (showToggle)
        {
            var tint = _showTranslation ? Readable(_album?.ProgressStart ?? _accent) : ink;
            var q = Bd2IconButton(Bd2QuoteIcon(side2 * 0.38, tint, _showTranslation), side2, active, BdToggleTranslation);
            Grid.SetColumn(q, 0);
            trans2.Children.Add(q);
        }
        controls.Children.Add(trans2);
        host2.Children.Add(body);
        return host2;
    }

    // ------------------------------------------------------------ lyrics widget

    private UIElement Bd2Lyrics(BoardWidget w, double W, double H, Palette p, BdCtx c, bool compact)
    {
        var cfg = w.Config;
        var font = FontFamily;
        bool track = BdTrackPhase();
        bool beat = track && (cfg.DisplayMode == WidgetLyricsMode.spectrum ||
            (cfg.DisplayMode == WidgetLyricsMode.followGlobal && ShowWaveform));
        var text2 = p.Text2;
        UIElement content;

        if (!track)
        {
            content = Bd2CenteredLeft(Bd2Fit(Sk.Tr("播放音乐后显示歌词", "Lyrics appear when music plays"), 24, 24 * 0.7, W - 32, FontWeights.Normal, text2, font), W, H);
        }
        else if (beat)
        {
            int bars = Math.Min(44, Math.Max(9, (int)(W / 18)));
            double h = Math.Min(220, H * 0.65);
            content = Bd2Beat(p, font, bars, h, W, H);
        }
        else if (_lyrics is null || _lyrics.Count == 0)
        {
            content = Bd2CenteredLeft(Bd2Fit(_findingLyrics ? "" : Sk.Tr("没有歌词", "No lyrics"), 24, 24 * 0.7, W - 32, FontWeights.Normal, text2, font), W, H);
        }
        else
        {
            var lines = _lyrics;
            content = MovingLyrics(W, H, lines, () => !compact && W >= 560 && H >= 478
                ? Bd2LyricColumn(cfg, p, font, W, H, lines)
                : Bd2LyricLines(cfg, p, font, W, H, compact, lines));
        }
        if (content is FrameworkElement fe && track && !_playing) fe.Opacity = 0.65;
        return content;
    }

    private static UIElement Bd2CenteredLeft(FrameworkElement child, double W, double H)
    {
        var g = new Grid { Width = W, Height = H };
        child.HorizontalAlignment = HorizontalAlignment.Left;
        child.VerticalAlignment = VerticalAlignment.Center;
        child.Margin = new Thickness(16, 0, 16, 0);
        g.Children.Add(child);
        return g;
    }

    private UIElement Bd2LyricColumn(WidgetConfig cfg, Palette p, FontFamily font, double W, double H, IReadOnlyList<LrcLine> lines)
    {
        bool showTr = cfg.ShowTranslation ?? _showTranslation;
        int idx = _lyricIdx < 0 ? 0 : Math.Min(lines.Count - 1, _lyricIdx);
        double width = Math.Min(960, W - 32);
        bool hasTranslation = showTr && idx >= 0 && idx < lines.Count && !string.IsNullOrWhiteSpace(lines[idx].Tr);
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Width = width };
        for (int d = -2; d <= 2; d++)
        {
            int i = idx + d;
            var line = i >= 0 && i < lines.Count ? lines[i] : null;
            if (d == 0)
            {
                var curStack = new StackPanel { Height = hasTranslation ? 170 : 126 };
                var cur = Bd2Fit(line?.Text ?? "", 70, 70 * 0.55, width, FontWeights.Bold, p.Text, font);
                cur.Tag = i;
                cur.Effect = new DropShadowEffect { Color = _album?.ProgressStart ?? _accent, Opacity = 0.35, BlurRadius = 16, ShadowDepth = 0 };
                curStack.Children.Add(cur);
                if (hasTranslation)
                {
                    var tr = Bd2Fit(line!.Tr, 32, 32 * 0.8, width, FontWeights.Normal, BdOnCover(p), font);
                    tr.Margin = new Thickness(0, 14, 0, 0);
                    curStack.Children.Add(tr);
                }
                sp.Children.Add(curStack);
            }
            else if (!hasTranslation || Math.Abs(d) == 1)
            {
                var ot = Bd2Fit(line?.Text ?? "", 44, 44 * 0.7, width, FontWeights.Normal, p.Text, font);
                ot.Tag = i;
                ot.Opacity = Math.Abs(d) == 1 ? 0.45 : 0.22;
                sp.Children.Add(new Grid { Height = 88, Width = width, Children = { ot } });
            }
        }
        var host = new Grid { Width = W, Height = H };
        var wrap = new Grid { Margin = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
        sp.VerticalAlignment = VerticalAlignment.Center;
        wrap.Children.Add(sp);
        host.Children.Add(wrap);
        return host;
    }

    private UIElement Bd2LyricLines(WidgetConfig cfg, Palette p, FontFamily font, double W, double H, bool compact, IReadOnlyList<LrcLine> lines)
    {
        bool showTr = cfg.ShowTranslation ?? _showTranslation;
        int idx = _lyricIdx < 0 ? 0 : Math.Min(lines.Count - 1, _lyricIdx);
        int[] offsets = compact ? new[] { 0, 1 } : new[] { -2, -1, 0, 1, 2 };
        double lead = Math.Min(70, H * (compact ? 0.26 : 0.16));
        double other = Math.Min(44, Math.Max(24, H * 0.105));
        double spacing = Math.Min(14, H * 0.03);
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        bool first = true;
        foreach (int d in offsets)
        {
            int i = idx + d;
            var line = i >= 0 && i < lines.Count ? lines[i] : null;
            double size = d == 0 ? lead : other;
            var tb = Bd2Fit(line?.Text ?? " ", size, size * 0.58, W - 32, d == 0 ? FontWeights.Bold : FontWeights.Normal, p.Text, font);
            tb.Tag = i;
            tb.Opacity = d == 0 ? 1 : Math.Abs(d) == 1 ? 0.60 : 0.38;
            if (!first) tb.Margin = new Thickness(0, spacing, 0, 0);
            sp.Children.Add(tb);
            first = false;
            if (d == 0 && showTr && line is not null && !string.IsNullOrWhiteSpace(line.Tr))
            {
                var tr = Bd2Fit(line.Tr, 24, 18, W - 32, FontWeights.Normal, BdOnCover(p), font);
                tr.Margin = new Thickness(0, spacing, 0, 0);
                sp.Children.Add(tr);
            }
        }
        var host = new Grid { Width = W, Height = H };
        var wrap = new Grid { Margin = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
        sp.VerticalAlignment = VerticalAlignment.Center;
        wrap.Children.Add(sp);
        host.Children.Add(wrap);
        return host;
    }

    private UIElement Bd2Beat(Palette p, FontFamily font, int n, double h, double W, double H)
    {
        double wc = Math.Max(1, W - 32);
        const double gap = 9;
        double barW = Math.Max(1, (wc - gap * (n - 1)) / n);
        var p2 = Palette.For(_theme).ForMusic;
        var c1 = AccentOf(_album?.ProgressStart ?? Color.FromRgb(0xF5, 0xF5, 0xF7), p2);
        var c2 = _album?.Accent2 is Color a2 ? AccentOf(a2, p2) : MixColor(c1, p2.IsLight ? Color.FromRgb(0, 0, 0) : Color.FromRgb(255, 255, 255), 0.3);
        var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(wc, 0) };
        brush.GradientStops.Add(new GradientStop(c1, 0));
        brush.GradientStops.Add(new GradientStop(c2, 1));
        var canvas = new Canvas { Width = wc, Height = h, ClipToBounds = true };
        var bars = new List<Rectangle>(n);
        for (int i = 0; i < n; i++)
        {
            var r = new Rectangle { Width = barW, Height = 8, RadiusX = barW / 2, RadiusY = barW / 2, Fill = brush };
            Canvas.SetLeft(r, i * (barW + gap));
            canvas.Children.Add(r);
            bars.Add(r);
        }
        bool light = p.IsLight;
        void Update()
        {
            double t = DateTime.UtcNow.TimeOfDay.TotalSeconds;
            t = Math.Floor(t / 0.25) * 0.25;
            bool play = _playing;
            for (int i = 0; i < n; i++)
            {
                double v;
                if (!play) v = 0.06;
                else if (_beatLevels is { Length: >= 44 } lv && i < lv.Length) v = 0.06 + 0.94 * lv[i];
                else v = 0.25 + 0.75 * Math.Abs(Math.Sin(t * (1.3 + 0.17 * (i % 5)) + i * 0.9) * Math.Cos(t * 0.7 + i * 0.35));
                v = Math.Clamp(v, 0, 1);
                double bh = 8 + (h - 8) * v;
                var r = bars[i];
                r.Height = bh;
                Canvas.SetTop(r, (h - bh) / 2);
                r.Opacity = light ? 0.6 + 0.4 * v : 0.4 + 0.55 * v;
            }
        }
        Update();
        _boardTickers.Add(Update);
        _beatTickers.Add(Update);
        var host = new Grid { Width = W, Height = H };
        var wrap = new Grid { Margin = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
        wrap.Children.Add(canvas);
        host.Children.Add(wrap);
        return host;
    }

    // ------------------------------------------------------------ cover widget

    private UIElement Bd2Cover(BoardWidget w, double W, double H, Palette p, BdCtx c, Rect rect)
    {
        var cfg = w.Config;
        bool flush = (cfg.Cover ?? c.Cover) == CoverStyle.fullBleed && rect.Left <= 0.01 && Math.Abs(rect.Height - c.Canvas.Height) < 0.5;
        double side = Math.Min(W, H);
        double radius = Math.Min(32, (flush ? Math.Min(W, H) : side) / 2);
        double boxW = flush ? W : side, boxH = flush ? H : side;
        var src = _studioFixture ? StudioCover() : CoverArt.Source;
        var box = new Grid { Width = boxW, Height = boxH };
        var img = new Border
        {
            Width = boxW, Height = boxH,
            Background = src is not null
                ? new ImageBrush(src) { Stretch = Stretch.UniformToFill }
                : new LinearGradientBrush(p.PanelTop, p.PanelBottom, 90),
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        box.Children.Add(img);
        if (src != null && !_studioFixture) FadeGridArtwork(box, img, backdrop:false);
        if (src is null)
        {
            box.Children.Add(new TextBlock
            {
                Text = "♪", FontSize = side * 0.26, FontWeight = FontWeights.SemiBold,
                Foreground = Bd2Ink(p, 0.18),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });
        }
        if (BdTrackPhase() && (!_playing || MotionVisible && Environment.TickCount64-_toggleAt<280))
        {
            var shade = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * 0.42), 0, 0, 0)),
                Opacity = _playing ? 0 : 1, IsHitTestVisible=false };
            box.Children.Add(shade);
            FadeToggle(shade,1-shade.Opacity,shade.Opacity);
        }
        if (!flush)
            box.Children.Add(new Border { BorderBrush = Bd2Ink(p, 0.10), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius) });

        if (flush)
        {
            var stream = new StreamGeometry();
            using (var ctx = stream.Open())
            {
                ctx.BeginFigure(new Point(0, 0), true, true);
                ctx.LineTo(new Point(boxW - radius, 0), true, false);
                ctx.ArcTo(new Point(boxW, radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new Point(boxW, boxH - radius), true, false);
                ctx.ArcTo(new Point(boxW - radius, boxH), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new Point(0, boxH), true, false);
                ctx.LineTo(new Point(0, 0), true, false);
            }
            stream.Freeze();
            box.Clip = stream;
        }
        else
            box.Clip = new RectangleGeometry(new Rect(0, 0, side, side), radius, radius);

        var shadowHost = new Grid { Width = boxW, Height = boxH, Children = { box } };
        shadowHost.Effect = new DropShadowEffect { Color = Colors.Black, Opacity = 0.45, BlurRadius = 24, ShadowDepth = 18, Direction = 270 };
        var glowHost = new Grid
        {
            Width = boxW, Height = boxH,
            HorizontalAlignment = flush ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Children = { shadowHost },
        };
        glowHost.Effect = new DropShadowEffect { Color = _album?.Glow ?? _accent, Opacity = 0.28, BlurRadius = 60, ShadowDepth = 10, Direction = 270 };
        var host = new Grid { Width = W, Height = H };
        host.Children.Add(glowHost);
        return host;
    }

    // ------------------------------------------------------------ idle music clock

    private UIElement Bd2IdleMusicClock(BoardCanvas canvas, Palette p)
    {
        double s = Math.Min(1.0, canvas.Width / 1150.0);
        var font = FontFamily;
        var ink = p.Text;
        var text2 = p.Text2;
        var culture = CultureInfo.GetCultureInfo("zh-CN");
        var now = DateTime.Now;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var time = Bd2Txt(now.ToString("HH:mm", culture), 220 * s, FontWeights.Bold, ink, font);
        time.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(time);
        row.Children.Add(new Rectangle
        {
            Width = 2, Height = 150 * s, Fill = new SolidColorBrush(p.Ink), Opacity = 0.14,
            Margin = new Thickness(40 * s, 0, 40 * s, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var date = Bd2Txt(PanelDate(now, showWeekday:false), 46 * s, FontWeights.Bold, ink, font);
        col.Children.Add(date);
        var wd = Bd2Txt(PanelDate(now, showDate:false), 36 * s, FontWeights.Normal, text2, font);
        wd.Margin = new Thickness(0, 4, 0, 0);
        col.Children.Add(wd);
        row.Children.Add(col);
        _boardTickers.Add(() =>
        {
            var n = DateTime.Now;
            time.Text = n.ToString("HH:mm", culture);
            date.Text = PanelDate(n, showWeekday:false);
            wd.Text = PanelDate(n, showDate:false);
        });
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
        stack.Children.Add(row);
        if (!string.IsNullOrWhiteSpace(_smtc.OtherAppName))
        {
            var hint = Sk.Tr(_smtc.OtherAppName + " 正在播放 · 副屏只显示允许的播放来源", _smtc.OtherAppName + " is playing · only allowed sources show here");
            var h = Bd2Txt(hint, 24, FontWeights.Normal, text2, font);
            h.TextAlignment = TextAlignment.Center;
            h.TextWrapping = TextWrapping.Wrap;
            h.TextTrimming = TextTrimming.None;
            h.Margin = new Thickness(0, 18, 0, 0);
            h.MaxWidth = canvas.Width - 48;
            stack.Children.Add(h);
        }
        var host = new Grid { Width = canvas.Width, Height = canvas.Height, IsHitTestVisible = false };
        host.Children.Add(stack);
        return host;
    }
}
