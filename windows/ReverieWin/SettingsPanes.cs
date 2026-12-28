using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using ReverieWin.Services;

namespace ReverieWin;

/// <summary>Port of SettingsPanes.swift: the five preference panes.</summary>
public sealed partial class SettingsPanes
{
    private readonly SkBuilder _b;
    private readonly SettingsWindow _w;
    private SettingsTheme T => _b.T;
    private string L(string zh, string en) => _b.L(zh, en);

    public SettingsPanes(SkBuilder b, SettingsWindow w) { _b = b; _w = w; }

    public FrameworkElement Build(SettingsPane pane) => pane switch
    {
        SettingsPane.Studio => BuildStudio(),
        SettingsPane.Wallpaper => _w.BuildWallpaperPane(),
        SettingsPane.Music => BuildMusic(),
        SettingsPane.Quota when AppSettings.UsageEnabled => BuildQuota(),
        SettingsPane.Account when AppSettings.UsageEnabled => BuildAccount(),
        SettingsPane.Screen => BuildScreen(),
        SettingsPane.Daily => BuildDaily(),
        _ => BuildAppearance(),
    };

    // ------------------------------------------------------------ Studio (layout board not ported yet)

    private FrameworkElement BuildStudio()
    {
        return _w.BuildStudioPane();
    }

