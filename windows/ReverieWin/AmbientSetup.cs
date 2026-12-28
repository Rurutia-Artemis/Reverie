using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ReverieWin.Services;
using static ReverieWin.Sk;

namespace ReverieWin;

// This window is only constructed on first launch. Subsequent edits use
// the same controls directly inside the existing SettingsWindow.
internal sealed class AmbientSetup : Window
{
    private readonly AmbientEditor _editor;

    internal AmbientSetup(PanelMonitor? sample=null)
    {
        Title="Reverie  ·  "+Tr("桌搭与轮播","Desk & rotation");
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var area=SystemParameters.WorkArea;
        Width=Math.Min(1072,area.Width-18); Height=Math.Min(830,area.Height-18);
        MinWidth=Math.Min(820,Width);MinHeight=Math.Min(560,Height);
        FontFamily=InterfaceFont;
        UseLayoutRounding=true;
        TextOptions.SetTextHintingMode(this,TextHintingMode.Animated);
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
        _editor=new AmbientEditor(this,sample);
        if(sample==null)ThemedFrame.Attach(this);
        PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Escape)return;
            if(!_editor.StopTrial())Close();
            e.Handled=true;
        };
        Closed+=(_,_)=>_editor.Dispose();
        _editor.Start();
    }

#if CALIBRATION
    internal FrameworkElement Sample(int step)=>_editor.Sample(step);
#endif
}

internal sealed partial class AmbientEditor : IDisposable
{
    private readonly Window _owner;
    private readonly bool _first;
    private AmbientPlan _draft;
    private BoardSettings _boards;
    private readonly List<PanelMonitor> _screens;
    private PanelMonitor? _target;
    private string _theme;
    private int _step;
    private bool _showClock=true, _closed;
    private SettingsTheme _t=null!;
    private SkBuilder _b=null!;
    private ScrollViewer? _scroll;
    private TextBlock _notice=null!;
    private AmbientSurface? _surface;
    private Window? _trial;
    private AmbientSurface? _trialSurface;
    private WallpaperEngine? _trialEngine;
    private AmbientClock? _previewClock,_trialClock;
    private SceneClockOverlay? _trialOverlay;
    private UniformGrid? _presetCards;
    private SkSlider? _framing;
    private SkToggle? _muteSwitch;
    internal void SyncWallpaperMute()=>_muteSwitch?.SetValue(AppSettings.WallpaperMuted,false);
    private int _request;
    private List<string> _selectedFiles=new();
    private WallpaperItem? _project;
    private TextBlock? _previewCaption;
#if CALIBRATION
    internal static bool CheckLiveFrame;
#endif

    internal AmbientEditor(Window owner,PanelMonitor? sample=null)
    {
        _owner=owner;
        _first=owner is AmbientSetup;
        _theme=_first?"night":AppSettings.Theme;
        _boards=sample!=null?new BoardSettings():BoardDocument.Restore()??new BoardSettings();
        _draft=_first?new AmbientPlan():AppSettings.Ambient.Normalized();
        _screens=sample is {} m?[m]:ScreenLocator.All().Where(x=>!x.Primary && x.Width>0 && x.Height>0).ToList();
        _target=ScreenTarget.Resolve(_screens,_first?"":AppSettings.TargetDisplay,"");
        if(_first && _target==null)_draft.Windowed=true;
        if(!_first)PrepareDraft();
        _draft.Enabled=true;
        if(_draft.LocalFile!=null || _draft.EngineScene)_showClock=false;
    }

    internal void Start()=>Build();

    internal bool StopTrial()
    {
        if(_picker!=null){CloseLibrary();Build();return true;}
        if(_trial==null)return false;
        _trial.Close();
        return true;
    }

    internal void Suspend()
    {
        CloseLibrary();
        _request++;
        StopTrial();
        _previewCaption=null;
        _surface?.Dispose();
        _surface=null;
        _previewClock=null;
    }

    public void Dispose()
    {
        _closed=true;
        Suspend();
    }

    private Button ActionButton(string label,Action click,SkTone tone=SkTone.Ghost,bool enabled=true,double height=32)
    {
        var button=_b.Button(label,click,tone,height,enabled:enabled);
        AutomationProperties.SetName(button,label);
        return button;
    }

    private static Grid Between(FrameworkElement left,FrameworkElement right)
    {
        var row=new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        Grid.SetColumn(right,1);
        left.VerticalAlignment=right.VerticalAlignment=VerticalAlignment.Center;
        row.Children.Add(left);row.Children.Add(right);
        return row;
    }

    private TextBlock Note(string value)=>_b.Text(value,13,480,Brush(_t.Text2),true);

    private void Step(int next)
    {
        _trial?.Close();
        _step=next;
        _scroll=null;
        Build();
    }

