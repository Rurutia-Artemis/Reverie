using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ReverieWin.Services;

namespace ReverieWin;

/// <summary>Settings → 版式工作台 (port of Settings/BoardStudioView.swift + StudioStage.swift).</summary>
public partial class SettingsWindow
{
    private BoardSettings? _studioDraft;
    private readonly List<BoardSettings> _studioUndo = new();
    private readonly List<BoardSettings> _studioRedo = new();
    private string? _studioCoalesce;
    private string _studioScreen = "connected";
    private string? _studioPageId;
    private string? _lastStagePage;
    private string? _studioSelected;
    private string? _studioNotice;
    private string? _galleryPage, _galleryGroup;

    private static BoardSettings StudioApplied() => BoardDocument.Restore() ?? new BoardSettings();

    private (double W, double H) StudioScreenSize()
    {
        if (_studioScreen == "connected")
        {
            if(AppSettings.Ambient.Windowed)return (1920,462);
            var t = ScreenLocator.Peek();
            return t is { Width: > 0, Height: > 0 } m ? (m.Width, m.Height) : (2304, 528);
        }
        switch (_studioScreen)
        {
            case "ultrawide": return (2304, 528);
            case "landscape": return (1280, 720);
            case "square": return (1024, 768);
            case "portrait": return (720, 1280);
            default: return (2304, 528);
        }
    }

    private static string StudioScreenLabel(string screen)
    {
        (double W, double H) s;
        if (screen == "connected")
        {
            if(AppSettings.Ambient.Windowed)return Sk.Tr("小窗模式","Window mode");
            var t = ScreenLocator.Peek();
            s = t is { Width: > 0, Height: > 0 } m ? (m.Width, m.Height) : (2304, 528);
        }
        else
        {
            s = screen switch
            {
                "ultrawide" => (2304, 528),
                "landscape" => (1280, 720),
                "square" => (1024, 768),
                "portrait" => (720, 1280),
                _ => (2304, 528),
            };
        }
        string dims = $"{(int)s.W}×{(int)s.H}";
        return screen switch
        {
            "connected" => (AppSettings.Language == "en" ? "Current " : "当前副屏 ") + dims,
            "ultrawide" => (AppSettings.Language == "en" ? "Ultrawide " : "带鱼 ") + dims,
            "landscape" => "16:9 · " + dims,
            "square" => "4:3 · " + dims,
            "portrait" => "9:16 · " + dims,
            _ => dims,
        };
    }

    private void StudioEdit(BoardSettings next, string? coalesce = null)
    {
        if (_studioDraft is null || next.Same(_studioDraft)) return;
        if (coalesce is null || coalesce != _studioCoalesce || _studioUndo.Count == 0)
        {
            _studioUndo.Add(_studioDraft.Clone());
            if (_studioUndo.Count > 40) _studioUndo.RemoveAt(0);
        }
        _studioCoalesce = coalesce;
        _studioDraft = next;
        _studioRedo.Clear();
        _studioNotice = null;
    }

    private void StudioSaveLayout(BoardLayout layout, BoardProfile profile, string? coalesce = null)
    {
        if (_studioDraft is null) return;
        var next = _studioDraft.Clone();
        next.Save(layout, profile);
        StudioEdit(next, coalesce);
    }

    private void StudioUndo()
    {
        if (_studioDraft is null || _studioUndo.Count == 0) return;
        _studioCoalesce = null;
        var prev = _studioUndo[^1];
        _studioUndo.RemoveAt(_studioUndo.Count - 1);
        _studioRedo.Add(_studioDraft);
        _studioDraft = prev;
        _studioSelected = null;
        RebuildAll();
    }

    private void StudioRedo()
    {
        if (_studioDraft is null || _studioRedo.Count == 0) return;
        _studioCoalesce = null;
        var next = _studioRedo[^1];
        _studioRedo.RemoveAt(_studioRedo.Count - 1);
        _studioUndo.Add(_studioDraft);
        _studioDraft = next;
        _studioSelected = null;
        RebuildAll();
    }

    private static BoardWidget? StudioSelectedWidget(BoardPage page, string? id) =>
        id is null ? null : page.Widgets.FirstOrDefault(w => w.Id == id);

    private GridSlot? StudioFirstFreeSlot(MagneticGrid grid, List<BoardWidget> widgets, WidgetKind kind)
    {
        if (StudioPlacement.HasTiers(kind))
            return grid.Nearest(StudioPlacement.Medium(grid,kind),widgets)
                ?? grid.Nearest(new GridSlot { ColSpan=1, RowSpan=1 },widgets);
        (int cs, int rs) = kind switch
        {
            WidgetKind.cooToday or WidgetKind.dshAccount or WidgetKind.dshToday or WidgetKind.dshBalance => (4, 1),
            WidgetKind.dshTrend or WidgetKind.dshBudget or WidgetKind.dshModels => (4, 2),
            WidgetKind.cooWhale or WidgetKind.cooDragon or WidgetKind.cooGemini or WidgetKind.cooHistory => (5, 2),
            WidgetKind.statusOverview => (2, 1),
            WidgetKind.clock => (2, 1),
            WidgetKind.wallpaper => (5, 2),
            WidgetKind.musicCover => (4, 2),
            WidgetKind.musicControls => (5, 2),
            WidgetKind.musicLyrics => (4, 2),
            WidgetKind.quotaProvider => (5, 2),
            WidgetKind.costOverview => (4, 2),
            WidgetKind.costDetail => (5, 2),
            _ => (2, 1),
        };
        for (int c = cs; c >= 1; c--)
        for (int r = rs; r >= 1; r--)
        for (int row = 0; row + r <= grid.Rows; row++)
        for (int col = 0; col + c <= grid.Columns; col++)
        {
            var slot = new GridSlot { Col = col, Row = row, ColSpan = c, RowSpan = r };
            if (grid.CanPlace(slot, widgets)) return slot;
        }
        return null;
    }