    private FrameworkElement LegacyStudioPlaceholder()
    {
        var sp = new StackPanel { Orientation = Orientation.Vertical };
        // Toolbar row: 三页 / 一屏混搭 (board presets) + undo/redo/reset/synced
        var bar = new Grid();
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var presets = _b.HStack(8,
            _b.Segments(new[] { (L("三页", "Three pages"), "three"), (L("一屏混搭", "Mixed"), "mixed") }, "three", _ => { }, compact: true));
        bar.Children.Add(presets);
        var tools = _b.HStack(8,
            _b.Button(L("恢复原版", "Reset"), () => { }, width: null),
            _b.Button(L("已同步", "Synced"), () => { }, width: null));
        Grid.SetColumn(tools, 1);
        bar.Children.Add(tools);
        sp.Children.Add(bar);

        var stage = _b.Group(new Border
        {
            Height = 330,
            Margin = new Thickness(16),
            CornerRadius = new CornerRadius(14),
            Background = Sk.Brush(T.Inset),
            Child = new TextBlock
            {
                Text = L("版式工作台尚未接入 Windows 版", "Layout Studio is not wired up in the Windows build yet"),
                FontFamily = new FontFamily(Sk.UiFontName),
                FontSize = 15,
                Foreground = Sk.Brush(T.Text2),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        stage.Margin = new Thickness(0);
        sp.Children.Add(stage);

        var hint = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        hint.Children.Add(_b.Text(L("点画面里的积木来编辑 · 拖动换位置 · 拉边上的手柄改大小", "Click a tile to edit · drag to move · drag its handles to resize"), 13, 480, Sk.Brush(T.Text2)));
        var grid = _b.Text(L("17 × 2 磁吸网格", "17 × 2 magnetic grid"), 13, 480, Sk.Brush(T.Text2));
        grid.HorizontalAlignment = HorizontalAlignment.Right;
        hint.Children.Add(grid);
        sp.Children.Add(hint);
        return sp;
    }

    // ------------------------------------------------------------ 外观与字体

    private FrameworkElement BuildAppearance()
    {
        var root = new StackPanel { Orientation = Orientation.Vertical };
        void Add(FrameworkElement el, double top = 24)
        {
            el.Margin = new Thickness(0, top, 0, 0);
            root.Children.Add(el);
        }

        // Theme swatches
        var swatches = new StackPanel { Orientation = Orientation.Horizontal };
        var previews = new List<SkSwatchPreview>();
        var backdrops = new (string Id, string Zh, string En, string NoteZh, string NoteEn)[]
        {
            ("night", "夜读", "Cocoa", "暖棕深底", "Warm cocoa"),
            ("light", "纸白", "Paper", "奶油暖白", "Warm cream"),
            ("butter", "奶黄", "Butter", "柔和暖黄", "Soft yellow"),
            ("pink", "淡粉", "Petal", "樱粉卡片", "Petal pink"),
            ("system", "跟随系统", "System", "随系统深浅", "Matches Windows"),
        };
        bool first = true;
        foreach (var bd in backdrops)
        {
            bool selected = AppSettings.Theme == bd.Id;
            var preview = new SkSwatchPreview(bd.Id);
            previews.Add(preview);
            var titles = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(7, 10, 0, 0) };
            titles.Children.Add(_b.Text(L(bd.Zh, bd.En), 14, 640));
            var note = _b.Text(L(bd.NoteZh, bd.NoteEn), 13, 480, Sk.Brush(T.Text2));
            note.Margin = new Thickness(0, 2, 0, 0);
            titles.Children.Add(note);
            var inner = new StackPanel { Orientation = Orientation.Vertical };
            var sampleFrame=new Border
            {
                CornerRadius=new CornerRadius(14), Height=84,Child=preview,
                BorderBrush=Sk.Alpha(T.Text,.08), BorderThickness=new Thickness(1)
            };
            var outline=new Border {
                CornerRadius=new CornerRadius(17),BorderThickness=new Thickness(2),
                BorderBrush=selected ? Sk.Brush(T.Accent) : Brushes.Transparent,
                Padding=new Thickness(1), Child=sampleFrame
            };
            inner.Children.Add(outline);
            inner.Children.Add(titles);
            var sw=new Button {Template=SkButton.BuildEmptyTemplate(),Content=inner,
                Cursor=Cursors.Hand,Margin=new Thickness(first?0:12,0,0,0)};
            System.Windows.Automation.AutomationProperties.SetName(sw,L(bd.Zh,bd.En));
            sw.MouseEnter+=(_,_)=>{if(!selected)outline.BorderBrush=Sk.Alpha(T.Accent,.40);};
            sw.MouseLeave+=(_,_)=>{if(!selected)outline.BorderBrush=Brushes.Transparent;};
            first=false;
            sw.Click+=(_,_)=>{
                if(selected)return;
                AppSettings.Theme=bd.Id;
                AppSettings.Save();
                _w.Host?.ApplyThemeLive();
                _w.RebuildAll();
            };
            swatches.Children.Add(sw);
        }
        // equal-width columns
        var cols = new Grid();
        for (int i = 0; i < backdrops.Length; i++) cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var kids = swatches.Children.Cast<FrameworkElement>().ToList();
        swatches.Children.Clear();
        for (int i = 0; i < kids.Count; i++)
        {
            Grid.SetColumn(kids[i], i);
            cols.Children.Add(kids[i]);
        }
        var themeGroup = new StackPanel();
        themeGroup.Children.Add(new Border { Padding = new Thickness(16, 16, 16, 18), Child = cols });
        themeGroup.Children.Add(_b.Hairline());
        themeGroup.Children.Add(BuildFinishPicker());
        themeGroup.Children.Add(_b.Hairline());
        themeGroup.Children.Add(BuildWindowGlow(previews));
        Add(_b.Section(L("背景主题", "Theme"), null, null, _b.Group(themeGroup)), 0);

        // Typeface
        double adjust = AppSettings.FontWeightAdjust;
        var specimen = new StackPanel { Orientation = Orientation.Vertical };
        var sample = _b.Text("Aa 75%", 46, 640);
        specimen.Children.Add(sample);
        var second = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var summerText = _b.Text(L("夏天 · ", "Summer · "), 15, 430, Sk.Brush(T.Text2));
        var kanaText = _b.Text("なつのうた", 15, 430, Sk.Brush(T.Text2));
        second.Children.Add(summerText);
        second.Children.Add(kanaText);
        specimen.Children.Add(second);
        // Preview uses the same live Alimama instance / kana fallback as the panel and tracks it live.
        sample.SetResourceReference(System.Windows.Controls.TextBlock.FontFamilyProperty, "UsageFont");
        summerText.SetResourceReference(System.Windows.Controls.TextBlock.FontFamilyProperty, "UsageFont");
        kanaText.SetResourceReference(System.Windows.Controls.TextBlock.FontFamilyProperty, "UsageFont");
        sample.FontWeight = Sk.Weight((int)Math.Round(640 + adjust * 50));
        summerText.FontWeight = Sk.Weight((int)Math.Round(430 + adjust * 50));
        kanaText.FontWeight = summerText.FontWeight;
        var specimenBorder = new Border
        {
            Width = 260,
            Padding = new Thickness(20, 18, 20, 18),
            CornerRadius = new CornerRadius(14),
            Background = Sk.Brush(T.Inset),
            Child = specimen,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(12, 12, 0, 12),
        };
        var settingsCol = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
        var weightSlider = _b.SliderRow(adjust, -3, 3, true, L("细", "Thin"), L("粗", "Bold"), v =>
        {
            AppSettings.FontWeightAdjust = Math.Round(v);
            AppSettings.Save();
            _w.Host?.RequestTypographyLive();
        });
        var weightItem = _b.Item(L("粗细", "Weight"), trailing: weightSlider);
        settingsCol.Children.Add(weightItem);
        settingsCol.Children.Add(_b.Hairline());
        var roundSlider = _b.SliderRow(AppSettings.FontBevel, 1, 100, false, L("方", "Square"), L("圆", "Round"), v =>
        {
            AppSettings.FontBevel = Math.Round(v);
            AppSettings.Save();
            _w.Host?.RequestTypographyLive();
        });
        settingsCol.Children.Add(_b.Item(L("圆角", "Roundness"), trailing: roundSlider));
        settingsCol.Children.Add(_b.Hairline());
        var jpChoices = new List<(string, string)>
        {
            ("Rounded M+ 1c", "Rounded Mplus 1c"), ("Hiragino Sans", "Hiragino Sans"),
            ("Hiragino Mincho ProN", "Hiragino Mincho ProN"), ("YuGothic", "YuGothic"), ("Klee", "Klee"),
        };
        var jpChoice = _b.Choice(L("日文假名", "Japanese kana"), jpChoices, AppSettings.JapaneseFont,
            v => { AppSettings.JapaneseFont = v; AppSettings.Save(); _w.Host?.ApplyTypographyLive(); _w.RebuildAll(); },
            display: AppSettings.JapaneseFont == "Rounded Mplus 1c" ? "Rounded M+ 1c" : AppSettings.JapaneseFont);
        settingsCol.Children.Add(_b.Item(L("日文假名", "Japanese kana"), trailing: jpChoice));
        var fontRow = new Grid();
        fontRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        fontRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fontRow.Children.Add(specimenBorder);
        Grid.SetColumn(settingsCol, 1);
        fontRow.Children.Add(settingsCol);
        bool fontBundle=System.IO.File.Exists(LiveFonts.ScriptPath);
        if(!fontBundle){weightSlider.IsEnabled=roundSlider.IsEnabled=false;weightSlider.Opacity=roundSlider.Opacity=.48;}
        Add(_b.Section(L("字体", "Typeface"), fontBundle?"阿里妈妈方圆体 / Alimama FangYuanTi":L("系统字体 · 不支持调整字重与圆角","System font · weight and roundness unavailable"), null, _b.Group(fontRow)));

        // Cocoa text colour
        var dots = new StackPanel { Orientation = Orientation.Horizontal };
        var colors = new[] { "#F5F5F7", "#FAE9CD", "#F7D0CC", "#D4E9DE", "#C9DDF6", "#DCD3F1" };
        foreach (var hex in colors)
        {
            bool active = string.Equals(AppSettings.TextColor, hex, StringComparison.OrdinalIgnoreCase);
            var dot = new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(17),
                BorderBrush = active ? Sk.Brush(T.Accent) : Brushes.Transparent,
                BorderThickness = new Thickness(2),
                Padding = new Thickness(3),
                Child = new Border
                {
                    CornerRadius = new CornerRadius(14),
                    Background = Sk.Brush(Sk.Hex(hex)),
                    BorderBrush = Sk.Alpha(Colors.Black, T.Dark ? 0.28 : 0.12),
                    BorderThickness = new Thickness(1),
                },
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 16, 0),
                ToolTip = hex,
            };
            dot.MouseLeftButtonDown += (_, _) =>
            {
                AppSettings.TextColor = hex;
                AppSettings.Save();
                _w.Host?.ApplyThemeLive();
                _w.RebuildAll();
            };
            dots.Children.Add(dot);
        }
        var custom = new Border
        {
            Height = 32, CornerRadius = new CornerRadius(16),
            Background = Sk.Alpha(T.Text, 0.07),
            Padding = new Thickness(14, 0, 8, 0),
            Cursor = Cursors.Hand,
            Child = _b.HStack(8,
                _b.Text(L("自定义", "Custom"), 13, 640),
                new Border
                {
                    Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                    Background = Sk.Brush(Sk.Hex(AppSettings.TextColor)),
                    BorderBrush = Sk.Brush(Sk.AlphaColor(Colors.Black, 0.18)),
                    BorderThickness = new Thickness(1),
                }),
        };
        custom.MouseLeftButtonDown += (_, _) =>
        {
            using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.ColorTranslator.FromHtml(AppSettings.TextColor) };
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                AppSettings.TextColor = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
                AppSettings.Save();
                _w.Host?.ApplyThemeLive();
                _w.RebuildAll();
            }
        };
        var reset = _b.Button(L("恢复默认", "Reset"), () =>
        {
            AppSettings.TextColor = "#F5F5F7";
            AppSettings.Save();
            _w.Host?.ApplyThemeLive();
            _w.RebuildAll();
        });
        var colorGrid = new Grid();
        colorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        colorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        colorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        colorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        colorGrid.Children.Add(dots);
        Grid.SetColumn(custom, 2);
        colorGrid.Children.Add(custom);
        Grid.SetColumn(reset, 3);
        reset.Margin = new Thickness(16, 0, 0, 0);
        colorGrid.Children.Add(reset);
        var colorHost = new Border { Padding = new Thickness(20, 0, 20, 0), MinHeight = 60, Child = colorGrid };
        Add(_b.Section(L("夜读文字色", "Cocoa text color"), T.Dark ? null : L("只在夜读主题生效", "Cocoa theme only"), null, _b.Group(colorHost)));
        Add(ThemeWorkshop());
        return root;
    }

    private FrameworkElement BuildFinishPicker()
    {
        var row = new Grid { Margin=new Thickness(20,12,13,12) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(166) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var heading=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
        heading.Children.Add(_b.Text(L("背景质感","Texture"),15,560));
        heading.Children.Add(_b.Text(L("设置、工作台与副屏同步","Settings, studio and panel"),13,480,T.Text2Brush,true));
        row.Children.Add(heading);
        var items = new UniformGrid { Rows=1,Columns=4 };
        Grid.SetColumn(items,1);
        row.Children.Add(items);
        foreach (var (id, label) in new[] {
            ("classic", L("原版", "Original")), ("frost", L("磨砂", "Frost")),
            ("velvet", L("丝绒", "Velvet")), ("aurora", L("极光", "Aurora")) })
        {
            bool active = AppSettings.GlowFinish == id;
            var sheen = new LinearGradientBrush
            {
                StartPoint=new Point(0,0),EndPoint=new Point(1,.36),
                GradientStops = {new(Colors.Transparent,.23),new(Color.FromArgb(100,255,255,255),.49),
                    new(Colors.Transparent,.74)}
            };
            var sweep = new TranslateTransform(-1,0);
            sheen.RelativeTransform=sweep;
            var sample = new Border { Height=50, CornerRadius=new CornerRadius(11),
                Background=SettingsTheme.WindowBrush(T,1,id),BorderBrush=Sk.Alpha(T.Text,.09),
                BorderThickness=new Thickness(1),Child=new Border{Background=sheen,CornerRadius=new CornerRadius(10)} };
            RenderOptions.SetBitmapScalingMode(sample,BitmapScalingMode.HighQuality);
            var rim = new Border { CornerRadius=new CornerRadius(14),BorderThickness=new Thickness(2),
                BorderBrush=active?Sk.Brush(T.Accent):Brushes.Transparent,Padding=new Thickness(1),Child=sample };
            var text = _b.Text(label,13,active?640:560,active?T.AccentTextBrush:T.TextBrush);
            text.HorizontalAlignment=HorizontalAlignment.Center;
            text.Margin=new Thickness(0,4,0,0);
            var choice = new Button { Content=new StackPanel{Children={rim,text}}, Template=SkButton.BuildEmptyTemplate(),
                Margin=new Thickness(5,0,5,0),Cursor=Cursors.Hand };
            choice.MouseEnter+=(_,_)=>{
                if(!active)rim.BorderBrush=Sk.Alpha(T.Accent,.42);
                if(SystemParameters.ClientAreaAnimation)
                    sweep.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(-1,1,TimeSpan.FromMilliseconds(560))
                        { FillBehavior=FillBehavior.Stop });
            };
            choice.MouseLeave+=(_,_)=>{if(!active)rim.BorderBrush=Brushes.Transparent;};
            choice.Click+=(_,_)=>
            {
                if (active && AppSettings.GlowStrength > 0) return;
                var previous = (AppSettings.GlowFinish, AppSettings.GlowStrength);
                AppSettings.GlowFinish = id;
                if (AppSettings.GlowStrength == 0) AppSettings.GlowStrength = 1;
                if (!AppSettings.TrySave())
                {
                    (AppSettings.GlowFinish, AppSettings.GlowStrength) = previous;
                    MessageBox.Show(_w, L("未能保存背景设置。","Could not save the background."), "Reverie");
                    return;
                }
                _w.Host?.ApplyFinishLive();
                _w.RebuildAll();
            };
            System.Windows.Automation.AutomationProperties.SetName(choice,L("质感 · ","Texture · ")+label);
            System.Windows.Automation.AutomationProperties.SetItemStatus(choice,active?L("已选中","Selected"):"");
            items.Children.Add(choice);
        }
        return row;
    }

    private FrameworkElement BuildWindowGlow(List<SkSwatchPreview> previews)
    {
        string title = L("氛围光强度", "Glow intensity");
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        var percent = _b.Text($"{AppSettings.GlowStrength * 100:0}%", 13, 560, T.Text2Brush);
        percent.Width = 48;
        percent.TextAlignment = TextAlignment.Center;
        percent.VerticalAlignment = VerticalAlignment.Center;
        bool changed = false;
        void Preview(double value)
        {
            if (AppSettings.GlowStrength == value / 100) return;
            AppSettings.GlowStrength = value / 100;
            changed = true;
            percent.Text = $"{value:0}%";
            _w.ApplyWindowGlow();
            _w.Host?.ApplyFinishLive();
            foreach (var preview in previews) preview.InvalidateVisual();
        }
        void Commit()
        {
            if (!changed) return;
            changed = false;
            AppSettings.Save();
        }
        var slider = new SkSlider(AppSettings.GlowStrength * 100, 0, 100, false, T, Preview)
        {
            Width = 220, VerticalAlignment = VerticalAlignment.Center, Focusable = true
        };
        System.Windows.Automation.AutomationProperties.SetName(slider, title);
        // The preview is live. Write the settings once, including interrupted drags.
        slider.LostMouseCapture += (_, _) => Commit();
        void Set(double value)
        {
            slider.Value = value;
            Preview(slider.Value);
            Commit();
        }
        slider.KeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            switch (e.Key)
            {
                case Key.Home: Set(0); break;
                case Key.End: Set(100); break;
                case Key.Left: case Key.Down: Set(slider.Value - 1); break;
                case Key.Right: case Key.Up: Set(slider.Value + 1); break;
                default: return;
            }
            e.Handled = true;
        };
        controls.Children.Add(_b.Button(L("纯色", "Solid"), () => Set(0), height: 28, padding: 11));
        controls.Children.Add(slider);
        controls.Children.Add(percent);
        controls.Children.Add(_b.Button(L("默认", "Default"), () => Set(100), height: 28, padding: 11));
        return _b.Item(title, trailing: controls);
    }

    // ------------------------------------------------------------ 音乐播放

    private FrameworkElement BuildMusic()
    {
        var root = new StackPanel { Orientation = Orientation.Vertical };
        void Add(FrameworkElement el, double top = 24)
        {
            el.Margin = new Thickness(0, top, 0, 0);
            root.Children.Add(el);
        }

        var picture = new StackPanel { Orientation = Orientation.Vertical };
        picture.Children.Add(_b.Item(L("封面构图", "Artwork"), trailing: _b.Segments(
            new[] { (L("贴边", "Edge to edge"), "fullBleed"), (L("留边", "Inset"), "framed") },
            AppSettings.CoverStyle, v => { AppSettings.CoverStyle = v; AppSettings.Save(); _w.Host?.ApplyLookLive(); _w.RebuildAll(); })));
        picture.Children.Add(_b.Hairline());
        var tint = new Border();
        void ShowTint() => tint.Child = _b.Segments(
            new[] { (L("无染色", "None"), "none"), (L("淡", "Light"), "light"),
                    (L("适中", "Medium"), "normal"), (L("浓", "Rich"), "strong") },
            AppSettings.CoverTint, v =>
            {
                AppSettings.CoverTint = v;
                AppSettings.Save();
                _w.Host?.ApplyCoverTintLive();
                ShowTint();
            });
        ShowTint();
        picture.Children.Add(_b.Item(L("背景染色", "Backdrop tint"), trailing: tint));
        picture.Children.Add(_b.Hairline());
        picture.Children.Add(_b.Item(L("右侧区域", "Right side"), trailing: _b.Segments(
            new[] { (L("滚动歌词", "Lyrics"), "lyrics"), (L("真实频谱", "Live spectrum"), "spectrum") },
            AppSettings.MusicRight, v => { AppSettings.MusicRight = v; AppSettings.Save(); _w.Host?.ApplyLookLive(); _w.RebuildAll(); })));
        Add(_b.Section(L("画面", "Picture"), null, null, _b.Group(picture)), 0);

        var lyrics = new StackPanel { Orientation = Orientation.Vertical };
        lyrics.Children.Add(_b.Item(L("外文歌显示中文翻译", "Show lyric translations"), trailing: _b.Switch(
            AppSettings.Translation, v =>
            {
                AppSettings.Translation = v;
                AppSettings.Save();
                _w.Host?.ApplyTranslationLive();
                _w.RebuildAll();
            })));
        var plan = AppSettings.Ambient;
        if (plan.Enabled)
        {
            var detail = !plan.Order.Contains(AmbientPlan.Music) ? L("轮播未选择音乐页","Music is not in the rotation") :
                plan.IdleWallpaper && plan.CanRestOnWallpaper ? plan.IdleTarget==AmbientPlan.Clock
                    ? L("停播后停留在壁纸时钟","Stay on the wallpaper clock when idle")
                    : L("停播后停留在纯壁纸","Stay on wallpaper when idle") :
                L("按轮播设置显示","Follow rotation settings");
            lyrics.Children.Add(_b.Hairline());
            lyrics.Children.Add(_b.Item(L("音乐待机","Music idle"), detail,
                trailing: _b.Button(L("调整轮播","Edit rotation"), _w.ShowRotation, tone: SkTone.Ghost)));
        }
        else if (AppSettings.UsageEnabled)
        {
            lyrics.Children.Add(_b.Hairline());
            lyrics.Children.Add(_b.Item(L("没在播放时切到额度页", "Show Usage when nothing plays"), trailing: _b.Switch(
                AppSettings.IdleShowsQuota, v => { AppSettings.IdleShowsQuota = v; AppSettings.Save(); _w.Host?.ApplyLookLive(); _w.RebuildAll(); })));
        }
        Add(_b.Section(plan.Enabled || AppSettings.UsageEnabled ? L("歌词与待机", "Lyrics & idle") : L("歌词", "Lyrics"), null, null, _b.Group(lyrics)));

        // Players
        var sources = new (string Id, string Zh, string En, string Mark, string A, string B)[]
        {
            ("com.netease.163music", "网易云音乐", "NetEase Music", "网", "E5383B", "F2545B"),
            ("com.apple.Music", "Apple Music", "Apple Music", "♪", "FA2D55", "FF6482"),
            ("com.spotify.client", "Spotify", "Spotify", "S", "1AAE52", "36C96E"),
            ("com.tencent.QQMusicMac", "QQ 音乐", "QQ Music", "Q", "21B26F", "F2C230"),
        };
        var allOn = AppSettings.AllowedSources.Count == 0;
        var allSwitch = _b.Switch(allOn, v =>
        {
            AppSettings.AllowedSources = v ? new List<string>() : sources.Take(2).Select(s => s.Id).ToList();
            AppSettings.Save();
            _w.RebuildAll();
        });
        var playersTrailing = _b.HStack(8, _b.Text(L("全部应用", "All apps"), 13, 560, Sk.Brush(T.Text2)), allSwitch);
        var playerGroup = new StackPanel { Orientation = Orientation.Vertical };
        for (int i = 0; i < sources.Length; i++)
        {
            var s = sources[i];
            if (i > 0) playerGroup.Children.Add(_b.Hairline(62));
            bool running = MusicLauncher.Running(s.Id);
            bool installed = running || MusicLauncher.Installed(s.Id);
            string status = running ? L("运行中", "Running") : installed ? L("未运行", "Not running") : L("未安装", "Not installed");
            var tone = running ? StatusTone.Ok : StatusTone.Idle;
            bool on = AppSettings.AllowedSources.Count == 0 || AppSettings.AllowedSources.Contains(s.Id);
            bool enabled = AppSettings.AllowedSources.Count > 1 ||
                (AppSettings.AllowedSources.Count == 1 && AppSettings.AllowedSources[0] != s.Id);
            var sw = _b.Switch(on, v =>
            {
                var list = AppSettings.AllowedSources;
                if (v) { if (!list.Contains(s.Id)) list.Add(s.Id); }
                else list.RemoveAll(x => x == s.Id);
                AppSettings.Save();
                _w.RebuildAll();
            }, enabled: enabled);
            playerGroup.Children.Add(_b.Item(L(s.Zh, s.En), status: status, tone: tone,
                leading: _b.Tile(L(s.Mark == "网" ? s.Zh[..1] : s.Mark, s.Mark), s.A, s.B), trailing: sw));
        }
        Add(_b.Section(L("播放来源", "Players"), L("在副屏点播放或切歌，可启动已启用的播放器", "Play or skip on the panel to open an enabled player"), playersTrailing, _b.Group(playerGroup)));
        // Windows preview follows the parent project's no-favourites rule.
        // Let existing users remove the encrypted legacy value without accepting another one.
        if (!string.IsNullOrEmpty(AppSettings.NeteaseCookie))
        {
            var clear=_b.Button(L("清除","Clear"),()=>{
                if(AppSettings.SaveMusicCookie(null))_w.RebuildAll();
                else MessageBox.Show(_w,L("清除失败，原记录已保留。","Could not clear the saved entry."));
            });
            Add(_b.Section(L("旧版数据","Legacy data"),null,null,
                _b.Group(_b.Item(L("网易云旧版登录记录","Previous NetEase session"),
                    L("此版本不使用这条记录。","This version does not use this entry."),trailing:clear))));
        }
        return root;
    }

    // ------------------------------------------------------------ 额度与消费

    private static readonly (string Provider, string Zh, string En, Func<SkBuilder, Border> Icon, (string Id, string Zh, string En)[] Items)[] LocalQuotaRows =
    {
        ("dsh", QuotaProviders.DisplayName("dsh"), QuotaProviders.DisplayName("dsh"), b => b.Tile("D", ProviderArt.DshA, ProviderArt.DshB), new[]
        {
            ("dsh.week", "近 7 天", "Last 7 days"), ("dsh.balance", "余额", "Balance"), ("dsh.model", "模型", "Models"),
        }),
        ("coo", "Coopanion", "Coopanion", b => b.CoopanionTile(), new[]
        {
            ("coo.week", "近 7 天", "Last 7 days"), ("coo.balance", "余额", "Balance"), ("coo.model", "模型", "Models"),
        }),
    };

    private FrameworkElement BuildQuota()
    {
        var root = new StackPanel { Orientation = Orientation.Vertical };
        void Add(FrameworkElement el, double top = 24)
        {
            el.Margin = new Thickness(0, top, 0, 0);
            root.Children.Add(el);
        }

        var pages = new StackPanel();
        if(AppSettings.Ambient.Enabled)
            pages.Children.Add(_b.Item(L("翻页显示","Visible pages"),L("正在使用自定义轮播。","Custom rotation is active."),
                trailing:_b.Button(L("调整轮播","Edit rotation"),_w.ShowRotation)));
        else pages.Children.Add(_b.Item(L("翻页显示", "Visible pages"),
            L("音乐 · DeepSeek 总账 · Coo · 订阅用量与花费", "Music · DeepSeek · Coo · Plans"),
            trailing: _b.Segments(new[] { (L("全部", "All"), "both"), ("DeepSeek + Coo", "dsh"), (L("订阅", "Plans"), "original") },
                AppSettings.PageMode, v =>
                {
                    var previous = AppSettings.PageMode;
                    AppSettings.PageMode = v;
                    if (!AppSettings.TrySave())
                    {
                        AppSettings.PageMode = previous;
                        MessageBox.Show(L("未能保存翻页设置。","Could not save page mode."));
                    }
                    _w.Host?.ReloadBoardFromSettings();
                    _w.RebuildAll();
                })));
        pages.Children.Add(_b.Hairline(16));
        pages.Children.Add(_b.Item(L("订阅 · 原版布局", "Original layout"), string.Join("  ·  ", QuotaProviders.Cli.Select(QuotaProviders.DisplayName))));
        Add(_b.Section(L("分页预设", "Page presets"), null, null, _b.Group(pages)), 0);

        var deepseek = ExtraCatalog.First(e => e.Id == "deepseek");
        Add(_b.Section(L("DeepSeek API Key", "DeepSeek API key"),
            L("只查询账户余额。账户扣减来自本地账本，Coo 不重复计入。密钥由当前 Windows 用户加密保存。",
              "Balance only. DeepSeek spend comes from local records. The key is encrypted for this Windows user."),
            null, _b.Group(BuildEditor(deepseek,compact:true))));

        var pets = new StackPanel();
        var options = new StackPanel { Visibility=_w.LedgersExpanded ? Visibility.Visible : Visibility.Collapsed };
        string LedgerCaption() => _w.LedgersExpanded ? L("收起账本","Collapse ledgers") : L("管理账本","Ledgers");
        var caption=_b.Text(LedgerCaption(),13,640);
        Button? manage=null;
        manage=SkButton.Make(caption,()=>
        {
            _w.LedgersExpanded = !_w.LedgersExpanded;
            options.Visibility=_w.LedgersExpanded ? Visibility.Visible : Visibility.Collapsed;
            caption.Text=LedgerCaption();
            System.Windows.Automation.AutomationProperties.SetName(manage!,caption.Text);
        },SkTone.Ghost,T);
        System.Windows.Automation.AutomationProperties.SetName(manage,caption.Text);
        string? dragonFile=AppSettings.DragonLedger ?? PetDiscovery.Find(false);
        string? geminiFile=AppSettings.GeminiLedger ?? PetDiscovery.Find(true);
        var names=new List<string>{WidgetKind.cooWhale.PetName()};
        if(!string.IsNullOrWhiteSpace(dragonFile)) names.Add(WidgetKind.cooDragon.PetName());
        if(!string.IsNullOrWhiteSpace(geminiFile)) names.Add(WidgetKind.cooGemini.PetName());
        pets.Children.Add(_b.Item(string.Join("  ·  ",names),L("自动识别最近使用的模型","Latest model detected automatically"),trailing:manage));
        pets.Children.Add(options);
        options.Children.Add(_b.Hairline(16));
        options.Children.Add(_b.Item(WidgetKind.cooWhale.PetName(),L("Coo 默认账本","Default Coo ledger")));
        void LedgerRow(string label,bool gemini)
        {
            var path=gemini ? AppSettings.GeminiLedger : AppSettings.DragonLedger;
            string? resolved=gemini ? geminiFile : dragonFile;
            bool linked=!string.IsNullOrWhiteSpace(resolved);
            void Set(string? value)
            {
                if(gemini) AppSettings.GeminiLedger=value;
                else AppSettings.DragonLedger=value;
            }
            void Link(string? value)
            {
                Set(value);
                if(!AppSettings.TrySave())
                {
                    Set(path);
                    MessageBox.Show(_w,L("未能保存账本设置","Could not save ledger settings"));
                    return;
                }
                _w.Host?.PetLedgersChanged();
                _w.RebuildAll();
            }
            var pick=_b.Button(L("选择账本","Choose ledger"),()=>
            {
                var picker=new Microsoft.Win32.OpenFileDialog { Title=label,Filter="Coo |usage.jsonl", CheckFileExists=true };
                if(picker.ShowDialog(_w)!=true) return;
                string? other=gemini ? AppSettings.DragonLedger : AppSettings.GeminiLedger;
                if(!UsageService.IsSeparateLedger(picker.FileName) || UsageService.SameLedger(other ?? PetDiscovery.Find(!gemini),picker.FileName))
                {
                    MessageBox.Show(_w,L("请为每只桌宠选择不同的本机 usage.jsonl。桌宠一已使用默认账本。","Choose a different local usage.jsonl for each pet. Pet 1 uses the default ledger."));
                    return;
                }
                Link(picker.FileName);
            });
            if(linked) pick.ToolTip=resolved;
            options.Children.Add(_b.Hairline(16));
            string status=path==null ? (linked ? L("已自动识别","Detected") : L("自动检测中","Auto-detect enabled")) :
                linked ? L("已选择独立账本","Ledger selected") : L("已断开","Disconnected");
            var actions=new List<UIElement>();
            if(path!=null) actions.Add(_b.Button(L("自动","Auto"),()=>Link(null)));
            if(linked) actions.Add(_b.Button(L("断开","Unlink"),()=>Link("")));
            actions.Add(pick);
            options.Children.Add(_b.Item(label,status,trailing:_b.HStack(8,actions.ToArray())));
        }
        LedgerRow(WidgetKind.cooDragon.PetName(),false);
        LedgerRow(WidgetKind.cooGemini.PetName(),true);
        Add(_b.Section(L("Coo 桌宠","Coo pets"),L("默认页随桌宠数量调整，仅合计已标价记录。自定义页可在积木盒添加桌宠。",
            "The default page adapts to linked pets. Only priced entries count. Add pets to custom pages in Widgets."),null,_b.Group(pets)));

        var budgets = new StackPanel();
        FrameworkElement Budget(string title, decimal current, Action<decimal> set, bool rate = false)
        {
            var format = rate ? "0.00##" : "0.##";
            var field = _b.Field("0", current.ToString(format), _ => { }, width: 116);
            var input = ((Grid)field.Child).Children.OfType<TextBox>().Single();
            void Commit()
            {
                string v = string.IsNullOrWhiteSpace(input.Text) ? "0" : input.Text.Trim();
                if (decimal.TryParse(v, System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.CurrentCulture, out var n) && (rate ? n is >= 0.0001m and <= 1000m : n <= 99999999))
                {
                    n = Math.Round(n, rate ? 4 : 2);
                    if (n != current)
                    {
                        var old = current;
                        current = n;
                        set(n);
                        if (!AppSettings.TrySave())
                        {
                            set(old);
                            current = old;
                            input.ToolTip = L("保存失败，已恢复原值", "Save failed, restored previous value");
                            input.Foreground = Brushes.IndianRed;
                        }
                        _w.Host?.ApplyUsageLive();
                    }
                }
                input.Text = current.ToString(format);
            }
            input.LostFocus += (_, _) => Commit();
            input.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { Commit(); e.Handled = true; } };
            return _b.Item(title, trailing: field);
        }
        budgets.Children.Add(Budget(L("每日预算（元）", "Daily (CNY)"), AppSettings.DshDailyBudget, v => AppSettings.DshDailyBudget = v));
        budgets.Children.Add(_b.Hairline(16));
        budgets.Children.Add(Budget(L("每月预算（元）", "Monthly (CNY)"), AppSettings.DshMonthlyBudget, v => AppSettings.DshMonthlyBudget = v));
        Add(_b.Section(L("DeepSeek 账户预算", "DeepSeek budget"), L("按整个账户的扣减计算。填 0 关闭，仅作提醒，不会停止调用。", "Account debits. Set 0 to disable. Display only."), null, _b.Group(budgets)));

        var rates = new StackPanel();
        var currentRate=AppSettings.YuanPerDollar;
        bool auto=AppSettings.AutoRate;
        string source = !auto ? L("手动","Manual") : AppSettings.CachedRate<=0 ? L("等待更新 · 暂用手动值","Waiting · manual fallback") :
            "ECB · "+AppSettings.RateDate.ToString("yyyy-MM-dd")+(AppSettings.RateDate<DateTime.Today.AddDays(-4) ? L(" · 旧缓存"," · stale") : "");
        rates.Children.Add(_b.Item(L("自动更新参考汇率","Automatic reference rate"),trailing:_b.Switch(auto, v =>
        {
            AppSettings.AutoRate=v;
            if (!AppSettings.TrySave()) AppSettings.AutoRate=!v;
            _w.Host?.ApplyUsageLive();
            _w.RebuildAll();
            if (AppSettings.AutoRate) _ = _w.Host?.RefreshRateAsync(true);
        })));
        rates.Children.Add(_b.Hairline(16));
        if (auto)
            rates.Children.Add(_b.Item($"$1 ≈ ¥{currentRate:0.0000}    ·    ¥1 ≈ ${(currentRate>0 ? 1m/currentRate : 0):0.0000}",status:source));
        else
            rates.Children.Add(Budget(L("1 美元 ≈ 人民币（¥）", "CNY per US dollar"), AppSettings.ManualRate, v => AppSettings.ManualRate = v, true));
        Add(_b.Section(L("人民币显示", "CNY display"),
            L("欧洲央行工作日参考汇率。离线沿用上次数据，首次获取前使用手动值。仅用于估算。", "ECB working-day rates. Uses the last quote or manual fallback when offline. Estimates only."),
            null, _b.Group(rates)));
        var allIds = LocalQuotaRows.SelectMany(p => p.Items.Select(i => i.Id)).ToList();
        var selected = AppSettings.QuotaSelected.Count == 0 ? new List<string>(allIds) : new List<string>(AppSettings.QuotaSelected);
        void CommitSelection(List<string> next)
        {
            AppSettings.QuotaSelected = next;
            AppSettings.Save();
            _w.Host?.ApplyUsageLive();
            _w.RebuildAll();
        }

        var showTrailing = new Border();
        void RefreshDisplayChoice() => showTrailing.Child = _b.Segments(
            new[] { (L("显示剩余", "Show left"), "left"), (L("显示已用", "Show used"), "used") },
            AppSettings.QuotaShowUsed ? "used" : "left",
            v =>
            {
                AppSettings.QuotaShowUsed = v == "used";
                AppSettings.Save();
                _w.Host?.ApplyUsageLive();
                RefreshDisplayChoice();
            });
        RefreshDisplayChoice();

        var quotaGroup = new StackPanel { Orientation = Orientation.Vertical };
        // Local ledgers and actual quota probes.
        var rows = new List<(string Key, string Zh, string En, Border Icon, (string Id, string Zh, string En)[] Items, bool Real)>();
        foreach (var local in LocalQuotaRows)
            rows.Add((local.Provider, local.Zh, local.En, local.Icon(_b), local.Items, false));
        try
        {
            var q = _w.Host?.Quota;
            if (q is not null)
            {
                var order = QuotaProviders.Cli.ToList();
                foreach (var e in AppSettings.EnabledExtraProviders) if (!order.Contains(e)) order.Add(e);
                var active = q.ActiveProviders();
                foreach (var prov in order)
                {
                    if (!active.Contains(prov)) continue;
                    var reading = q.ForPanel(prov, DateTime.Now);
                    var items = reading.Items;
                    if (items is null || items.Count == 0) continue;
                    var name = reading.Title(prov);
                    var mark = name.Length > 0 ? name[..1].ToUpperInvariant() : "?";
                    var (c1, c2) = prov switch
                    {
                        "claude" => ("E5383B", "F2545B"),
                        "codex" => (ProviderArt.CodexA, ProviderArt.CodexB),
                        "antigravity" => ("7B5CFF", "A58CFF"),
                        _ => ("8E6CFF", "C9B8FF"),
                    };
                    rows.Add((prov, name, name, _b.Tile(mark, c1, c2), items.Select(it => (it.Id, it.Title, it.Title)).ToArray(), true));
                }
            }
        }
        catch { }
        for (int i = 0; i < rows.Count; i++)
        {
            var p = rows[i];
            if (i > 0) quotaGroup.Children.Add(_b.Hairline(62));
            List<string> rowSel;
            if (p.Real)
            {
                rowSel = selected.Where(id => id.StartsWith(p.Key + ".", StringComparison.Ordinal) && p.Items.Any(it => it.Id == id)).ToList();
                if (rowSel.Count == 0)
                {
                    try
                    {
                        var q = _w.Host?.Quota;
                        if (q?.ForPanel(p.Key, DateTime.Now).Items is { } available) rowSel = ReverieWin.Services.QuotaStore.PickSelected(p.Key, available).Select(it => it.Id).ToList();
                    }
                    catch { }
                }
            }
            else
            {
                rowSel = selected.Where(id => p.Items.Any(it => it.Id == id)).ToList();
            }
            var rest = p.Items.Where(it => !rowSel.Contains(it.Id)).ToList();
            List<string> NextFor(string key, IEnumerable<string> ids)
            {
                var next = selected.Where(id => !id.StartsWith(key + ".", StringComparison.Ordinal)).ToList();
                next.AddRange(ids);
                return next;
            }
            var chips = new List<FrameworkElement>();
            foreach (var id in rowSel)
            {
                var it = p.Items.First(x => x.Id == id);
                int order = rowSel.IndexOf(id) + 1;
                chips.Add(_b.OrderChip(L(it.Zh, it.En), order, () =>
                {
                    CommitSelection(NextFor(p.Key, rowSel.Where(x => x != id)));
                }));
            }
            foreach (var it in rest)
            {
                var id = it.Id;
                chips.Add(_b.OrderChip(L(it.Zh, it.En), null, () =>
                {
                    if (rowSel.Count >= 4) return;
                    CommitSelection(NextFor(p.Key, rowSel.Append(id)));
                }, enabled: rowSel.Count < 4));
            }
            var titleText = L(p.Zh, p.En);
            var detailText = rowSel.Count > 1 ? L($"已选 {rowSel.Count} 项 · 拖动排序", $"{rowSel.Count} on · drag to reorder")
                : L($"已选 {rowSel.Count} 项", $"{rowSel.Count} on");
            var row = _b.Item(titleText, detail: detailText, leading: p.Icon,
                trailing: _b.ChipFlow(chips), minHeight: 60, wrapTitle: false);
            row.Margin = new Thickness(20, 12, 20, 12);
            quotaGroup.Children.Add(row);
        }
        Add(_b.Section(L("额度页", "Usage page"), null, showTrailing, _b.Group(quotaGroup)));

        // Spend page
        var scanAt = AppSettings.CostScanAt;
        string scanText;
        if (AppSettings.CostScanning) scanText = L("正在扫描…", "Scanning…");
        else if (scanAt is null) scanText = L("还没扫描", "Not scanned yet");
        else
        {
            var minutes = Math.Max(0, (int)(DateTime.Now - scanAt.Value).TotalMinutes);
            var when = minutes < 1 ? L("刚刚", "just now") : L($"{minutes} 分钟前", $"{minutes} min ago");
            scanText = L($"{when}扫描", $"Scanned {when}");
        }
        var scanBtn = _b.Button(L("重新扫描本机记录", "Rescan local records"), () =>
        {
            AppSettings.CostScanning = true;
            AppSettings.Save();
            _w.RebuildAll();
            _w.Host?.RunOnUi(() =>
            {
                try { _w.Host.ForceSpendRefresh(); } catch { }
                AppSettings.CostScanning = false;
                AppSettings.CostScanAt = DateTime.Now;
                AppSettings.Save();
                _w.RebuildAll();
            });
        }, withIcon: true, iconData: "M14,7 A6,6 0 1 1 9,2 M14,2 V7 H9", enabled: !AppSettings.CostScanning);
        var spendGroup = new StackPanel { Orientation = Orientation.Vertical };
        spendGroup.Children.Add(_b.Item(L("统计周期", "Period"), trailing: _b.Segments(
            new[] { (L("近 7 天", "Last 7 days"), "week"), (L("本月", "This month"), "month") },
            AppSettings.MonthDefault ? "month" : "week",
            v =>
            {
                AppSettings.MonthDefault = v == "month";
                AppSettings.Save();
                _w.Host?.ApplySpendPeriodLive(v == "month");
                _w.RebuildAll();
            })));
        spendGroup.Children.Add(_b.Hairline());
        spendGroup.Children.Add(_b.Item(L("默认样式", "Default style"), trailing: _b.Segments(
            new[] { (L("总环", "Ring"), "ring"), (L("排行", "Ranking"), "rank"), (L("趋势", "Trend"), "trend") },
            AppSettings.CostStyle, v => { AppSettings.CostStyle = v; AppSettings.Save(); _w.Host?.ApplyCostStyleLive(); _w.RebuildAll(); })));
        spendGroup.Children.Add(_b.Hairline());
        spendGroup.Children.Add(_b.Item(L("本机记录", "Local records"), trailing: _b.Text(scanText, 15, 480, Sk.Brush(T.Text2))));
        Add(_b.Section(L("Spend 用量页", "Spend"), L("按模型统计本机 Token，含输入、输出和缓存读写。", "Local tokens by model, including input, output, cache reads and writes."), scanBtn, _b.Group(spendGroup)));
        return root;
    }

    // ------------------------------------------------------------ 账号与接口

    public static readonly (string Id, string Zh, string En, string Input, bool AcceptsWeb)[] ExtraCatalog =
    {
        ("deepseek", "DeepSeek", "DeepSeek", "key", false),
        ("zai", "智谱 GLM", "Z.ai GLM", "regionalKey", false),
        ("moonshot", "Moonshot", "Moonshot", "regionalKey", false),
        ("kimi", "Kimi Code", "Kimi Code", "regionalKey", true),
        ("minimax", "MiniMax", "MiniMax", "regionalKey", true),
        ("alibaba", "阿里云百炼", "Alibaba Model Studio", "regionalKey", true),
        ("doubao", "火山方舟", "Volcano Ark", "accessKeyPair", false),
        ("mimo", "小米 MiMo", "Xiaomi MiMo", "regionalKey", false),
        ("sub2api", "Sub2API", "Sub2API", "urlAndKey", false),
        ("siliconflow", "硅基流动", "SiliconFlow", "regionalKey", true),
        ("openrouter", "OpenRouter", "OpenRouter", "key", false),
        ("chatbox", "Chatbox AI", "Chatbox AI", "key", false),
        ("tripo", "Tripo 3D", "Tripo 3D", "key", false),
        ("zenmux", "ZenMux", "ZenMux", "key", false),
        ("stepfun", "阶跃星辰", "StepFun", "web", false),
        ("longcat", "美团 LongCat", "LongCat", "web", false),
        ("qwencloud", "Qwen Cloud", "Qwen Cloud", "web", false),
        ("traecn", "Trae 中国版", "Trae CN", "web", false),
        ("qoder", "Qoder", "Qoder", "regionalWeb", false),
        ("workbuddy", "腾讯 WorkBuddy", "WorkBuddy", "web", false),
        ("manus", "Manus", "Manus", "web", false),
    };

    private FrameworkElement BuildAccount()
    {
        var root = new StackPanel { Orientation = Orientation.Vertical };
        void Add(FrameworkElement el, double top = 24)
        {
            el.Margin = new Thickness(0, top, 0, 0);
            root.Children.Add(el);
        }

        // Local platforms — auto-detect what is actually present on this machine.
        var refreshTrailing = _b.HStack(8,
            _b.Text(L("刷新", "Refresh"), 13, 560, Sk.Brush(T.Text2)),
            _b.Segments(new[] { (L("2 分", "2 min"), "2"), (L("5 分", "5 min"), "5"), (L("10 分", "10 min"), "10"), (L("15 分", "15 min"), "15") },
                AppSettings.QuotaRefreshMinutes.ToString(), v => { AppSettings.QuotaRefreshMinutes = int.Parse(v); AppSettings.Save(); _w.RebuildAll(); }, compact: true),
            _b.IconButton("M14,7 A6,6 0 1 1 9,2 M14,2 V7 H9", L("立即刷新", "Refresh now"), () => { _w.RebuildAll(); _w.Host?.RunOnUi(() => _w.Host.ForceUsageRefresh()); }));
        var locals = new StackPanel { Orientation = Orientation.Vertical };
        int localCount = 0;
        void AddLocal(FrameworkElement content)
        {
            if (localCount > 0) locals.Children.Add(_b.Hairline(62));
            locals.Children.Add(content);
            localCount++;
        }
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cooDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Coopanion", "data", "home", "companion", "data");
        bool ExistsPath(string path)
        {
            try { return System.IO.File.Exists(path) || System.IO.Directory.Exists(path); }
            catch { return false; }
        }
        string UpdatedText(string path)
        {
            try
            {
                if (System.IO.File.Exists(path))
                {
                    var mins = (int)Math.Max(0, Math.Floor((DateTime.Now - System.IO.File.GetLastWriteTime(path)).TotalMinutes));
                    return L("更新于 ", "Updated ") + QuotaTime.Ago(mins);
                }
            }
            catch { }
            return L("已检测到本机平台", "Detected on this machine");
        }

        // This Windows build reads two machine-local ledgers first (DSH widget + Coopanion pet).
        var dshFile = System.IO.Path.Combine(profile, ".dsh", ".dshw-usage.json");
        if (ExistsPath(dshFile) || UsageProbe.Find("dsh") is not null || OnPath("dsh"))
        {
            AddLocal(_b.Item(QuotaProviders.DisplayName("dsh"), status: UpdatedText(dshFile), tone: StatusTone.Ok, minHeight: 64,
                leading: _b.Tile("D", ProviderArt.DshA, ProviderArt.DshB, 30)));
        }
        var cooFile = System.IO.Path.Combine(cooDir, "usage.jsonl");
        if (ExistsPath(cooFile) || ExistsPath(System.IO.Path.Combine(cooDir, "deepseek-usage-state.json")))
        {
            AddLocal(_b.Item("Coopanion", status: UpdatedText(cooFile), tone: StatusTone.Ok, minHeight: 64,
                leading: _b.CoopanionTile()));
        }

        // Original CLI platforms (Claude Code / Codex / Antigravity): only rows present on this machine.
        var localDefs = new (string Key, string[] Presets, Func<string> Get, Action<string> Set)[]
        {
            ("claude", new[] { "Pro", "Max 5x", "Ultra" }, () => AppSettings.ClaudePlanLabel, v => AppSettings.ClaudePlanLabel = v),
            ("codex", new[] { "Plus", "Pro", "Pro 20x", "Business" }, () => AppSettings.CodexPlanLabel, v => AppSettings.CodexPlanLabel = v),
            ("antigravity", new[] { "Free", "Pro", "Ultra" }, () => AppSettings.AntigravityPlanLabel, v => AppSettings.AntigravityPlanLabel = v),
        };
        foreach (var d in localDefs)
        {
            var name = QuotaProviders.DisplayName(d.Key);
            var exe = QuotaProviders.CliExe(d.Key);
            bool cliInstalled = UsageProbe.Find(exe) is not null || OnPath(exe);
            bool localData = d.Key switch
            {
                "antigravity" => ExistsPath(System.IO.Path.Combine(profile, ".gemini", "antigravity")),
                "claude" => ExistsPath(System.IO.Path.Combine(profile, ".claude", "projects")),
                "codex" => ExistsPath(System.IO.Path.Combine(profile, ".codex", "sessions"))
                    || ExistsPath(System.IO.Path.Combine(profile, ".codex", "archived_sessions")),
                _ => false,
            };
            var quotaStore = _w.Host?.Quota;
            if (!cliInstalled && !localData)
            {
                if (d.Key == "claude" && quotaStore?.ForPanel(d.Key, DateTime.Now) is { Shared:true } shared)
                    AddLocal(_b.Item(name, status: shared.Problem?.ShortText() ?? L("共享额度", "Shared quota"),
                        tone: shared.Problem == null ? StatusTone.Idle : StatusTone.Warn, minHeight: 64,
                        leading: _b.Tile("✳", "FF7A3D", "FFA25E", 30)));
                continue;
            }
            string status;
            StatusTone tone;
            if (quotaStore?.Problem(d.Key) is { } problem)
            {
                status = problem.ShortText();
                tone = StatusTone.Warn;
            }
            else if (quotaStore?.Items(d.Key) is { Count: > 0 })
            {
                var at = quotaStore.UpdatedAt(d.Key) ?? DateTime.Now;
                var mins = (int)Math.Max(0, Math.Floor((DateTime.Now - at).TotalMinutes));
                status = L("更新于 ", "Updated ") + QuotaTime.Ago(mins);
                tone = StatusTone.Idle;
            }
            else if (cliInstalled)
            {
                status = L("尚未取到额度", "Not fetched yet");
                tone = StatusTone.Idle;
            }
            else
            {
                status = L("本机数据 · 自动读取", "Local data · read automatically");
                tone = StatusTone.Ok;
            }
            var current = d.Get();
            string autoText = L("自动", "Auto") + " · " + L("未识别", "not detected");
            var choices = new List<(string, string)> { (autoText, "") };
            foreach (var p in d.Presets) choices.Add((p, p));
            if (current != "" && current != "-" && !d.Presets.Contains(current)) choices.Add((current, current));
            choices.Add((L("不显示", "Hidden"), "-"));
            string Display(string v) => v == "" ? autoText : v == "-" ? L("不显示", "Hidden") : v;
            var plan = _b.Choice(L("档位铭牌", "Plan badge"), choices, current, v =>
            {
                d.Set(v);
                AppSettings.Save();
                _w.RebuildAll();
                _w.Host?.ApplyUsageLive();
            }, display: Display(current));
            plan.ToolTip = L("自动识别不对或没认出来时，直接选你的档位", "Pick your plan if auto-detection is wrong or missing");
            FrameworkElement? trailing = plan;
            if (cliInstalled)
            {
                var signIn = _b.Button(L("重新登录", "Sign in again"), () =>
                {
                    var exePath = UsageProbe.Find(exe);
                    if (exePath is null)
                    {
                        System.Windows.MessageBox.Show(_w,
                            L($"没有检测到 {name} 命令行（{exe}），先安装它。", $"{name} command line ({exe}) was not found; install it first."),
                            "Reverie", MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }
                    var args = QuotaProviders.LoginArgs(d.Key);
                    var command = args.Length > 0 ? exe + " " + args : exe;
                    try
                    {
                        var psi = d.Key == "antigravity" && exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                            ? new System.Diagnostics.ProcessStartInfo(exePath, args) { UseShellExecute = true }
                            : new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c start \"\" cmd.exe /k " + command)
                        {
                            UseShellExecute = true,
                        };
                        System.Diagnostics.Process.Start(psi);
                    }
                    catch (Exception ex)
                    {
                        System.Windows.MessageBox.Show(_w, ex.Message, "Reverie", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }, tone: SkTone.Ghost);
                trailing = _b.HStack(8, plan, signIn);
            }
            var brand = d.Key switch
            {
                "claude" => _b.Tile("✳", "FF7A3D", "FFA25E", 30),
                "codex" => _b.Tile("G", ProviderArt.CodexA, ProviderArt.CodexB, 30),
                _ => _b.Tile("G", "7B5CFF", "A58CFF", 30),
            };
            AddLocal(_b.Item(name, status: status, tone: tone, minHeight: 64, leading: brand, trailing: trailing));
        }
        if (localCount == 0)
        {
            locals.Children.Add(new Border
            {
                Padding = new Thickness(20, 16, 20, 16),
                Child = _b.Text(L("没有检测到本机数据源", "No local sources detected"), 13, 480, Sk.Brush(T.Text2)),
            });
        }
        Add(_b.Section(L("本机数据源", "Local sources"), L("自动检测", "Auto-detected"), refreshTrailing, _b.Group(locals)), 0);

        // Extra providers
        var enabled = AppSettings.EnabledExtraProviders;
        string meta = L($"{ExtraCatalog.Length} 家 · 已启用 {enabled.Count}", $"{ExtraCatalog.Length} · {enabled.Count} on");
        _w.EnsureExtraSelection();
        var editorHost = new Border { VerticalAlignment = VerticalAlignment.Stretch };
        Grid.SetColumn(editorHost, 2);

        // A vertical StackPanel measured the viewer at infinity. The outer
        // frame clipped its children, while the viewer saw no scrollable area.
        var listCol = new Grid { Margin = new Thickness(12) };
        listCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        listCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var sv = new ScrollViewer
        {
            Name = "ProviderList",
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = Brushes.Transparent, Margin = new Thickness(0, 4, 0, 0),
            Padding = new Thickness(0, 0, 0, 8)
        };
        var search = _b.Field(L("搜索服务", "Search"), _w.ExtraSearch ?? "", v =>
        {
            _w.ExtraSearch = v;
            RefreshList();
            sv.ScrollToTop();
        }, withSearchIcon: true);
        listCol.Children.Add(search);
        Grid.SetRow(sv, 1);
        listCol.Children.Add(sv);
        void RefreshList()
        {
            var query = (_w.ExtraSearch ?? "").Trim().ToLowerInvariant();
            var matches = ExtraCatalog.Where(e => query.Length == 0
                || L(e.Zh, e.En).ToLowerInvariant().Contains(query) || e.Id.Contains(query)).ToList();
            var on = matches.Where(e => enabled.Contains(e.Id)).ToList();
            var off = matches.Where(e => !enabled.Contains(e.Id)).ToList();
            var inner = new StackPanel { Orientation = Orientation.Vertical };
            void Header(string text) => inner.Children.Add(new Border
            {
                Padding = new Thickness(12, 10, 12, 4),
                Child = _b.Text(text, 13, 560, Sk.Brush(T.Text3)),
            });
            if (on.Count > 0) Header(L("已启用", "On"));
            foreach (var e in on) inner.Children.Add(ProviderItem(e));
            if (off.Count > 0) Header(L("未启用", "Off"));
            foreach (var e in off) inner.Children.Add(ProviderItem(e));
            if (on.Count == 0 && off.Count == 0)
                inner.Children.Add(new Border { Padding = new Thickness(12), Child = _b.Text(L("没有匹配的服务", "No match"), 13, 480, Sk.Brush(T.Text2)) });
            sv.Content = inner;

            FrameworkElement ProviderItem((string Id, string Zh, string En, string Input, bool AcceptsWeb) e)
            {
                bool selected = _w.SelectedExtraProvider == e.Id;
                bool enabled2 = enabled.Contains(e.Id);
                bool ready = enabled2 && IsReady(e);
                var g = new Grid { Height = 40, Background = selected ? Sk.Brush(T.Accent.WithAlphaFor(T, 0.13)) : Brushes.Transparent, Cursor = Cursors.Hand };
                // make capsule highlight
                var capsuleBg = new Border
                {
                    CornerRadius = new CornerRadius(20),
                    Background = selected ? Sk.Alpha(T.Accent, 0.13) : Brushes.Transparent,
                };
                g.Children.Add(capsuleBg);
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
                var name = L(e.Zh, e.En);
                row.Children.Add(_b.Tile(name[..1].ToUpperInvariant(), "6E655C", "8A8075", 24));
                var tb = _b.Text(name, 14, selected ? 640 : 560, Sk.Brush(selected ? T.AccentText : T.Text));
                tb.Margin = new Thickness(10, 0, 0, 0);
                row.Children.Add(tb);
                if (ready)
                {
                    var dot = new Ellipse { Width = 7, Height = 7, Fill = Sk.Brush(T.Ok), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
                    g.Children.Add(dot);
                }
                g.Children.Add(row);
                g.MouseLeftButtonDown += (_, e2) =>
                {
                    e2.Handled = true;
                    if (_w.SelectedExtraProvider == e.Id) return;
                    var offset = sv.VerticalOffset;
                    _w.SelectedExtraProvider = e.Id;
                    RefreshList();
                    sv.ScrollToVerticalOffset(offset);
                    editorHost.Child = BuildEditor(ExtraCatalog.First(x => x.Id == _w.SelectedExtraProvider));
                };
                return g;
            }
        }
        RefreshList();

        var divider = new Rectangle { Width = 1, Fill = Sk.Alpha(T.Text, 0.07), HorizontalAlignment = HorizontalAlignment.Left };
        var grid = new Grid { Height = 340 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(248) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(listCol);
        Grid.SetColumn(divider, 1);
        grid.Children.Add(divider);
        grid.Children.Add(editorHost);
        editorHost.Child = BuildEditor(ExtraCatalog.First(x => x.Id == _w.SelectedExtraProvider));

        Add(_b.Section(L("扩展额度接口", "More usage APIs"), meta, null, _b.Group(grid)));
        return root;
    }

    private bool IsReady((string Id, string Zh, string En, string Input, bool AcceptsWeb) e)
    {
        if (!AppSettings.ExtraCredentials.TryGetValue(e.Id, out var c) || c is null) return false;
        bool key = !string.IsNullOrWhiteSpace(c.ApiKey);
        bool cookie = !string.IsNullOrWhiteSpace(c.WebCookie);
        bool accessId = !string.IsNullOrWhiteSpace(c.AccessKeyId);
        bool url = c.BaseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || c.BaseUrl.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase) || c.BaseUrl.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase);
        return e.Input switch
        {
            "key" => key,
            "regionalKey" => key || (e.AcceptsWeb && cookie),
            "urlAndKey" => key && url,
            "accessKeyPair" => key && accessId,
            _ => cookie,
        };
    }

    private FrameworkElement BuildEditor((string Id, string Zh, string En, string Input, bool AcceptsWeb) svc, bool compact = false)
    {
        var draft = _w.DraftFor(svc.Id);
        bool enabled = AppSettings.EnabledExtraProviders.Contains(svc.Id);
        bool hasSaved = AppSettings.ExtraCredentials.TryGetValue(svc.Id, out var saved) && saved is not null && saved.HasAny;
        string SaveProblem()
        {
            if (AppSettings.CredentialIssue is not { } issue) return "";
            string reason = issue.Code switch
            {
                unchecked((int)0x80070020) or unchecked((int)0x80070021) => L("文件被占用，请稍后重试","File busy. Try again shortly"),
                unchecked((int)0x80070005) when issue.Stage==AppSettings.SaveStage.Commit =>
                    L("Windows 不允许替换旧文件，原凭证已保留","Replace denied. Original preserved"),
                unchecked((int)0x80070005) when issue.Stage==AppSettings.SaveStage.Read =>
                    L("Windows 不允许读取旧文件，原凭证已保留","Read denied. Original preserved"),
                unchecked((int)0x80070005) when issue.Stage==AppSettings.SaveStage.Write =>
                    L("Windows 不允许写入凭证文件","Windows denied writing the file"),
                unchecked((int)0x80070070) => L("磁盘空间不足","Not enough disk space"),
                _ => issue.Stage switch
                {
                    AppSettings.SaveStage.Read => L("原凭证无法读取，已保留原文件","Cannot read existing file. Original preserved"),
                    AppSettings.SaveStage.Prepare => L("无法创建保存目录","Cannot create folder"),
                    AppSettings.SaveStage.Encrypt => L("Windows 用户加密失败","Windows encryption failed"),
                    AppSettings.SaveStage.Verify => L("加密校验失败，未替换原文件","Verification failed. Original preserved"),
                    AppSettings.SaveStage.Commit => L("无法替换凭证文件","Could not replace file"),
                    _ => L("无法写入凭证文件","Could not write file"),
                }
            };
            return $"{reason}  ({issue.Code:X8})";
        }
        var root = new StackPanel { Orientation = Orientation.Vertical };
        var header = new Grid { MinHeight = 76, Margin = new Thickness(20, 0, 20, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = L(svc.Zh, svc.En);
        var tile = _b.Tile(name[..1].ToUpperInvariant(), "6E655C", "8A8075", 30);
        tile.Margin = new Thickness(0, 0, 12, 0);
        header.Children.Add(tile);
        var titleCol = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
        titleCol.Children.Add(_b.Text(name, 17, 640));
        if (enabled)
        {
            var (text, tone) = IsReady(svc) ? (L("已填写凭证", "Credentials saved"), StatusTone.Ok)
                : (L("请填写凭证", "Enter credentials"), StatusTone.Warn);
            if (svc.Id == "deepseek" && hasSaved && _w.Host?.Quota is { } q)
            {
                if (q.Problem(svc.Id) is { } problem) (text,tone) = (problem.ShortText(),StatusTone.Warn);
                else if (q.UpdatedAt(svc.Id) is DateTime time)
                    text = L("余额已更新 · ","Balance updated · ") + time.ToString("HH:mm");
                else text = L("已保存 · 等待查询","Saved · waiting for refresh");
            }
            var st = _b.Status(text, tone);
            st.Margin = new Thickness(0, 3, 0, 0);
            st.HorizontalAlignment = HorizontalAlignment.Left;
            titleCol.Children.Add(st);
        }
        else titleCol.Children.Add(_b.Text(L("未启用", "Off"), 13, 480, Sk.Brush(T.Text2)));
        Grid.SetColumn(titleCol, 1);
        header.Children.Add(titleCol);
        var sw = _b.Switch(enabled, v =>
        {
            if (v) { if (!AppSettings.EnabledExtraProviders.Contains(svc.Id)) AppSettings.EnabledExtraProviders.Add(svc.Id); }
            else AppSettings.EnabledExtraProviders.RemoveAll(x => x == svc.Id);
            if (!AppSettings.TrySave())
            {
                if (enabled) AppSettings.EnabledExtraProviders.Add(svc.Id);
                else AppSettings.EnabledExtraProviders.RemoveAll(x=>x==svc.Id);
                MessageBox.Show(L("未能保存开关状态。", "Could not save setting."));
            }
            else
            {
                _w.Host?.Quota.Invalidate(svc.Id);
                _w.Host?.ApplyUsageLive();
                if (v && hasSaved) _w.Host?.ForceQuotaRefresh();
            }
            _w.RebuildAll();
        });
        Grid.SetColumn(sw, 2);
        header.Children.Add(sw);
        root.Children.Add(header);
        root.Children.Add(new Border { Height = 1, Background = Sk.Alpha(T.Text, 0.07) });

        var fields = new StackPanel { Orientation = Orientation.Vertical };
        FrameworkElement FieldRow(string title, FrameworkElement field, bool last = false)
        {
            var sp = new StackPanel { Orientation = Orientation.Vertical };
            field.Width = 260;
            sp.Children.Add(_b.Item(title, trailing: field));
            if (!last) sp.Children.Add(_b.Hairline());
            return sp;
        }
        FrameworkElement SecretRow(string title, string value, string placeholder, Action<string> onChange, bool last = false) =>
            FieldRow(title, _b.Field(placeholder, value, onChange, secure: true), last);

        bool hasRegion = svc.Input is "regionalKey" or "regionalWeb";
        if (hasRegion)
        {
            fields.Children.Add(_b.Item(L("站点", "Region"), trailing: _b.Segments(
                new[] { (L("自动", "Auto"), "auto"), (L("国内", "China"), "cn"), (L("国际", "Global"), "global") },
                draft.Region, v => { draft.Region = v; })));
            fields.Children.Add(_b.Hairline());
        }
        if (svc.Input == "urlAndKey")
            fields.Children.Add(FieldRow(L("服务网址", "Base URL"), _b.Field("https://", draft.BaseUrl, v => draft.BaseUrl = v)));
        if (svc.Input == "accessKeyPair")
        {
            fields.Children.Add(SecretRow("AccessKey ID", draft.AccessKeyId, hasSaved ? L("已保存 · 输入新值替换", "Saved · type to replace") : L("粘贴到这里", "Paste here"), v => draft.AccessKeyId = v));
            fields.Children.Add(SecretRow(L("AccessKey Secret", "Secret Access Key"), draft.ApiKey, hasSaved ? L("已保存 · 输入新值替换", "Saved · type to replace") : L("粘贴到这里", "Paste here"), v => draft.ApiKey = v));
        }
        else if (svc.Input is not ("web" or "regionalWeb"))
        {
            fields.Children.Add(SecretRow(svc.Id == "chatbox" ? L("许可证密钥", "License key") : L("接口密钥", "API key"),
                draft.ApiKey, hasSaved ? L("已保存 · 输入新值替换", "Saved · type to replace") : L("粘贴到这里", "Paste here"), v => draft.ApiKey = v));
        }
        if (svc.AcceptsWeb || svc.Input is "web" or "regionalWeb")
        {
            fields.Children.Add(SecretRow(L("网页 Cookie", "Web cookie"), draft.WebCookie,
                hasSaved ? L("已保存 · 输入新值替换", "Saved · type to replace") : L("粘贴到这里", "Paste here"), v => draft.WebCookie = v));
        }
        if (svc.Id != "deepseek" || !compact) fields.Children.Add(FieldRow(L("档位铭牌", "Plan badge"),
            _b.Field(L("不显示", "Hidden"), AppSettings.ExtraPlanLabels.TryGetValue(svc.Id, out var pl) ? pl ?? "" : "", v =>
            {
                if (string.IsNullOrWhiteSpace(v)) AppSettings.ExtraPlanLabels.Remove(svc.Id);
                else AppSettings.ExtraPlanLabels[svc.Id] = v;
            }), last: true));

        var scroll = new ScrollViewer
        {
            Content = fields,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        root.Children.Add(scroll);

        // footer
        var footerGrid = new Grid { Margin = new Thickness(20, 14, 20, 14) };
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var failureTb = _b.Text(SaveProblem(), 13, 480, T.DangerBrush, wrap:true);
        var clearBtn = _b.Button(L("清除凭证", "Clear credentials"), () =>
        {
            if (!AppSettings.UpdateCredential(svc.Id,null)) { failureTb.Text = SaveProblem(); return; }
            AppSettings.EnabledExtraProviders.RemoveAll(id => id == svc.Id);
            _w.Host?.Quota.Invalidate(svc.Id);
            _w.Host?.ApplyUsageLive();
            if (!AppSettings.TrySave()) MessageBox.Show(L("密钥已清除，开关状态未保存。","Key cleared. Could not save switch."));
            _w.ExtraDrafts.Remove(svc.Id);
            _w.RebuildAll();
        }, SkTone.Danger, enabled: hasSaved);
        footerGrid.Children.Add(clearBtn);
        failureTb.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(failureTb, 1);
        footerGrid.Children.Add(failureTb);

        bool CanSave()
        {
            var savedCred = AppSettings.ExtraCredentials.TryGetValue(svc.Id, out var s0) ? s0 : null;
            bool key = !string.IsNullOrWhiteSpace(draft.ApiKey) || !string.IsNullOrWhiteSpace(savedCred?.ApiKey);
            bool cookie = !string.IsNullOrWhiteSpace(draft.WebCookie) || !string.IsNullOrWhiteSpace(savedCred?.WebCookie);
            bool access = !string.IsNullOrWhiteSpace(draft.AccessKeyId) || !string.IsNullOrWhiteSpace(savedCred?.AccessKeyId);
            var url = !string.IsNullOrWhiteSpace(draft.BaseUrl) ? draft.BaseUrl : savedCred?.BaseUrl ?? "";
            bool urlOk = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase);
            return svc.Input switch
            {
                "key" => key,
                "regionalKey" => key || (svc.AcceptsWeb && cookie),
                "urlAndKey" => key && urlOk,
                "accessKeyPair" => key && access,
                _ => cookie,
            };
        }
        var saveBtn = _b.Button(L("保存并刷新", "Save & refresh"), () =>
        {
            if (!CanSave()) { failureTb.Text = L("请先填写凭证", "Enter credentials"); return; }
            var savedCred = AppSettings.ExtraCredentials.TryGetValue(svc.Id, out var s0) ? s0 : new ExtraCredential();
            string Pick(string typed, string old) => string.IsNullOrWhiteSpace(typed) ? old : typed.Trim();
            var cred = new ExtraCredential
            {
                ApiKey = Pick(draft.ApiKey, savedCred.ApiKey),
                WebCookie = Pick(draft.WebCookie, savedCred.WebCookie),
                Region = draft.Region,
                BaseUrl = Pick(draft.BaseUrl, savedCred.BaseUrl),
                AccessKeyId = Pick(draft.AccessKeyId, savedCred.AccessKeyId),
            };
            if (!AppSettings.UpdateCredential(svc.Id, cred))
            {
                failureTb.Text = SaveProblem();
                return;
            }
            _w.Host?.Quota.Invalidate(svc.Id);
            if (!AppSettings.EnabledExtraProviders.Contains(svc.Id)) AppSettings.EnabledExtraProviders.Add(svc.Id);
            if (!AppSettings.TrySave()) MessageBox.Show(L("密钥已加密保存，启用状态未保存。", "Key saved. Could not persist switch."));
            _w.Host?.ApplyUsageLive();
            _w.ExtraDrafts.Remove(svc.Id);
            _w.RebuildAll();
            _w.Host?.ForceQuotaRefresh();
        }, SkTone.Primary);
        var footRight = new StackPanel { Orientation = Orientation.Horizontal };
        footRight.Children.Add(saveBtn);
        Grid.SetColumn(footRight, 2);
        footerGrid.Children.Add(footRight);
        root.Children.Add(new Border
        {
            BorderBrush = Sk.Alpha(T.Text, 0.07),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = footerGrid,
        });
        return root;
    }

    private static bool OnPath(string exe)
    {
        try
        {
            var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator);
            var exts = new[] { "", ".exe", ".cmd", ".bat" };
            foreach (var dir in paths)
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                foreach (var ext in exts)
                {
                    try { if (System.IO.File.Exists(System.IO.Path.Combine(dir.Trim(), exe + ext))) return true; } catch { }
                }
            }
        }
        catch { }
        return false;
    }

    // ------------------------------------------------------------ 屏幕与通用

    private FrameworkElement BuildScreen()
    {
        var root = new StackPanel { Orientation = Orientation.Vertical };
        void Add(FrameworkElement el, double top = 24)
        {
            el.Margin = new Thickness(0, top, 0, 0);
            root.Children.Add(el);
        }
        var monitors = ScreenLocator.All();
        var secondary = monitors.Where(m => !m.Primary).ToList();
        var picked = AppSettings.Ambient.Windowed ? null : ScreenLocator.Peek();
        bool connected = picked is { Device: not null };
        var target = AppSettings.Ambient.Windowed ? SettingsWindow.WindowChoice : AppSettings.TargetDisplay;
        string targetTitle = picked is { Device: not null } p ? p.Name : L("未检测到副屏", "No second display");
        string targetStatusText = connected
            ? $"{picked!.Value.Width}×{picked.Value.Height} · " + (string.IsNullOrEmpty(target) ? L("自动选择", "Automatic") : L("已指定", "Pinned"))
            : L("未连接", "Not connected");
        var statusTone = connected ? StatusTone.Ok : StatusTone.Warn;

        var choices = new List<(string, string)> {
            (L("小窗模式 · 主屏居中","Window mode · main display"), SettingsWindow.WindowChoice),
            (L("自动 · 识别小副屏", "Auto-detect a small display"), "") };
        foreach (var m in secondary)
            choices.Add(($"{m.Name} · {m.Width}×{m.Height}", m.Uuid));
        var displayChoice = _b.Choice(L("目标屏幕", "Target display"), choices, target,
            _w.SelectDisplay, display: L("更换", "Change"));
        System.Windows.Automation.AutomationProperties.SetName(displayChoice,L("更换目标屏幕","Change target display"));

        var displayGroup = new StackPanel { Orientation = Orientation.Vertical };
        if(AppSettings.Ambient.Windowed)
        {
            displayGroup.Children.Add(_b.Item(L("小窗模式","Window mode"),L("主屏居中","Centered on main display"),
                trailing:displayChoice));
        }
        else
        {
            displayGroup.Children.Add(_b.Item(targetTitle, status: targetStatusText, tone: statusTone,
                leading: _b.TileSymbol("M3,3 H15 V14 H3 Z M6,17 H12 M9,14 V17", 30), trailing: displayChoice));
        }
        displayGroup.Children.Add(_b.Hairline());
        void LaunchPreview(string option)
        {
            try
            {
                var exe=System.IO.Path.Combine(AppContext.BaseDirectory,"ReverieWin.exe");
                using var preview=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,option){UseShellExecute=false});
            }
            catch (Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                MessageBox.Show(_w,L("无法打开模拟器，请检查安装文件。","Cannot open the simulator. Check your installation."),"Reverie");
            }
        }
        displayGroup.Children.Add(_b.Item(L("副屏模拟器","Panel simulator"),
            L("跟随本机读取已保存的设置和真实数据，播放按钮会控制本机播放器。","Live preview uses saved settings, real data and real player controls."),
            trailing:_b.HStack(8,
                _b.Button(L("离线示例","Offline demo"),()=>LaunchPreview("--simulator")),
                _b.Button(L("跟随本机","Live preview"),()=>LaunchPreview("--simulator-live"),SkTone.Selected))));
        Add(_b.Section(L("目标副屏", "Second display"), null, null, _b.Group(displayGroup)), 0);
        if (picked is { Primary: false } screen) Add(BuildPanelTone(screen));
        if (!AppSettings.Ambient.Windowed)
        {
            var windowGroup = new StackPanel();
            windowGroup.Children.Add(_b.Item(L("阻止窗口进入副屏", "Keep windows off the panel"),
                L("拖到边缘时拦住普通窗口，鼠标和桌宠不受影响。", "Stops ordinary windows at the edge. Pets and pointer stay free."),
                trailing: _b.Switch(AppSettings.EvictorEnabled, v =>
                {
                    AppSettings.EvictorEnabled = v;
                    AppSettings.Save();
                    _w.Host?.ApplyWindowGuardLive();
                    _w.RebuildAll();
                })));
            windowGroup.Children.Add(_b.Hairline());
            windowGroup.Children.Add(_b.Item(L("光标锁（鼠标进不了副屏）", "Cursor lock (pointer can't enter the display)"), trailing: _b.Switch(
                AppSettings.CursorFenceEnabled, v => { AppSettings.CursorFenceEnabled = v; AppSettings.Save(); _w.Host?.ApplyCursorFenceLive(); _w.RebuildAll(); })));
            windowGroup.Children.Add(_b.Hairline());
            windowGroup.Children.Add(_b.Item(L("辅助功能权限", "Accessibility"), status: L("已开启", "On"), tone: StatusTone.Ok));
            windowGroup.Children.Add(_b.Hairline());
            windowGroup.Children.Add(_b.Item(L("面板位置", "Panel position"), trailing: _b.Button(L("重新固定到副屏", "Re-pin to display"), () =>
            {
                if (_w.Host is {} host) host.RepinPanel();
                else _w.RebuildAll();
            })));
            Add(_b.Section(L("窗口与光标", "Windows and cursor"), null, null, _b.Group(windowGroup)));
        }

        var autostart = Autostart.IsOn();
        var sysGroup = new StackPanel { Orientation = Orientation.Vertical };
        sysGroup.Children.Add(_b.Item(L("开机自动启动", "Launch at login"), trailing: _b.Switch(autostart, v =>
        {
            Autostart.Set(v);
            _w.RebuildAll();
        })));
        var updateRow=new ContentControl();
        void ShowUpdate()
        {
            updateRow.Content=_b.Item(L("检查 Windows 更新","Check for Windows updates"),
                WindowsUpdates.Status,trailing:_b.HStack(10,
                _b.Button(L("查看发布页","Releases"),WindowsUpdates.OpenReleases),
                _b.Switch(AppSettings.CheckWindowsUpdates,enabled=>{
                    bool previous=AppSettings.CheckWindowsUpdates;
                    AppSettings.CheckWindowsUpdates=enabled;
                    if(AppSettings.TrySave()) WindowsUpdates.Configure();
                    else
                    {
                        AppSettings.CheckWindowsUpdates=previous;
                        MessageBox.Show(_w,L("保存失败，已保留原设置。","Could not save. Previous value kept."));
                    }
                    ShowUpdate();
                })));
        }
        updateRow.Loaded+=(_,_)=>{WindowsUpdates.Changed+=ShowUpdate;ShowUpdate();};
        updateRow.Unloaded+=(_,_)=>WindowsUpdates.Changed-=ShowUpdate;
        ShowUpdate();
        sysGroup.Children.Add(_b.Hairline());
        sysGroup.Children.Add(updateRow);
        Add(_b.Section(L("系统", "System"), WindowsUpdates.Label, null, _b.Group(sysGroup)));
        return root;
    }
}

