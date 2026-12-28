using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

/// <summary>Version-2 board ("Studio") rendering on the magnetic grid.
/// Classic ultrawide pages (untouched official layouts) still render through the original pages.</summary>
public partial class MainWindow
{
    private BoardSettings? _boardSettings;
    private BoardCanvas _boardCanvas = BoardCanvas.FromScreen(2304, 528);
    private Canvas? _boardLayer;
    private bool _boardVisible;
    private readonly List<Action> _boardTickers = new();
    // 真实频谱 30fps 专用刷新：不跟 BoardTick 的 120ms 节流走（否则律动条卡成 8fps）。
    private readonly List<Action> _beatTickers = new();
    private string _boardSig = "";
    private DateTime _boardLastRebuild = DateTime.MinValue;
    private DateTime _boardLastCheck = DateTime.MinValue;
    private BoardPage? _boardPage;
    private BoardLayout? _boardLayout;
    private bool _original;
    private List<UsageGroup> _allGroups = new();
    private List<UsageGroup> _usageGroups = new();
    private Color _boardAccent = Color.FromRgb(0x2F, 0x7B, 0xFF);

    private void InitBoard()
    {
        try { _boardSettings = _draftPanel?.Current ?? BoardDocument.Restore(); } catch { _boardSettings = null; }
        // dev/test fixture: --board-demo (grid templates) / --board-demo=mixed (all-in-one mixed page)
        var demoArg = Environment.GetCommandLineArgs().FirstOrDefault(a => a == "--board-demo" || a.StartsWith("--board-demo="));
        if (demoArg is not null && _boardSettings is null)
        {
            if (demoArg.EndsWith("=mixed", StringComparison.Ordinal))
                _boardSettings = new BoardSettings { Preset = "allInOne" };
            else
            {
                var lay = BoardLayout.Official(BoardPreset.auto, BoardProfile.ultrawide);
                foreach (var pg in lay.Pages) pg.TrackMode = BoardTrackMode.grid;
                var bs = new BoardSettings { Preset = "auto" };
                bs.Custom["ultrawide"] = lay;
                _boardSettings = bs;
            }
        }
        _boardSettings ??= new BoardSettings();
        UpdateCanvasForWindow();
    }

    /// <summary>原版 RootView：画布 = BoardCanvas.FromScreen(屏幕逻辑尺寸)；比例变了要重排积木/重排经典页布局。</summary>
    private void UpdateCanvasForWindow()
    {
        double w = Width, h = Height;
        if (_simulation is { } sample) (w,h)=(sample.Width,sample.Height);
        if (_shotPath is null && _panelTarget is {} target)
            (w,h)=(target.Width,target.Height);
        if (!(w > 0 && h > 0)) return;
        _boardCanvas = BoardCanvas.FromScreen(w, h);
        Root.Width = _boardCanvas.Width;
        Root.Height = _boardCanvas.Height;
        StageView.Stretch = Stretch.Uniform;
        HoverZone.Width = Math.Min(_boardCanvas.Width, 760);
        HoverZone.Height = Math.Min(_boardCanvas.Height, 140);
        if (_boardLayer is not null)
        {
            _boardLayer.Width = _boardCanvas.Width;
            _boardLayer.Height = _boardCanvas.Height;
        }
        ApplyLayout();
    }

    // Studio renders synchronously on the UI thread, using the draft's own page
    // and screen. Preview callbacks must never become live display tickers.
    public UIElement RenderStudioWidget(BoardWidget w, Rect frame, BoardPage page, MagneticGridEngine engine, BoardCanvas canvas, bool sample=false)
    {
        var p = Palette.For(_theme);
        var saved = (_lastUsage,_allGroups,_lyrics,_lyricIdx,_playing,_studioFixture);
        bool music = w.Kind.IsMusic() && (sample || !BdTrackPhase());
        if (w.Kind.IsMusic()) p = p.ForMusic;
        var original = _original;
        var livePage = _boardPage;
        var groups = _usageGroups;
        var cards = _usageCards;
        int ticks = _boardTickers.Count, beats = _beatTickers.Count;
        bool studio = _paintingStudio;
        UIElement el;
        try
        {
            _paintingStudio = true;
            _studioFixture=sample || music;
            if (sample) (_lastUsage,_allGroups)=StudioNumbers();
            if (music)
            {
                _playing=true; _lyricIdx=2;
                _lyrics=StudioLyrics();
            }
            _original = page.Source == "original";
            _boardPage = page;
            _usageGroups = CurrentGroups();
            _usageCards = _usageGroups.SelectMany(g => g.Cards).ToList();
            el = Bd2BuildWidget(w, frame, p, new BdCtx { Page = page, Engine = engine, Canvas = canvas, P = p, Cover = BdGlobalCover() });
        }
        finally
        {
            _paintingStudio = studio;
            (_lastUsage,_allGroups,_lyrics,_lyricIdx,_playing,_studioFixture)=saved;
            _original = original;
            _boardPage = livePage;
            _usageGroups = groups;
            _usageCards = cards;
            _boardTickers.RemoveRange(ticks, _boardTickers.Count - ticks);
            _beatTickers.RemoveRange(beats, _beatTickers.Count - beats);
        }
        // The settings window has its own theme resources, so DynamicResource lookups inside
        // preview widgets must be pinned to the main window's palette (Card style etc.).
        return BindStudioResources(el);
    }

    private UIElement BindStudioResources(UIElement el)
    {
        if (el is FrameworkElement fe)
        {
            foreach (var key in new[] { "PanelFinishBrush", "AlbumFinishBrush", "CardBg", "CardBorder", "CardShadow", "Ink", "Ink2", "Ink3", "Warn", "Like", "InkTrack", "InkTrackStrong", "InkLine", "InkPill", "InkHover" })
                if (Resources.Contains(key)) fe.Resources[key] = Resources[key];
        }
        return el;
    }

    public void ReloadBoardFromSettings()
    {
        var id = _boardPage?.Id;
        var role = CurrentPageRole();
        InitBoard();
        var pages = _boardSettings==null ? null : PanelLayout(_boardSettings).Pages;
        int target = pages?.FindIndex(p => p.Id == id) ?? -1;
        SwitchPage(target >= 0 ? target : PageIndexOfRole(role, 0));
    }

    private Canvas EnsureBoardLayer()
    {
        if (_boardLayer is null)
        {
            _boardLayer = new Canvas
            {
                Width = _boardCanvas.Width, Height = _boardCanvas.Height, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true,
            };
            int idx = Root.Children.IndexOf(HoverZone);
            if (idx < 0) Root.Children.Add(_boardLayer); else Root.Children.Insert(idx, _boardLayer);
        }
        return _boardLayer;
    }

    private int BoardPageCount()
    {
        if (_boardSettings is null) return 3;
        var layout = PanelLayout(_boardSettings);
        return Math.Max(1, layout.Pages.Count);
    }

    private int PageIndexOfRole(BoardPageRole role, int fallback)
    {
        if (_boardSettings is null) return fallback;
        var layout = PanelLayout(_boardSettings);
        int i = layout.Pages.FindIndex(p => p.Source == (_original ? "original" : "dsh") && p.Role == role);
        if (i < 0) i = layout.Pages.FindIndex(p => BoardRoleMatches(p, role));
        return i >= 0 ? i : Math.Min(fallback, Math.Max(0, layout.Pages.Count - 1));
    }

    private BoardPageRole CurrentPageRole()
    {
        if (_boardLayout is not null && _page >= 0 && _page < _boardLayout.Pages.Count)
        {
            var pg = _boardLayout.Pages[_page];
            if (pg.Role != BoardPageRole.mixed) return pg.Role;
            if (pg.HasMusic) return BoardPageRole.music;
            if (pg.Widgets.Any(w => w.Kind == WidgetKind.quotaProvider)) return BoardPageRole.quota;
            if (pg.Widgets.Any(w => w.Kind is WidgetKind.costOverview or WidgetKind.costDetail)) return BoardPageRole.cost;
            return BoardPageRole.mixed;
        }
        return _page == 0 ? BoardPageRole.music : _page == 1 ? BoardPageRole.quota : BoardPageRole.cost;
    }