    private void Build()
    {
        CloseLibrary();
        StopTrial();
        _request++;
        _presetCards=null;
        // Only a two-page rotation has a choice of which page to preview.
        _showClock=_draft.WallpaperSelection switch
        {
            WallpaperPages.Clock=>true,
            WallpaperPages.Both=>_showClock,
            _=>false
        };
        double scroll=_scroll?.VerticalOffset??0;
        _previewCaption=null;
        _surface?.Dispose();
        _surface=null;
        _previewClock=null;
        _framing=null;
        var descriptor=_draft.Source=="engine"?WallpaperLibrary.ProjectFor(_draft.FileName):null;
        _project=descriptor==null?null:WallpaperLibrary.Read(descriptor);
        _t=SettingsTheme.For(_theme);
        _b=new SkBuilder(_t,Build);
        if(!_first){BuildPane(scroll);return;}
        var root=new Grid();
        var body=new Grid{Margin=new Thickness(38,20,38,18)};
        root.Children.Add(body);
        void Row(FrameworkElement child,GridLength height)
        {
            Grid.SetRow(child,body.RowDefinitions.Count);
            body.RowDefinitions.Add(new RowDefinition{Height=height});
            body.Children.Add(child);
        }
        string[] names=[Tr("选屏幕","Display"),Tr("选内容","Content"),Tr("设轮播","Rotation"),Tr("体验","Try it")];
        var steps=names.Select((s,i)=>ActionButton($"{i+1}   {s}",()=>Step(i),_step==i?SkTone.Primary:SkTone.Plain)).ToArray();
        var mark=new Image{Source=SeaSunset.Icon,Width=34,Height=34};
        RenderOptions.SetBitmapScalingMode(mark,BitmapScalingMode.HighQuality);
        var title=_b.HStack(9,mark,_b.Text("Reverie",22,720),Note(Tr("桌搭与轮播","Desk & rotation")));
        var head=Between(title,_b.HStack(3,steps));
        head.Margin=new Thickness(0,0,0,16);
        Row(head,GridLength.Auto);
        Row(PreviewScene(_step==2?138:240,out var clockTools),GridLength.Auto);
        var info=_b.Text($"{SourceTitle}     ·     {ScreenSize()}    "+Tr("预览","Preview"),13,560,Brush(_t.Text2));
        _previewCaption=info;
        info.TextTrimming=TextTrimming.CharacterEllipsis;
        var caption=Between(info,clockTools);
        caption.Margin=new Thickness(2,9,2,12);
        Row(caption,GridLength.Auto);

        var options=new StackPanel{Margin=new Thickness(0,8,0,10)};
        var heading=_b.Text(_step switch{
            0=>Tr("想把画面放在哪里？","Where should Reverie appear?"),
            1=>Tr("平时想看什么？","What would you like to see?"),
            2=>Tr("哪些页面一起轮播？","Which pages should rotate?"),
            _=>Tr("先看看实际效果","Try it on your display")
        },21,700);
        heading.Margin=new Thickness(22,13,22,7);
        options.Children.Add(heading);
        _notice=Note("");
        switch(_step)
        {
            case 0: ScreenOptions(options);break;
            case 1: ContentOptions(options);break;
            case 2: RotationOptions(options);break;
            default: Summary(options);break;
        }
        var group=_b.Group(options);
        group.VerticalAlignment=VerticalAlignment.Top;
        _scroll=new ScrollViewer{Content=group,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        _scroll.ScrollToVerticalOffset(scroll);
        Row(_scroll,new GridLength(1,GridUnitType.Star));
        var back=ActionButton(_step>0?Tr("‹   上一步","‹   Back"):Tr("取消","Cancel"),()=>{if(_step>0)Step(_step-1);else _owner.Close();},height:38);
        var next=ActionButton(_step==3?Tr("应用到屏幕","Apply"):Tr("下一步   ›","Next   ›"),()=>{
            if(_step<3)Step(_step+1);else Save(false);
        },SkTone.Primary,height:38);
        back.HorizontalAlignment=HorizontalAlignment.Left;
        back.MinWidth=next.MinWidth=100;
        if(_step==0)Warn(Tr("仅首次显示。取消后，下次启动只显示时钟。","Shown once. If cancelled, the next launch shows a clock."));
        if(_step==1)Warn(WallpaperHint());
        var bottom=Between(Between(back,_notice),next);
        _notice.MaxWidth=490;_notice.Margin=new Thickness(10,0,16,0);
        bottom.Margin=new Thickness(0,12,0,0);
        Row(bottom,GridLength.Auto);
        var surface=SettingsTheme.WindowBrush(_t,AppSettings.GlowStrength);
        if(_owner.Content is ThemedFrame frame)
        {
            frame.Background=surface;
            frame.Refresh(_t);
            frame.Body=root;
        }
        else
        {
            root.Background=surface;
            _owner.Content=root;
        }
    }

    private string ScreenSize()=>_draft.Windowed?Tr("小窗","Window"):_target is {} m?$"{m.Width} × {m.Height}":Tr("未连接","Disconnected");

    private string BuiltInName=>_t.Id=="pink"?Tr("湖上月色","Moon lake"):Tr("海上日落","Sea sunset");
    private string SourceTitle=>_draft.Source switch{
        "engine" when _draft.EngineVideo=>"Wallpaper Engine  ·  "+(_project?.Title??Path.GetFileName(_draft.FileName)),
        "engine" when _surface?.HasSceneFrame==true && _project!=null=>"Wallpaper Engine  ·  "+_project.Title+Tr("  ·  高清预览","  ·  HD preview"),
        "engine" when _project is {Preview.Length:>0}=>"Wallpaper Engine  ·  "+_project.Title+Tr("  ·  场景封面","  ·  Scene cover"),
        "engine"=>"Wallpaper Engine  ·  "+BuiltInName+Tr("占位"," preview"),
        "local"=>Path.GetFileName(_draft.FileName),
        _=>BuiltInName
    };

    private void PreviewChanged()
    {
        if(_surface?.HasSceneFrame==true && _previewCaption!=null)
            _previewCaption.Text=SourceTitle+"    ·    "+ScreenSize()+(_first?Tr("  预览","  Preview"):"");
        if(_surface?.FellBack==true)
            Warn(Tr($"文件无法播放，暂时显示「{BuiltInName}」。",$"Cannot play this file. Showing {BuiltInName}."));
        // A workshop cover may be square, pre-cropped, or absent. Its dimensions
        // cannot tell us whether the separately rendered scene has room to pan.
        else if(!_draft.EngineScene && _surface is { CanPanVertically:false } && _framing!=null)
        {
            _framing.IsEnabled=false;
            _framing.Opacity=.45;
            Warn(Tr("画面高度刚好铺满，没有可上下移动的部分。","The image fills the height exactly, with no vertical crop."));
        }
    }

    private string WallpaperHint()=>_draft.WallpaperSelection switch
    {
        WallpaperPages.Wall=>Tr("已关闭独立时钟页，其他页面照常显示。","The clock page is off. Other pages are unchanged."),
        WallpaperPages.Clock when !_draft.ClockOverWallpaper && _draft.Style=="classic"=>Tr("要把时钟叠在壁纸上，请在「背景方式」选择「整页背景」。",
            "Choose Full page under Backdrop to put the clock over your wallpaper."),
        WallpaperPages.Clock=>Tr("只保留带时钟的页面，其他轮播内容不变。","The clock replaces the plain wallpaper page. Other pages are unchanged."),
        WallpaperPages.Both when _draft.IdleWallpaper && _draft.Order.Contains(AmbientPlan.Music)
            =>Tr("停播时停留在纯壁纸。可手动翻到时钟页，或在「轮播」中关闭停留。","Stay on wallpaper when idle. Turn to the clock manually or disable the hold in Rotation."),
        WallpaperPages.Both=>Tr("壁纸和时钟分两页显示。点击预览切换查看，选「仅壁纸」可关闭时钟页。",
            "Wallpaper and clock are separate pages. Click the preview to switch. Wallpaper only turns the clock page off."),
        _=>Tr("壁纸和时钟均未加入轮播。选择上方模式即可添加。","Choose a mode above to add wallpaper or clock to the rotation.")
    };

    private FrameworkElement ClockTools(Action<WallpaperPages> select)
    {
        var choices=new List<(string,string)>{(Tr("仅壁纸","Wallpaper only"),nameof(WallpaperPages.Wall))};
        choices.Add((_draft.ClockOverWallpaper?Tr("带时钟","With clock"):Tr("时钟页","Clock page"),nameof(WallpaperPages.Clock)));
        choices.Add((_draft.Auto && !(_draft.IdleWallpaper && _draft.Order.Contains(AmbientPlan.Music))
            ?Tr("两页轮播","Rotate both"):Tr("保留两页","Both pages"),nameof(WallpaperPages.Both)));
        var modes=_b.Segments(choices,_draft.WallpaperSelection.ToString(),k=>select(Enum.Parse<WallpaperPages>(k)),true);
        if(!_showClock)return modes;
        var reset=ActionButton(Tr("时钟归位","Reset clock"),()=>{
            _draft.ClockX=0;
            _draft.ClockY=.5;
            _previewClock?.Place();
            _trialClock?.Place();
            _trialOverlay?.Place();
        });
        return _b.HStack(10,Note(Tr("可拖动时钟","Drag the clock")),reset,modes);
    }

    private Viewbox PreviewScene(double maxHeight,out FrameworkElement tools)
    {
        var preview=new Viewbox{Child=Scene(out _surface,out _previewClock,true),Stretch=Stretch.Uniform,MaxHeight=maxHeight,
            HorizontalAlignment=HorizontalAlignment.Center,Cursor=Cursors.Hand};
        var controls=new Border();
        controls.Child=ClockTools(Select);
        tools=controls;
        void Select(WallpaperPages pages)
        {
            _draft.SelectWallpaper(pages);
            UpdatePreview(pages!=WallpaperPages.Wall);
        }
        void UpdatePreview(bool show)
        {
            _showClock=show;
            // A full-page video can keep playing while only the clock overlay changes.
            if(!_draft.ClockOverWallpaper || _previewClock==null || (_first && _step>=2)){Build();return;}
            StopTrial();
            _previewClock.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            controls.Child=ClockTools(Select);
            if(_presetCards!=null)FillPresets(_presetCards);
            if(!_first || _step==1)Warn(WallpaperHint());
        }
        preview.SizeChanged+=(_,e)=>preview.Clip=new RectangleGeometry(new Rect(e.NewSize),20,20);
        // Only a click which began on the backdrop switches modes. A clock drag owns its whole gesture.
        Point? pressed=null;
        preview.PreviewMouseLeftButtonDown+=(_,_)=>pressed=null;
        preview.MouseLeftButtonDown+=(_,e)=>pressed=e.GetPosition(preview);
        preview.MouseLeftButtonUp+=(_,e)=>{
            if(pressed is not {} start)return;
            pressed=null;
            var movement=e.GetPosition(preview)-start;
            if(Math.Abs(movement.X)>SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(movement.Y)>SystemParameters.MinimumVerticalDragDistance)return;
            if(_draft.WallpaperSelection==WallpaperPages.Both)UpdatePreview(!_showClock);
            else Select(_showClock?WallpaperPages.Wall:WallpaperPages.Clock);
        };
        _surface.SourceChanged+=PreviewChanged;
        return preview;
    }

    // Frame the preview and trial on the same logical canvas as the live page.
    private Grid Scene(out AmbientSurface surface,out AmbientClock? clock,bool edit=false)
    {
        var canvas=BoardCanvas.FromScreen(_draft.Windowed?1920:_target?.Width??1920,_draft.Windowed?462:_target?.Height??462);
        double w=canvas.Width,h=canvas.Height;
        var frame=new Grid{Width=w,Height=h,Background=Brush(_t.Bg),ClipToBounds=true};
        surface=new AmbientSurface();
#if CALIBRATION
        if(CheckLiveFrame)
#endif
        if(edit && _draft.EngineScene && _project is {Type:"scene"})surface.ScenePreview=_project;
        surface.SetSource(_draft.EngineScene?_project?.Preview:_draft.LocalFile,_draft.Focus,_t.Id);
        bool behind=!_showClock || _draft.ClockOverWallpaper;
        if(!behind)
        {
            MainWindow.PaintBoardLight(frame,Palette.For(_t.Id),canvas);
            frame.Children.Add(new Border { Background=BackdropFinish.Panel(Palette.For(_t.Id)), IsHitTestVisible=false });
            if(_draft.Style=="tile")
            {
                surface.Width=w*.41;surface.Height=h*.85;
                surface.Margin=new Thickness(0,0,w*.04,0);
                surface.HorizontalAlignment=HorizontalAlignment.Right;
                surface.Clip=new RectangleGeometry(new Rect(0,0,surface.Width,surface.Height),28,28);
            }
            else surface.Visibility=Visibility.Collapsed;
        }
        frame.Children.Add(surface);
        clock=_showClock || (edit && _draft.ClockOverWallpaper)
            ?new AmbientClock(_draft,canvas,Palette.For(_t.Id).Text,edit?()=>{_trialClock?.Place();_trialOverlay?.Place();}:null):null;
        if(clock!=null)
        {
            if(!_showClock)clock.Visibility=Visibility.Collapsed;
            frame.Children.Add(clock);
        }
        return frame;
    }

    private void Hint(StackPanel rows,string value)
    {
        var hint=Note(value);
        hint.Margin=new Thickness(22,0,22,14);
        rows.Children.Add(hint);
    }

    private void Item(StackPanel rows,string text,FrameworkElement action,string? detail=null,bool line=true)
    {
        if(line)rows.Children.Add(_b.Hairline());
        rows.Children.Add(_b.Item(text,detail,trailing:action,minHeight:detail==null?48:58,padV:5,wrapTitle:true));
    }

    private void ScreenOptions(StackPanel rows)
    {
        Hint(rows,Tr("主屏不会被全屏覆盖。可以先试放，再决定是否使用。","Your main display stays free. Try a preview before applying."));
        foreach(var screen in _screens)
        {
            bool selected=!_draft.Windowed && screen==_target;
            Item(rows,screen.Name,_b.HStack(8,ActionButton(Tr("识别屏幕","Identify"),()=>{
                var original=(_target,_draft.Windowed);
                _target=screen;_draft.Windowed=false;
                try{TryPanel(3);}finally{(_target,_draft.Windowed)=original;}
            }),ActionButton(selected?Tr("已选择","Selected"):Tr("选择","Select"),
                ()=>{_target=screen;_draft.Windowed=false;Build();},selected?SkTone.Primary:SkTone.Ghost)),
                $"{screen.Width} × {screen.Height}");
        }
        Item(rows,Tr("小窗模式","Window mode"),ActionButton(_draft.Windowed?Tr("已选择","Selected"):Tr("选择","Select"),
            ()=>{_draft.Windowed=true;Build();},_draft.Windowed?SkTone.Primary:SkTone.Ghost),
            Tr("没有副屏也可以用，在主屏中央显示小窗。","A compact window in the center of your main display."));
        Item(rows,Tr("外观","Appearance"),_b.Segments([
            (Tr("夜读","Night"),"night"),(Tr("纸白","Light"),"light"),(Tr("奶黄","Butter"),"butter"),
            (Tr("淡粉","Pink"),"pink"),(Tr("跟随系统","System"),"system")],_theme,s=>{_theme=s;Build();}),
            Tr("在外观与字体里可调整背景质感和氛围光。","Adjust texture and glow in Appearance."));
    }

    private string Preset()
    {
        var basic=_draft.Order.Where(k=>k is AmbientPlan.Wall or AmbientPlan.Music or AmbientPlan.Clock);
        if(basic.SequenceEqual(new[]{AmbientPlan.Wall,AmbientPlan.Music,AmbientPlan.Clock}) && _draft.MusicFirst)return "mood";
        if(basic.SequenceEqual(new[]{AmbientPlan.Clock,AmbientPlan.Wall}) && !_draft.MusicFirst)return "quiet";
        if(basic.SequenceEqual(new[]{AmbientPlan.Music,AmbientPlan.Clock}) && _draft.MusicFirst)return "music";
        return "";
    }

    private void SetPreset(string key)
    {
        var other=_draft.Order.Where(k=>k is not (AmbientPlan.Clock or AmbientPlan.Wall or AmbientPlan.Music)).ToList();
        _draft.Order=key switch{
            "quiet"=>[AmbientPlan.Clock,AmbientPlan.Wall],"music"=>[AmbientPlan.Music,AmbientPlan.Clock],
            _=>[AmbientPlan.Wall,AmbientPlan.Music,AmbientPlan.Clock]
        };
        _draft.Order.AddRange(other);
        _draft.MusicFirst=key!="quiet";
        Build();
    }

    private void FillPresets(UniformGrid cards)
    {
        cards.Children.Clear();
        void Card(string id,string title,string detail)
        {
            bool selected=Preset()==id;
            var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            text.Children.Add(_b.Text(title+(selected?"  ✓":""),15,650));
            var caption=Note(detail);caption.Margin=new Thickness(0,4,0,0);text.Children.Add(caption);
            var inset=_draft.EngineVideo?10:16;
            var shape=new Border{CornerRadius=new CornerRadius(16),Padding=new Thickness(15,inset,15,inset),Child=text,
                BorderBrush=Sk.Alpha(selected?_t.Accent:_t.Text,selected ? .76 : .1),BorderThickness=new Thickness(selected?1.5:1),
                Background=Sk.Alpha(selected?_t.Accent:_t.Text,selected ? .09 : .025)};
            var card=new Button{Content=shape,Template=SkBuilder.SkButtonEmpty(),Margin=new Thickness(4,0,4,0),
                HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,Cursor=Cursors.Hand};
            AutomationProperties.SetName(card,title);
            card.Click+=(_,_)=>SetPreset(id);
            cards.Children.Add(card);
        }
        Card("mood",Tr("氛围模式","Ambient"),_draft.IdleWallpaper
            ? Tr("听歌看音乐，停播后停留在壁纸。","Music while playing, then stay on wallpaper.")
            : Tr("听歌看音乐，保留壁纸和时钟页。","Music, wallpaper and clock pages."));
        Card("quiet",Tr("安静时钟","Quiet clock"),Tr("保留时钟和壁纸，移除音乐页。","Clock and wallpaper without Music."));
        Card("music",Tr("只看音乐","Music"), _draft.IdleWallpaper && _draft.Style=="behind"
            ? Tr("停歌回到带时钟的壁纸。","Return to the wallpaper clock when idle.")
            : Tr("听歌看播放器，停播后看时钟。","Player during music, clock when idle."));
    }

    private static string MuteHint=>Tr("仅控制副屏壁纸，自动保存。预览和试放始终静音。",
        "Panel wallpaper only. Saved automatically. Previews always stay muted.");

    private SkToggle WallpaperMuteSwitch()
    {
        _muteSwitch=_b.Switch(AppSettings.WallpaperMuted,value=>{
            if(!AppSettings.SaveWallpaperMuted(value))
            {
                SyncWallpaperMute();
                Warn(Tr("无法保存壁纸声音设置。","Could not save wallpaper sound settings."));
                return;
            }
            (_owner as SettingsWindow)?.Host?.RefreshWallpaperAudio();
        });
        AutomationProperties.SetName(_muteSwitch,Tr("壁纸静音","Mute wallpaper"));
        _muteSwitch.ToolTip=MuteHint;
        return _muteSwitch;
    }

    private void ContentOptions(StackPanel rows)
    {
        if(_first)Hint(rows,Tr("壁纸、时钟和音乐都无需登录。可在下一步添加工作台页面。","No sign-in needed for wallpapers, time or music. Add studio pages next."));
        _presetCards=new UniformGrid{Rows=1,Columns=3,Margin=new Thickness(16,3,16,16)};
        FillPresets(_presetCards);
        rows.Children.Add(_presetCards);
        var sources=_b.Segments([(BuiltInName,"lake"),
            (Tr("本地文件","Local file"),"local"),("Wallpaper Engine","engine")],_draft.Source,s=>{
                if(s=="local"){Choose(false);return;}
                _draft.Source=s;_draft.FileName="";
                _selectedFiles.Clear();
                if(s=="engine")_showClock=false;
                else {_draft.Style="behind";_showClock=true;}
                Build();
            },compact:_draft.EngineVideo);
        var pickProject=_draft.Source=="engine"
            ? _b.HStack(5,ActionButton(Tr("壁纸库","Library"),OpenLibrary,SkTone.Primary),
                ActionButton(Tr("读取当前","Use current"),UseCurrent),
                ActionButton(Tr("选择项目","Choose project"),()=>Choose(true)))
            : null;
        Item(rows,Tr("选择壁纸","Wallpaper"),sources);
        if(_first && _draft.HasWallpaperAudio)
            Item(rows,Tr("壁纸静音","Mute wallpaper"),WallpaperMuteSwitch(),MuteHint);
        if(_draft.Source=="engine")
        {
            Item(rows,"Wallpaper Engine",pickProject!,
                Tr("已安装、收藏和创意工坊搜索","Installed wallpapers, favorites and Workshop search"));
            foreach(var path in _selectedFiles)
                Item(rows,Path.GetFileName(path),ActionButton(Tr("用这张","Use this"),()=>SelectFile(path,true)),
                    Path.GetFileName(Path.GetDirectoryName(path)));
            if(_draft.EngineScene && _draft.FileName.Length>0)
            {
                FramingOptions(rows);
                Hint(rows,SceneHint);
            }
        }
        if(!_draft.EngineScene)
        {
            if(_draft.LocalFile!=null)FramingOptions(rows);
            Item(rows,Tr("背景方式","Backdrop"),_b.Segments([(Tr("整页背景","Full page"),"behind"),
                (Tr("时钟旁积木","Clock tile"),"tile"),(Tr("原版底色","Classic"),"classic")],_draft.Style,s=>{
                    _draft.Style=s;
                    if(s=="tile" && !_draft.Order.Contains(AmbientPlan.Clock))_draft.SelectWallpaper(WallpaperPages.Clock);
                    _showClock=s!="classic" || _draft.LocalFile==null;Build();
                }),_draft.EngineVideo?Tr("视频循环播放，背景和积木保持静音。","Video loops. Backdrops and widgets stay silent."):
                    Tr("在工作台也可以单独添加壁纸积木。","You can also add a wallpaper tile in Studio."));
        }
    }

    private void FramingOptions(StackPanel rows)
    {
        var amount=Note($"{_draft.Focus*100:0}%");
        amount.Width=44;
        amount.TextAlignment=TextAlignment.Center;
        void Preview(double value)
        {
            _draft.Focus=value;
            amount.Text=$"{value*100:0}%";
            _surface?.SetFocus(value);
            _trialSurface?.SetFocus(value);
            if(_trialEngine!=null && _target is {} screen)
                _trialEngine.SetViewport(0,0,screen.Width,screen.Height,value);
        }
        var row=_b.SliderRow(_draft.Focus,0,1,false,Tr("上","Top"),Tr("下","Bottom"),Preview);
        row.Width=250;
        var slider=row.Children.OfType<SkSlider>().Single();
        _framing=slider;
        slider.Step=0;
        if(_showClock && _draft.Style=="classic" && !_draft.EngineScene)
        {
            slider.IsEnabled=false;
            slider.Opacity=.45;
            Warn(Tr("切换到壁纸预览即可调整取景。","Switch to the wallpaper preview to adjust framing."));
        }
        slider.Focusable=true;
        AutomationProperties.SetName(slider,Tr("画面取景","Framing"));
        void Set(double value)
        {
            slider.Value=value;
            Preview(slider.Value);
        }
        slider.KeyDown+=(_,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.None)return;
            switch(e.Key)
            {
                case Key.Home: Set(0);break;
                case Key.End: Set(1);break;
                case Key.Up: case Key.Left: Set(slider.Value-.01);break;
                case Key.Down: case Key.Right: Set(slider.Value+.01);break;
                default:return;
            }
            e.Handled=true;
        };
        var centre=ActionButton(Tr("居中","Center"),()=>Set(.5));
        var controls=_draft.Source=="engine"?_b.HStack(8,row,amount,centre)
            :_b.HStack(8,row,amount,centre,ActionButton(Tr("换文件","Replace"),()=>Choose(false)));
        Item(rows,Tr("画面取景","Framing"),controls);
    }

