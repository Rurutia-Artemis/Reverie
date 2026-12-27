using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using ReverieWin.Services;

namespace ReverieWin;

public sealed class ExtraDraft
{
    public string ApiKey = "";
    public string WebCookie = "";
    public string Region = "auto";
    public string BaseUrl = "";
    public string AccessKeyId = "";
}

public partial class SettingsWindow : Window
{
    private SettingsPane _pane = SettingsPane.Account;
    private readonly List<SettingsPane> _order = new();
    private SettingsTheme _t = SettingsTheme.For("night");
    private MainWindow? _host;
    private Grid? _railHost;
    private Border? _deviceCard;
    private TextBlock? _deviceName;
    private TextBlock? _deviceDetail;
    private Ellipse? _deviceDot;

    public MainWindow? Host => _host ??= Application.Current.MainWindow as MainWindow;
    public string ExtraSearch = "";
    public string SelectedExtraProvider = "deepseek";
    public Dictionary<string, ExtraDraft> ExtraDrafts { get; } = new();

    public SettingsWindow()
    {
        InitializeComponent();
        var envPage = Environment.GetEnvironmentVariable("REVERIE_SETTINGS")
            ?? Environment.GetEnvironmentVariable("REVERIE_SETTINGS_PAGE");
        if (!string.IsNullOrWhiteSpace(envPage) && Enum.TryParse<SettingsPane>(envPage, true, out var sp))
            _pane = sp;
        FilterAmbientTabs();
        ThemedFrame.Attach(this);
        // Image raises the same routed event as Window. Rebuilding the gallery
        // in response creates another batch of Images and starves input.
        DpiChanged+=(_,e)=>{
            if (!ReferenceEquals(e.OriginalSource,this) || e.OldDpi.Equals(e.NewDpi) || _pendingDpi) return;
            _pendingDpi=true;
            Dispatcher.InvokeAsync(() => {
                _pendingDpi=false;
                if(IsVisible && _pane==SettingsPane.Studio && _studioSelected==null) RebuildAll();
            },System.Windows.Threading.DispatcherPriority.Background);
        };
        Loaded += (_, _) => LayoutCentered();
        Closed += (_, _) => _wallpaper?.Dispose();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.Alt)
            {
                int i = _order.IndexOf(_pane);
                int next = e.Key == Key.Up ? (i - 1 + _order.Count) % _order.Count : (i + 1) % _order.Count;
                _pane = _order[next];
                RebuildAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                if(_wallpaper?.StopTrial()==true){e.Handled=true;return;}
                if (_pane==SettingsPane.Studio && _studioSelected!=null)
                {
                    _studioSelected=null;
                    RebuildAll();
                    e.Handled=true;
                    return;
                }
                Close();
            }
        };
        RebuildAll();
    }

    private void FilterAmbientTabs()
    {
        _order.Clear();
        _order.AddRange([SettingsPane.Studio,SettingsPane.Appearance,SettingsPane.Wallpaper,SettingsPane.Music,SettingsPane.Daily]);
        if(AppSettings.UsageEnabled)_order.AddRange([SettingsPane.Quota,SettingsPane.Account]);
        _order.Add(SettingsPane.Screen);
        if(!_order.Contains(_pane))_pane=SettingsPane.Appearance;
    }

    internal void RefreshAmbientMode()
    {
        FilterAmbientTabs();
        _studioSelected=null;
        RebuildAll();
    }

    public void OnQuotaUpdated()
    {
        if (!IsVisible) return;
        if (_pane is SettingsPane.Account or SettingsPane.Quota && !IsKeyboardFocusWithin) RebuildAll();
    }

    internal void OnPanelChanged()
    {
        if (!IsVisible) return;
        if (_pane is SettingsPane.Screen or SettingsPane.Wallpaper || (_pane==SettingsPane.Studio && _studioScreen=="connected" && !IsKeyboardFocusWithin))
        {
            RebuildAll();
            return;
        }
        // Do not rebuild editable panes while the user is entering a credential.
        if(ShowWindowMode())return;
        var picked=ScreenLocator.Peek();
        if(_deviceName!=null) _deviceName.Text=picked.HasValue ? ScreenDisplayName(picked.Value.Name) : L("未检测到副屏","No second display");
        if(_deviceDot!=null) _deviceDot.Fill=Sk.Brush(picked.HasValue?_t.Ok:_t.Accent);
        if(_deviceDetail!=null) _deviceDetail.Text=picked is {} m
            ? $"{m.Width}×{m.Height} · {ScreenMeta()}" : L("插上副屏后自动显示","Plug in a second display");
    }

    private string ScreenDisplayName(string name)
    {
#if CALIBRATION
        return L("示例副屏","Sample panel");
#else
        return name;
#endif
    }

    /// <summary>Size the window so its client area is the 1160×760 design, then center it in the work area.</summary>
    private void LayoutCentered()
    {
        var wa = SystemParameters.WorkArea; // already in DIPs
        UpdateLayout();
        double frameW = Math.Max(0, ActualWidth - Card.ActualWidth);
        double frameH = Math.Max(0, ActualHeight - Card.ActualHeight);
        double cw = Math.Min(1160, Math.Max(980, wa.Width - 24));
        double ch = Math.Min(760, Math.Max(640, wa.Height - 24));
        Width = cw + frameW;
        Height = ch + frameH;
        Left = wa.Left + (wa.Width - Width) / 2;
        Top = wa.Top + (wa.Height - Height) / 2;
    }

    private static bool IsInteractive(DependencyObject? d)
    {
        while (d is not null)
        {
            if (d is ButtonBase || d is TextBox || d is PasswordBox || d is SkToggle || d is SkSlider || d is ScrollViewer)
                return true;
            if (d is FrameworkElement fe && fe.Cursor == Cursors.Hand)
                return true;
            try { d = VisualTreeHelper.GetParent(d); }
            catch { d = LogicalTreeHelper.GetParent(d); }
        }
        return false;
    }

    public ExtraDraft DraftFor(string id)
    {
        if (ExtraDrafts.TryGetValue(id, out var d)) return d;
        d = new ExtraDraft();
        if (AppSettings.ExtraCredentials.TryGetValue(id, out var c) && c is not null)
        {
            d.Region = string.IsNullOrWhiteSpace(c.Region) ? "auto" : c.Region;
            d.BaseUrl = c.BaseUrl ?? "";
        }
        ExtraDrafts[id] = d;
        return d;
    }

    public void EnsureExtraSelection()
    {
        if (SettingsPanes.ExtraCatalog.Any(e => e.Id == SelectedExtraProvider)) return;
        SelectedExtraProvider = SettingsPanes.ExtraCatalog[0].Id;
    }

    public void RunOnUi(Action a) => Dispatcher.BeginInvoke(a);

    private string L(string zh, string en) => Sk.L(zh, en);

    // ------------------------------------------------------------ build

    private bool _pendingDpi;
    private SettingsPane? _lastPane;
    private ScrollViewer? _paneScroll;
    internal bool LedgersExpanded { get; set; }