    // RootView uses a 250 ms opacity transition. Keep the outgoing grid alive
    // just for that transition. Classic views reuse their controls and need an in-memory frame.
    private UIElement? _outgoing;
    private void FadePreviousPage(BoardPage next)
    {
        if (_boardPage==null || next.Id==_boardPage.Id) return;
        if (_outgoing!=null)
        {
            _outgoing.BeginAnimation(OpacityProperty,null);
            Root.Children.Remove(_outgoing);
            _outgoing=null;
        }
        if (_simulator || !MotionVisible || !SystemParameters.ClientAreaAnimation) return;
        UIElement previous;
        if (_boardVisible && _boardLayer is { IsVisible:true } layer)
        {
            previous=layer;
            _boardLayer=null;
        }
        else
        {
            var old=PageMusic.IsVisible ? PageMusic : PageSpend.IsVisible ? PageSpend : PageUsage;
            if (!old.IsVisible || old.ActualWidth<1 || old.ActualHeight<1) return;
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)old.ActualWidth,(int)old.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(old);
            bitmap.Freeze();
            previous=new Image {Source=bitmap,Stretch=Stretch.Fill};
            Root.Children.Insert(Root.Children.IndexOf(HoverZone),previous);
        }
        _outgoing=previous;
        previous.IsHitTestVisible=false;
        Panel.SetZIndex(previous,1);
        Panel.SetZIndex(HoverZone,2);
        var fade=PageEase(0,TimeSpan.FromMilliseconds(250));
        fade.Completed+=(_,_)=>{
            Root.Children.Remove(previous);
            if (ReferenceEquals(_outgoing,previous)) _outgoing=null;
        };
        previous.BeginAnimation(OpacityProperty,fade);
    }

    private void SwitchPage(int page)
    {
        CancelDrag();
        _dwell = 0;
        _manualUntil = DateTime.Now.AddSeconds(5);
        var board = _boardSettings;
        if (board is null)
        {
            _watchPetUntil=0;
            _boardVisible = false;
            if (_boardLayer is not null) _boardLayer.Visibility = Visibility.Collapsed;
            _boardLayout = null; _boardPage = null;
            _page = ((page % 3) + 3) % 3;
            PageMusic.Visibility = _page == 0 ? Visibility.Visible : Visibility.Collapsed;
            PageUsage.Visibility = _page == 1 ? Visibility.Visible : Visibility.Collapsed;
            PageSpend.Visibility = _page == 2 ? Visibility.Visible : Visibility.Collapsed;
            UpdateHoverNav();
            PublishRemote();
            return;
        }
        var layout = PanelLayout(board);
        if (layout.Pages.Count == 0) layout = WindowsPages.DefaultLayout(board.PresetValue, _boardCanvas.Profile);
        _boardLayout = layout;
        _page = ((page % layout.Pages.Count) + layout.Pages.Count) % layout.Pages.Count;
        var pg = layout.Pages[_page];
        // DPI, theme and startup layout passes can rebuild the same clock page.
        // Only a real departure ends the live preview early.
        if(pg.Id!=AmbientPlan.Clock)_watchPetUntil=0;
        if (_boardPage?.Id != pg.Id)
        {
            _chartValues.Clear();
            _chartEnteredAt = Environment.TickCount64;
            _lyricCue?.Stop();
            _gridLyrics.Clear();
            ResetArtworkTransition();
            _titleAt=_toggleAt=-1000;
        }
        if (_demoSimulator && pg.Role == BoardPageRole.music) pg.TrackMode = BoardTrackMode.grid;
        FadePreviousPage(pg);
        bool previousMeter = MeterScope;
        bool previousCoo = CooScope;
        _boardPage = pg;
        SetAmbientPage(pg);
        bool original = pg.Source == "original" || (pg.Source == "shared" && pg.Role == BoardPageRole.music
            && (AppSettings.PageMode == "original" || AppSettings.PageMode == "both" && _original));
        if (_original != original || _allGroups.Count == 0 || previousMeter != MeterScope || previousCoo != CooScope ||
            !original && !MeterScope && _usageGroups.LastOrDefault()?.Key != AppSettings.DshThird)
        {
            _original = original;
            _boardVisible = false;
            ApplyUsage(_lastUsage);
        }
        bool classic = pg.RendersClassic(_boardCanvas) && pg.Role is BoardPageRole.music or BoardPageRole.quota or BoardPageRole.cost;
        if (classic && !DraftHandles && !ShowIdlePlayer(pg))
        {
            _boardVisible = false;
            if (_boardLayer is not null) _boardLayer.Visibility = Visibility.Collapsed;
            PageMusic.Visibility = pg.Role == BoardPageRole.music ? Visibility.Visible : Visibility.Collapsed;
            PageUsage.Visibility = pg.Role == BoardPageRole.quota ? Visibility.Visible : Visibility.Collapsed;
            PageSpend.Visibility = pg.Role == BoardPageRole.cost ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            _boardVisible = true;
            PageMusic.Visibility = Visibility.Collapsed;
            PageUsage.Visibility = Visibility.Collapsed;
            PageSpend.Visibility = Visibility.Collapsed;
            RenderBoardCurrent();
        }
        if (DraftHandles)DrawDraftOverlay();
        UpdateHoverNav();
        PublishRemote();
    }

    private void GotoRole(BoardPageRole role, int fallback) => SwitchPage(PageIndexOfRole(role, fallback));

    // A manual visit while stopped should still look like the music page.
    // Use the existing empty player widgets instead of a second large clock.
    private bool ShowIdlePlayer(BoardPage page) =>
        page.Role == BoardPageRole.music && page.OnlyMusic && !BdTrackPhase() &&
        AppSettings.Ambient.Enabled && AppSettings.Ambient.Order.Contains(AmbientPlan.Music);

    private void RenderBoardCurrent()
    {
        if (_dragRow!=null) { _boardSig = ""; return; }
        if (_boardSettings is null || _boardLayout is null || _boardPage is null) return;
        var pg = _boardPage;
        var layout = _boardLayout;
        var canvas = _boardCanvas;
        var p = Palette.For(_theme);
        var layer = EnsureBoardLayer();
        _boardTickers.Clear();
        _gridLyrics.Clear();
        _beatTickers.Clear();
        layer.Children.Clear();
        _boardSig = BdSignature(pg);
        if (!DraftHandles) pg = WindowsPages.VisiblePets(pg,canvas.Profile,layout.Grid,_lastUsage);
        _boardLastRebuild = DateTime.Now;
        _boardAccent = _accent;
        if (AmbientPlan.IsSpecial(pg))
        {
            AddAmbientContent(layer,pg,canvas);
            layer.Visibility=Visibility.Visible;
            return;
        }

        // 原版 GridBoardView：整页只有音乐积木且当前没有在放歌 → 只画 IdleMusicClock（背景仍是两团氛围光）
        if (!DraftHandles && pg.OnlyMusic && !BdTrackPhase() && !ShowIdlePlayer(pg))
        {
            if(!BehindPage(pg))layer.Children.Add(BdBoardBackground(pg, p, canvas));
            layer.Children.Add(Bd2IdleMusicClock(canvas, p));
            layer.Visibility = Visibility.Visible;
            return;
        }

        if(!BehindPage(pg)) layer.Children.Add(BdBoardBackground(pg, p, canvas));
        else if (pg.Widgets.Any(w=>w.Kind==WidgetKind.dshAccount))
        {
            var surfaces = new Grid { Width=canvas.Width, Height=canvas.Height, IsHitTestVisible=false };
            AddDshSurface(surfaces,pg,canvas);
            layer.Children.Add(surfaces);
        }

        var engine = new MagneticGridEngine(layout.Grid, canvas.Width, canvas.Height);
        var wctx = new BdCtx { Page = pg, Engine = engine, Canvas = canvas, P = p, Cover = BdGlobalCover() };
        foreach (var w in pg.Widgets)
        {
            Rect frame;
            try { frame = engine.WidgetFrame(w, BdGlobalCover()); }
            catch { continue; }
            if (frame.Width <= 8 || frame.Height <= 8) continue;
            UIElement el;
            try { el = Bd2BuildWidget(w, frame, p, wctx); }
            catch (Exception ex)
            {
                el = BdPlaceholder(w, frame.Width, frame.Height, p, ex.Message);
            }
            Canvas.SetLeft(el, frame.X);
            Canvas.SetTop(el, frame.Y);
            layer.Children.Add(el);
        }
        layer.Visibility = Visibility.Visible;
    }


    private string BdSignature(BoardPage pg)
    {
        var sb = new StringBuilder(128);
        sb.Append(_page).Append('|').Append(pg.Id).Append('|').Append(_theme)
          .Append('|').Append(DateTime.Now.ToString("yyyyMMddHHmm"));
        if (pg.HasMusic)
            sb.Append('|').Append(_smtc.Title).Append('|').Append(_smtc.Artist).Append('|').Append(_smtc.Album)
              .Append('|').Append(_coverVersion).Append('|').Append(_playing).Append('|').Append(_duration.Ticks).Append('|').Append(_findingLyrics)
              .Append('|').Append(_showTranslation).Append('|').Append(_lyrics?.Count ?? -1)
              .Append('|').Append(_lyrics is { Count: > 0 } ? _lyrics[0].Text : "")
              .Append('|').Append(AppSettings.MusicRight).Append('|').Append(AppSettings.Lyrics);
        if (pg.OnlyMusic) return sb.ToString();
        sb.Append('|').Append(_lastUsage.At.Ticks).Append('|').Append(_spendMonth)
          .Append('|').Append(AppSettings.DshThird).Append('|').Append(AppSettings.DshDailyBudget).Append('|').Append(AppSettings.DshMonthlyBudget)
          .Append('|').Append(AppSettings.CostStyle).Append('|').Append(AppSettings.QuotaShowUsed);
        foreach (var c in _usageCards)
            sb.Append(c.Id).Append(':').Append(c.Kind).Append(':').Append((int)(c.Used * 10)).Append(':').Append((int)c.Amount).Append(';');
        return sb.ToString();
    }

    /// <summary>AudioSpectrum 的 30Hz 新数据到了：直接刷新积木页里的频谱条。</summary>
    private void KickBoardBeat()
    {
        if (!_boardVisible) return;
        try { foreach (var t in _beatTickers) t(); } catch { }
    }

    private void BoardTick()
    {
        if (!_boardVisible) return;
        var now = DateTime.Now;
        if ((now - _boardLastCheck).TotalMilliseconds < 120) return;
        _boardLastCheck = now;
        try { foreach (var t in _boardTickers) t(); } catch { }
        if (_boardPage is null || AmbientPlan.IsSpecial(_boardPage)) return;
        if (_dragRow!=null) return; // 正在拖进度条：不整页重建（重建会销毁控件、丢鼠标捕获）
        var sig = BdSignature(_boardPage);
        if (sig != _boardSig && (now - _boardLastRebuild).TotalMilliseconds > 220)
            RenderBoardCurrent();
    }

    // ------------------------------------------------------------ widget frame / helpers

    private UIElement BdBuildWidget(BoardWidget w, double W, double H, Palette p, MagneticGridEngine engine, BoardCanvas canvas)
    {
        bool cardSurface = w.Surface == WidgetSurface.card || (w.Kind is WidgetKind.quotaProvider or WidgetKind.costOverview or WidgetKind.costDetail && w.Surface != WidgetSurface.transparent);
        switch (w.Kind)
        {
            case WidgetKind.statusOverview:
                return BdWrapCard(w, W, H, p, BdStatusWidget(w, W, H, p));
            case WidgetKind.clock:
                return BdWrapCard(w, W, H, p, BdClockWidget(w, W, H, p));
            case WidgetKind.quotaProvider:
                return BdQuotaWidget(w, W, H, p, cardSurface);
            case WidgetKind.musicCover:
                return BdMusicCover(w, W, H, p, engine);
            case WidgetKind.musicControls:
                return BdWrapCard(w, W, H, p, BdMusicControls(w, W, H, p));
            case WidgetKind.musicLyrics:
                return BdWrapCard(w, W, H, p, BdMusicLyrics(w, W, H, p));
            case WidgetKind.costOverview:
                return BdCostOverview(w, W, H, p, cardSurface);
            case WidgetKind.costDetail:
                return BdCostDetail(w, W, H, p, cardSurface);
            default:
                return BdPlaceholder(w, W, H, p, "");
        }
    }

    private UIElement BdWrapCard(BoardWidget w, double W, double H, Palette p, UIElement content)
    {
        bool card = w.Surface == WidgetSurface.card;
        if (!card)
        {
            var host = new Grid { Width = W, Height = H };
            host.Children.Add(content);
            return host;
        }
        double pad = Math.Clamp(Math.Min(W, H) * 0.055, 12, 28);
        var border = new PanelSurface
        {
            Width = W, Height = H, Style = (Style)FindResource("Card"), Padding = new Thickness(pad), Child = content,
        };
        return border;
    }

    private UIElement BdPlaceholder(BoardWidget w, double W, double H, Palette p, string err)
    {
        var font = (FontFamily)FindResource("UsageFont");
        var tb = new TextBlock
        {
            Text = w.StudioTitle + (string.IsNullOrEmpty(err) ? "" : "\n" + err), FontFamily = font, FontSize = 20,
            Foreground = (Brush)FindResource("Ink3"), TextWrapping = TextWrapping.Wrap,
        };
        return BdWrapCard(w, W, H, p, tb);
    }

    private static HorizontalAlignment BdHAlign(WidgetAlignment a) =>
        a == WidgetAlignment.center ? HorizontalAlignment.Center : a == WidgetAlignment.trailing ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    private static UIElement BdGlow(Color c, double a, double size, double left, double top)
    {
        var e = new Ellipse { Width = size, Height = size, Fill = GlowBrush(c, a), IsHitTestVisible = false };
        Canvas.SetLeft(e, left);
        Canvas.SetTop(e, top);
        return e;
    }

    private TextBlock BdText(string text, double size, FontWeight weight, Brush fg, FontFamily font, bool ellipsis = true) => new()
    {
        Text = text, FontSize = size * AppSettings.TileTextPercent / 100d, FontWeight = weight, Foreground = fg, FontFamily = font,
        TextTrimming = ellipsis ? TextTrimming.CharacterEllipsis : TextTrimming.None,
        TextWrapping = TextWrapping.NoWrap,
    };

    private static void BdShrinkToFit(TextBlock tb, double maxWidth, double minSize)
    {
        if (string.IsNullOrEmpty(tb.Text) || maxWidth <= 1) return;
        // Conservative em estimate (CJK 1em, others 0.62em) — FormattedText on the Alimama fallback
        // under-measured the currency symbol, letting the TextBlock ellipsize inside its MaxWidth.
        double em = 0;
        foreach (var ch in tb.Text) em += ch > 0x2E80 ? 1.0 : 0.62;
        double fit = maxWidth / Math.Max(0.3, em);
        if (fit < tb.FontSize) tb.FontSize = Math.Max(minSize, fit);
        tb.MaxWidth = maxWidth;
    }

    private Border BdHit(UIElement content, Action onClick, Brush? bg = null, double radius = 0, Thickness? padding = null, Brush? border = null, double borderThickness = 0)
    {
        var b = new Border
        {
            Child = content, Background = bg ?? Brushes.Transparent, CornerRadius = new CornerRadius(radius),
            Padding = padding ?? new Thickness(0), Cursor = Cursors.Hand,
            BorderBrush = border ?? Brushes.Transparent, BorderThickness = new Thickness(borderThickness),
        };
        b.MouseLeftButtonDown += (_, e) => { onClick(); e.Handled = true; };
        return b;
    }

    private TimeSpan BdPosition()
    {
        if (_preview.Active) return _preview.Position;
        bool hasDuration = _duration > TimeSpan.Zero;
        var position = hasDuration ? _anchorPos : _estAnchor;
        if (_playing && (hasDuration || _estRunning))
            position += DateTime.UtcNow - (hasDuration ? _anchorUtc : _estUtc);
        if (position < TimeSpan.Zero) return TimeSpan.Zero;
        return hasDuration && position > _duration ? _duration : position;
    }

    private TimeSpan BdDuration()
    {
        if (_preview.Active) return _preview.Duration;
        var total = _duration;
        if (total <= TimeSpan.Zero)
            total = _lyrics is { Count: > 0 } ? TimeSpan.FromSeconds(Math.Max(60, _lyrics[^1].Time + 6)) : TimeSpan.FromSeconds(240);
        return total;
    }

    // ------------------------------------------------------------ status / clock

    private UIElement BdStatusWidget(BoardWidget w, double W, double H, Palette p)
    {
        var cfg = w.Config;
        var uf = (FontFamily)FindResource("UsageFont");
        var ink = new SolidColorBrush(p.Text);
        var ink2 = new SolidColorBrush(p.Text2);
        var ink3 = new SolidColorBrush(p.Text3);
        var warn = new SolidColorBrush(p.Warn);
        double k = Math.Clamp(Math.Min(W / 560.0, H / 300.0), 0.8, 1.0);
        double pad = cfg.ShowTitle ? 0 : 0;
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = BdHAlign(cfg.Align) };

        if (cfg.ShowTitle)
        {
            var title = string.IsNullOrWhiteSpace(cfg.CustomTitle) ? WidgetKinds.Title(WidgetKind.statusOverview) : cfg.CustomTitle!;
            stack.Children.Add(BdText(title, 42 * k, FontWeights.Bold, ink, uf));
        }
        if (cfg.ShowUpdated)
        {
            var upd = BdText("", 24 * k, FontWeights.Normal, ink2, uf);
            upd.Margin = new Thickness(0, cfg.ShowTitle ? 4 : 0, 0, 0);
            stack.Children.Add(upd);
            _boardTickers.Add(() => upd.Text = BdUpdatedLabel());
        }
        if (cfg.ShowFastWarn)
        {
            int fast = _usageCards.Count(c => c.Fast(DateTime.Now) == true);
            if (fast > 0)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                row.Children.Add(new System.Windows.Shapes.Path {
                    Style = (Style)FindResource("UsageWarningMark"), Width = 24*k, Height = 21*k,
                    Margin = new Thickness(0, 0, 8*k, 0), Fill = warn
                });
                row.Children.Add(BdText(fast + " 项偏快", 24 * k, FontWeights.SemiBold, warn, uf));
                stack.Children.Add(row);
            }
        }
        if (cfg.ShowCostPeriodAndDelta)
        {
            if (BdWeekChange() is double change)
            {
                var pct = Math.Round(change * 100, MidpointRounding.AwayFromZero);
                var delta = (pct > 0 ? "+" : "") + pct.ToString("0", CultureInfo.InvariantCulture) + "%";
                stack.Children.Add(BdText(Sk.Tr("本周比上周 ", "vs last week ") + delta, 24 * k, FontWeights.Normal, ink2, uf));
            }
            // period pills
            var pills = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var pillBg = (Brush)FindResource("InkPill");
            var pillActive = new SolidColorBrush(p.Warn);
            Border Pill(string label, bool active, Action click)
            {
                var tb = BdText(label, 22 * k, FontWeights.SemiBold, active ? Brushes.White : ink2, uf);
                return BdHit(tb, click, active ? pillActive : pillBg, 999, new Thickness(14, 4, 14, 4));
            }
            var w7 = Pill("7 天", !_spendMonth, () => { _spendMonth = false; RenderBoardCurrent(); });
            w7.Margin = new Thickness(0, 0, 8, 0);
            pills.Children.Add(w7);
            pills.Children.Add(Pill("本月", _spendMonth, () => { _spendMonth = true; RenderBoardCurrent(); }));
            stack.Children.Add(pills);
        }
        if (cfg.ShowTodayCost)
        {
            var today = TodaySpend();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
            row.Children.Add(BdText("今天 ", 26 * k, FontWeights.Normal, ink2, uf));
            row.Children.Add(BdText(TodayText(today), (today.Mixed ? 20 : 36) * k, FontWeights.SemiBold, ink, uf));
            stack.Children.Add(row);
        }
        return stack;
    }

    private string BdUpdatedLabel()
    {
        var now = DateTime.Now;
        int mins = _lastUsage.At > DateTime.MinValue ? (int)Math.Max(0, Math.Floor((now - _lastUsage.At).TotalMinutes)) : -1;
        int staleAfter = Math.Max(15, AppSettings.UsageInterval * 3 / 60);
        if (mins < 0 || mins > staleAfter)
            return mins < 0 ? "更新时间未知" : "数据停在 " + QuotaTime.Ago(mins);
        return "更新于 " + QuotaTime.Ago(mins);
    }

    private UIElement BdClockWidget(BoardWidget w, double W, double H, Palette p)
    {
        var cfg = w.Config;
        var uf = (FontFamily)FindResource("UsageFont");
        var ink = new SolidColorBrush(p.Text);
        var ink2 = new SolidColorBrush(p.Text2);
        double size = Math.Clamp(Math.Min(H * 0.5, (W - 16) / 2.7), 28, 120);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = BdHAlign(cfg.Align) };
        if (cfg.ShowTitle && !string.IsNullOrWhiteSpace(cfg.CustomTitle))
            stack.Children.Add(BdText(cfg.CustomTitle!, 26, FontWeights.Normal, ink2, uf));
        var time = BdText(DateTime.Now.ToString("HH:mm", new CultureInfo("zh-CN")), size, FontWeights.Bold, ink, uf);
        BdShrinkToFit(time, W - 8, size * 0.6);
        stack.Children.Add(time);
        var date = BdText("", 24, FontWeights.Normal, ink2, uf);
        stack.Children.Add(date);
        void Update()
        {
            var now = DateTime.Now;
            var culture = new CultureInfo("zh-CN");
            time.Text = now.ToString("HH:mm", culture);
            var d = cfg.ShowDate ? now.ToString("M月d日", culture) : "";
            var wd = cfg.ShowWeekday ? now.ToString("ddd", culture) : "";
            date.Text = (d + " " + wd).Trim();
            date.Visibility = date.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        Update();
        _boardTickers.Add(Update);
        return stack;
    }

    // ------------------------------------------------------------ quota provider widget

    // DeepSeek 现行峰谷价（自 2025-09-05 起，官方价格页 https://api-docs.deepseek.com/zh-cn/quick_start/pricing）：
    // 北京时间 周一至周五 09:00–12:00、14:00–18:00 为峰时（标准价 ×2）；其余时间（含周末、法定节假日全天）
    // 为谷时（峰价 50%）。判定与 2026 法定节假日名单同 hojas/dsh-price-tip 插件 src/policy.js。
    private static readonly HashSet<string> BdPeakHolidays2026 = new(StringComparer.Ordinal)
    {
        "2026-01-01", "2026-01-02", "2026-02-16", "2026-02-17", "2026-02-18", "2026-02-19", "2026-02-20", "2026-02-23",
        "2026-04-06", "2026-05-01", "2026-05-04", "2026-05-05", "2026-06-19", "2026-09-25",
        "2026-10-01", "2026-10-02", "2026-10-05", "2026-10-06", "2026-10-07",
    };

    private static bool BdIsPeakAt(DateTime beijing)
    {
        if (beijing.DayOfWeek == DayOfWeek.Saturday || beijing.DayOfWeek == DayOfWeek.Sunday) return false;
        if (BdPeakHolidays2026.Contains(beijing.ToString("yyyy-MM-dd"))) return false;
        var tod = beijing.TimeOfDay;
        return (tod >= new TimeSpan(9, 0, 0) && tod < new TimeSpan(12, 0, 0))
            || (tod >= new TimeSpan(14, 0, 0) && tod < new TimeSpan(18, 0, 0));
    }

    /// <summary>当前是否谷时，并返回距下一次峰/谷切换的 HH:mm:ss（窗口半开区间，逻辑同插件 nextSwitchAt）。</summary>
    private static string BdPeakCountdown(out bool offPeak) => BdPeakCountdown(DateTime.UtcNow.AddHours(8), out offPeak);
    private static string BdPeakCountdown(DateTime bj, out bool offPeak)
    {
        offPeak = false;
        if (bj.Year != 2026) return "";
        bool nowPeak = BdIsPeakAt(bj);
        offPeak = !nowPeak;
        DateTime? next = null;
        for (int d = 0; d <= 21 && next is null; d++)
        {
            var dd = bj.Date.AddDays(d);
            if (dd.Year != 2026) break;
            foreach (var hm in new[] { (9, 0), (12, 0), (14, 0), (18, 0) })
            {
                var c = dd.AddHours(hm.Item1).AddMinutes(hm.Item2);
                if (c <= bj) continue;
                if (BdIsPeakAt(c) != nowPeak) { next = c; break; }
            }
        }
        if (next is null) return "";
        TimeSpan span = next.Value - bj;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        return ((int)span.TotalHours).ToString("00") + ":" + span.Minutes.ToString("00") + ":" + span.Seconds.ToString("00");
    }

    private UIElement BdQuotaWidget(BoardWidget w, double W, double H, Palette p, bool cardSurface)
    {
        var cfg = w.Config;
        var uf = (FontFamily)FindResource("UsageFont");
        var ink = new SolidColorBrush(p.Text);
        var ink2 = new SolidColorBrush(p.Text2);
        var ink3 = new SolidColorBrush(p.Text3);
        var warn = new SolidColorBrush(p.Warn);
        string provider = string.IsNullOrWhiteSpace(cfg.Provider) ? "claude" : cfg.Provider;
        if (provider == "dshThird") provider = AppSettings.DshThird;
        var groupKey = provider;
        var group = _allGroups.FirstOrDefault(g => g.Key == groupKey);
        string title = group?.Title ?? AppSettings.NameOf(groupKey, QuotaProviders.DisplayName(provider));
        var cards = group is null ? new List<QuotaCard>() : BdFilterQuota(group.Cards, cfg, provider);
        var now = DateTime.Now;
        bool stale = group is not null && group.StaleMinutes >= 0;
        string? problem = group?.ProblemText;

        // 原版：放得下圆环/标题/周期条（约 470 高、560 宽）才用大卡（和额度页同一张卡）；
        // 带三位大写币种（USD/CNY…）的余额大卡只留一位小数，仍走紧凑画法保住精度。
        static bool HasCurrencyUnit(QuotaCard c)
        {
            if (c.Kind != QuotaValueKind.Balance) return false;
            var token = (c.Unit ?? "").Trim().Split(new[] { ' ', '·', '　' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            return token.Length == 3 && token.All(ch => ch <= 0x7F && char.IsUpper(ch));
        }
        bool currency = cards.Any(HasCurrencyUnit);
        if (group is not null && H >= 470 && W >= 560 && cards.Count > 0 && !currency)
        {
            // 原版 ProviderTile(plan: .some(showPlanBadge ? badge : nil))：showPlanBadge 关掉时不出小牌。
            var tile = BuildQuotaTile(groupKey, title, cards.Take(4).ToList(), W, H, p, uf, ink, ink2, ink3, warn, now,
                group.StaleMinutes, WidgetBadge(cfg,group), false, problem, group.QuotaHint);
            if (!cardSurface) tile.Style = null;
            return tile;
        }
        var compact = BdQuotaCompact(cfg, provider, title, group, groupKey, cards, W, H, p, uf, ink, ink2, ink3, warn, now, stale, problem, cardSurface);
        if (group?.QuotaHint is { } hint) ToolTipService.SetToolTip(compact, hint);
        return compact;
    }

    private static string? WidgetBadge(WidgetConfig cfg, UsageGroup? group)
    {
        if (!cfg.ShowPlanBadge || group is null) return null;
        if (group.ShowModeBadge)
            return string.IsNullOrWhiteSpace(cfg.PlanBadge) ? AppSettings.BillingLabel(group.Key) : cfg.PlanBadge;
        return group.PlanBadge ?? cfg.PlanBadge;
    }

    private UIElement BdQuotaCompact(WidgetConfig cfg, string provider, string title, UsageGroup? group, string groupKey,
        List<QuotaCard> cards, double W, double H, Palette p, FontFamily uf, Brush ink, Brush ink2, Brush ink3, Brush warn,
        DateTime now, bool stale, string? problem, bool cardSurface)
    {
        bool vertical = W < 480 && H >= 420;
        bool compact = H < 300;
        double padding = compact ? 16 : 24;
        bool showUsed = AppSettings.QuotaShowUsed;
        var rings = cards.Where(c => c.IsRing).OrderByDescending(c => c.WindowMinutes ?? 0).ToList();
        var main = rings.FirstOrDefault();
        if (H < 200 && W >= 620 && main is not null)
            return BdQuotaThin(cfg, provider, group, groupKey, cards, rings, W, H, p, uf, ink, ink2, ink3, warn, now, stale, cardSurface);

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // header：provider 名 + 档位小牌 + 过期/问题警告图标
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleTb = BdText(title, 32, FontWeights.Bold, ink, uf);
        titleTb.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(titleTb);
        string? plan = WidgetBadge(cfg,group);
        if (!string.IsNullOrEmpty(plan))
        {
            var (pc1, pc2) = ProviderColors(groupKey, p.IsLight);
            var badge = new Grid
            {
                Margin = new Thickness(8, 0, 0, 0), Height = 30,
                VerticalAlignment = VerticalAlignment.Center, MaxWidth = Math.Max(75, W * 0.32), ToolTip = plan,
            };
            badge.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(15), Background = Gradient(pc2, pc1, new Point(0, 0), new Point(1, 1)),
                Effect = new DropShadowEffect { Color = pc1, Opacity = .35, BlurRadius = 20, ShadowDepth = 0 },
            });
            badge.Children.Add(new Viewbox
            {
                Margin = new Thickness(12, 0, 12, 0), StretchDirection = StretchDirection.DownOnly,
                Child = BdText(plan, 24, FontWeights.Bold, new SolidColorBrush(Readable(pc2)), uf),
            });
            Grid.SetColumn(badge, 1);
            header.Children.Add(badge);
        }
        if (cards.Count > 0 && (stale || !string.IsNullOrEmpty(problem)))
        {
            var warnTb = new TextBlock
            {
                Text = "\uE7BA", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 24, Foreground = warn,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
                ToolTip = !string.IsNullOrEmpty(problem) ? problem : Sk.Tr("数据已过期","Outdated"),
            };
            Grid.SetColumn(warnTb, 3);
            header.Children.Add(warnTb);
        }
        // 只有 DSH（纯 DeepSeek 按量、峰谷定价）在标题行右上角显示大字「峰」/「谷」+ 倒计时；
        // Coo 来源混杂不显示。峰时 = 北京时间工作日 09:00–12:00、14:00–18:00（排除法定节假日）；峰时红色、谷时绿色。
        if (groupKey == "dsh" && AppSettings.Mode(groupKey) == "paygo" && !string.IsNullOrEmpty(plan)
            && string.IsNullOrEmpty(problem) && W >= 560)
        {
            var good = new SolidColorBrush(p.IsLight ? Color.FromRgb(0x12, 0xA8, 0x77) : Color.FromRgb(0x1F, 0xCF, 0x94));
            var red = new SolidColorBrush(p.IsLight ? Color.FromRgb(0xD9, 0x3A, 0x3E) : Color.FromRgb(0xFF, 0x5D, 0x5D));
            bool off0; string hms0 = BdPeakCountdown(out off0);
            if (hms0.Length == 0) hms0 = Sk.Tr("峰谷表待更新", "Update tariff");
            var peakTb = BdText(hms0.Contains(':') ? off0 ? "谷" : "峰" : "", 34, FontWeights.Bold, off0 ? good : red, uf);
            peakTb.VerticalAlignment = VerticalAlignment.Center;
            var cdTb = BdText(hms0, 24, FontWeights.SemiBold, ink2, uf);
            cdTb.VerticalAlignment = VerticalAlignment.Center;
            cdTb.Margin = new Thickness(6, 0, 0, 0);
            var peakHost = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
            peakHost.Children.Add(peakTb);
            peakHost.Children.Add(cdTb);
            const string rule = "北京时间 · dsh-price-tip 2026 日历 · 仅供参考";
            peakHost.ToolTip = rule;
            Grid.SetColumn(peakHost, 2);
            header.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            peakHost.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            if (header.DesiredSize.Width + peakHost.DesiredSize.Width <= W - padding * 2)
                header.Children.Add(peakHost);
            string lastHms = hms0; bool lastOff = off0;
            _boardTickers.Add(() =>
            {
                bool off; string hms = BdPeakCountdown(out off);
                if (hms.Length == 0)
                {
                    peakTb.Text = "";
                    cdTb.Text = Sk.Tr("峰谷表待更新", "Update tariff");
                    return;
                }
                if (hms == lastHms && off == lastOff) return;
                lastHms = hms; lastOff = off;
                peakTb.Text = off ? "谷" : "峰";
                peakTb.Foreground = off ? good : red;
                cdTb.Text = hms;
                peakHost.ToolTip = rule + (off ? " · 距峰时 " : " · 距谷时 ") + hms;
            });
        }
        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        // body
        UIElement bodyEl;
        if (main is not null)
        {
            if (vertical)
            {
                double d = Math.Min(224, Math.Min(W * 0.56, H * (cards.Count >= 4 ? 0.34 : 0.41)));
                var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                st.Children.Add(BdQuotaRing(main, rings, d, p, uf, now, showUsed));
                var lg = BdQuotaLegend(cards, compact, p, uf, ink, warn, now, showUsed);
                lg.Margin = new Thickness(0, 16, 0, 0);
                st.Children.Add(lg);
                bodyEl = st;
            }
            else
            {
                double d = Math.Max(32, Math.Min(240, Math.Min((W - padding * 2) * (W < 450 ? 0.29 : 0.42), H * (compact ? 0.43 : 0.52))));
                var row = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var legendEl = BdQuotaLegend(cards, compact, p, uf, ink, warn, now, showUsed);
                legendEl.VerticalAlignment = VerticalAlignment.Center;
                if (!compact || W >= 240)
                {
                    var ringEl = BdQuotaRing(main, rings, d, p, uf, now, showUsed);
                    ringEl.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(ringEl, 0);
                    row.Children.Add(ringEl);
                    legendEl.Margin = new Thickness(Math.Min(24, W * 0.045), 0, 0, 0);
                    Grid.SetColumn(legendEl, 1);
                    row.Children.Add(legendEl);
                }
                else
                {
                    Grid.SetColumn(legendEl, 1);
                    row.Children.Add(legendEl);
                }
                bodyEl = row;
            }
        }
        else if (cards.FirstOrDefault(c => c.Kind == QuotaValueKind.Balance) is { } bal)
        {
            bodyEl = BdQuotaBalanceBody(bal, cards, H, p, uf, ink2);
        }
        else
        {
            string msg = !string.IsNullOrEmpty(problem) ? problem
                : cards.Count == 0 && (cfg.SelectedItems is null || cfg.SelectedItems.Count == 0) ? Sk.Tr("没有勾选条目","No items selected")
                : !QuotaProviders.Cli.Contains(provider) ? Sk.Tr("在设置的账号页连接来源","Connect a source in Settings")
                : Sk.Tr("暂无额度数据","No quota data");
            var mt = BdText(msg, 24, FontWeights.Normal, ink2, uf);
            mt.TextWrapping = TextWrapping.Wrap;
            mt.VerticalAlignment = VerticalAlignment.Center;
            mt.HorizontalAlignment = HorizontalAlignment.Left;
            bodyEl = mt;
        }
        Grid.SetRow(bodyEl, 1);
        grid.Children.Add(bodyEl);

        // footer：够大就用原版 CycleBar（经典周期条），否则周期进度 + 重置时间
        UIElement? footer = H >= 300 ? BudgetFooter(groupKey, uf, ink2, warn) : null;
        footer ??= BdQuotaCycleFooter(cards, main, compact, vertical, W, Math.Max(0, W - padding * 2), p, uf, ink, ink2, ink3, warn, now);
        if (footer is not null)
        {
            Grid.SetRow(footer, 2);
            grid.Children.Add(footer);
        }

        if (stale) grid.Opacity = 0.8;
        if (cardSurface)
            return new PanelSurface { Width = W, Height = H, Style = (Style)FindResource("Card"), Padding = new Thickness(padding), Child = grid };
        var host = new Grid { Width = W, Height = H };
        host.Children.Add(new Border { Padding = new Thickness(padding), Child = grid });
        return host;
    }

    /// <summary>原版 cycleFooter(_:)：够大用 CycleBar，否则「周期 xx%     重置时间」+ 进度条（compact/竖排用）。</summary>
    private UIElement? BdQuotaCycleFooter(List<QuotaCard> cards, QuotaCard? cycleCard, bool compact, bool vertical, double W, double barW,
        Palette p, FontFamily uf, Brush ink, Brush ink2, Brush ink3, Brush warn, DateTime now)
    {
        if (!compact && !vertical && W >= 560)
            return BuildCycleBar(cards, barW, p, uf, ink, ink2, ink3, warn, now);
        if (cycleCard is null || cycleCard.Kind != QuotaValueKind.Percent || cycleCard.WindowMinutes is not { } minutes || cycleCard.ResetsAt is not { } resets || minutes <= 0)
            return null;
        double elapsed = Math.Clamp(1 - (resets - now).TotalSeconds / (minutes * 60.0), 0, 1);
        string reset = QuotaTime.Reset(resets, now, compact);
        var (c1, c2) = QuotaColorsOf(cycleCard, p.IsLight);
        var fv = new StackPanel();
        var lineG = new Grid();
        var resetTb = BdText(reset, 24, FontWeights.Normal, ink2, uf);
        resetTb.VerticalAlignment = VerticalAlignment.Center;
        resetTb.HorizontalAlignment = HorizontalAlignment.Right;
        resetTb.Margin = new Thickness(4, 0, 0, 0);
        lineG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        lineG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (W >= 280)
        {
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(BdText(Sk.Tr("周期", "Cycle"), 24, FontWeights.Normal, ink2, uf));
            var pctTb = BdText(QuotaNumbers.Percent(elapsed * 100) + "%", 24, FontWeights.Bold, ink, uf);
            pctTb.Margin = new Thickness(6, 0, 0, 0);
            left.Children.Add(pctTb);
            Grid.SetColumn(left, 0);
            lineG.Children.Add(left);
            Grid.SetColumn(resetTb, 1);
            lineG.Children.Add(resetTb);
        }
        else
        {
            resetTb.HorizontalAlignment = HorizontalAlignment.Left;
            lineG.Children.Add(resetTb);
        }
        fv.Children.Add(lineG);
        var bar = new Grid { Height = 7, Margin = new Thickness(0, 5, 0, 0) };
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(3.5), Background = new SolidColorBrush(Color.FromArgb(26, p.Text.R, p.Text.G, p.Text.B)) });
        var fill = new Border
        {
            Width = Math.Max(4, barW * elapsed), HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3.5),
            Background = Gradient(c2, c1, new Point(0, 0), new Point(0, 1)),
        };
        bar.Children.Add(fill);
        fv.Children.Add(bar);
        return fv;
    }

    /// <summary>原版 thinUsage：特别扁的积木（H&lt;200 且 W≥620）横排 名/环/图例/周期条。</summary>
    private UIElement BdQuotaThin(WidgetConfig cfg, string provider, UsageGroup? group, string groupKey, List<QuotaCard> cards,
        List<QuotaCard> rings, double W, double H, Palette p, FontFamily uf, Brush ink, Brush ink2, Brush ink3, Brush warn,
        DateTime now, bool stale, bool cardSurface)
    {
        const double padding = 16;
        var main = rings[0];
        bool compact = true;
        bool showUsed = AppSettings.QuotaShowUsed;
        var row = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Min(225, W * 0.25)) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nameCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var nameTb = BdText(group?.Title ?? provider, 32, FontWeights.Bold, ink, uf);
        nameCol.Children.Add(nameTb);
        string? plan = WidgetBadge(cfg,group);
        if (!string.IsNullOrEmpty(plan))
        {
            var (pc1, pc2) = ProviderColors(groupKey, p.IsLight);
            var badge = new Border
            {
                CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 9, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = Math.Max(75, W * 0.32),
                Background = Gradient(pc2, pc1, new Point(0, 0), new Point(1, 1)),
                Child = BdText(plan, 24, FontWeights.Bold, new SolidColorBrush(Readable(pc2)), uf),
            };
            nameCol.Children.Add(badge);
        }
        Grid.SetColumn(nameCol, 0);
        row.Children.Add(nameCol);

        double d = Math.Min(112, (H - padding * 2) * 0.80);
        var ringEl = BdQuotaRing(main, rings, d, p, uf, now, showUsed);
        ringEl.VerticalAlignment = VerticalAlignment.Center;
        ringEl.Margin = new Thickness(24, 0, 0, 0);
        Grid.SetColumn(ringEl, 1);
        row.Children.Add(ringEl);

        var legendEl = BdQuotaLegend(cards, compact, p, uf, ink, warn, now, showUsed);
        legendEl.VerticalAlignment = VerticalAlignment.Center;
        legendEl.Margin = new Thickness(24, 0, 0, 0);
        Grid.SetColumn(legendEl, 2);
        row.Children.Add(legendEl);

        var footer = BdQuotaCycleFooter(cards, main, compact, false, 0, Math.Min(200, W * 0.23), p, uf, ink, ink2, ink3, warn, now);
        if (footer is not null)
        {
            ((FrameworkElement)footer).Width = Math.Min(200, W * 0.23);
            ((FrameworkElement)footer).VerticalAlignment = VerticalAlignment.Center;
            ((FrameworkElement)footer).Margin = new Thickness(24, 0, 0, 0);
            Grid.SetColumn(footer, 3);
            row.Children.Add(footer);
        }

        if (stale) row.Opacity = 0.8;
        if (cardSurface)
            return new PanelSurface { Width = W, Height = H, Style = (Style)FindResource("Card"), Padding = new Thickness(padding), Child = row };
        var host = new Grid { Width = W, Height = H };
        host.Children.Add(new Border { Padding = new Thickness(padding), Child = row });
        return host;
    }

    private Grid BdQuotaRing(QuotaCard main, List<QuotaCard> rings, double diameter, Palette p, FontFamily uf, DateTime now, bool showUsed)
    {
        var m = QuotaLayout.Rings(rings.Count);
        double scale = diameter / (m.Outer + m.Line);
        var (a, b) = QuotaColorsOf(main, p.IsLight);
        double readout = Math.Min(76, Math.Max(24, diameter * (rings.Count > 2 ? 0.27 : 0.37)));
        var host = new Grid { Width = diameter, Height = diameter, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < rings.Count; i++)
        {
            var card = rings[i];
            double cd = (m.Outer - i * m.Step) * scale;
            double line = m.Line * scale;
            var (c1, c2) = QuotaColorsOf(card, p.IsLight);
            host.Children.Add(BuildQuotaRingFrame(card, cd, line, p, c1, c2, showUsed));
        }
        if (main.Kind == QuotaValueKind.Percent)
        {
            var tb = BdText(QuotaNumbers.Percent(showUsed ? main.Used : main.Remaining), readout, FontWeights.Bold, NumberBrush(a, b, p.IsLight), uf);
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            tb.VerticalAlignment = VerticalAlignment.Center;
            RollQuota(tb,main,showUsed);
            host.Children.Add(tb);
        }
        return host;
    }

    private StackPanel BdQuotaLegend(List<QuotaCard> cards, bool compact, Palette p, FontFamily uf, Brush ink, Brush warn, DateTime now, bool showUsed)
    {
        var legend = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
        bool first = true;
        foreach (var card in cards)
        {
            var (c1, c2) = QuotaColorsOf(card, p.IsLight);
            var row = new Grid { Margin = new Thickness(0, first ? 0 : (compact ? 4 : 6), 0, 0) };
            first = false;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new Border
            {
                Width = 4, Height = 22, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center,
                Background = card.Kind == QuotaValueKind.Missing
                    ? new SolidColorBrush(Color.FromArgb(89, c1.R, c1.G, c1.B))
                    : Gradient(c2, c1, new Point(0, 0), new Point(0, 1)),
            });
            var nameTb = BdText(card.Title, 24, FontWeights.Normal, ink, uf);
            nameTb.Margin = new Thickness(8, 0, 0, 0);
            nameTb.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(nameTb, 1);
            row.Children.Add(nameTb);
            int col = 2;
            if (card.Fast(now) == true && !compact)
            {
                var bolt = new TextBlock
                {
                    Text = "\uE945", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 22, Foreground = warn,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), ToolTip = Sk.Tr("使用偏快","Ahead of pace"),
                };
                Grid.SetColumn(bolt, col++);
                row.Children.Add(bolt);
            }
            string val = card.Kind == QuotaValueKind.Balance ? BdFormatBalance2(card.Amount)
                : card.Kind == QuotaValueKind.Percent ? QuotaNumbers.Percent(showUsed ? card.Used : card.Remaining) + "%"
                : "—";
            var valTb = BdText(val, 24, FontWeights.Bold, new SolidColorBrush(AccentOf(c1,p)), uf);
            valTb.VerticalAlignment = VerticalAlignment.Center;
            valTb.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(valTb, 3);
            row.Children.Add(valTb);
            legend.Children.Add(row);
        }
        return legend;
    }

    private UIElement BdQuotaBalanceBody(QuotaCard main, List<QuotaCard> cards, double H, Palette p, FontFamily uf, Brush ink2)
    {
        var (a, b) = QuotaColorsOf(main, p.IsLight);
        string symbol = main.Unit switch { "CNY" or "JPY" => "¥", "USD" => "$", "EUR" => "€", _ => "" };
        double moneySize = Math.Min(84, Math.Max(64, H * 0.24));
        var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        var money = BdText(symbol + BdFormatBalance2(main.Amount), moneySize, FontWeights.Bold, NumberBrush(a, b, p.IsLight), uf);
        money.VerticalAlignment = VerticalAlignment.Bottom;
        top.Children.Add(money);
        top.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(10, 0, 0, 4),
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Color.FromArgb(26, p.Text.R, p.Text.G, p.Text.B)),
            Child = BdText(main.Unit, 24, FontWeights.Normal, ink2, uf),
        });
        st.Children.Add(top);
        var tt = BdText(main.Title, 24, FontWeights.Normal, ink2, uf);
        tt.Margin = new Thickness(0, 10, 0, 0);
        st.Children.Add(tt);
        foreach (var item in cards.Where(c => c.Id != main.Id))
        {
            var r = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            r.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lt = BdText(item.Title, 24, FontWeights.Normal, ink2, uf);
            lt.VerticalAlignment = VerticalAlignment.Center;
            r.Children.Add(lt);
            string label = item.Kind == QuotaValueKind.Balance ? BdLabeledBalance(item.Amount, item.Unit)
                : item.Kind == QuotaValueKind.Percent ? QuotaNumbers.Percent(AppSettings.QuotaShowUsed ? item.Used : item.Remaining) + "%" : "—";
            var rt = BdText(label, 24, FontWeights.Bold, new SolidColorBrush(p.Text), uf);
            rt.VerticalAlignment = VerticalAlignment.Center;
            rt.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(rt, 1);
            r.Children.Add(rt);
            st.Children.Add(r);
        }
        return st;
    }

    private static string BdFormatBalance2(double v) => v.ToString("#,0.##", CultureInfo.InvariantCulture);

    /// <summary>原版 QuotaNumbers.labeledBalance：带币种符号的保留两位小数，带单位后缀。</summary>
    private static string BdLabeledBalance(double amount, string unit)
    {
        string? currency = unit switch { "CNY" or "JPY" => "¥", "USD" => "$", "EUR" => "€", _ => null };
        string value = amount.ToString(currency is null ? "0.##" : "0.00", CultureInfo.InvariantCulture);
        return (currency ?? "") + value + (string.IsNullOrEmpty(unit) ? "" : " " + unit);
    }

    private UIElement BdCardOrPlain(BoardWidget w, double W, double H, Palette p, UIElement content, bool cardSurface)
    {
        if (!cardSurface)
        {
            var host = new Grid { Width = W, Height = H };
            host.Children.Add(content);
            return host;
        }
        return new PanelSurface { Width = W, Height = H, Style = (Style)FindResource("Card"), Padding = new Thickness(Math.Min(24, W * 0.05)), Child = content };
    }

    private List<QuotaCard> BdFilterQuota(List<QuotaCard> all, WidgetConfig cfg, string provider)
    {
        if (cfg.SelectedItems is null || cfg.SelectedItems.Count == 0) return all;
        var ids = cfg.QuotaIds(cfg.SelectedItems);
        if (ids.Count == 0) return all;
        var picked = new List<QuotaCard>();
        foreach (var sid in ids)
        {
            if (sid.EndsWith(".week", StringComparison.Ordinal))
                picked.AddRange(all.Where(c => c.Id.EndsWith(".weekly", StringComparison.Ordinal) || c.Id.EndsWith(".cost", StringComparison.Ordinal)));
            else if (sid.EndsWith(".balance", StringComparison.Ordinal))
                picked.AddRange(all.Where(c => c.Id.EndsWith(".balance", StringComparison.Ordinal)));
            else if (sid.EndsWith(".model", StringComparison.Ordinal))
                picked.AddRange(all.Where(c => c.Id.Contains(".model.")));
            else
                picked.AddRange(all.Where(c => c.Id == sid));
        }
        return picked.Count > 0 ? picked : all;
    }

    // ------------------------------------------------------------ music widgets

    private UIElement BdMusicCover(BoardWidget w, double W, double H, Palette p, MagneticGridEngine engine)
    {
        var cover = w.Config.Cover ?? CoverStyle.fullBleed;
        bool fullBleed = cover == CoverStyle.fullBleed && w.Slot.Col == 0 && w.Slot.Row == 0 && w.Slot.RowSpan == engine.Grid.Rows;
        double radius = fullBleed ? 32 : 28;
        var src = _hdCover ?? _coverSource;
        var host = new Border
        {
            Width = W, Height = H, Background = new LinearGradientBrush(p.PanelTop, p.PanelBottom, 90),
            CornerRadius = new CornerRadius(fullBleed ? 0 : 28, radius, radius, fullBleed ? 0 : 28),
        };
        if (src is not null)
        {
            host.Child = new Image { Source = src, Stretch = Stretch.UniformToFill };
        }
        else
        {
            var glyph = new TextBlock
            {
                Text = "♪", FontSize = Math.Min(W, H) * 0.32, Foreground = new SolidColorBrush(p.Text3),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            host.Child = glyph;
        }
        host.SizeChanged += (_, _) =>
        {
            if (host.ActualWidth > 0 && host.ActualHeight > 0)
            {
                var geo = new RectangleGeometry(new Rect(0, 0, host.ActualWidth, host.ActualHeight), radius, radius);
                if (fullBleed)
                {
                    // left side is flush with the screen edge: square the left corners
                    var r = radius;
                    var stream = new StreamGeometry();
                    using (var ctx = stream.Open())
                    {
                        ctx.BeginFigure(new Point(0, 0), true, true);
                        ctx.LineTo(new Point(host.ActualWidth - r, 0), true, false);
                        ctx.ArcTo(new Point(host.ActualWidth, r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                        ctx.LineTo(new Point(host.ActualWidth, host.ActualHeight - r), true, false);
                        ctx.ArcTo(new Point(host.ActualWidth - r, host.ActualHeight), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                        ctx.LineTo(new Point(0, host.ActualHeight), true, false);
                        ctx.LineTo(new Point(0, 0), true, false);
                    }
                    stream.Freeze();
                    host.Clip = stream;
                }
                else host.Clip = geo;
            }
        };
        host.Effect = new DropShadowEffect { Color = Colors.Black, Opacity = p.PanelShadow + 0.1, BlurRadius = 26, ShadowDepth = 10, Direction = 270 };
        return host;
    }

    private UIElement BdMusicControls(BoardWidget w, double W, double H, Palette p)
    {
        var cfg = w.Config;
        var uf = (FontFamily)FindResource("UiFont");
        var ink = new SolidColorBrush(p.Text);
        var ink2 = new SolidColorBrush(p.Text2);
        var ink3 = new SolidColorBrush(p.Text3);
        double k = Math.Clamp(Math.Min(W / 640.0, H / 430.0), 0.5, 1.0);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        if (cfg.ShowClock)
        {
            var clockRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6 * k) };
            var timeTb = BdText("", 34 * k, FontWeights.SemiBold, ink, uf);
            var dateTb = BdText("", 24 * k, FontWeights.Normal, ink2, uf);
            dateTb.Margin = new Thickness(12 * k, 4 * k, 0, 0);
            clockRow.Children.Add(timeTb);
            clockRow.Children.Add(dateTb);
            stack.Children.Add(clockRow);
            _boardTickers.Add(() =>
            {
                var n = DateTime.Now; var c = new CultureInfo("zh-CN");
                timeTb.Text = n.ToString("HH:mm", c);
                dateTb.Text = n.ToString("M月d日 ddd", c);
            });
        }
        string title = _smtc.Title ?? "";
        string artist = _smtc.Artist ?? "";
        string album = _smtc.Album ?? "";
        if (string.IsNullOrWhiteSpace(title))
        {
            title = Sk.Tr("正在待机", "Idle");
            artist = Sk.Tr("没有正在播放的音乐", "Nothing playing");
        }
        else if (string.IsNullOrWhiteSpace(artist)) artist = "未知歌手";
        var titleTb = BdText(title, 60 * k, FontWeights.Bold, ink, uf);
        BdShrinkToFit(titleTb, W - 8, 26 * k);
        stack.Children.Add(titleTb);
        var artistTb = BdText(artist, 30 * k, FontWeights.SemiBold, ink2, uf);
        artistTb.Margin = new Thickness(0, 4 * k, 0, 0);
        stack.Children.Add(artistTb);
        if (cfg.ShowAlbum && !string.IsNullOrWhiteSpace(album) && album != artist)
        {
            var albumTb = BdText(album, 24 * k, FontWeights.Normal, ink3, uf);
            albumTb.Margin = new Thickness(0, 2 * k, 0, 0);
            stack.Children.Add(albumTb);
        }

        // progress bar
        var trackBrush = (Brush)FindResource("InkTrackStrong");
        var fillBrush = new SolidColorBrush(p.PlayFill);
        var progressRow = new Grid { Height = 22 * k, Margin = new Thickness(0, 24 * k, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        var track = new Border { Height = 10 * k, CornerRadius = new CornerRadius(5 * k), Background = trackBrush, VerticalAlignment = VerticalAlignment.Center };
        var fill = new Border { Height = 10 * k, CornerRadius = new CornerRadius(5 * k), Background = fillBrush, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0 };
        var knob = new Ellipse { Width = 20 * k, Height = 20 * k, Fill = new SolidColorBrush(p.PlayFill), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0) };
        progressRow.Children.Add(track);
        progressRow.Children.Add(fill);
        progressRow.Children.Add(knob);
        stack.Children.Add(progressRow);
        var timeRow = new Grid { Margin = new Thickness(0, 8 * k, 0, 0) };
        var elapsedTb = BdText("0:00", 24 * k, FontWeights.Normal, ink2, uf);
        var remainTb = BdText("-0:00", 24 * k, FontWeights.Normal, ink2, uf);
        remainTb.HorizontalAlignment = HorizontalAlignment.Right;
        timeRow.Children.Add(elapsedTb);
        timeRow.Children.Add(remainTb);
        stack.Children.Add(timeRow);

        // transport row
        var transport = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12 * k, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        double btn = 64 * k;
        var prev = BdHit(BdText("\uE892", 26 * k, FontWeights.Normal, ink, new FontFamily("Segoe MDL2 Assets"), false), () => _ = MusicButtonAsync(MusicCommand.Previous), null, 999, new Thickness(14 * k, 10 * k, 14 * k, 10 * k));
        prev.VerticalAlignment = VerticalAlignment.Center;
        transport.Children.Add(prev);
        var playIcon = BdText(_playing ? "\uE769" : "\uE768", 28 * k, FontWeights.Normal, new SolidColorBrush(p.Dark ? Deep(_accent) : p.PlayIcon), new FontFamily("Segoe MDL2 Assets"), false);
        var play = BdHit(playIcon, () => _ = MusicButtonAsync(MusicCommand.Play), new SolidColorBrush(p.PlayFill), 999, new Thickness(20 * k, 18 * k, 20 * k, 18 * k));
        play.Width = btn + 16 * k; play.Height = btn + 16 * k; play.Margin = new Thickness(18 * k, 0, 18 * k, 0);
        play.VerticalAlignment = VerticalAlignment.Center;
        play.Effect = new DropShadowEffect { Color = Colors.Black, Opacity = p.Dark ? 0.35 : 0.18, BlurRadius = 14 * k, ShadowDepth = 5 * k, Direction = 270 };
        transport.Children.Add(play);
        var next = BdHit(BdText("\uE893", 26 * k, FontWeights.Normal, ink, new FontFamily("Segoe MDL2 Assets"), false), () => _ = MusicButtonAsync(MusicCommand.Next), null, 999, new Thickness(14 * k, 10 * k, 14 * k, 10 * k));
        next.VerticalAlignment = VerticalAlignment.Center;
        transport.Children.Add(next);
        if (cfg.ShowTranslationToggle)
        {
            bool hasTr = _lyrics is not null && _lyrics.Any(l => !string.IsNullOrWhiteSpace(l.Tr));
            var trTb = BdText("译", 22 * k, FontWeights.SemiBold, hasTr ? (Brush)ink : new SolidColorBrush(p.Text3), uf);
            var trBtn = BdHit(trTb, BdToggleTranslation, (Brush)FindResource("InkPill"), 999, new Thickness(12 * k, 6 * k, 12 * k, 6 * k));
            trBtn.VerticalAlignment = VerticalAlignment.Center;
            trBtn.Margin = new Thickness(16 * k, 0, 0, 0);
            trBtn.Opacity = hasTr ? 1 : 0.4;
            transport.Children.Add(trBtn);
        }
        stack.Children.Add(transport);

        void UpdateProgress()
        {
            var pos = BdPosition();
            var total = BdDuration();
            var ratio = Math.Clamp(pos.TotalSeconds / Math.Max(1, total.TotalSeconds), 0, 1);
            var tw = progressRow.ActualWidth;
            fill.Width = tw * ratio;
            knob.Margin = new Thickness(tw * ratio - knob.Width / 2, 0, 0, 0);
            elapsedTb.Text = FormatTime(pos);
            var remain = total - pos; if (remain < TimeSpan.Zero) remain = TimeSpan.Zero;
            remainTb.Text = "-" + FormatTime(remain);
            playIcon.Text = _playing ? "\uE769" : "\uE768";
        }
        if (!_studioFixture) AttachProgress(progressRow, UpdateProgress);
        progressRow.SizeChanged += (_, _) => UpdateProgress();
        _boardTickers.Add(UpdateProgress);
        return stack;
    }

    private void BdToggleTranslation()
    {
        bool hasTr = _lyrics is not null && _lyrics.Any(l => !string.IsNullOrWhiteSpace(l.Tr));
        if (!hasTr) return;
        _showTranslation = !_showTranslation;
        UpdateTranslationButton();
        RenderBoardCurrent();
    }

    private UIElement BdMusicLyrics(BoardWidget w, double W, double H, Palette p)
    {
        var cfg = w.Config;
        var uf = (FontFamily)FindResource("UiFont");
        var ink = new SolidColorBrush(p.Text);
        var ink2 = new SolidColorBrush(p.Text2);
        var widgetTr = cfg.ShowTranslation ?? _showTranslation;
        var mode = cfg.DisplayMode;
        bool beat = mode == WidgetLyricsMode.spectrum ||
                    (mode == WidgetLyricsMode.followGlobal && ShowWaveform);
        if (beat) return BdBeatCanvas(W, H, p);
        if (string.IsNullOrWhiteSpace(_smtc.Title) || _lyrics is null || _lyrics.Count == 0)
        {
            var empty = BdText(string.IsNullOrWhiteSpace(_smtc.Title) ? Sk.Tr("正在待机", "Idle") : _findingLyrics ? "" : Sk.Tr("暂无歌词", "No lyrics"), 28, FontWeights.Normal, ink2, uf);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            return empty;
        }
        int idx = _lyricIdx < 0 ? 0 : Math.Min(_lyrics.Count - 1, _lyricIdx);
        double k = Math.Clamp(Math.Min(W / 960.0, H / 520.0), 0.5, 1.1);
        double currentSize = 52 * k;
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        for (int off = -2; off <= 1; off++)
        {
            int i = idx + off;
            if (i < 0 || i >= _lyrics.Count) continue;
            bool current = off == 0;
            var tb = BdText(_lyrics[i].Text, current ? currentSize : 34 * k, current ? FontWeights.Bold : FontWeights.SemiBold,
                new SolidColorBrush(p.Text), uf);
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            tb.Opacity = current ? 1.0 : off == -1 || off == 1 ? 0.45 : 0.22;
            if (current)
            {
                tb.Effect = new DropShadowEffect { Color = _accent, Opacity = 0.35, BlurRadius = 16, ShadowDepth = 0 };
                tb.MaxWidth = W - 32;
            }
            stack.Children.Add(tb);
            if (current && widgetTr && !string.IsNullOrWhiteSpace(_lyrics[i].Tr))
            {
                var tr = BdText(_lyrics[i].Tr, 28 * k, FontWeights.Normal, ink2, uf);
                tr.HorizontalAlignment = HorizontalAlignment.Center;
                tr.MaxWidth = W - 32;
                tr.Margin = new Thickness(0, 6 * k, 0, 0);
                stack.Children.Add(tr);
            }
        }
        return stack;
    }

    private UIElement BdBeatCanvas(double W, double H, Palette p)
    {
        const int N = 44;
        double gap = 9 * Math.Clamp(W / 960.0, 0.4, 1.2);
        double barW = Math.Clamp((W - 32 - (N - 1) * gap) / N, 4, 14);
        double totalW = N * barW + (N - 1) * gap;
        double left = (W - totalW) / 2;
        double maxH = Math.Max(24, H * 0.62);
        var canvas = new Canvas { Width = W, Height = H };
        var bars = new List<Rectangle>(N);
        var light = p.ForMusic.IsLight;
        Color c1 = _accent;
        for (int i = 0; i < N; i++)
        {
            var c = Color.FromRgb((byte)Math.Min(255, c1.R + 30), (byte)Math.Min(255, c1.G + 30), (byte)Math.Min(255, c1.B + 30));
            var r = new Rectangle { Width = barW, RadiusX = barW / 2, RadiusY = barW / 2, Fill = Gradient(c1, c, new Point(0, 0), new Point(0, 1)) };
            Canvas.SetLeft(r, left + i * (barW + gap));
            canvas.Children.Add(r);
            bars.Add(r);
        }
        void Update()
        {
            bool play = _playing;
            var t = DateTime.UtcNow.TimeOfDay.TotalSeconds;
            for (int i = 0; i < N; i++)
            {
                double v;
                if (!play) v = 0.06;
                else if (_beatLevels is { Length: >= 44 } lv && i < lv.Length) v = 0.06 + 0.94 * lv[i];
                else v = 0.25 + 0.75 * Math.Abs(Math.Sin(t * (1.3 + 0.17 * (i % 5)) + i * 0.9) * Math.Cos(t * 0.7 + i * 0.35));
                v = Math.Clamp(v, 0, 1);
                var bh = 8 + (maxH - 8) * v;
                var r = bars[i];
                r.Height = bh;
                var rad = Math.Min(barW, bh) / 2;
                r.RadiusX = rad; r.RadiusY = rad;
                Canvas.SetTop(r, (H - bh) / 2);
                r.Opacity = light ? 0.6 + 0.4 * v : 0.4 + 0.55 * v;
            }
        }
        Update();
        _boardTickers.Add(Update);
        return canvas;
    }

    // ------------------------------------------------------------ cost widgets

    private sealed class BdCostProvider
    {
        public string Key = "";
        public string Name = "";
        public string Currency = "CNY";
        public decimal Total;
        public bool Available;
        public string Hint = "";
        public string Note = "";
        public decimal OtherUsd;
        public bool Estimated;
        public List<(string Name, decimal Value)> Models = new();
        public List<(string Name, decimal Value, Color C1, Color C2, double Shade)> ModelRows = new();
        public List<double> Daily = new();
        public Color C1, C2;
    }

    private sealed class BdCostData
    {
        public bool Month;
        public List<BdCostProvider> Providers = new();
        public List<string> Labels = new();
        public List<double> DayTotals = new();
        public SpendSummary Summary;
        public decimal Total => Summary.Primary;
        public List<BdCostProvider> ChartProviders => Providers.Where(p => p.Currency == Summary.Currency).ToList();
        public bool Many => Labels.Count > 10;
    }

    private BdCostData BdCostDataFor(WidgetConfig cfg)
    {
        var data = new BdCostData();
        bool month = cfg.PeriodOverride switch
        {
            BoardCostPeriod.month => true,
            BoardCostPeriod.week => false,
            _ => _spendMonth,
        };
        data.Month = month;
        var sources = cfg.SpendSources;
        bool Wants(string key) => sources is null || sources.Count == 0 ||
            sources.Any(s => string.Equals(s, key, StringComparison.OrdinalIgnoreCase));
        var defs = SpendProviders();
        List<(string Label, double Value, bool Today)> reference = null!;
        foreach (var d in defs)
        {
            if (!Wants(d.Key)) continue;
            var series = BdSeries(d.Bucket, month);
            if (reference is null) reference = series;
            var p = new BdCostProvider
            {
                Key = d.Key, Name = LedgerName(d.Name, d.Bucket), Currency = d.Currency, C1 = d.C1, C2 = d.C2,
                Available = d.Bucket.Available, Hint = LedgerHint(d.Bucket), Note = LedgerNote(d.Bucket,month), Estimated = d.Bucket.IsEstimate,
                OtherUsd = d.Bucket.OtherUsd is { } other ? month ? MonthTotal(other) : other.WeekCost : 0,
                Total = month ? MonthTotal(d.Bucket) : d.Bucket.WeekCost,
            };
            foreach (var s in series) p.Daily.Add(s.Value);
            var all = d.Bucket.ModelBreakdown(month, p.Total).ToList();
            var topModels = all.Count > 4 ? all.Take(3).ToList() : all;
            var palette = d.Palette;
            var shades = MacUI.Shades;
            for (int r = 0; r < topModels.Count; r++)
            {
                var mc = palette[Math.Min(r, 3)];
                p.Models.Add((topModels[r].Key, topModels[r].Value));
                p.ModelRows.Add((topModels[r].Key, topModels[r].Value, mc.C1, mc.C2, shades[Math.Min(r, 3)]));
            }
            if (all.Count > 4)
            {
                var rest = all.Skip(3).ToList();
                var mc = palette[3];
                p.Models.Add((Sk.Tr($"其他 {rest.Count} 个", $"{rest.Count} others"), rest.Sum(x => x.Value)));
                p.ModelRows.Add((Sk.Tr($"其他 {rest.Count} 个", $"{rest.Count} others"), rest.Sum(x => x.Value), mc.C1, mc.C2, 0.18));
            }
            data.Providers.Add(p);
        }
        data.Summary = SpendSummary.Sum(defs.Where(d => Wants(d.Key)).Select(d => d.Bucket),
            b => month ? MonthTotal(b) : b.WeekCost);
        if (reference is not null)
        {
            for (int i = 0; i < reference.Count; i++)
            {
                data.Labels.Add(reference[i].Label);
                double total = 0;
                foreach (var p in data.ChartProviders) if (i < p.Daily.Count) total += p.Daily[i];
                data.DayTotals.Add(total);
            }
        }
        return data;
    }

    private List<(string Label, double Value, bool Today)> BdSeries(UsageBucket bucket, bool month)
    {
        var list = new List<(string, double, bool)>();
        if (!month)
        {
            var wd = new[] { "日", "一", "二", "三", "四", "五", "六" };
            for (int d = 0; d < 7; d++)
            {
                DateTime day = DateTime.Today.AddDays(d - 6);
                list.Add((d == 6 ? Sk.Tr("今天","Today") : Sk.Tr(wd[(int)day.DayOfWeek],
                    day.ToString("ddd",CultureInfo.InvariantCulture)), bucket.Last7[d], d == 6));
            }
            return list;
        }
        var start = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        int totalDays = (DateTime.Today - start).Days + 1;
        var map = bucket.Currency == "USD" ? bucket.GeminiDayCosts : bucket.DayCosts;
        for (int idx = 0; idx < totalDays; idx++)
        {
            var day = start.AddDays(idx);
            string lbl;
            if (idx == totalDays - 1) lbl = Sk.Tr("今天","Today");
            else lbl = ((day.Day == 1 || day.Day % 5 == 0) && totalDays - 1 - idx >= 3) ? day.Day.ToString(CultureInfo.InvariantCulture) : "";
            list.Add((lbl, map.TryGetValue(day, out var cost) ? (double)cost : 0, idx == totalDays - 1));
        }
        return list;
    }

    /// <summary>原版 BoardSpendTotal：大积木（≥400×400）走 CostRingHero，否则 compactBody。</summary>
    private UIElement BdCostOverview(BoardWidget w, double W, double H, Palette p, bool cardSurface)
    {
        var cfg = w.Config;
        var uf = (FontFamily)FindResource("UsageFont");
        var ink = new SolidColorBrush(p.Text);
        var ink2 = new SolidColorBrush(p.Text2);
        var data = BdCostDataFor(cfg);
        if (!data.Providers.Any(v => v.Available))
            return BdPlainCard(W,H, BdText(data.Summary.CountsTokens ? Sk.Tr("暂无本机记录","No local records") :
                Sk.Tr("暂无账本数据", "No ledger data"), MacUI.CostRow, FontWeights.Normal, ink2, uf), cardSurface);
        string periodName = data.Month ? Sk.Tr("本月", "This month") : Sk.Tr("近 7 天", "Last 7 days");
        if (data.Summary.CountsTokens) periodName += " · Token";
        if (data.Providers.Any(v=>v.Estimated) && !data.Summary.Mixed) periodName += Sk.Tr(" · 估算", " · est.");
        var lead = data.ChartProviders.Where(pv => pv.Total > 0).OrderByDescending(pv => pv.Total).FirstOrDefault();
        Brush leadBrush = lead is null ? ink : NumberBrush(lead.C1, lead.C2, p.IsLight);
        bool large = W >= 400 && H >= 400 && data.Providers.Count > 0;
        bool ringStyle = string.Equals(AppSettings.CostStyle, "ring", StringComparison.OrdinalIgnoreCase);

        if (large && !ringStyle && !data.Summary.Mixed && data.Providers.Count == 3)
        {
            var ctx = BoardChartContext(data, p, uf);
            var hero = new Grid { Margin = new Thickness(40, 32, 40, 32) };
            if (AppSettings.CostStyle == "rank") RenderRankHero(ctx, hero);
            else RenderTrendHero(ctx, hero);
            var design = new Grid { Width = 464, Height = 480, Children = { hero } };
            return BdPlainCard(W, H, new Viewbox { Child = design, Stretch = Stretch.Uniform }, cardSurface);
        }

        if (large && cfg.ShowRing && (ringStyle || data.Summary.Mixed))
        {
            // CostRingHero：464×480 里半径 160、线宽 44，按积木尺寸等比缩放（scale ≤ 1.25）。
            double scale = Math.Min(1.25, Math.Min(W / MacUI.SpendHeroWidth, H / 480.0));
            double radius = MacUI.SpendRadius * scale;
            double line = MacUI.SpendLine * scale;
            double frame = radius * 2 + line;
            var host = new Grid { Width = W, Height = H };
            host.Children.Add(BdCostTotalRing(data.ChartProviders, radius, line, frame, p));
            var stack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Width = 250 * scale,
            };
            double size = (data.Summary.Mixed ? 64 : MacUI.CostTotal) * scale;
            var numTb = BdText(data.Summary.Mixed ? Money(data.Total,data.Summary.Currency) : SpendHero(data.Summary,data.Total), size, FontWeights.Bold, leadBrush, uf);
            if (data.Summary.CountsTokens) numTb.ToolTip = TokenHint(data.Total);
            numTb.TextAlignment = TextAlignment.Center;
            numTb.HorizontalAlignment = HorizontalAlignment.Center;
            BdShrinkToFit(numTb, 250 * scale, size * 0.6);
            if (!data.Summary.Mixed)
                MarkChart(numTb,"total/"+w.Id,(double)data.Total,
                    value=>numTb.Text=SpendHero(data.Summary,(decimal)value));
            stack.Children.Add(numTb);
            var periodTb = BdText(periodName, 26 * scale, FontWeights.Normal, ink2, uf);
            periodTb.TextAlignment = TextAlignment.Center;
            periodTb.HorizontalAlignment = HorizontalAlignment.Center;
            periodTb.Margin = new Thickness(0, 2 * scale, 0, 0);
            stack.Children.Add(periodTb);
            if (data.Summary.Mixed)
            {
                var other = BdText((data.Providers.Any(x=>x.Estimated) ? Sk.Tr("折算约 ", "Est. ") : Sk.Tr("另计 ", "Plus ")) + Money(data.Summary.Dollars, "USD"), 26 * scale, FontWeights.SemiBold, ink, uf);
                other.TextAlignment = TextAlignment.Center;
                BdShrinkToFit(other, 225 * scale, 16 * scale);
                stack.Children.Add(other);
            }
            host.Children.Add(stack);
            return BdPlainCard(W, H, host, cardSurface);
        }

        // compactBody
        double diameter = Math.Min(300, Math.Min(W * 0.68, H * 0.70));
        bool ringShown = cfg.ShowRing && diameter >= 116 && data.Providers.Count > 0;
        var root = new Grid { Width = W, Height = H };
        if (ringShown)
        {
            double line = Math.Min(36, diameter * 0.13);
            root.Children.Add(BdCostTotalRing(data.ChartProviders, diameter / 2, line, diameter, p));
        }
        var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        double boxW = ringShown ? diameter * 0.89 : W;
        double avail = Math.Max(10, boxW - 32); // padding(.horizontal, compactInset=16)
        string symbol = data.Summary.Symbol;
        double moneySize = data.Summary.Mixed ? Math.Min(54, diameter * 0.22) : Math.Min(80, Math.Max(44, diameter * 0.30));
        var moneyTb = BdCostMoneyText(symbol, data.Total, moneySize, leadBrush, uf);
        BdShrinkMoney(moneyTb, symbol, SpendDigits(data.Total,symbol), moneySize, avail, 0.55);
        if (data.Summary.CountsTokens) moneyTb.ToolTip = TokenHint(data.Total);
        if (moneyTb.Inlines.LastInline is Run digits)
            MarkChart(moneyTb,"total/"+w.Id,(double)data.Total,
                value=>digits.Text=SpendDigits((decimal)value,symbol));
        st.Children.Add(moneyTb);
        var pTb = BdText(periodName, 24, FontWeights.Normal, ink2, uf);
        pTb.HorizontalAlignment = HorizontalAlignment.Center;
        BdShrinkToFit(pTb, avail, 24 * 0.75);
        pTb.Margin = new Thickness(0, 5, 0, 0);
        st.Children.Add(pTb);
        if (data.Summary.Mixed)
        {
            var other = BdText((data.Providers.Any(x=>x.Estimated) ? Sk.Tr("折算约 ", "Est. ") : Sk.Tr("另计 ", "Plus ")) + Money(data.Summary.Dollars, "USD"), 22, FontWeights.Normal, ink, uf);
            other.HorizontalAlignment = HorizontalAlignment.Center;
            BdShrinkToFit(other, avail, 14);
            st.Children.Add(other);
        }
        root.Children.Add(st);
        return BdPlainCard(W, H, root, cardSurface);
    }

    /// <summary>积木自带卡片底：原版只会叠 Panel() 背景，不给内容加内边距。</summary>
    private Border BdPlainCard(double W, double H, UIElement content, bool cardSurface)
        => cardSurface
            ? new PanelSurface { Width = W, Height = H, Style = (Style)FindResource("Card"), Padding = new Thickness(0), Child = content }
            : new Border { Width = W, Height = H, Padding = new Thickness(0), Child = content, Background = Brushes.Transparent };

    /// <summary>原版 CostTotalRing：track ink(0.06)，圆头分段（段间 gapF=(line+10)/(2πr)），上浅下深来源渐变 + 光晕；单家画满圈。</summary>
    private UIElement BdCostTotalRing(List<BdCostProvider> providers, double radius, double line, double frame, Palette p)
    {
        var host = new Grid { Width = frame, Height = frame, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        byte inkA = (byte)Math.Round(255 * 0.06 * p.InkScale);
        host.Children.Add(new Ellipse
        {
            Width = frame, Height = frame, StrokeThickness = line, IsHitTestVisible = false,
            Stroke = new SolidColorBrush(Color.FromArgb(inkA, p.Ink.R, p.Ink.G, p.Ink.B)),
        });
        var act = providers.Where(pv => pv.Total > 0).ToList();
        if (act.Count == 0) return host;
        double blur = 27.0 * line / 44.0;
        if (act.Count == 1)
        {
            var pv = act[0];
            var circle=new Ellipse
            {
                Width = frame, Height = frame, StrokeThickness = line, IsHitTestVisible = false,
                Stroke = Gradient(pv.C2, pv.C1, new Point(0, 0), new Point(0, 1)),
                Effect = new DropShadowEffect { Color = pv.C1, Opacity = 0.4, BlurRadius = blur, ShadowDepth = 0 },
            };
            host.Children.Add(circle);
            MarkChart(circle,"single-ring",1,progress =>
            {
                if (progress>=1) { circle.Clip=null; return; }
                var midpoint = new Point(frame/2,frame/2);
                var cut = ArcFigure(midpoint,frame,-90,Math.Max(.001,progress*360));
                cut.Segments.Add(new LineSegment(midpoint,true));
                cut.IsClosed = true;
                circle.Clip = new PathGeometry(new[] {cut});
            });
            return host;
        }
        double total = Math.Max(0.0001, act.Sum(pv => (double)pv.Total));
        double gapF = (line + 10.0) / (2 * Math.PI * radius);
        double usable = 1 - gapF * act.Count;
        var raw = act.Select(pv => Math.Max(0.001, usable * (double)pv.Total / total)).ToArray();
        double k = usable / Math.Max(raw.Sum(), 0.0001);
        var center = new Point(frame / 2, frame / 2);
        double prefix = 0;
        for (int j = 0; j < act.Count; j++)
        {
            var pv = act[j];
            double start = gapF / 2 + prefix + gapF * j;
            double len = raw[j] * k;
            prefix += len;
            var geo = new PathGeometry(new[] { ArcFigure(center, radius, -90 + start * 360, len * 360) });
            geo.Freeze();
            var arc = new ArcVisual
            {
                Geometry = geo, Stroke = SpendSegmentBrush(pv.C2, pv.C1, frame), StrokeThickness = line,
                Width = frame, Height = frame, IsHitTestVisible = false,
                Effect = new DropShadowEffect { Color = pv.C1, Opacity = 0.4, BlurRadius = blur, ShadowDepth = 0 },
            };
            host.Children.Add(arc);
            DrawArc(arc,center,radius,-90+start*360,len*360,"total-arc/"+j);
        }
        return host;
    }

    /// <summary>原版 costMoney：币种符号小一号（0.6×、半粗），数字本身粗。</summary>
    private TextBlock BdCostMoneyText(string symbol, decimal value, double size, Brush fg, FontFamily uf)
    {
        var tb = new TextBlock
        {
            FontFamily = uf, Foreground = fg, FontWeight = FontWeights.Bold,
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.None,
        };
        tb.Inlines.Add(new Run(symbol) { FontSize = Math.Round(size * 0.6), FontWeight = FontWeights.SemiBold });
        tb.Inlines.Add(new Run(SpendDigits(value,symbol)) { FontSize = size, FontWeight = FontWeights.Bold });
        return tb;
    }

    // Measure both labels in the actual font. Preserve space for the name by
    // shrinking the money runs together before letting a long name truncate.
    private static void FitSpendHeader(TextBlock name, TextBlock money, double width, double minName)
    {
        var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
        name.TextTrimming = TextTrimming.None;
        name.Measure(free);
        money.Measure(free);
        double nameWidth = name.DesiredSize.Width - name.Margin.Left - name.Margin.Right;
        double reserve = Math.Min(width * 0.64, nameWidth * minName / name.FontSize + 4);
        double scale = Math.Clamp((width - reserve) / Math.Max(1, money.DesiredSize.Width), 0.5, 1);
        if (scale < 1)
        {
            foreach (var run in money.Inlines.OfType<Run>()) run.FontSize *= scale;
            money.Measure(free);
        }
        var available = Math.Max(10, width - money.DesiredSize.Width - 3);
        name.FontSize *= Math.Clamp(available / Math.Max(1, nameWidth), 0.5, 1);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
    }

    private static void BdShrinkMoney(TextBlock tb, string symbol, string number, double size, double maxWidth, double minFactor)
    {
        if (tb.Inlines.Count < 2 || maxWidth <= 1) return;
        double em = 0.62 * (symbol.Length * 0.6 + number.Length);
        double fit = maxWidth / Math.Max(0.3, em);
        double fs = Math.Min(size, Math.Max(size * minFactor, fit));
        if (fs >= size) return;
        if (tb.Inlines.FirstInline is Run r0) r0.FontSize = Math.Round(fs * 0.6);
        if (tb.Inlines.LastInline is Run r1) r1.FontSize = fs;
    }

    /// <summary>原版 BoardSpendDetail（BoardDataWidgets.swift:279）：高积木默认 columns → CostRingColumns（三家各一列，
    /// 模型渐变胶囊、按平台各自每日柱），小积木走 compactBody；排行/趋势暂沿用旧实现。</summary>
    private UIElement BdCostDetail(BoardWidget w, double W, double H, Palette p, bool cardSurface)
    {
        var cfg = w.Config;
        var uf = (FontFamily)FindResource("UsageFont");
        var data = BdCostDataFor(cfg);
        WidgetCostStyle style;
        if (cfg.Style is { } sv) style = sv;
        else if (string.Equals(AppSettings.CostStyle, "rank", StringComparison.OrdinalIgnoreCase)) style = WidgetCostStyle.ranking;
        else if (string.Equals(AppSettings.CostStyle, "trend", StringComparison.OrdinalIgnoreCase)) style = WidgetCostStyle.trend;
        else style = WidgetCostStyle.columns;
        if (data.Summary.Mixed) style = WidgetCostStyle.columns;
        bool fullRank = style == WidgetCostStyle.ranking && H >= 478 && W >= 1100;
        bool fullTrend = style == WidgetCostStyle.trend && H >= 400 && W >=
            (data.Month ? data.Labels.Count * 24 + 56 : data.Labels.Count * 176 + 64);
        if (data.Providers.Count == 3 && (fullRank || fullTrend))
        {
            var ctx = BoardChartContext(data, p, uf);
            var plot = new Grid { Width = W, Height = 480 };
            if (fullRank) RenderRankLanes(ctx, plot, W);
            else RenderTrendChart(ctx, plot);
            return BdPlainCard(W, H, new Viewbox { Child = plot, Stretch = Stretch.Uniform }, cardSurface);
        }
        if (style is WidgetCostStyle.ranking or WidgetCostStyle.trend)
            return BdCostDetailLegacy(w, W, H, p, cardSurface, data, style);
        bool tall = H >= 400 && data.Providers.Count > 0;
        if (tall && style == WidgetCostStyle.columns && W >= 1100)
            return BdPlainCard(W, H, BdCostRingColumns(data, W, H, p, uf), cardSurface);
        return BdPlainCard(W, H, BdCostCompactColumns(data, style, W, H, p, uf), cardSurface);
    }

    private CostCtx BoardChartContext(BdCostData data, Palette p, FontFamily font)
    {
        var providers = data.Providers;
        return CreateCostContext(p, font, new SolidColorBrush(p.Text), new SolidColorBrush(p.Text2),
            new SolidColorBrush(p.Text3), SpendBuckets(), providers.Select(v => v.Name).ToArray(),
            providers.Select(v => v.C1).ToArray(), providers.Select(v => v.C2).ToArray(),
            MacUI.Shades, providers.Select(v => v.Total).ToArray(), data.Total, data.Month);
    }

    /// <summary>原版 CostRingColumns（CostLayouts.swift:72）：三家并排，中间 1px T.ink(0.07) 分隔线。</summary>
    private UIElement BdCostRingColumns(BdCostData data, double W, double H, Palette p, FontFamily uf)
    {
        var grid = new Grid { Width = W, Height = H, ClipToBounds = true };
        var list = data.Providers.Take(3).ToList();
        for (int i = 0; i < list.Count; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        double colW = W / Math.Max(1, list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            var col = BdCostColumn(list[i], data, colW, H, p, uf);
            Grid.SetColumn(col, i);
            grid.Children.Add(col);
            if (i > 0)
            {
                var sep = new Rectangle { Width = 1, Fill = Bd2Ink(p, 0.07), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch };
                Grid.SetColumn(sep, i);
                grid.Children.Add(sep);
            }
        }
        return grid;
    }

    /// <summary>原版 CostColumn（CostLayouts.swift:119）：名字 32 heavy + 金额 bigNumber 64（币种符号 0.6×），
    /// 最多 4 行模型（渐变胶囊 8×26、名次深浅 1/.58/.32/.18，行高 40），每天柱（宽 30/本月 9、高 max(9/10, 120v/mx)、
    /// 非今天 0.5、今天发光），日期行高 30；整列 padding 上 30、左右 38、下 26。</summary>
    private UIElement BdCostColumn(BdCostProvider pv, BdCostData data, double colW, double H, Palette p, FontFamily uf)
    {
        var ink = new SolidColorBrush(p.Text);
        var ink2 = new SolidColorBrush(p.Text2);
        var ink3 = new SolidColorBrush(p.Text3);
        bool zero = pv.Total <= 0;
        double innerW = Math.Max(20, colW - 2*MacUI.SpendSide);
        double innerH = Math.Max(20, H - MacUI.SpendTop - MacUI.SpendBottom);
        var col = new Grid { Width = innerW, Height = innerH };
        col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(68) });
        col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new Grid { Height = 68 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var nm = BdText(pv.Name, MacUI.Provider, FontWeights.Bold, zero ? ink2 : ink, uf);
        nm.VerticalAlignment = VerticalAlignment.Bottom;
        nm.Margin = new Thickness(0, 0, 12, 4);
        var money = BdCostMoneyText(MoneySymbol(pv.Currency), pv.Total, MacUI.BigNumber, zero ? ink3 : NumberBrush(pv.C1, pv.C2, p.IsLight), uf);
        if (!pv.Available) { money.Text = "—"; money.FontSize = 42; }
        head.ToolTip = data.Summary.CountsTokens && pv.Available ? TokenHint(pv.Total) : (pv.Hint + "\n" + pv.Note).Trim();
        money.VerticalAlignment = VerticalAlignment.Bottom;
        money.Margin = new Thickness(0, 0, 0, -4);
        Grid.SetColumn(money, 1);
        head.Children.Add(nm);
        head.Children.Add(money);
        FitSpendHeader(nm, money, innerW - 12, 24);
        Grid.SetRow(head, 0);
        col.Children.Add(head);

        var models = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        if (zero)
        {
            var none = BdText(pv.Available ? Sk.Tr("这段时间没用", "No use in this period") : pv.Hint, MacUI.CostRow, FontWeights.Normal, ink3, uf);
            none.MinHeight = 40;
            none.VerticalAlignment = VerticalAlignment.Center;
            models.Children.Add(none);
        }
        else
        {
            foreach (var m in pv.ModelRows.Take(4))
            {
                models.Children.Add(BuildSpendModelRow(m.Name, MoneyRun(pv.Currency, m.Value),
                    (m.C1,m.C2), m.Shade, uf, ink, ink2, innerW));
            }
        }
        if (pv.Note.Length > 0 && models.Children.Count < 4)
        {
            var note = BdText(pv.Note,22,FontWeights.Normal,ink2,uf);
            BdShrinkToFit(note, innerW, 16);
            note.Margin = new Thickness(0, 7, 0, 0);
            models.Children.Add(note);
        }
        Grid.SetRow(models, 1);
        col.Children.Add(models);

        AddCostBars(col, pv, data, innerW, p, uf);
        return new Border { Width = colW, Height = H, Padding = new Thickness(MacUI.SpendSide, MacUI.SpendTop, MacUI.SpendSide, MacUI.SpendBottom), ClipToBounds = true, Child = col };
    }

    private void AddCostBars(Grid col, BdCostProvider pv, BdCostData data, double innerW, Palette p, FontFamily uf)
    {
        Brush ink = new SolidColorBrush(p.Text), ink3 = new SolidColorBrush(p.Text3);
        bool zero = pv.Total <= 0;
        int count = pv.Daily.Count;
        bool many = data.Many;
        var bars = new Grid { Height = 120, VerticalAlignment = VerticalAlignment.Bottom };
        if (count > 0)
        {
            double mx = Math.Max(pv.Daily.Max(), 0.0001);
            double barW = many ? 9 : 30;
            double barR = many ? 4.5 : 10;
            for (int i = 0; i < count; i++)
            {
                bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                bool today = i == count - 1;
                Border bar;
                if (zero)
                {
                    bar = new Border { Width = barW, Height = 10, CornerRadius = new CornerRadius(5), Background = Bd2Ink(p, 0.12) };
                }
                else
                {
                    double h = Math.Max(many ? 9 : 10, 120.0 * (pv.Daily[i] / mx));
                    bar = new Border
                    {
                        Width = barW, Height = h, CornerRadius = new CornerRadius(barR),
                        Background = Gradient(pv.C2, pv.C1, new Point(0, 0), new Point(0, 1)),
                        Opacity = today ? 1 : 0.5,
                    };
                    if (today) bar.Effect = new DropShadowEffect { Color = pv.C1, Opacity = 0.5, BlurRadius = 27, ShadowDepth = 0 };
                }
                bar.ToolTip=data.Summary.CountsTokens ? TokenHint((decimal)pv.Daily[i]) : Money((decimal)pv.Daily[i],pv.Currency);
                if (!zero) GrowBar(bar,i);
                bar.HorizontalAlignment = HorizontalAlignment.Center;
                bar.VerticalAlignment = VerticalAlignment.Bottom;
                Grid.SetColumn(bar, i);
                bars.Children.Add(bar);
            }
        }
        Grid.SetRow(bars, 2);
        col.Children.Add(bars);

        if (data.Labels.Count > 0 && !zero)
        {
            var labels = SpendAxis(data.Labels, innerW, 0, 8, uf, ink, ink3);
            Grid.SetRow(labels, 3);
            col.Children.Add(labels);
        }
    }

    // Keep the labels centred under the real bar positions. On narrow monthly
    // charts today's label may span several slots, so place it first.
    private static Canvas SpendAxis(List<string> labels, double width, double gap, double top,
        FontFamily font, Brush ink, Brush secondary)
    {
        var canvas = new Canvas { Height = 30, Margin = new Thickness(0, top, 0, 0) };
        double slot = (width + gap) / labels.Count;
        double edge = width;
        var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
        for (int i = labels.Count - 1; i >= 0; i--)
        {
            if (labels[i].Length == 0) continue;
            bool today = i == labels.Count - 1;
            var text = new TextBlock
            {
                Text = labels[i], FontFamily = font, FontSize = 24,
                FontWeight = today ? FontWeights.Bold : FontWeights.Normal,
                Foreground = today ? ink : secondary, TextWrapping = TextWrapping.NoWrap,
            };
            text.Measure(free);
            double available = labels.Count > 10 ? Math.Min(width, 3 * slot) : slot - 2;
            if (text.DesiredSize.Width > available)
            {
                text.FontSize *= Math.Clamp(available / text.DesiredSize.Width, .66, 1);
                text.Measure(free);
            }
            double size = text.DesiredSize.Width;
            double left = Math.Clamp((i + .5) * slot - (size + gap) * .5, 0, Math.Max(0, width - size));
            if (left + size > edge) continue;
            Canvas.SetLeft(text, left);
            canvas.Children.Add(text);
            edge = left - 2;
        }
        return canvas;
    }

    /// <summary>原版 BoardSpendDetail.compactBody（columns / bars 分支）：窄/矮积木的紧凑版。</summary>
    private UIElement BdCostCompactColumns(BdCostData data, WidgetCostStyle style, double W, double H, Palette p, FontFamily uf)
    {
        var ink = new SolidColorBrush(p.Text);
        var ink2 = new SolidColorBrush(p.Text2);
        double pad = H < 225 ? 16 : 24;
        double cw = Math.Max(10, W - pad * 2), ch = Math.Max(10, H - pad * 2);
        var root = new Grid { Width = W, Height = H };
        var inner = new Grid { Margin = new Thickness(pad), Width = cw, Height = ch };
        root.Children.Add(inner);
        if (data.Providers.Count == 0)
        {
            var none = BdText(Sk.Tr("暂无用量明细", "No usage data"), 24, FontWeights.Normal, ink2, uf);
            none.HorizontalAlignment = HorizontalAlignment.Center;
            none.VerticalAlignment = VerticalAlignment.Center;
            inner.Children.Add(none);
            return root;
        }
        bool compact = style == WidgetCostStyle.bars || H < 225;
        if (compact)
        {
            inner.Children.Add(BdCostBars(data, cw, ch, p, uf, ch >= 130, false));
            return root;
        }
        bool wide = W >= 625;
        var shown = data.Providers.Take(3).ToList();
        var colHost = wide ? new StackPanel { Orientation = Orientation.Horizontal } : new StackPanel();
        for (int i = 0; i < shown.Count; i++)
        {
            var pv = shown[i];
            var col = new StackPanel();
            if (wide)
            {
                col.Width = Math.Max(40, (cw - 20 * (shown.Count - 1)) / Math.Max(1, shown.Count));
                if (i > 0) col.Margin = new Thickness(20, 0, 0, 0);
            }
            else if (i > 0) col.Margin = new Thickness(0, 12, 0, 0);
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var nt = BdText(pv.Name, 28, FontWeights.Bold, ink, uf);
            nt.VerticalAlignment = VerticalAlignment.Center;

            var rt = BdCostMoneyText(MoneySymbol(pv.Currency), pv.Total, 34, pv.Total <= 0 ? new SolidColorBrush(p.Text3) : NumberBrush(pv.C1, pv.C2, p.IsLight), uf);
            if (!pv.Available) rt.Text = "—";
            head.ToolTip = data.Summary.CountsTokens && pv.Available ? TokenHint(pv.Total) : (pv.Hint + "\n" + pv.Note).Trim();
            rt.Margin = new Thickness(2, 0, 0, 0);
            rt.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(rt, 1);
            head.Children.Add(nt);
            if (wide && col.Width < 280)
            {
                head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetColumnSpan(nt, 2);
                Grid.SetColumn(rt, 0);
                Grid.SetRow(rt, 1);
                Grid.SetColumnSpan(rt, 2);
                nt.FontSize = 24;
                nt.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                nt.FontSize *= Math.Min(1, (col.Width - 3) / Math.Max(1, nt.DesiredSize.Width));
            }
            else FitSpendHeader(nt, rt, (wide ? col.Width : cw) - 6, 19);
            head.Children.Add(rt);
            col.Children.Add(head);
            if (wide && H >= 360)
            {
                // Allow two lines on tall cards, one on short cards. Always reserve
                // enough space for the amount, all four models and the chart.
                bool twoLines = ch >= 390;
                double size = col.Width < 240 ? 20 : 24;
                double rowHeight = twoLines ? 2 * Math.Ceiling(size * 1.2) : Math.Ceiling(size * 1.2);
                foreach (var m in pv.ModelRows.Take(4))
                {
                    var mr = new Grid { Margin = new Thickness(0, 6, 0, 0), Height = rowHeight };
                    mr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    mr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var mn = BdText(m.Name, size, FontWeights.Normal, ink2, uf);
                    var mv = BdText(MoneyRun(pv.Currency, m.Value), size, FontWeights.SemiBold, ink, uf, false);
                    mv.Margin = new Thickness(6, 0, 0, 0);
                    mv.VerticalAlignment = VerticalAlignment.Top;
                    mr.ToolTip = m.Name + "   " + mv.Text;
                    var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
                    mv.Measure(free);
                    mv.FontSize *= Math.Clamp(col.Width * .57 / mv.DesiredSize.Width, .70, 1);
                    mv.Measure(free);
                    mn.Measure(free);
                    mn.FontSize *= Math.Clamp((col.Width - mv.DesiredSize.Width - 2) / Math.Max(1,mn.DesiredSize.Width), .76, 1);
                    if (twoLines)
                    {
                        mn.TextWrapping = TextWrapping.Wrap;
                        mn.LineHeight = rowHeight / 2;
                        mn.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                    }
                    Grid.SetColumn(mv, 1);
                    mr.Children.Add(mn);
                    mr.Children.Add(mv);
                    col.Children.Add(mr);
                }
            }
            colHost.Children.Add(col);
        }
        colHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double colsH = colHost.DesiredSize.Height;
        var grid = new Grid { Width = cw, Height = ch };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(colHost, 0);
        grid.Children.Add(colHost);
        double barsH = Math.Max(30, ch - colsH - 12);
        bool showLabels = ch >= 320;
        var bars = BdCostBars(data, cw, barsH, p, uf, showLabels, false);
        if (bars is FrameworkElement bfe) bfe.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetRow(bars, 1);
        grid.Children.Add(bars);
        inner.Children.Add(grid);
        return root;
    }

    /// <summary>原版 BoardSpendDetail.bars（BoardDataWidgets.swift:371）：合并柱（每天所有家合计/堆叠），
    /// 柱宽 min(slot, 42/20)、圆角 12/8、gap 8/3、非今天 0.58 透明；标签元 24（今天粗体）。</summary>
    private UIElement BdCostBars(BdCostData data, double W, double H, Palette p, FontFamily uf, bool showLabels, bool stacked)
    {
        var ink2 = new SolidColorBrush(p.Text2);
        int count = data.Labels.Count;
        var root = new Grid { Width = W, Height = H };
        if (count == 0) return root;
        double gap = data.Many ? 3 : 8;
        double maximum = Math.Max(data.DayTotals.Max(), 0.001);
        double barsH = showLabels ? Math.Max(20, H - 5 - 30) : Math.Max(10, H);
        double slotW = Math.Max(2, (W - (count - 1) * gap) / count);
        double barW = Math.Min(slotW, data.Month ? 20.0 : 42.0);
        double radius = data.Month ? 8 : 12;
        var bars = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        for (int i = 0; i < count; i++)
        {
            bool today = i == count - 1;
            var cell = new Grid { Width = slotW, Height = barsH, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(i == 0 ? 0 : gap, 0, 0, 0) };
            if (stacked)
            {
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Width = barW };
                double sumH = 0;
                foreach (var pv in data.Providers)
                {
                    double v = i < pv.Daily.Count ? pv.Daily[i] : 0;
                    if (v <= 0) continue;
                    double h = barsH * v / maximum;
                    sumH += h;
                    stack.Children.Add(new Border { Height = h, Width = barW, Background = Gradient(pv.C2, pv.C1, new Point(0, 0), new Point(0, 1)) });
                }
                if (sumH > 0)
                {
                    stack.Height = sumH;
                    stack.OpacityMask = RoundedMask(barW, sumH, radius);
                }
                stack.Opacity = today ? 1 : 0.58;
                cell.Children.Add(stack);
            }
            else
            {
                double value = i < data.DayTotals.Count ? data.DayTotals[i] : 0;
                var lead = data.ChartProviders.OrderByDescending(pv => i < pv.Daily.Count ? pv.Daily[i] : 0).FirstOrDefault();
                double h = Math.Max(3, barsH * value / maximum);
                Brush fill = value > 0 && lead is not null ? Gradient(lead.C2, lead.C1, new Point(0, 0), new Point(0, 1)) : Bd2Ink(p, 0.10);
                var bar = new Border
                {
                    Width = barW, Height = h, CornerRadius = new CornerRadius(radius), Background = fill,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                    Opacity = today ? 1 : 0.58,
                };
                cell.Children.Add(bar);
            }
            GrowBar(cell,i);
            bars.Children.Add(cell);
        }
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(barsH) });
        Grid.SetRow(bars, 0);
        root.Children.Add(bars);
        if (showLabels)
        {
            var lblHost = SpendAxis(data.Labels, W, gap, 5, uf, new SolidColorBrush(p.Text), ink2);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(lblHost, 1);
            root.Children.Add(lblHost);
        }
        return root;
    }

    private UIElement BdCostDetailLegacy(BoardWidget w, double W, double H, Palette p, bool cardSurface, BdCostData data, WidgetCostStyle style)
    {
        var uf = (FontFamily)FindResource("UsageFont");
        var ink = new SolidColorBrush(p.Text);
        var ink2 = new SolidColorBrush(p.Text2);
        var ink3 = new SolidColorBrush(p.Text3);
        double k = Math.Clamp(Math.Min(W / 900.0, H / 420.0), 0.5, 1.0);
        var root = new Grid();
        if (data.Providers.Count == 0)
        {
            var none = BdText(Sk.Tr("暂无用量明细", "No usage data"), 24, FontWeights.Normal, ink2, uf);
            none.HorizontalAlignment = HorizontalAlignment.Center;
            none.VerticalAlignment = VerticalAlignment.Center;
            root.Children.Add(none);
            return BdCardOrPlain(w, W, H, p, root, cardSurface);
        }
        bool ranking = style == WidgetCostStyle.ranking && H >= 260;
        bool trend = style == WidgetCostStyle.trend;
        bool barsStyle = style == WidgetCostStyle.bars;
        if (ranking || (H < 225 && !trend))
        {
            // ranking rows: name / total / proportional bar
            double maxTotal = Math.Max(0.001, (double)data.Providers.Max(pv => pv.Total));
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            bool first = true;
            foreach (var pv in data.Providers.OrderByDescending(pv => pv.Total))
            {
                var block = new StackPanel();
                if (!first) block.Margin = new Thickness(0, 12 * k, 0, 0);
                first = false;
                var head = new Grid();
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var nt = BdText(pv.Name, 28 * k, FontWeights.Bold, ink, uf);
                var rt = BdText(Money(pv.Total, pv.Currency), 34 * k, FontWeights.Bold, NumberBrush(pv.C1, pv.C2, p.IsLight), uf);
                Grid.SetColumn(rt, 1);
                head.Children.Add(nt);
                head.Children.Add(rt);
                block.Children.Add(head);
                var barTrack = new Border { Height = 14 * k, CornerRadius = new CornerRadius(7 * k), Background = (Brush)FindResource("InkTrack"), Margin = new Thickness(0, 6 * k, 0, 0) };
                var barFill = new Border
                {
                    Height = 14 * k, CornerRadius = new CornerRadius(7 * k), HorizontalAlignment = HorizontalAlignment.Left,
                    Width = Math.Max(8, W * 0.4 * ((double)pv.Total / maxTotal)),
                    Background = Gradient(pv.C1, pv.C2, new Point(0, 0), new Point(1, 0)),
                };
                var barHost = new Grid();
                barHost.Children.Add(barTrack);
                barHost.Children.Add(barFill);
                block.Children.Add(barHost);
                stack.Children.Add(block);
            }
            return BdCardOrPlain(w, W, H, p, stack, cardSurface);
        }

        // columns + day bars
        var outer = new Grid();
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        bool showLabels = H >= 300 || trend;
        bool tall = H >= 330;
        var cols = new Grid();
        int ncol = data.Providers.Count;
        for (int i = 0; i < ncol; i++) cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < ncol; i++)
        {
            var pv = data.Providers[i];
            var col = new StackPanel { Margin = new Thickness(i == 0 ? 0 : 16 * k, 0, 0, 0) };
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var nt = BdText(pv.Name, 28 * k, FontWeights.Bold, ink, uf);
            var rt = BdText(Money(pv.Total, pv.Currency), 32 * k, FontWeights.Bold, NumberBrush(pv.C1, pv.C2, p.IsLight), uf);
            Grid.SetColumn(rt, 1);
            head.Children.Add(nt);
            head.Children.Add(rt);
            col.Children.Add(head);
            if (tall)
            {
                int shown = 0;
                foreach (var m in pv.Models)
                {
                    if (shown++ >= 3) break;
                    var mr = new Grid { Margin = new Thickness(0, 4 * k, 0, 0) };
                    mr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    mr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var mn = BdText(m.Name, 21 * k, FontWeights.Normal, ink2, uf);
                    var mv = BdText(Money(m.Value, pv.Currency), 21 * k, FontWeights.SemiBold, ink, uf);
                    Grid.SetColumn(mv, 1);
                    mr.Children.Add(mn);
                    mr.Children.Add(mv);
                    col.Children.Add(mr);
                }
            }
            Grid.SetColumn(col, i);
            cols.Children.Add(col);
        }
        Grid.SetRow(cols, 0);
        outer.Children.Add(cols);

        // bars
        int count = data.Labels.Count;
        double max = Math.Max(0.001, data.DayTotals.Max());
        double barsH = Math.Clamp(H - (tall ? 170 : 110) * k - (showLabels ? 30 : 0), 50, 260);
        var barsHost = new StackPanel();
        var colGrid = new Grid { Margin = new Thickness(0, 12 * k, 0, 0), Height = barsH };
        for (int i = 0; i < count; i++) colGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        double barW = Math.Min(trend ? 22 : 26, Math.Max(6, (W / Math.Max(1, count)) * 0.55));
        for (int i = 0; i < count; i++)
        {
            UIElement bar;
            if (trend)
            {
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Width = barW };
                for (int pi = data.Providers.Count - 1; pi >= 0; pi--)
                {
                    var pv = data.Providers[pi];
                    double v = i < pv.Daily.Count ? pv.Daily[i] : 0;
                    if (v <= 0) continue;
                    double h = Math.Max(1, (double)max > 0 ? v / max * barsH : 0);
                    stack.Children.Add(new Border { Height = h, Background = Gradient(pv.C1, pv.C2, new Point(0, 0), new Point(1, 1)) });
                }
                bar = stack;
            }
            else
            {
                double val = i < data.DayTotals.Count ? data.DayTotals[i] : 0;
                var lead = data.Providers.OrderByDescending(pv => i < pv.Daily.Count ? pv.Daily[i] : 0).First();
                bool any = val > 0;
                var rect = new Border
                {
                    Height = Math.Max(3, (double)max > 0 ? val / max * barsH : 0),
                    CornerRadius = new CornerRadius(Math.Min(8, barW / 2)),
                    Background = any ? Gradient(lead.C1, lead.C2, new Point(0, 0), new Point(0, 1)) : (Brush)FindResource("InkTrack"),
                    Opacity = i == count - 1 ? 1.0 : 0.85,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Width = barW,
                };
                bar = rect;
            }
            var cell = new Grid { Height = barsH, VerticalAlignment = VerticalAlignment.Bottom };
            cell.Children.Add(bar);
            GrowBar(cell,i);
            if (bar is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetColumn(cell, i);
            colGrid.Children.Add(cell);
        }
        barsHost.Children.Add(colGrid);
        if (showLabels)
        {
            var labels = new Grid { Margin = new Thickness(0, 4 * k, 0, 0) };
            for (int i = 0; i < count; i++) labels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bool many = count > 16;
            for (int i = 0; i < count; i++)
            {
                bool show = !many || i == 0 || i == count - 1 || (i + 1) % 5 == 0;
                var tb = BdText(show ? data.Labels[i] : "", 20 * k, i == count - 1 ? FontWeights.Bold : FontWeights.Normal, ink2, uf);
                tb.HorizontalAlignment = HorizontalAlignment.Center;
                Grid.SetColumn(tb, i);
                labels.Children.Add(tb);
            }
            barsHost.Children.Add(labels);
        }
        Grid.SetRow(barsHost, 1);
        outer.Children.Add(barsHost);
        outer.RowDefinitions[1].Height = GridLength.Auto;
        root.Children.Add(outer);
        return BdCardOrPlain(w, W, H, p, root, cardSurface);
    }

    // ------------------------------------------------------------ 原版 BoardPageView / MusicPage
    private bool BdTrackPhase() => _studioFixture || !_forceIdle && !string.IsNullOrWhiteSpace(_smtc.Title);

    internal static CoverStyle BdGlobalCover() => AppSettings.CoverStyle == "framed" ? CoverStyle.framed : CoverStyle.fullBleed;

    private static bool BdIsMusicWidget(BoardWidget w) =>
        w.Kind is WidgetKind.musicCover or WidgetKind.musicControls or WidgetKind.musicLyrics;

    /// <summary>原版 GridBoardView 背景：音乐页在放歌 → CoverBackground（封面氛围光）或 AlbumGlow；否则 T.bg + 两团氛围光。</summary>
    private UIElement BdBoardBackground(BoardPage pg, Palette p, BoardCanvas canvas)
    {
        var host = new Grid { Width = canvas.Width, Height = canvas.Height, IsHitTestVisible = false, ClipToBounds = true };
        bool musicTrack = pg.Widgets.Any(BdIsMusicWidget) && BdTrackPhase();
        if (musicTrack)
        {
            var pm = p.ForMusic;
            host.Children.Add(new Rectangle { Fill = new SolidColorBrush(pm.Bg) });
            if (CurrentTint.Enabled && _hasBackdrop && MusicBg.Source is { } bmp)
            {
                var image = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
                host.Children.Add(image);
                if (ReferenceEquals(pg,_boardPage)) FadeGridArtwork(host, image, backdrop:true);
                host.Children.Add(new Rectangle { Fill = CoverShade(pm.IsLight) });
                if (!pm.IsLight)
                {
                    host.Children.Add(new Rectangle
                    {
                        Fill = new LinearGradientBrush(new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(0, 0, 0, 0), 0),
                            new GradientStop(Color.FromArgb(77, 0, 0, 0), 1),
                        }, new Point(0.5, 0.5), new Point(0.5, 1)),
                    });
                    // 原版 additionalShade: T.Board.coverShade = 0.14
                    host.Children.Add(new Rectangle { Fill = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * 0.14), 0, 0, 0)) });
                }
            }
            else if (CurrentTint.Enabled)
            {
                host.Children.Add(BdAlbumGlow(pm, canvas));
            }
        }
        else
        {
            PaintBoardLight(host,p,canvas);
        }
        var finish = new Rectangle { IsHitTestVisible=false };
        finish.SetResourceReference(Shape.FillProperty, musicTrack ? "AlbumFinishBrush" : "PanelFinishBrush");
        host.Children.Add(finish);
        AddDshSurface(host,pg,canvas);
        return host;
    }

    internal static void PaintBoardLight(Grid host,Palette p,BoardCanvas canvas)
    {
        host.Children.Add(new Rectangle { Fill = new SolidColorBrush(p.Bg) });
        var glow=MacUI.Glow(p.Id);
        host.Children.Add(BdRadial(MacUI.WarmColor,glow.Warm,MacUI.WarmCenter,MacUI.WarmRadius,canvas));
        host.Children.Add(BdRadial(MacUI.CoolColor,glow.Cool,MacUI.CoolCenter,MacUI.CoolRadius,canvas));
    }

    private static Rectangle BdRadial(Color c, double alpha, Point center, double radius, BoardCanvas canvas)
    {
        byte A(double op) => (byte)Math.Round(255 * Math.Clamp(op, 0, 1));
        return new Rectangle
        {
            Fill = new RadialGradientBrush
            {
                Center = center,
                GradientOrigin = center,
                RadiusX = radius / canvas.Width,
                RadiusY = radius / canvas.Height,
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(A(alpha), c.R, c.G, c.B), 0),
                    new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1),
                },
            },
        };
    }

    /// <summary>原版 AlbumGlow：T.bg + 两团专辑色光（中心 0.12,0.5）+ 底部压暗。</summary>
    private UIElement BdAlbumGlow(Palette pm, BoardCanvas canvas)
    {
        var host = new Grid { Width = canvas.Width, Height = canvas.Height, IsHitTestVisible = false, ClipToBounds = true };
        host.Children.Add(new Rectangle { Fill = new SolidColorBrush(pm.Bg) });
        var glow = _album?.Glow ?? _accent;
        var glow2 = _album?.Glow2 ?? _accent;
        double strength = AlbumGlowStrength(pm);
        double cx = 0.12, cy = 0.5;
        byte A(double op) => (byte)Math.Round(255 * Math.Clamp(op, 0, 1));
        host.Children.Add(new Rectangle
        {
            Fill = new RadialGradientBrush
            {
                Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy),
                RadiusX = 560.0 / canvas.Width, RadiusY = 560.0 / canvas.Height,
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(A(0.30 * strength), glow.R, glow.G, glow.B), 0),
                    new GradientStop(Color.FromArgb(A(0.08 * strength), glow.R, glow.G, glow.B), 0.5),
                    new GradientStop(Color.FromArgb(0, glow.R, glow.G, glow.B), 1),
                },
            },
        });
        host.Children.Add(new Rectangle
        {
            Fill = new RadialGradientBrush
            {
                Center = new Point(cx - 0.12, cy - 0.42), GradientOrigin = new Point(cx - 0.12, cy - 0.42),
                RadiusX = 520.0 / canvas.Width, RadiusY = 520.0 / canvas.Height,
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(A(0.35 * strength), glow2.R, glow2.G, glow2.B), 0),
                    new GradientStop(Color.FromArgb(0, glow2.R, glow2.G, glow2.B), 1),
                },
            },
        });
        host.Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 0),
                new GradientStop(pm.BottomShade, 1),
            }, new Point(0.5, 0.5), new Point(0.5, 1)),
        });
        return host;
    }

    /// <summary>原版 MusicPage.IdleMusicClock（scale = min(1, canvas.width/1150)）。</summary>
    private UIElement BdIdleMusicClock(BoardCanvas canvas, Palette p)
    {
        double s = Math.Min(1.0, canvas.Width / 1150.0);
        var font = FontFamily;
        var ink = (Brush)FindResource("Ink");
        var ink2 = (Brush)FindResource("Ink2");
        var now = DateTime.Now;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(new TextBlock
        {
            Text = now.ToString("HH:mm"), FontFamily = font, FontSize = 220 * s, FontWeight = FontWeights.Bold,
            Foreground = ink, VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new Rectangle
        {
            Width = 2 * s, Height = 150 * s, Fill = ink, Opacity = 0.14,
            Margin = new Thickness(20 * s, 0, 20 * s, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        col.Children.Add(new TextBlock
        {
            Text = now.Month + "月" + now.Day + "日", FontFamily = font, FontSize = 46 * s, FontWeight = FontWeights.Bold, Foreground = ink,
        });
        col.Children.Add(new TextBlock
        {
            Text = "周" + _dayNames[(int)now.DayOfWeek], FontFamily = font, FontSize = 36 * s, FontWeight = FontWeights.Normal,
            Foreground = ink2, Margin = new Thickness(0, 4 * s, 0, 0),
        });
        row.Children.Add(col);
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(row);
        if (!string.IsNullOrEmpty(_smtc.OtherAppName))
        {
            stack.Children.Add(new TextBlock
            {
                Text = _smtc.OtherAppName, FontFamily = font, FontSize = 24 * s, Foreground = ink2,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18 * s, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = canvas.Width - 48,
            });
        }
        var host = new Grid { Width = canvas.Width, Height = canvas.Height, IsHitTestVisible = false };
        stack.Margin = new Thickness(24 * s);
        host.Children.Add(stack);
        return host;
    }
}