    private void Warn(string message)=>_notice.Text=message;

    private void Choose(bool engine)
    {
        _request++;
        var dialog=new Microsoft.Win32.OpenFileDialog{CheckFileExists=true,Multiselect=false,
            Filter=engine?"Wallpaper Engine|project.json;scene.pkg;*.mp4;*.m4v;*.webm;*.wmv;*.avi;*.mov;*.mkv":
                Tr("图片或视频","Images or video")+"|*.jpg;*.jpeg;*.png;*.bmp;*.mp4;*.m4v;*.wmv;*.mov;*.avi;*.webm;*.mkv"};
        if(dialog.ShowDialog(_owner)!=true)return;
        SelectFile(dialog.FileName,engine);
    }

    private bool SelectFile(string path,bool engine)
    {
        var media=path;
        if(!AmbientPlan.LocalPath(path) || engine && !WallpaperEngine.TryResolve(path,out media))
        { Warn(Tr("请选择支持的本地文件。","Choose a supported local file."));return false; }
        bool wasScene=_draft.EngineScene && _draft.FileName.Length>0;
        _draft.FileName=media;
        _project=null;
        _draft.Source=engine?"engine":"local";
        if(_draft.EngineScene)
        {
            _draft.Style="classic";
            if(_draft.WallpaperSelection==WallpaperPages.None)_draft.Order.Insert(0,AmbientPlan.Wall);
        }
        else if(wasScene)_draft.Style="behind";
        _selectedFiles.Clear();
        _showClock=false;
        _scroll=null;
        Build();
        return true;
    }