#if CALIBRATION
    internal int RebuildCount;
#endif
    internal void ApplyWindowGlow()
    {
        // Keep the existing visual tree and input capture intact during a drag.
        var surface = SettingsTheme.WindowBrush(_t, AppSettings.GlowStrength);
        if (Content is ThemedFrame frame)
        {
            Card.Background = Brushes.Transparent;
            frame.Background = surface;
        }
        else Card.Background = surface;
    }

    public void RebuildAll()
    {
#if CALIBRATION
        RebuildCount++;
#endif
        _t = SettingsTheme.For(AppSettings.Theme);
        if(_pane!=SettingsPane.Wallpaper)_wallpaper?.Suspend();
        Background = _t.BgBrush;
        ApplyWindowGlow();
        Title = L("Reverie 设置", "Reverie Settings");
        if (Content is ThemedFrame frame) frame.Refresh(_t);

        var root = new Grid();
        ContentHost.Children.Clear();
        ContentHost.Children.Add(root);

        var popupHost = new Grid { IsHitTestVisible = false };
        root.Children.Add(popupHost);

        // main two-column layout (left 32, rail 204, gap 28, right 32)
        var main = new Grid { Margin = new Thickness(32, 0, 32, 0) };
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(204) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(main);

        // rail
        _railHost = BuildRail(popupHost);
        Grid.SetColumn(_railHost, 0);
        main.Children.Add(_railHost);

        // content
        if (_lastPane != _pane)
        {
            _paneScroll = null;
            LedgersExpanded = false;
        }
        var builder = new SkBuilder(_t, RebuildAll) { AttachPopup = p => popupHost.Children.Add(p) };
        var panes = new SettingsPanes(builder, this);
        var paneContent = panes.Build(_pane);
        FrameworkElement content;
        if (_pane is SettingsPane.Studio or SettingsPane.Wallpaper)
        {
            content = new Border { Child = paneContent, Margin = new Thickness(0, 64, 0, 24) };
        }
        else
        {
            // Keep the same viewport through edits and background updates, even
            // when several rebuilds occur before the next layout pass.
            var sv = _paneScroll ??= new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                Margin = new Thickness(-20,0,-20,0),
            };
            if (sv.Parent is Grid previous) previous.Children.Remove(sv);
            paneContent.Margin = new Thickness(22, 64, 22, 24);
            sv.Content = paneContent;
            content = sv;
        }
        Grid.SetColumn(content, 2);
        main.Children.Add(content);
        if (IsLoaded && _lastPane!=null && _lastPane!=_pane) Sk.FadeIn(content,180);
        _lastPane=_pane;

        // language switch (top-right)
        var lang = builder.Segments(
            new[] { ("中文", "zh"), ("EN", "en") }, AppSettings.Language,
            v =>
            {
                if (AppSettings.Language == v) return;
                AppSettings.Language = v;
                AppSettings.Save();
                Host?.ApplyTranslationLive();
                RebuildAll();
            });
        lang.HorizontalAlignment = HorizontalAlignment.Right;
        lang.VerticalAlignment = VerticalAlignment.Top;
        lang.Margin = new Thickness(0, 14, 32, 0);
        root.Children.Add(lang);
    }

    private string PaneTitle(SettingsPane p) => p switch
    {
        SettingsPane.Studio => L("版式工作台", "Layout Studio"),
        SettingsPane.Appearance => L("外观与字体", "Look & Type"),
        SettingsPane.Wallpaper => L("壁纸与轮播", "Wallpapers"),
        SettingsPane.Daily => L("日常与场景","Daily & Scenes"),
        SettingsPane.Music => L("音乐播放", "Music"),
        SettingsPane.Quota => L("额度与消费", "Usage & Spend"),
        SettingsPane.Account => L("账号与接口", "Accounts & APIs"),
        _ => L("屏幕与通用", "Display & System"),
    };

    private string PaneMeta(SettingsPane p) => p switch
    {
        SettingsPane.Studio => AppSettings.Ambient.Enabled?L("自定义","Custom"):
            AppSettings.PageMode switch { "original" => L("原版", "Original"), "dsh" => "DeepSeek", _ => L("双预设", "Both") },
        SettingsPane.Daily => L("积木","Widgets"),
        SettingsPane.Appearance => BackdropTitle(AppSettings.Theme),
        SettingsPane.Wallpaper => AppSettings.Ambient.Enabled ? L("自定义","Custom") : L("经典","Classic"),
        SettingsPane.Music => AppSettings.AllowedSources.Count == 0
            ? L("全部来源", "All")
            : L($"{AppSettings.AllowedSources.Count} 个来源", $"{AppSettings.AllowedSources.Count} apps"),
        SettingsPane.Quota => AppSettings.MonthDefault ? L("本月", "This month") : L("7 天", "7 days"),
        SettingsPane.Account => L($"{3 + AppSettings.EnabledExtraProviders.Count} 家", $"{3 + AppSettings.EnabledExtraProviders.Count}"),
        _ => ScreenMeta(),
    };

    private string BackdropTitle(string id) => id switch
    {
        "night" => L("夜读", "Cocoa"),
        "light" => L("纸白", "Paper"),
        "butter" => L("奶黄", "Butter"),
        "pink" => L("淡粉", "Petal"),
        _ => L("跟随系统", "System"),
    };

    private bool ShowWindowMode()
    {
        if(!AppSettings.Ambient.Windowed)return false;
        if(_deviceName!=null)_deviceName.Text=L("小窗模式","Window mode");
        if(_deviceDetail!=null)_deviceDetail.Text=L("主屏居中","Main display");
        if(_deviceDot!=null)_deviceDot.Fill=Sk.Brush(_t.Ok);
        return true;
    }

    private string ScreenMeta()
    {
        if(AppSettings.Ambient.Windowed)return L("小窗","Window");
        var p = ScreenLocator.Peek();
        bool connected = p is { Device: not null };
        if (!connected) return L("未连接", "Offline");
        return AppSettings.EvictorEnabled ? L("已接管", "Managed") : L("已连接", "Connected");
    }

    private static string IconData(SettingsPane p) => p switch
    {
        SettingsPane.Daily => "M3,3 H15 V16 H3 Z M3,7 H15 M6,1 V5 M12,1 V5 M6,10 H8 M10,10 H12 M6,13 H8",
        SettingsPane.Wallpaper => "M3,2.5 H15 Q17,2.5 17,4.5 V13.5 Q17,15.5 15,15.5 H3 Q1,15.5 1,13.5 V4.5 Q1,2.5 3,2.5 Z M1,13 L6,8 L10,12 L12.5,9.5 L17,14 M13.5,6.5 A1.25,1.25 0 1 1 11,6.5 A1.25,1.25 0 1 1 13.5,6.5",
        SettingsPane.Studio => "M3.2,2 H14.8 A2,2 0 0 1 16.8,4 V14 A2,2 0 0 1 14.8,16 H3.2 A2,2 0 0 1 1.2,14 V4 A2,2 0 0 1 3.2,2 Z M7,2 V16 M7,8 H16.8",
        SettingsPane.Appearance => "M5,9 A4,4 0 1 0 13,9 A4,4 0 1 0 5,9 Z M15.4,9 L17,9 M13.525,13.525 L14.657,14.657 M9,15.4 L9,17 M4.475,13.525 L3.343,14.657 M2.6,9 L1,9 M4.475,4.475 L3.343,3.343 M9,2.6 L9,1 M13.525,4.475 L14.657,3.343",
        SettingsPane.Music => "M7,13 V4 L16,2 V11 M2,14 A2.5,2 0 1 0 7,14 A2.5,2 0 1 0 2,14 Z M11,12 A2.5,2 0 1 0 16,12 A2.5,2 0 1 0 11,12 Z",
        SettingsPane.Quota => "M7.6,1.9 A7.1,7.1 0 1 0 16.1,10.4 H7.6 Z M10.3,1.3 V7.7 H16.7 A7.5,7.5 0 0 0 10.3,1.3 Z",
        SettingsPane.Account => "M6,4.6 A3,3 0 1 0 12,4.6 A3,3 0 1 0 6,4.6 Z M2.7,15.8 Q9,4.8 15.3,15.8 Z",
        _ => "M2,3 H16 A1,1 0 0 1 17,4 V12 A1,1 0 0 1 16,13 H2 A1,1 0 0 1 1,12 V4 A1,1 0 0 1 2,3 Z M9,13 V16 M5,16 H13",
    };

    private Grid BuildRail(Grid popupHost)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // title + items
        var rail=new Grid {Margin=new Thickness(0,58,0,0)};
        var top = new StackPanel { Orientation = Orientation.Vertical };
        rail.Children.Add(top);
        var title = Sk.Tb(L("设置", "Settings"), 26, 700, Sk.Brush(_t.Text));
        title.Height = 40;
        title.Margin = new Thickness(12, 0, 0, 16);
        title.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(title);

        foreach (var p in _order)
        {
            var item = new Grid { Height = 44, Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            bool selected = p == _pane;
            var bg = new Border { CornerRadius = new CornerRadius(22), Background=Brushes.Transparent };
            if(selected)
            {
                var raised=Sk.PanelSurface(_t,22,false);
                raised.Height=44;
                raised.VerticalAlignment=VerticalAlignment.Top;
                raised.Margin=new Thickness(0,58+48*_order.IndexOf(p),0,0);
                rail.Children.Insert(0,raised);
                if(IsLoaded && _lastPane!=null && _lastPane!=p && SystemParameters.ClientAreaAnimation)
                {
                    var shift=new TranslateTransform();
                    raised.RenderTransform=shift;
                    double distance=(_order.IndexOf(_lastPane.Value)-_order.IndexOf(p))*48;
                    shift.BeginAnimation(TranslateTransform.YProperty,
                        new System.Windows.Media.Animation.DoubleAnimation(distance,0,TimeSpan.FromMilliseconds(180))
                        {EasingFunction=new System.Windows.Media.Animation.CubicEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseOut}});
                }
            }
            item.Children.Add(bg);
            var row = new Grid { Margin = new Thickness(12, 0, 14, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new Path
            {
                Data = Geometry.Parse(IconData(p)),
                Stroke = Sk.Brush(selected ? _t.Accent : _t.Text2),
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = Brushes.Transparent,
                SnapsToDevicePixels = false,
            };
            var iconHost = new Canvas { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            iconHost.Children.Add(icon);
            Canvas.SetLeft(icon, 0);
            Canvas.SetTop(icon, 0);
            row.Children.Add(iconHost);
            var label = Sk.Tb(PaneTitle(p), 15, selected ? 700 : 640, Sk.Brush(_t.Text));
            label.Margin = new Thickness(0, 0, 0, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextWrapping = TextWrapping.NoWrap;
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            var meta = Sk.Tb(PaneMeta(p), 13, 480, Sk.Brush(_t.Text3));
            meta.VerticalAlignment = VerticalAlignment.Center;
            meta.Margin = new Thickness(6, 0, 0, 0);
            meta.TextWrapping = TextWrapping.NoWrap;
            // ViewThatFits: when label + meta do not fit, the meta is hidden and the label stays whole.
            label.Measure(new Size(double.PositiveInfinity, 44));
            meta.Measure(new Size(double.PositiveInfinity, 44));
            double railAvail = 204 - 26 - 18 - 12;
            if (label.DesiredSize.Width + 6 + meta.DesiredSize.Width > railAvail) meta.Visibility = Visibility.Collapsed;
            Grid.SetColumn(meta, 2);
            row.Children.Add(meta);
            item.Children.Add(row);
            item.MouseEnter += (_, _) => { if (!selected) bg.Background = Sk.Alpha(_t.Text, 0.045); };
            item.MouseLeave += (_, _) => { if (!selected) bg.Background = Brushes.Transparent; };
            var tab=new Button { Content=item, Template=SkBuilder.SkButtonEmpty(), Cursor=Cursors.Hand,
                HorizontalContentAlignment=HorizontalAlignment.Stretch, VerticalContentAlignment=VerticalAlignment.Stretch };
            System.Windows.Automation.AutomationProperties.SetName(tab,PaneTitle(p));
            tab.Click += (_, e) =>
            {
                e.Handled = true;
                if (_pane == p) return;
                _pane = p;
                RebuildAll();
            };
            top.Children.Add(tab);
        }
        grid.Children.Add(rail);

        // device card + hint anchored to bottom
        var bottom = new StackPanel { Orientation = Orientation.Vertical };
        var picked = AppSettings.Ambient.Windowed ? null : ScreenLocator.Peek();
        bool connected = picked is { Device: not null };
        var pickedName = picked is { Device: not null } pm ? ScreenDisplayName(pm.Name) : "";
        _deviceCard = new Border
        {
            CornerRadius = new CornerRadius(20),
            Background = Sk.Alpha(_t.Text, 0.045),
            Padding = new Thickness(16, 11, 16, 11),
            Margin = new Thickness(0, 0, 0, 0),
        };
        var cardStack = new StackPanel { Orientation = Orientation.Vertical };
        var cardLine = new StackPanel { Orientation = Orientation.Horizontal };
        _deviceDot = new Ellipse
        {
            Width = 8, Height = 8,
            Fill = Sk.Brush(connected ? _t.Ok : _t.Accent),
            Margin = new Thickness(3, 0, 11, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        cardLine.Children.Add(_deviceDot);
        _deviceName = Sk.Tb(connected ? pickedName : L("未检测到副屏", "No second display"), 13, 640, Sk.Brush(_t.Text));
        cardLine.Children.Add(_deviceName);
        cardStack.Children.Add(cardLine);
        _deviceDetail = Sk.Tb(connected ? $"{picked!.Value.Width}×{picked.Value.Height} · {(AppSettings.EvictorEnabled ? L("已接管", "Managed") : L("已连接", "Connected"))}" : L("插上副屏后自动显示", "Plug in a second display"), 13, 480, Sk.Brush(_t.Text2));
        _deviceDetail.Margin = new Thickness(22, 4, 0, 0);
        cardStack.Children.Add(_deviceDetail);
        ShowWindowMode();
        _deviceCard.Child = cardStack;
        bottom.Children.Add(_deviceCard);
        var hint = Sk.Tb(L("Ctrl+Alt+PgUp/PgDn 翻页", "Ctrl+Alt+PgUp/PgDn"), 13, 480, Sk.Brush(_t.Text3));
        hint.Margin = new Thickness(16, 12, 0, 0);
        bottom.Children.Add(hint);
        var spacerBottom = new Border { Height = 24 };
        bottom.Children.Add(spacerBottom);
        Grid.SetRow(bottom, 3);
        grid.Children.Add(bottom);
        _railHost = grid;
        return grid;
    }

    public void ApplyThemeNow()
    {
        // theme-only refresh without touching inputs
        RebuildAll();
    }

    /// <summary>Off-screen --settings-shot render, including the themed caption.</summary>
    public static void RenderShot(string path, string? page, string? lang = null)
    {
        Sk.LanguageOverride = string.IsNullOrWhiteSpace(lang) ? null : (lang == "en" ? "en" : "zh");
        try
        {
            var w = new SettingsWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                ShowInTaskbar = false,
                Left = -6000,
                Top = -6000,
            };
            if (!string.IsNullOrWhiteSpace(page) && Enum.TryParse<SettingsPane>(page, true, out var sp))
            {
                w._pane = sp;
                w.RebuildAll();
            }
            w.Show();
            w.UpdateLayout();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            w.UpdateLayout();
            var el = (FrameworkElement)w.Content;
            int pw = (int)Math.Round(el.ActualWidth);
            int ph = (int)Math.Round(el.ActualHeight);
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(el);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using (var fs = System.IO.File.Create(path)) enc.Save(fs);
            w.Close();
        }
        finally
        {
            Sk.LanguageOverride = null;
        }
    }
}