internal static class BrushExt
{
    public static Color WithAlphaFor(this Color c, SettingsTheme t, double a) => Sk.AlphaColor(c, a);
}

/// <summary>Mini theme preview used by the backdrop swatches (draws a ring + two text bars).</summary>
public sealed class SkSwatchPreview : FrameworkElement
{
    private readonly string _backdrop;
    public SkSwatchPreview(string backdrop) { _backdrop = backdrop; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 2 || h <= 2) return;
        dc.PushClip(new RectangleGeometry(new Rect(0,0,w,h),13,13));
        if (_backdrop == "system")
        {
            DrawSample(dc, new Rect(0, 0, w / 2, h), SettingsTheme.For("night"), true);
            DrawSample(dc, new Rect(w / 2, 0, w - w / 2, h), SettingsTheme.For("light"), true);
        }
        else
        {
            DrawSample(dc, new Rect(0, 0, w, h), SettingsTheme.For(_backdrop), false);
        }
        dc.Pop();
    }

    private void DrawSample(DrawingContext dc, Rect area, SettingsTheme t, bool half)
    {
        dc.PushClip(new RectangleGeometry(area));
        dc.DrawRectangle(SettingsTheme.WindowBrush(t, AppSettings.GlowStrength), null, area);
        double pad = half ? 10 : 14;
        var panel = new Rect(area.X + pad, area.Y + pad, Math.Max(0, area.Width - pad * 2), Math.Max(0, area.Height - pad * 2));
        dc.DrawRoundedRectangle(t.PanelBrush, null, panel, 10, 10);
        double contentPad = half ? 0 : 12;
        double cx = half ? panel.X+panel.Width/2 : panel.X + contentPad + 13;
        double cy = panel.Y + panel.Height / 2;
        // ring
        var ringPen = new Pen(new SolidColorBrush(t.Accent.WithAlphaFor(t, 0.15)), 4);
        dc.DrawEllipse(null, ringPen, new Point(cx, cy), 11, 11);
        var wash = new Pen(new LinearGradientBrush(t.Accent, t.AccentEnd, 0), 4)
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round,
        };
        wash.Freeze();
        // arc from -90° through 0.72 * 360°
        double start = -Math.PI / 2, sweep = Math.PI * 2 * 0.72, r = 11;
        var p0 = new Point(cx + r * Math.Cos(start), cy + r * Math.Sin(start));
        var p1 = new Point(cx + r * Math.Cos(start + sweep), cy + r * Math.Sin(start + sweep));
        bool large = sweep > Math.PI;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(p0, false, false);
            ctx.ArcTo(p1, new Size(r, r), 0, large, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, wash, geo);
        if (!half)
        {
            double startX = panel.X + contentPad + 26 + 10;
            double avail = Math.Max(0, panel.Right - contentPad - startX);
            double barH = 5, gap = 6;
            double totalH = barH * 2 + gap;
            double y0 = cy - totalH / 2;
            var b1 = new SolidColorBrush(t.Text.WithAlphaFor(t, 0.75));
            var b2 = new SolidColorBrush(t.Text.WithAlphaFor(t, 0.30));
            dc.DrawRoundedRectangle(b1, null, new Rect(startX, y0, avail * 0.85, barH), 2.5, 2.5);
            dc.DrawRoundedRectangle(b2, null, new Rect(startX, y0 + barH + gap, avail * 0.55, barH), 2.5, 2.5);
        }
        dc.Pop();
    }
}

/// <summary>Launch-at-login via HKCU\...\Run (Windows counterpart of Autostart.swift).</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ReverieWin";

    public static bool IsOn()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string s && s.Length > 0;
        }
        catch { return false; }
    }

    public static void Set(bool on)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null) return;
            if (on)
            {
                if (App.LoginCommand is { } command) key.SetValue(ValueName,command);
            }
            else key.DeleteValue(ValueName, false);
        }
        catch { }
    }
}