    private async void UseCurrent()
    {
        int id=++_request;
        Warn(Tr("正在读取当前项目…","Checking the current project…"));
        var ui=_owner.Dispatcher;
        var files=await WallpaperEngine.CurrentAsync().ConfigureAwait(false);
        if(ui.HasShutdownStarted)return;
        _=ui.BeginInvoke(new Action(()=>{
            if(_closed || id!=_request)return;
            _selectedFiles=files;Build();
            if(files.Count==0)Warn(Tr("未读到壁纸，请启动 Wallpaper Engine 或选择项目。","Start Wallpaper Engine or choose a local project."));
            else{_scroll?.ScrollToBottom();Warn(Tr("请在列表中选择一张壁纸。","Select a wallpaper from the list."));}
        }));
    }

    private IEnumerable<(string Key,string Name)> OtherPages()
    {
        var profile=BoardCanvas.FromScreen(_draft.Windowed?1920:_target?.Width??1920,_draft.Windowed?462:_target?.Height??462).Profile;
        var pages=_boards.EditLayout(profile).Pages;
        for(int i=0;i<pages.Count;i++)
        {
            var page=pages[i];
            if(page.Role==BoardPageRole.music || (!_draft.IncludeUsage && AmbientPlan.IsUsage(page)))continue;
            yield return (page.Id,_draft.IncludeUsage?page.TabTitle(i):Tr($"自定义 {i+1}",$"Custom {i+1}"));
        }
    }