    public FrameworkElement BuildStudioPane()
    {
        var applied = StudioApplied();
        _studioDraft ??= applied.Clone();
        var b = new SkBuilder(_t, RebuildAll);
        var draft = _studioDraft;
        var (pw, ph) = StudioScreenSize();
        var canvas = BoardCanvas.FromScreen(pw, ph);
        var profile = canvas.Profile;
        var layout = draft.EditLayout(profile);
        if (layout.Pages.Count == 0) layout.Pages.Add(new BoardPage { Role = BoardPageRole.mixed, Source = "shared" });
        // Keep the full draft, including the pages the current mode cannot display.
        // Stage edits and undo/redo always address the original page by its ID.
        bool usage = AppSettings.UsageEnabled;
        var visible = Enumerable.Range(0, layout.Pages.Count)
            .Where(i => !AmbientPlan.IsSpecial(layout.Pages[i]) && (usage || !AmbientPlan.IsUsage(layout.Pages[i])))
            .ToList();
        bool dirty = !draft.Same(applied);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        root.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        root.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});

        // ---- toolbar
        var bar = new Grid {Height=36, Margin = new Thickness(0, 0, 0, 16) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var preset = b.Segments(
            new[] { (L("分页", "Pages"), "auto"), (L("一屏混搭", "All in one"), "allInOne") },
            BoardSettings.Key(draft.PresetValue), v =>
            {
                var next = draft.Clone();
                next.PresetValue = v == "allInOne" ? BoardPreset.allInOne : BoardPreset.auto;
                StudioEdit(next);
                _studioPageId = null; _studioSelected = null;
                RebuildAll();
            });
        bool showPresets = usage || draft.PresetValue == BoardPreset.allInOne ||
            draft.PresetDrafts?.ContainsKey(BoardSettings.Key(BoardPreset.allInOne)) == true;
        if (showPresets) bar.Children.Add(preset);
        var tools = b.HStack(8,
            b.IconButton("M6,2 L1.5,6.5 L6,11 M1.5,6.5 H10 A4,4 0 0 1 10,14.5 H8", L("撤销", "Undo"), StudioUndo),
            b.IconButton("M10,2 L14.5,6.5 L10,11 M14.5,6.5 H6 A4,4 0 0 0 6,14.5 H8", L("重做", "Redo"), StudioRedo),
            b.Button(L("恢复默认", "Restore defaults"), () =>
            {
                var next = draft.Clone();
                if (!next.EditLayout(profile).Same(WindowsPages.DefaultLayout(next.PresetValue, profile)))
                    next.Save(null, profile);
                StudioEdit(next);
                _studioSelected = null;
                RebuildAll();
            }, enabled: !layout.Same(WindowsPages.DefaultLayout(draft.PresetValue, profile))),
            b.Button(L("放弃", "Discard"), () =>
            {
                StudioEdit(applied);
                _studioSelected = null;
                _studioPageId = null;
                RebuildAll();
            }, enabled: dirty),
            b.Button(dirty ? L("应用到副屏", "Apply to display") : L("✓  已同步", "✓  In sync"), () =>
            {
                if (BoardDocument.Save(draft)) { Host?.ReloadBoardFromSettings(); _studioUndo.Clear(); _studioRedo.Clear(); }
                else MessageBox.Show(this, L("保存失败，草稿已保留。请检查设置文件和磁盘空间。", "Could not save. Your draft is kept. Check settings and disk space."), "Reverie");
                RebuildAll();
            }, tone: SkTone.Primary, enabled: dirty));
        tools.Children[0].IsEnabled=_studioUndo.Count>0;
        tools.Children[1].IsEnabled=_studioRedo.Count>0;
        tools.Children[0].Opacity=tools.Children[0].IsEnabled?1:.45;
        tools.Children[1].Opacity=tools.Children[1].IsEnabled?1:.45;
        if (!usage) tools.Children[2].Visibility = Visibility.Collapsed;
        tools.Children[3].Visibility=dirty?Visibility.Visible:Visibility.Collapsed;
        Grid.SetColumn(tools, 2);
        bar.Children.Add(tools);
        FrameworkElement toolbar = bar;
        if (AppSettings.Ambient.Enabled)
        {
            var hint = b.Text(L("应用新页后，在「壁纸与轮播 → 轮播」里选择要显示的页面。",
                "Choose saved pages in Wallpapers → Rotation."),
                13, 480, Sk.Brush(_t.Text2), wrap: true);
            if (!showPresets)
            {
                Grid.SetColumn(hint, 1);
                hint.Margin = new Thickness(0, 0, 12, 0);
                hint.VerticalAlignment = VerticalAlignment.Center;
                bar.Height = double.NaN;
                bar.MinHeight = 36;
                bar.Children.Add(hint);
            }
            else
            {
                bar.Margin = new Thickness(0, 0, 0, 6);
                hint.Margin = new Thickness(0, 0, 0, 10);
                toolbar = new StackPanel { Children = { bar, hint } };
            }
        }
        root.Children.Add(toolbar);

        // ---- stage group
        var groupInner = new StackPanel { Orientation = Orientation.Vertical };
        var head = new Grid { Margin = new Thickness(16, 14, 16, 0) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var screenChoices = new List<(string Label, string Value)>
        {
            (StudioScreenLabel("connected"), "connected"),
            (StudioScreenLabel("ultrawide"), "ultrawide"),
            (StudioScreenLabel("landscape"), "landscape"),
            (StudioScreenLabel("square"), "square"),
            (StudioScreenLabel("portrait"), "portrait"),
        };
        head.Children.Add(b.Choice(L("模拟屏幕", "Preview screen"), screenChoices, _studioScreen, v =>
        {
            _studioScreen = v;
            _studioSelected = null;
            RebuildAll();
        },display:L("模拟  ·  ","Preview  ·  ")+StudioScreenLabel(_studioScreen)));
        void AddPage(string source)
        {
            if (layout.Pages.Count >= BoardDocument.MaxPages) return;
            var next = draft.Clone();
            var lay = next.EditLayout(profile);
            var np = new BoardPage { Role = BoardPageRole.mixed, Source = source };
            lay.Pages.Add(np);
            next.Save(lay, profile);
            StudioEdit(next);
            _studioPageId = np.Id;
            _studioSelected = null;
            RebuildAll();
        }
        if (visible.Count == 0)
        {
            // The old dashboard may consist entirely of usage widgets. Leave it intact.
            _studioPageId = _studioSelected = null;
            bool canAdd = layout.Pages.Count < BoardDocument.MaxPages;
            var add = b.Button(L("新建自定义页", "New custom page"), () => AddPage("shared"), enabled: canAdd);
            Grid.SetColumn(add, 2);
            head.Children.Add(add);
            groupInner.Children.Add(head);
            var empty = b.Text(canAdd
                ? L("当前版式没有可编辑的桌搭页。可新建一页，原有版式会保留。", "No editable pages here. Create a page to keep your existing layout intact.")
                : L("当前版式已满，暂无可编辑的桌搭页。", "This layout is full and has no editable pages."),
                14, 480, Sk.Brush(_t.Text2), wrap: true);
            empty.Margin = new Thickness(16, 24, 16, 24);
            groupInner.Children.Add(empty);
            var emptyGroup = b.Group(groupInner);
            Grid.SetRow(emptyGroup, 1);
            root.Children.Add(emptyGroup);
            return root;
        }
        int index = layout.Index(_studioPageId, BoardPageRole.music);
        if (!visible.Contains(index)) index = visible[0];
        var page = layout.Pages[index];
        _studioPageId = page.Id;
        var selected = StudioSelectedWidget(page, _studioSelected);
        if (selected is null) _studioSelected = null;
        string Tab(int i) => usage ? layout.Pages[i].TabTitle(i)
            : layout.Pages[i].Role == BoardPageRole.music ? L("音乐", "Music") : L($"自定义 {i + 1}", $"Custom {i + 1}");
        var pageChoices = visible.Select(i => (Tab(i), i.ToString(CultureInfo.InvariantCulture))).ToList();
        void PickPage(string v)
        {
            if (!int.TryParse(v,out var pi) || !visible.Contains(pi)) return;
            _studioPageId = layout.Pages[pi].Id;
            _studioSelected = null; _studioNotice=null;
            RebuildAll();
        }
        var current = index.ToString(CultureInfo.InvariantCulture);
        FrameworkElement pageHolder = b.Segments(pageChoices,current,PickPage,compact:pageChoices.Count>=5);
        pageHolder.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        if(pageChoices.Count>5 || pageHolder.DesiredSize.Width>334)
            pageHolder=b.Choice(L("选择页面","Select page"),pageChoices,current,PickPage);
        Grid.SetColumn(pageHolder,1);
        pageHolder.HorizontalAlignment=HorizontalAlignment.Right;
        pageHolder.Margin=new Thickness(0,0,8,0);
        pageHolder.VerticalAlignment=VerticalAlignment.Center;
        head.Children.Add(pageHolder);
        var actions = b.HStack(8,
            b.IconButton("M8,1.5 V14.5 M1.5,8 H14.5", L("新页","Add page"), () =>
                AddPage(!usage ? "shared" : page.Source is "dsh" or "coo" ? page.Source : "original")),
            StudioPageMenuButton(b, draft, profile, layout, page));
        if(actions.Children[0] is Button plus)
        {
            plus.IsEnabled=layout.Pages.Count < BoardDocument.MaxPages;
            if(!plus.IsEnabled)plus.Opacity=.45;
            plus.ToolTip=L("新页","Add page");
            System.Windows.Automation.AutomationProperties.SetName(plus,plus.ToolTip.ToString());
        }
        Grid.SetColumn(actions, 2);
        head.Children.Add(actions);
        groupInner.Children.Add(head);

        // ---- stage canvas
        var overlay = new Canvas { IsHitTestVisible=false };
        var stage = BuildStudioStage(b, layout, canvas, page, selected, profile, overlay,
            out var interaction, out var previewOpacity);
        stage.Margin = new Thickness(16, 12, 16, 0);
        if (IsLoaded && _lastStagePage!=null && _lastStagePage!=page.Id) Sk.FadeIn(stage);
        _lastStagePage=page.Id;
        groupInner.Children.Add(stage);

        // ---- readout
        var read = new Grid { Margin = new Thickness(20, 9, 20, 12) };
        read.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        read.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        string info = _studioNotice is not null
            ? "ⓘ " + _studioNotice
            : selected is not null
                ? $"{selected.StudioTitle} · {selected.StudioSize}"
                : L("点画面里的积木来编辑 · 从积木盒拖一块进来", "Click a widget to edit · drag one in from the box below");
        var infoTb = b.Text(info, 13, _studioNotice is not null || selected is not null ? 640 : 480,
            _studioNotice is not null || selected is not null ? Sk.Brush(_t.AccentText) : Sk.Brush(_t.Text2));
        read.Children.Add(infoTb);
        var gridTb = b.Text($"{layout.Grid.Columns} × {layout.Grid.Rows} " + L("磁吸网格", "snap grid"), 13, 480, Sk.Brush(_t.Text3));
        Grid.SetColumn(gridTb, 1);
        read.Children.Add(gridTb);
        groupInner.Children.Add(read);
        var group = b.Group(groupInner);
        Grid.SetRow(group,1);
        root.Children.Add(group);
        var tray = new ScrollViewer {
            VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            Content = selected is null ? null : new Border {Padding=new Thickness(20,16,20,16),
                Child=BuildStudioInspector(b,draft,profile,layout,page,selected,previewOpacity)}
        };
        var boxSurface=Sk.PanelSurface(_t,20,true);
        boxSurface.Opacity=(100-AppSettings.WidgetBoxTransparency)/100d;
        var console=b.Group(selected is null ? BuildStudioBox(b,draft,profile,layout,page,boxSurface,interaction) : tray,backdrop:boxSurface);
        if(!usage && selected is null)console.VerticalAlignment=VerticalAlignment.Top;
        console.Margin = new Thickness(0,16,0,0);
        Grid.SetRow(console,2);
        root.Children.Add(console);
        Grid.SetRowSpan(overlay,3);
        root.Children.Add(overlay);
        return root;
    }

    private Button StudioPageMenuButton(SkBuilder b, BoardSettings draft, BoardProfile profile, BoardLayout layout, BoardPage page)
    {
        var btn = b.Button("•••", () => { },padding:0,width:32);
        bool usage = AppSettings.UsageEnabled;
        btn.ToolTip = usage ? L("页面与分享", "Page & sharing") : L("页面选项", "Page options");
        System.Windows.Automation.AutomationProperties.SetName(btn,btn.ToolTip.ToString());
        var menu = new ContextMenu();
        void Add(string text, Action act, bool enabled = true)
        {
            var mi = new MenuItem { Header = text, IsEnabled = enabled };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }
        if (usage && page.Role == BoardPageRole.mixed && page.Id != "mixed")
        {
            void Choose(string source)
            {
                var next = draft.Clone();
                var lay = next.EditLayout(profile);
                lay.Pages[lay.Index(page.Id,page.Role)].Source = source;
                next.Save(lay,profile);
                StudioEdit(next);
                RebuildAll();
            }
            Add(L("本页合计 · DeepSeek 总账", "Page totals · DeepSeek"), () => Choose("dsh"), page.Source != "dsh");
            Add(L("本页合计 · Coo", "Page totals · Coo"), () => Choose("coo"), page.Source != "coo");
            Add(L("本页合计 · 订阅", "Page totals · Plans"), () => Choose("original"), page.Source != "original");
        }
        foreach(var template in WindowsPages.DefaultLayout(BoardPreset.auto,profile).Pages.Where(pg => usage && pg.Source is "dsh" or "coo" or "original"))
        {
            if (layout.Pages.Any(pg => pg.Id == template.Id)) continue;
            Add(L("添加 · ","Add · ") + template.TitleAt(0), () =>
            {
                var next = draft.Clone();
                var lay = next.EditLayout(profile);
                lay.Pages.Add(template.Clone());
                next.Save(lay,profile);
                StudioEdit(next);
                _studioPageId = template.Id;
                _studioSelected = null;
                RebuildAll();
            },layout.Pages.Count < BoardDocument.MaxPages);
        }
        Add(L("重置本页", "Reset page"), () =>
        {
            var next = draft.Clone();
            var lay = next.EditLayout(profile);
            var official = WindowsPages.DefaultLayout(next.PresetValue, profile);
            int i = lay.Index(page.Id, page.Role);
            int j = official.Pages.FindIndex(pg=>pg.Id==page.Id);
            if (i >= 0 && i < lay.Pages.Count && j >= 0 && j < official.Pages.Count)
            {
                lay.Pages[i] = official.Pages[j].Clone();
                lay.Pages[i].Id = page.Id;
                next.Save(lay, profile);
                StudioEdit(next);
                _studioSelected = null;
                RebuildAll();
            }
        }, WindowsPages.DefaultLayout(draft.PresetValue,profile).Pages.Any(p=>p.Id==page.Id && (usage || !AmbientPlan.IsUsage(p))));
        if (usage && draft.HasShelved(profile))
            Add(L("换用升级前另一套版式", "Use other pre-update layout"), () =>
            {
                var next = draft.Clone();
                if (!next.SwapShelved(profile)) return;
                StudioEdit(next);
                _studioSelected = null;
                RebuildAll();
            });
        void CopyLayout()
        {
            var code = draft.Code();
            if (code is null || BoardDocument.ParseShareCode(code) is null)
            {
                _studioNotice = L("版式太大，无法复制。", "Layout too large to share.");
                RebuildAll();
                return;
            }
            try
            {
                Clipboard.SetText(code);
                _studioNotice = L("已复制版式码", "Layout code copied");
            }
            catch { _studioNotice = null; }
            RebuildAll();
        }
        // Layout codes represent the whole document, including hidden pages.
        if (usage)
        {
            Add(L("复制版式码", "Copy layout code"), CopyLayout);
            Add(L("导入版式码", "Import layout code"), StudioImportDialog);
        }
        Add(L("删除本页", "Delete page"), () =>
        {
            if (layout.Pages.Count <= 1) return;
            var next = draft.Clone();
            var lay = next.EditLayout(profile);
            int i = lay.Index(page.Id, page.Role);
            if (lay.Pages.Count <= 1) return;
            lay.Pages.RemoveAt(i);
            next.Save(lay, profile);
            StudioEdit(next);
            _studioPageId = null; _studioSelected = null;
            RebuildAll();
        }, enabled: layout.Pages.Count > 1 && (usage || page.Role != BoardPageRole.music));
        btn.Click += (_, _) => { menu.PlacementTarget = btn; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; };
        return btn;
    }

    /// <summary>Port of BoardStudioView.importPanel (Swift sheet): paste a layout code and import it into the draft.</summary>
    private void StudioImportDialog()
    {
        var dlg = new Window
        {
            Title = L("导入版式码", "Import layout code"),
            Width = 460, Height = 340, ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.SingleBorderWindow,
            Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Sk.Brush(_t.PanelTop),
            ShowInTaskbar = false,
        };
        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Sk.Tb(L("导入版式码", "Import layout code"), 17, 640, Sk.Brush(_t.Text)));
        var box = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 130,
            Margin = new Thickness(0, 14, 0, 0), FontFamily = new FontFamily(Sk.UiFontName),
            FontSize = 13, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Padding = new Thickness(10), BorderThickness = new Thickness(1),
            BorderBrush = Sk.Alpha(_t.Text, 0.12), Background = Sk.Brush(_t.Bg), Foreground = Sk.Brush(_t.Text),
        };
        root.Children.Add(box);
        var err = Sk.Tb(L("版式码无效，草稿没有改动。", "Invalid layout code. Draft unchanged."), 13, 480, Sk.Brush(_t.Danger));
        err.Margin = new Thickness(0, 8, 0, 0);
        err.Visibility = Visibility.Collapsed;
        root.Children.Add(err);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button
        {
            Content = L("取消", "Cancel"), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(14, 6, 14, 6),
            Background = Sk.Brush(_t.PanelTop), Foreground = Sk.Brush(_t.Text),
            BorderBrush = Sk.Alpha(_t.Text, 0.14), BorderThickness = new Thickness(1), Cursor = Cursors.Hand,
        };
        cancel.Click += (_, _) => dlg.Close();
        var ok = new Button
        {
            Content = L("导入到草稿", "Import to draft"), Padding = new Thickness(14, 6, 14, 6),
            Background = Sk.Brush(_t.Accent), Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = Cursors.Hand,
        };
        ok.Click += (_, _) =>
        {
            var parsed = BoardDocument.ParseShareCode(box.Text.Trim());
            if (parsed is null) { err.Visibility = Visibility.Visible; return; }
            StudioEdit(parsed);
            _studioSelected = null;
            _studioPageId = null;
            dlg.Close();
            RebuildAll();
        };
        row.Children.Add(cancel);
        row.Children.Add(ok);
        root.Children.Add(row);
        dlg.Content = root;
        if (ThemedFrame.Attach(dlg) is {} frame)
        {
            frame.Background = SettingsTheme.WindowBrush(_t, AppSettings.GlowStrength);
            frame.Refresh(_t);
        }
        dlg.ShowDialog();
    }

    private FrameworkElement BuildStudioStage(SkBuilder b, BoardLayout layout, BoardCanvas canvas, BoardPage page,
        BoardWidget? selected, BoardProfile profile, Canvas overlay, out StudioStage interaction,
        out Action<WidgetConfig>? previewOpacity)
    {
        previewOpacity=null;
        const double pW = 804.0;
        double stageH = Math.Clamp(pW * canvas.Height / canvas.Width,110,190);
        double zoom = Math.Min(pW / canvas.Width, stageH / canvas.Height);
        var engine = new MagneticGridEngine(layout.Grid, canvas.Width, canvas.Height);
        var viewport = new Grid { ClipToBounds = true };
        var host = new Canvas
        {
            Width = canvas.Width * zoom,
            Height = canvas.Height * zoom,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
        };
        var stageBox = new Viewbox { Child=host, Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,
            Margin=new Thickness(12) };
        TextOptions.SetTextFormattingMode(host,TextFormattingMode.Ideal);
        host.UseLayoutRounding=false;
        host.Clip=new RectangleGeometry(new Rect(0,0,host.Width,host.Height),10,10);
        var backdrop=Host?.StudioBackdrop(page,canvas);
        if(backdrop!=null) host.Children.Add(new Viewbox {Width=host.Width, Height=host.Height,IsHitTestVisible=false,
            Child=backdrop,Stretch=Stretch.Fill});
        viewport.Children.Add(stageBox);
        var gestures=interaction=new StudioStage(this,host,overlay,engine,page,zoom);
        host.MouseLeftButtonDown+=(_,e)=>{if (_studioSelected!=null){_studioSelected=null; RebuildAll();} e.Handled=true;};

        // background grid hints
        if (engine.Cell.W > 0 && engine.Cell.H > 0)
        {
            for (int r = 0; r < layout.Grid.Rows; r++)
            for (int c = 0; c < layout.Grid.Columns; c++)
            {
                var slot = new GridSlot { Col = c, Row = r, ColSpan = 1, RowSpan = 1 };
                if (!layout.Grid.CanPlace(slot,page.Widgets)) continue;
                var fr = engine.Frame(slot);
                var cell = new Rectangle
                {
                    Width = fr.Width * zoom, Height = fr.Height * zoom,
                    RadiusX = 4, RadiusY = 4,
                    Stroke = Sk.Alpha(_t.Text, 0.06), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 2, 3 },
                    Fill = Brushes.Transparent, IsHitTestVisible = selected==null, Cursor=Cursors.Hand
                };
                cell.MouseLeftButtonDown+=(_,e)=>{ gestures.Pick(slot); e.Handled=true; };
                cell.MouseEnter+=(_,_)=>cell.Fill=Sk.Alpha(_t.Accent,.09);
                cell.MouseLeave+=(_,_)=>cell.Fill=Brushes.Transparent;
                Canvas.SetLeft(cell, fr.X * zoom);
                Canvas.SetTop(cell, fr.Y * zoom);
                host.Children.Add(cell);
            }
        }

        foreach (var w in page.Widgets)
        {
            var fr = engine.WidgetFrame(w, MainWindow.BdGlobalCover());
            var wv = new Grid
            {
                Width = fr.Width * zoom,
                Height = fr.Height * zoom,
                Background = Brushes.Transparent,
                Tag = w,
            };
            if (Host is not null)
            {
                try
                {
                    var content = Host.RenderStudioWidget(w, fr, page, engine, canvas);
                    if (selected?.Id==w.Id)
                        previewOpacity = cfg =>
                        {
                            MainWindow.SetWidgetOpacity(content,cfg);
                            MainWindow.PreviewSharedCard(backdrop,w.Id,cfg);
                        };
                    if (content is FrameworkElement cfe) { cfe.Width = fr.Width; cfe.Height = fr.Height; }
                    wv.Children.Add(new Viewbox
                    {
                        Child = content, Stretch = Stretch.Fill, IsHitTestVisible = false,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        VerticalAlignment = VerticalAlignment.Stretch,
                        Width = fr.Width * zoom, Height = fr.Height * zoom,
                    });
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
            }
            bool isSel = selected is not null && w.Id == selected.Id;
            if (!isSel && w.Config.Transparency==100)
            {
                // Invisible widgets stay selectable in the editor only.
                wv.Children.Add(new Rectangle { Stroke=Sk.Alpha(_t.Text,.55), StrokeDashArray=new DoubleCollection{4,3},
                    RadiusX=6,RadiusY=6,IsHitTestVisible=false });
                var hint=b.Text(w.StudioTitle+" · 100%",12,560);
                wv.Children.Add(new Viewbox { StretchDirection=StretchDirection.DownOnly,Margin=new Thickness(5),
                    Child=new Border { Background=_t.PanelBrush,CornerRadius=new CornerRadius(9),
                        Padding=new Thickness(8,3,8,3), Child=hint },IsHitTestVisible=false });
            }
            if (isSel)
            {
                wv.Children.Add(new Border
                {
                    BorderBrush=Sk.Alpha(_t.Accent,.16), BorderThickness=new Thickness(4), Margin=new Thickness(-4),
                    CornerRadius=new CornerRadius(10), IsHitTestVisible=false
                });
                wv.Children.Add(new Border
                {
                    BorderBrush = Sk.Brush(_t.Accent), BorderThickness = new Thickness(2),
                    CornerRadius = new CornerRadius(6), IsHitTestVisible = false,
                });
            }
            Canvas.SetLeft(wv, fr.X * zoom);
            Canvas.SetTop(wv, fr.Y * zoom);
            host.Children.Add(wv);

            gestures.AttachWidget(wv,w,profile);
            if (isSel)
            {
                gestures.AttachHandle(wv,w,profile,ResizeAxis.Horizontal,false);
                gestures.AttachHandle(wv,w,profile,ResizeAxis.Vertical,false);
                gestures.AttachHandle(wv,w,profile,ResizeAxis.Horizontal,true);
                gestures.AttachHandle(wv,w,profile,ResizeAxis.Vertical,true);
            }
        }
        return new Border
        {
            Height = stageH + 24,
            CornerRadius = new CornerRadius(12),
            Background = _t.InsetBrush,
            Child = viewport,
        };
    }



    private FrameworkElement BuildStudioInspector(SkBuilder b, BoardSettings draft, BoardProfile profile,
        BoardLayout layout, BoardPage page, BoardWidget w, Action<WidgetConfig>? previewOpacity)
    {
        var cfg = w.Config;
        var sp = new StackPanel { Orientation = Orientation.Vertical };
        var head = new DockPanel { LastChildFill=true,Margin=new Thickness(0,0,0,14) };
        var dimensions=new Border {CornerRadius=new CornerRadius(11),Background=_t.SelectionFill,Padding=new Thickness(8,2,8,2),
            Child=b.Text(L($"{w.Slot.ColSpan} 列 × {w.Slot.RowSpan} 行",w.StudioSize),13,600,Sk.Brush(_t.AccentText))};
        var titles=new StackPanel();
        titles.Children.Add(b.HStack(8,b.Text(w.StudioTitle,16,680),dimensions));
        titles.Children.Add(b.Text(L("拖动换位置，拉四边的手柄改大小","Drag to move · pull an edge to resize"),13,480,Sk.Brush(_t.Text3)));
        var surface=b.Segments(new[]{(L("卡片","Card"),"card"),(L("透明","Clear"),"transparent")},w.Surface.ToString(),v=>
        {
            var next=(_studioDraft??draft).Clone();
            var lay=next.EditLayout(profile);
            var me=lay.Pages[lay.Index(page.Id,page.Role)].Widgets.First(x=>x.Id==w.Id);
            me.Surface=v=="card"?WidgetSurface.card:WidgetSurface.transparent;
            next.Save(lay,profile);
            StudioEdit(next);
            RebuildAll();
        },compact:true);
        var actions=b.HStack(12,b.Text(L("底板","Surface"),13,560,Sk.Brush(_t.Text2)),surface,
            b.Button(L("删除", "Delete"), () =>
            {
                var next = draft.Clone();
                var lay = next.EditLayout(profile);
                var pg = lay.Pages[lay.Index(page.Id, page.Role)];
                pg.Widgets.RemoveAll(x => x.Id == w.Id);
                next.Save(lay, profile);
                StudioEdit(next);
                _studioSelected = null;
                RebuildAll();
            },SkTone.Danger),
            b.IconButton("M3,3 L13,13 M3,13 L13,3",L("完成，回到积木盒","Done, back to widgets"),()=>{_studioSelected=null;RebuildAll();}));
        bool hasSurface = w.Kind is not (WidgetKind.musicCover or WidgetKind.wallpaper);
        if (!hasSurface) actions.Children[0].Visibility=actions.Children[1].Visibility=Visibility.Collapsed;
        FrameworkElement controls=actions;
        if (StudioPlacement.HasTiers(w.Kind))
        {
            var sizeLabel=b.Text(L("大小","Size"),13,560,Sk.Brush(_t.Text2));
            var sizes=b.Segments(new[]{(L("小","S"),"S"),(L("中","M"),"M"),(L("大","L"),"L")},
                StudioPlacement.Tier(layout.Grid,w.Slot)?.ToString()??"", value=>
                {
                    if (!Enum.TryParse<WidgetSize>(value,out var size)) return;
                    var slot=StudioPlacement.Retier(layout.Grid,w,size,page.Widgets);
                    if (slot==null) { NoStudioRoom(); return; }
                    PlaceStudioWidget(profile,page.Id,w.Id,MagneticGrid.DropResult.Place(slot));
                },compact:true);
            controls=b.HStack(10,sizeLabel,sizes,actions);
            head.SizeChanged+=(_,e)=>
            {
                bool labels=e.NewSize.Width>=715;
                sizeLabel.Visibility=actions.Children[0].Visibility=labels ? Visibility.Visible : Visibility.Collapsed;
                dimensions.Visibility=e.NewSize.Width>=625 ? Visibility.Visible : Visibility.Collapsed;
                titles.Children[1].Visibility=labels ? Visibility.Visible : Visibility.Collapsed;
            };
        }
        DockPanel.SetDock(controls,Dock.Right);
        head.Children.Add(controls);
        head.Children.Add(titles);
        sp.Children.Add(head);
        sp.Children.Add(b.Hairline(0));

        void Apply(Action<WidgetConfig> mut, string? coalesce)
        {
            var next = (_studioDraft ?? draft).Clone();
            var lay = next.EditLayout(profile);
            var pg = lay.Pages[lay.Index(page.Id, page.Role)];
            var me = pg.Widgets.FirstOrDefault(x => x.Id == w.Id);
            if (me is null) return;
            mut(me.Config);
            next.Save(lay, profile);
            StudioEdit(next, coalesce);
            RebuildAll();
        }

        sp.Children.Add(WidgetTransparencyControls(b,w,hasSurface,previewOpacity,Apply));
        sp.Children.Add(b.Hairline(0));
        var row = new Grid { Margin = new Thickness(0, 10, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel();
        left.Children.Add(b.Text(L("标题（留空用默认）", "Title (blank = default)"), 12, 560, Sk.Brush(_t.Text2)));
        left.Children.Add(b.Field(L("标题", "Title"), cfg.CustomTitle ?? "", v => Apply(c => c.CustomTitle = string.IsNullOrWhiteSpace(v) ? null : v, "title-" + w.Id)));
        if (w.Kind is WidgetKind.quotaProvider or WidgetKind.dshBalance)
        {
            left.Children.Add(b.Text(w.Kind==WidgetKind.dshBalance ? L("铭牌（默认按量）","Badge (default Metered)") : L("档位铭牌（留空不显示）", "Plan badge (blank = hidden)"), 12, 560, Sk.Brush(_t.Text2)));
            left.Children.Add(b.Field(L("铭牌", "Badge"), cfg.PlanBadge ?? "", v => Apply(c => c.PlanBadge = string.IsNullOrWhiteSpace(v) ? null : v, "badge-" + w.Id)));
        }
        var right = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        right.Children.Add(b.Text(L("对齐", "Alignment"), 12, 560, Sk.Brush(_t.Text2)));
        right.Children.Add(b.Segments(new[]
        {
            (L("左", "Left"), "leading"), (L("中", "Center"), "center"), (L("右", "Right"), "trailing"),
        }, cfg.Align switch { WidgetAlignment.leading => "leading", WidgetAlignment.center => "center", _ => "trailing" }, v =>
        {
            Apply(c => c.Align = v == "center" ? WidgetAlignment.center : v == "trailing" ? WidgetAlignment.trailing : WidgetAlignment.leading, "align-" + w.Id);
        }, compact: true));
        if (w.Kind == WidgetKind.quotaProvider)
        {
            right.Children.Add(b.Text(L("来源", "Provider"), 12, 560, Sk.Brush(_t.Text2)));
            right.Children.Add(b.Choice(L("选择来源", "Select provider"), new[]
            {
                (L("DeepSeek · 账本","DeepSeek · Ledger"), "dsh"), ("Coopanion", "coo"),
                (QuotaProviders.DisplayName("claude"), "claude"), (QuotaProviders.DisplayName("codex"), "codex"),
                (QuotaProviders.DisplayName("antigravity"), "antigravity"), ("DeepSeek · API", "deepseek"),
            }, cfg.Provider, v => Apply(c => c.Provider = v, "provider-" + w.Id)));
        }
        if (w.Kind is WidgetKind.dshModels or WidgetKind.dshTrend or WidgetKind.dshBalance)
        {
            right.Children.Add(b.Text(L("统计周期", "Period"), 12, 560, Sk.Brush(_t.Text2)));
            right.Children.Add(b.Segments(new[] { (L("近 7 天","7 days"),"week"), (L("本月","Month"),"month") },
                cfg.PeriodOverride == BoardCostPeriod.month ? "month" : "week",
                v => Apply(c => c.PeriodOverride = v == "month" ? BoardCostPeriod.month : BoardCostPeriod.week, "period-" + w.Id), compact:true));
        }
        if (w.Kind is WidgetKind.costOverview or WidgetKind.costDetail)
        {
            right.Children.Add(b.Text(L("图表样式", "Chart style"), 12, 560, Sk.Brush(_t.Text2)));
            string curStyle = cfg.Style switch
            {
                WidgetCostStyle.ranking => "ranking", WidgetCostStyle.trend => "trend", WidgetCostStyle.bars => "bars", _ => "columns",
            };
            right.Children.Add(b.Segments(new[]
            {
                (L("分列", "Columns"), "columns"), (L("排行", "Ranking"), "ranking"), (L("趋势", "Trend"), "trend"), (L("柱状", "Bars"), "bars"),
            }, curStyle, v => Apply(c =>
            {
                c.Style = v == "ranking" ? WidgetCostStyle.ranking : v == "trend" ? WidgetCostStyle.trend : v == "bars" ? WidgetCostStyle.bars : WidgetCostStyle.columns;
            }, "style-" + w.Id), compact: true));
        }
        Grid.SetColumn(right, 1);
        row.Children.Add(left);
        row.Children.Add(right);
        sp.Children.Add(row);

        var toggles=b.HStack(8,b.Text(L("显示标题","Show title"),14,560,Sk.Brush(_t.Text2)),
            b.Switch(cfg.ShowTitle,v=>Apply(c=>c.ShowTitle=v,null)));
        toggles.Margin = new Thickness(0, 8, 0, 0);
        sp.Children.Add(toggles);
        if (w.Kind == WidgetKind.dshBalance)
            sp.Children.Add(b.HStack(8,b.Text(L("显示铭牌","Show badge"),14,560,Sk.Brush(_t.Text2)),
                b.Switch(cfg.ShowPlanBadge,v=>Apply(c=>c.ShowPlanBadge=v,null))));
        return sp;
    }

    private readonly Dictionary<WidgetKind,ImageSource> _thumbs=new();
    private string? _thumbStyle;

    private Button StudioTile(SkBuilder b,WidgetKind kind,Action add)
    {
        double dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
        var key=string.Join("|",_t.Id,AppSettings.GlowFinish,AppSettings.GlowStrength,AppSettings.Language,AppSettings.TextColor,AppSettings.CostStyle,dpi,AppSettings.FontWeightAdjust,AppSettings.FontBevel,
            AppSettings.QuotaShowUsed,AppSettings.MusicRight,AppSettings.CoverStyle,AppSettings.Lyrics);
        if (_thumbStyle!=key) { _thumbStyle=key; _thumbs.Clear(); }
        var preview=new Grid { Height=68, IsHitTestVisible=false };
        if (Host is {} main)
        {
            var shot = new Image {SnapsToDevicePixels=true};
            RenderOptions.SetBitmapScalingMode(shot,BitmapScalingMode.HighQuality);
            preview.Children.Add(shot);
            void ShowImage(ImageSource image)
            {
                shot.Width=image.Width;
                shot.Height=image.Height;
                shot.Clip=new RectangleGeometry(new Rect(0,0,image.Width,image.Height),6,6);
                shot.Source=image;
            }
            if (_thumbs.TryGetValue(kind,out var hit)) ShowImage(hit);
            else if (!IsLoaded)
                ShowImage(_thumbs[kind]=main.StudioThumbnail(kind,dpi));
            else
            {
                // Yield between thumbnails so input can preempt the gallery.
                Dispatcher.InvokeAsync(() =>
                {
                    if (!shot.IsLoaded || key!=_thumbStyle) return;
                    if (!_thumbs.TryGetValue(kind,out var image))
                        _thumbs[kind]=image=main.StudioThumbnail(kind,dpi);
                    ShowImage(image);
                },System.Windows.Threading.DispatcherPriority.Background);
            }
        }
        var name=WidgetKinds.Title(kind);
        var label=b.Text(name,13,640);
        label.TextTrimming=TextTrimming.CharacterEllipsis;
        label.Margin=new Thickness(0,0,18,0);
        var plus=new Path {Data=Geometry.Parse("M5,1 V9 M1,5 H9"),
            Width=10,Height=10,StrokeThickness=1.65,Stroke=Sk.Brush(_t.Text3),
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,1,0)};
        plus.HorizontalAlignment=HorizontalAlignment.Right;
        var line=new Grid { Height=15,Margin=new Thickness(2,7,2,0),Children={label,plus} };
        var imageBox = new Viewbox { Child=preview, Stretch=Stretch.Uniform, StretchDirection=StretchDirection.DownOnly };
        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition());
        content.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        Grid.SetRow(line,1);
        content.Children.Add(imageBox);
        content.Children.Add(line);
        var body=new Border {CornerRadius=new CornerRadius(12),Padding=new Thickness(7),
            BorderBrush=Brushes.Transparent,BorderThickness=new Thickness(1),
            Background=_t.Ink06,Child=content};
        var btn = new Button {Margin=new Thickness(5),Template=SkButton.BuildEmptyTemplate(),Content=body,
            Cursor=Cursors.Hand,ToolTip=name,MaxHeight=106};
        System.Windows.Automation.AutomationProperties.SetName(btn,L("添加","Add ")+name);
        void Highlight()
        {
            bool over=btn.IsMouseOver || btn.IsKeyboardFocused;
            body.Background=over ? _t.SelectionFill : _t.Ink06;
            body.BorderBrush=over ? Sk.Alpha(_t.Accent,.5) : Brushes.Transparent;
            plus.Stroke=Sk.Brush(over?_t.Accent:_t.Text3);
        }
        btn.MouseEnter+=(_,_)=>Highlight();btn.MouseLeave+=(_,_)=>Highlight();
        btn.IsKeyboardFocusedChanged+=(_,_)=>Highlight();
        btn.Click+=(_,_)=>add();
        return btn;
    }

    private FrameworkElement BuildStudioBox(SkBuilder b, BoardSettings draft, BoardProfile profile, BoardLayout layout,
        BoardPage page, Grid boxSurface, StudioStage interaction)
    {
        var box = new Grid { Margin=new Thickness(20,12,20,14) };
        box.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        box.RowDefinitions.Add(new RowDefinition {MaxHeight=226});
        var head=new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        var info=b.Text(L("缩略图为示例 · 拖入或点击","Samples · Drag or click"),13,480,Sk.Brush(_t.Text2));
        var boxOpacity=BoxTransparencyControl(b,boxSurface);
        var heading=b.HStack(10,b.Text(L("积木盒","Widgets"),16,680),info,boxOpacity);
        heading.SizeChanged+=(_,e)=>info.Visibility=e.NewSize.Width<455 ? Visibility.Collapsed:Visibility.Visible;
        head.Children.Add(heading);
        box.Children.Add(head);
        var flow = new UniformGrid {Rows=2,Columns=5,Margin=new Thickness(-5,0,-5,-5)};
        Grid.SetRow(flow,1);
        box.Children.Add(flow);
        flow.SizeChanged+=(_,e)=>{int cols=_galleryGroup is "common" or "daily" || e.NewSize.Width>=710 ? 5:4;if(flow.Columns!=cols)flow.Columns=cols;};
        var groups=new[]{(L("通用","General"),"common"),(L("日常","Daily"),"daily"),("DeepSeek","dsh"),("Coo","coo")};
        if(!AppSettings.UsageEnabled)groups=groups[..2];
        if (_galleryPage!=page.Id || _galleryGroup==null)
        {
            _galleryPage=page.Id;
            _galleryGroup=page.Source is "coo" or "dsh" ? page.Source : "common";
        }
        void ShowGroup(string group)
        {
            _galleryGroup=group;
            flow.Columns=group is "common" or "daily" || flow.ActualWidth>=710 ? 5:4;
            bool refocus=head.IsKeyboardFocusWithin;
            if(head.Children.Count>1)head.Children.RemoveAt(1);
            var tabs=b.Segments(groups,group,ShowGroup,compact:true);
            Grid.SetColumn(tabs,1);
            head.Children.Add(tabs);
            var buttons=((StackPanel)tabs.Child).Children;
            for(int i=0;i<groups.Length;i++)
            {
                var button=(Button)buttons[i];
                System.Windows.Automation.AutomationProperties.SetName(button,L("积木分类 ","Widget category ")+groups[i].Item1);
                if(refocus && groups[i].Item2==group)button.Focus();
            }
            flow.Children.Clear();
            foreach(var kind in WidgetKinds.All)
            {
                if(!AppSettings.UsageEnabled && !kind.IsDaily() && !kind.IsMusic() && kind is not (WidgetKind.clock or WidgetKind.wallpaper))continue;
                var kindGroup=kind.IsDaily()?"daily":kind.IsDsh()?"dsh":kind.IsCoo()?"coo":"common";
                if(group!=kindGroup) continue;
                var button=StudioTile(b,kind,()=>AddTile(kind,interaction.ClickSlot(kind)));
                interaction.AttachTile(button,kind,slot=>AddTile(kind,slot));
                flow.Children.Add(button);
            }
        }
        void AddTile(WidgetKind k, GridSlot? slot)
        {
            if (slot == null)
            {
                if (layout.Grid.Nearest(new GridSlot { ColSpan=1, RowSpan=1 },page.Widgets)!=null)
                {
                    NoStudioRoom();
                    return;
                }
                _studioNotice = L("本页已满。请缩小或删除积木，或点右上角「＋」新建页面。", "Page full. Resize or remove a tile, or add a page.");
                RebuildAll();
                return;
            }
            var next = (_studioDraft ?? draft).Clone();
            var lay = next.EditLayout(profile);
            var pg = lay.Pages.Find(p=>p.Id==page.Id);
            if (pg==null || !lay.Grid.CanPlace(slot,pg.Widgets)) { NoStudioRoom(); return; }
            var nw = new BoardWidget
            {
                Id = $"{k}-{slot.Col}-{slot.Row}-{Guid.NewGuid().ToString("N")[..6]}",
                Kind = k, Surface = k.DefaultSurface(), Slot = slot,
                Config = new WidgetConfig { Provider = k == WidgetKind.quotaProvider && page.Source is "dsh" or "coo" ? page.Source : "claude" },
            };
            pg.Widgets.Add(nw);
            next.Save(lay, profile);
            StudioEdit(next);
            _studioSelected = nw.Id;
            RebuildAll();
        }
        if (!groups.Any(g=>g.Item2==_galleryGroup)) _galleryGroup="common";
        ShowGroup(_galleryGroup);
        box.PreviewMouseWheel+=(_,e)=>{
            if(e.Delta==0)return;
            int index=Array.FindIndex(groups,g=>g.Item2==_galleryGroup);
            int next=Math.Clamp(index-Math.Sign(e.Delta),0,groups.Length-1);
            if(next!=index)ShowGroup(groups[next].Item2);
            e.Handled=true;
        };
        return box;
    }
}

/// <summary>Draft resize helper (StudioDraftModel.resizedSlot).</summary>
public static class BoardStudio
{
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
            if (axis == ResizeAxis.Horizontal) slot.ColSpan = value; else slot.RowSpan = value;
            if (fromLeading)
            {
                if (axis == ResizeAxis.Horizontal) slot.Col = end - value; else slot.Row = end - value;
            }
        }
        Set(Math.Max(1, Math.Min(limit, requested)));
        while (!grid.CanPlace(slot, widgets, widget.Id) && (axis == ResizeAxis.Horizontal ? slot.ColSpan : slot.RowSpan) > 1)
            Set((axis == ResizeAxis.Horizontal ? slot.ColSpan : slot.RowSpan) - 1);
        return grid.CanPlace(slot, widgets, widget.Id) ? slot : widget.Slot.Clone();
    }
}