    private Dictionary<string,string> Options()
    {
        var available=new Dictionary<string,string>{
            [DayPlan.Key]=Tr("日常","Today"),
            [AmbientPlan.Wall]=Tr("壁纸","Wallpaper"),[AmbientPlan.Music]=Tr("音乐","Music"),[AmbientPlan.Clock]=Tr("时钟","Clock")
        };
        foreach(var (key,name) in OtherPages())available.TryAdd(key,name);
        return available;
    }

    private void RotationOptions(StackPanel rows)
    {
        var options=Options();
        var active=_draft.Order.Where(options.ContainsKey).ToList();
        if(_first)Hint(rows,Tr("用箭头调整顺序，点时间两边的按钮增减 5 秒。","Reorder with arrows or adjust time in 5-second steps."));
        Item(rows,Tr("自动轮播","Auto-rotate"),_b.HStack(10,_b.Switch(_draft.Auto,v=>{_draft.Auto=v;Build();}),
            _b.Text(Tr("播放时优先显示音乐","Prefer music when playing"),14,550),
            _b.Switch(_draft.MusicFirst,v=>{_draft.MusicFirst=v;Build();},enabled:active.Contains(AmbientPlan.Music))),line:_first);
        if (_draft.CanRestOnWallpaper)
            Item(rows,_draft.IdleTarget==AmbientPlan.Clock ? Tr("停播后停留在壁纸时钟","Stay on the wallpaper clock when idle")
                    : Tr("停播后停留在纯壁纸","Stay on wallpaper when idle"),
                _b.Switch(_draft.IdleWallpaper,v=>{_draft.IdleWallpaper=v;Build();}),
                Tr("停歌或暂停约 5 秒后回到壁纸，暂停自动轮播。仍可手动翻页。","Hold after stop or a 5-second pause. You can still turn pages manually."));
        Item(rows,Tr("显示 AI 用量和桌宠","Include AI usage and pets"),_b.Switch(_draft.IncludeUsage,v=>{
            _draft.IncludeUsage=v;Build();
        }),Tr("关闭后隐藏相关设置和页面，保留原来的账本与版式。","Hide usage settings and pages while keeping your ledgers and layouts."));
        foreach(var key in active.Concat(options.Keys.Except(active)))
        {
            int i=active.IndexOf(key);
            bool on=i>=0;
            void Move(int delta)
            {
                int a=_draft.Order.IndexOf(key),b=_draft.Order.IndexOf(active[i+delta]);
                (_draft.Order[a],_draft.Order[b])=(_draft.Order[b],_draft.Order[a]);
                Build();
            }
            Button Small(string label,string tip,Action action,bool enabled)
            {
                var button=_b.Button(label,action,SkTone.Ghost,28,5,32,enabled);
                button.ToolTip=tip;AutomationProperties.SetName(button,options[key]+" "+tip);
                return button;
            }
            var toggle=_b.Switch(on,v=>{
                if(v)_draft.Order.Add(key);else _draft.Order.Remove(key);
                Build();
            },enabled:!on || active.Count>1);
            int seconds=_draft.Stay(key);
            var time=_b.Text(seconds+Tr(" 秒"," s"),14,600);
            time.Width=56;time.TextAlignment=TextAlignment.Center;
            var label = key==AmbientPlan.Music && _draft.IdleWallpaper && _draft.CanRestOnWallpaper && !_draft.Order.Contains(_draft.IdleTarget)
                ? Tr("音乐 · 与待机壁纸共用时长","Music · Same time for idle wallpaper") : options[key];
            Item(rows,(on?$"{i+1}     ":"")+label,on?_b.HStack(8,
                Small("−",Tr("缩短","Shorter"),()=>{_draft.Seconds[key]=seconds-5;Build();},_draft.Auto && seconds>5),
                time,Small("+",Tr("延长","Longer"),()=>{_draft.Seconds[key]=seconds+5;Build();},_draft.Auto && seconds<300),
                Small("↑",Tr("上移","Up"),()=>Move(-1),i>0),Small("↓",Tr("下移","Down"),()=>Move(1),i+1<active.Count),toggle):toggle);
        }
    }

    private string SceneHint=>_project is {Preview.Length:>0}
        ?Tr("先显示封面，高清画面就绪后自动替换。点「试放 30 秒」查看动态效果。","The cover updates when an HD frame is ready. Try for 30s to see it in motion.")
        :Tr($"上方用「{BuiltInName}」占位。试放时可在副屏上调整场景。",$"{BuiltInName} is a placeholder. Adjust the live scene during a panel trial.");

    private void Summary(StackPanel rows)
    {
        var options=Options();
        var selected=_draft.Order.Where(options.ContainsKey).Select(s=>options[s]).ToArray();
        Hint(rows,selected.Length>0?string.Join("    ›    ",selected):Tr("请选择至少一页。","Select at least one page."));
        Item(rows,_draft.Windowed?ScreenSize():_target?.Name+"  ·  "+ScreenSize(),
            ActionButton(Tr("试放 30 秒","Try for 30s"),()=>TryPanel(30)),
            _draft.EngineScene?SceneHint:
            Tr("试放上方的画面，按 Esc 提前结束。","Try the picture above. Press Esc to stop."));
        Item(rows,_draft.IdleWallpaper && _draft.CanRestOnWallpaper
            ? Tr("停播后停留在壁纸","Stay on wallpaper when idle")
            : _draft.Auto?Tr("自动轮播","Automatic rotation"):Tr("手动翻页","Manual paging"),
            ActionButton(Tr("调整","Edit"),()=>Step(2)),_draft.IncludeUsage?Tr("保留用量和桌宠入口。","Usage and pet settings enabled."):
            Tr("只使用普通桌搭功能。","Usage and pet settings hidden."));
        Hint(rows,Tr("以后可在设置里直接调整屏幕、壁纸和轮播。","Edit your display, wallpaper and rotation in Settings anytime."));
    }

    private bool Connected()=>_target is {Primary:false} panel && ScreenLocator.All().Contains(panel);
    private void Save(bool classic)
    {
        _trial?.Close();
        if(!classic)
        {
            if(_first && !_draft.Windowed && !Connected()){Warn(Tr("屏幕已更改，请重新选屏。","Display changed. Select a screen again."));return;}
            if(!_draft.Order.Any(Options().ContainsKey)){Warn(Tr("请在轮播中选择至少一页。","Select at least one page."));return;}
            if(_draft.Source=="engine")_draft.ResolveSavedProject();
            if(_draft.Source=="engine" && !WallpaperEngine.Supports(_draft.FileName))
            {Warn(Tr("请先选择有效的 Wallpaper Engine 项目或视频。","Choose a valid Wallpaper Engine project or video."));return;}
            if(_draft.EngineScene && (_draft.Windowed || _draft.WallpaperSelection==WallpaperPages.None))
            {Warn(Tr("场景壁纸需要副屏，请保留壁纸页或时钟页。","Scenes require a second display and a wallpaper or clock page."));return;}
        }
        var before=(AppSettings.Theme,AppSettings.Ambient,AppSettings.NeedsSetup,AppSettings.TargetDisplay,AppSettings.UltrawideMigrationDone);
        var plan=classic?AppSettings.Ambient.Normalized():_draft.Normalized();
        plan.Enabled=!classic;
        plan.Configured=true;
        AppSettings.Ambient=plan;
        AppSettings.NeedsSetup=false;
        if(_first)
        {
            AppSettings.Theme=_theme;
            if(!_draft.Windowed && _target is {} screen)
            {
                AppSettings.TargetDisplay=screen.Uuid;
                AppSettings.UltrawideMigrationDone=true;
            }
        }
        if(!AppSettings.TrySave())
        {
            (AppSettings.Theme,AppSettings.Ambient,AppSettings.NeedsSetup,AppSettings.TargetDisplay,AppSettings.UltrawideMigrationDone)=before;
            Warn(Tr("保存失败，原设置已保留。","Could not save. Previous settings kept."));return;
        }
        if(_first)_owner.DialogResult=true;
        else
        {
            var host=(SettingsWindow)_owner;
            _draft=plan.Normalized();
            PrepareDraft();
            var selectedPage=classic || _rotation ? null : _showClock ? AmbientPlan.Clock : AmbientPlan.Wall;
            host.Host?.ApplyAmbientLive(selectedPage);
            host.RefreshAmbientMode();
            Warn(classic?Tr("已恢复经典页面。","Classic pages restored."):Tr("已应用到屏幕。","Applied to display."));
        }
    }

    private async void TryPanel(int duration)
    {
        _trial?.Close();
        bool floating=_draft.Windowed;
        if(!floating && !Connected()){Warn(Tr("屏幕已更改，请重新选屏。","Display changed. Select a screen again."));return;}
        var target=_target;
        bool Present()=>target is {Primary:false} m && ScreenLocator.All().Contains(m);
        var trial=new Window{Title="Reverie · "+Tr("试放","Preview"),ShowInTaskbar=false,ShowActivated=false,
            Topmost=true,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Opacity=0,
            WindowStartupLocation=WindowStartupLocation.CenterScreen,Content=new Viewbox{Child=Scene(out var view,out _trialClock),
                Effect = floating ? null : PanelToneEffect.Create(AppSettings.ToneFor(target))},
            Width=Math.Min(850,SystemParameters.WorkArea.Width*.7),Height=Math.Min(850,SystemParameters.WorkArea.Width*.7)*462/1920};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        bool sceneFailed=false;
        var started=Environment.TickCount64;
        var host=(_owner as SettingsWindow)?.Host;
        timer.Tick+=(_,_)=>{
            int left=duration-(int)((Environment.TickCount64-started)/1000);
            if(left<=0 || !floating && !Present())trial.Close();
            else if(sceneFailed)Warn(Tr("场景未启动。请确认 Wallpaper Engine 正在运行。","Scene unavailable. Check that Wallpaper Engine is running."));
            else Warn(Tr($"试放中，剩余 {left} 秒。按 Esc 结束。",$"Preview · {left}s left. Press Esc to stop."));
        };
        trial.Closed+=(_,_)=>{
            timer.Stop();
            _trialOverlay?.Dispose();
            _trialOverlay=null;
            _trialEngine?.Dispose();
            _trialEngine=null;
            view.Dispose();_trial=null;_trialSurface=null;_trialClock=null;Warn("");
            host?.SetWallpaperTrial(false);
        };
        trial.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)trial.Close();};
        trial.MouseLeftButtonDown+=(_,_)=>trial.Close();
        _surface?.CancelPreview();
        _trial=trial;
        _trialSurface=view;
        host?.SetWallpaperTrial(true);
        try {trial.Show();}
        catch {trial.Close();throw;}
        if(!floating && target is {} s && (!Connected() || !MainWindow.PlaceOnDisplay(trial,s)))
        {trial.Close();Warn(Tr("试放失败，请重新选屏。","Preview failed. Choose the screen again."));return;}
        trial.Opacity=1;
        timer.Start();
        if(!floating && target is {Primary:false} m &&
            _draft.EngineScene && _draft.FileName.Length>0)
        {
            var engine=_trialEngine=new WallpaperEngine();
            engine.Attach(new System.Windows.Interop.WindowInteropHelper(trial).Handle);
            bool ready=await engine.ShowAsync(_draft.FileName,m.Left,m.Top,m.Width,m.Height,_draft.Focus);
            if(_trial!=trial)return;
            sceneFailed=!ready || !engine.SetViewport(0,0,m.Width,m.Height,_draft.Focus);
            if(!sceneFailed && _trialClock!=null)
            {
                _trialOverlay=SceneClockOverlay.Open(trial,m,_draft,_t.Id);
                if(_trialOverlay==null){sceneFailed=true;engine.Hide();}
            }
        }
    }

#if CALIBRATION
    internal FrameworkElement Sample(int step)
    {
        Step(step);
        var ui=(FrameworkElement)_owner.Content;
        _owner.Content=null;
        return ui;
    }
#endif
}
