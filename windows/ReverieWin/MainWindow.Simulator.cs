using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

internal sealed class SimulatorSession
{
    internal static readonly (int W,int H)[] Sizes = [(1920,462),(2304,528),(1920,1080),(800,480),(720,720),(480,800),(1080,1920),(1920,480),(480,1920)];
    internal (int Width,int Height) Size=Sizes[0];
    internal int Width=>Size.Width;
    internal int Height=>Size.Height;
    internal readonly DockPanel Body=new(){LastChildFill=true};
    internal readonly WrapPanel Controls=new(){Margin=new Thickness(16,10,16,8)};
    internal readonly WrapPanel Tabs=new(){Margin=new Thickness(16,6,16,10)};
    internal ThemedFrame? Frame;
    internal readonly DispatcherTimer Tick=new(){Interval=TimeSpan.FromMilliseconds(150)};
    internal bool Live { get; init; }
    internal bool? AutoOverride;
    internal TextBlock? Status;
    internal TextBlock? Details;
    internal bool Inspect, Compact;
    internal double NormalHeight;
    internal bool Alternative;
    internal int LastSecond=-1;
    internal string DailyDemo="status";
}

// Both modes run in a separate process without a tray or global hooks.
// Only the explicit live session binds the production media and usage services.
public partial class MainWindow
{
    private readonly SimulatorSession? _simulation;
    private bool _simulator => _simulation!=null;
    private bool _demoSimulator => _simulation is {Live:false};
    private bool _liveSimulator => _simulation is {Live:true};

    internal MainWindow(SimulatorSession session)
    {
        _simulation=session;
        AppSettings.Simulation=true;
        AppSettings.LivePreview=session.Live;
        if (session.Live) LoadLiveProfile();
        else LoadDemoProfile();
        InitializeSimulatorWindow(session);
    }

    private void LoadDemoProfile()
    {
        AppSettings.Theme=_theme="pink";
        AppSettings.Ambient=new AmbientPlan
        {
            Enabled=true,Configured=true,IncludeUsage=true,Auto=false,Windowed=true,
            Order=[AmbientPlan.Clock,AmbientPlan.Music,DayPlan.Key,WindowsPages.MeterId,WindowsPages.CooId,"original-quota","original-cost"]
        };
        WindowsPages.DetectedDragon=WindowsPages.DetectedGemini=true;
    }

    private void InitializeSimulatorWindow(SimulatorSession session)
    {
        InitializeComponent();
        Title=session.Live ? Sk.Tr("Reverie   ·   跟随本机","Reverie   ·   Live preview") : "Reverie   ·   副屏模拟器";
        Icon=new BitmapImage(new Uri("pack://application:,,,/Resources/icon.png"));
        ShowActivated=ShowInTaskbar=true;
        WindowStyle=WindowStyle.SingleBorderWindow;
        ResizeMode=ResizeMode.CanResize;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        MinWidth=420;MinHeight=340;
        Width=Math.Min(1240,SystemParameters.WorkArea.Width*.92);
        Height=Math.Min(508,SystemParameters.WorkArea.Height*.89);
        if (session.Live)
        {
            var area=SystemParameters.WorkArea;
            WindowStartupLocation=WindowStartupLocation.Manual;
            Left=area.Left+(area.Width-Width)/2;
            Top=area.Top+(area.Height-Height)/2;
        }
        Content=null;
        DockPanel.SetDock(session.Controls,Dock.Top);
        DockPanel.SetDock(session.Tabs,Dock.Bottom);
        session.Body.Children.Add(session.Controls);
        session.Body.Children.Add(session.Tabs);
        StageView.Margin=new Thickness(20,0,20,0);
        session.Body.Children.Add(StageView);
        Root.ClipToBounds=true;
        Content=session.Body;
        session.Frame=ThemedFrame.Attach(this);
        // Tabs in the frame stay usable at any aspect ratio.
        HoverZone.Visibility=Visibility.Collapsed;
        if (!session.Live) LoadDemoData();
        BindSimulatorInput(session);
    }

    private void LoadDemoData()
    {
        _boardSettings=new BoardSettings();
        _studioFixture=true;
        _showTranslation=true;
        (_lastUsage,_)=StudioNumbers();
        foreach(var (key,used) in new[]{("claude",30),("codex",56),("antigravity",32)})
        {
            var items=new List<QuotaItem>{QuotaItem.PercentItem(key+".weekly",key,"每周",used,10080,DateTime.Now.AddDays(4))};
            if(key!="codex")items.Insert(0,QuotaItem.PercentItem(key+".session",key,"5 小时",used/2,300,DateTime.Now.AddHours(2)));
            _quotaStore.RecordProbe(key,0,QuotaFetchResult.Ok(items,"Pro"));
        }
        _lyrics=StudioLyrics();
        _lyricIdx=2;
        _duration=TimeSpan.FromSeconds(246);
        _anchorPos=TimeSpan.FromSeconds(94);
        _anchorUtc=DateTime.UtcNow;
    }

    private void BindSimulatorInput(SimulatorSession session)
    {
        PreviewKeyDown+=(_,e)=>{
            if (DraftHandles)
            {
                bool undo=Keyboard.Modifiers==ModifierKeys.Control && e.Key is Key.Z or Key.Y;
                if (undo && !e.IsRepeat)DraftStep(e.Key==Key.Y);
                else if(e.Key==Key.Escape && !e.IsRepeat)
                {
                    if(_draftDrag)Mouse.Capture(null);
                    else EndDraft();
                }
                e.Handled=undo || e.Key is Key.Escape or Key.Space or Key.F8 or Key.F11 or Key.PageDown or Key.PageUp;
                return;
            }
            switch(e.Key)
            {
                case Key.PageDown:case Key.Right:SwitchPage(_page+1);break;
                case Key.PageUp:case Key.Left:SwitchPage(_page-1);break;
                case Key.Space:
                    if (!e.IsRepeat && (!session.Live || WantsMusic)) _=MusicButtonAsync(MusicCommand.Play);
                    break;
                case Key.F11 when session.Live:
                    if (!e.IsRepeat) SetCompact(!session.Compact);
                    break;
                case Key.Escape when session.Compact:SetCompact(false);break;
                case Key.F8:if (!e.IsRepeat) SaveSimulatorImage();break;
                default:return;
            }
            e.Handled=true;
        };
        StageView.PreviewMouseWheel+=(_,e)=>{if(!DraftHandles)ConsumeWheel(e.Delta);e.Handled=true;};
        if (session.Live) { InitializeLiveSimulator(); return; }
        session.Tick.Tick+=(_,_)=>{
            if(WindowState==WindowState.Minimized)return;
            if (_playing && BdPosition()>=_duration && !_preview.Active) SimulateCommand(MusicCommand.Next);
            if (_playing || _preview.Active) BoardTick();
            if(session.LastSecond!=DateTime.Now.Second)
            {
                session.LastSecond=DateTime.Now.Second;
                UpdateClock();
                FollowMusic(true,Environment.TickCount64);
                AmbientTick();
                if (!_playing) BoardTick();
            }
        };
        Loaded+=(_,_)=>session.Tick.Start();
        Closed+=(_,_)=>{
            session.Tick.Stop();
            CancelDrag();
            StopAmbient();
        };
        RefreshSimulator();
    }

    private void RefreshSimulator()
    {
        UpdateCanvasForWindow();
        ApplyTheme();
        UpdateClock();
    }

    private void SimulateCommand(MusicCommand command)
    {
        if(_simulation is not {} session)return;
        if(command==MusicCommand.Play)
        {
            _anchorPos=BdPosition();
            _playing=!_playing;
        }
        else
        {
            session.Alternative=!session.Alternative;
            _anchorPos=TimeSpan.Zero;
            _playing=true;
        }
        _anchorUtc=DateTime.UtcNow;
        FollowMusic(true,Environment.TickCount64);
        if(_boardPage?.HasMusic==true) RenderBoardCurrent();
        UpdateSimulatorChrome();
    }

    private void UpdateSimulatorChrome()
    {
        if(_simulation is not {} s || _boardLayout==null || _comparingDraft)return;
        var t=SettingsTheme.For(_theme);
        var b=new SkBuilder(t,RefreshSimulator);
        var plan=AppSettings.Ambient;
        s.Frame?.Refresh(t);
        Background=SettingsTheme.WindowBrush(t);
        if(s.Frame!=null)s.Frame.Background=Background;
        else s.Body.Background=Background;
        s.Controls.Children.Clear();
        s.Tabs.Children.Clear();
        void Add(WrapPanel panel,FrameworkElement item)
        {
            item.VerticalAlignment=VerticalAlignment.Center;
            item.Margin=new Thickness(4);
            panel.Children.Add(item);
        }
        if (DraftHandles)
        {
            DraftToolbar(s,b,t,Add);
            return;
        }
        Add(s.Controls,b.Text(s.Live ? Sk.Tr("跟随本机","Live preview") : Sk.Tr("离线示例","Offline demo"),14,650));
        Add(s.Controls,b.Choice(Sk.Tr("尺寸","Size"),SimulatorSession.Sizes.Select(dim=>($"{dim.W} × {dim.H}",$"{dim.W}x{dim.H}")).ToList(),
            $"{s.Width}x{s.Height}",id=>{
                s.Size=SimulatorSession.Sizes.Single(dim=>$"{dim.W}x{dim.H}"==id);
                if(WindowState==WindowState.Normal) Height=Math.Min(SystemParameters.WorkArea.Height*.9,
                    Math.Max(400,(Width-40)*s.Height/s.Width+174));
                RefreshSimulator();
            }));
        if (s.Live)
        {
            Add(s.Controls,b.Button(Sk.Tr("版式试排","Edit layout"),BeginDraft,SkTone.Selected));
            if(_displayReturned)Add(s.Controls,b.Button(Sk.Tr("回到音响","Return to panel"),ReturnToPanel,SkTone.Primary));
            Add(s.Controls,b.Button(Sk.Tr("打开原设置","Open settings"),OpenOriginalSettings));
            Add(s.Controls,b.Button(Sk.Tr("重新同步","Sync now"),()=>SyncLiveProfile(true)));
            Add(s.Controls,b.Button(Sk.Tr("保存截图","Save PNG"),SaveSimulatorImage));
            Add(s.Controls,b.Button(Sk.Tr("连接详情","Details"),()=>{s.Inspect=!s.Inspect;UpdateSimulatorChrome();},
                s.Inspect ? SkTone.Selected : SkTone.Ghost));
            Add(s.Controls,b.Button(Sk.Tr("只看副屏  F11","Panel only  F11"),()=>SetCompact(true)));
            Add(s.Controls,s.Status=b.Text("",13,500,Sk.Brush(t.Text2)));
            if (s.Details is {} previous) s.Body.Children.Remove(previous);
            s.Details=null;
            if (s.Inspect)
            {
                var info=s.Details=b.Text("",13,480,Sk.Brush(t.Text2),true);
                info.Margin=new Thickness(20,0,20,8);
                DockPanel.SetDock(info,Dock.Top);
                info.Visibility=s.Controls.Visibility;
                s.Body.Children.Insert(1,info);
            }
            UpdateLiveStatus();
        }
        else
        {
            Add(s.Controls,b.Button(Sk.Tr("跟随本机","Live preview"),OpenLiveSimulator,SkTone.Selected));
            Add(s.Controls,b.Segments([(Sk.Tr("夜读","Night"),"night"),(Sk.Tr("浅色","Light"),"light"),
                (Sk.Tr("奶黄","Butter"),"butter"),(Sk.Tr("淡粉","Pink"),"pink")],_theme,
                id=>{AppSettings.Theme=_theme=id;RefreshSimulator();},true));
            Add(s.Controls,b.Choice(Sk.Tr("质感","Finish"),[(Sk.Tr("原版","Classic"),"classic"),(Sk.Tr("磨砂","Frost"),"frost"),
                (Sk.Tr("丝绒","Velvet"),"velvet"),(Sk.Tr("极光","Aurora"),"aurora")],AppSettings.GlowFinish,
                id=>{AppSettings.GlowFinish=id;RefreshSimulator();}));
            Add(s.Controls,b.Segments([(Sk.Tr("桌搭","Everyday"),"basic"),(Sk.Tr("全部页面","All pages"),"full")],
                plan.IncludeUsage?"full":"basic",id=>SetSimulatorPages(id=="full"),true));
            Add(s.Controls,b.Button(Sk.Tr("保存截图","Save PNG"),SaveSimulatorImage));
            Add(s.Controls,b.Button(Sk.Tr("EN","中文"),()=>{AppSettings.Language=Sk.Tr("en","zh");RefreshSimulator();}));
            if(_boardPage?.Id==DayPlan.Key)
                Add(s.Controls,b.Choice(Sk.Tr("日常示例","Daily demo"),[
                    (Sk.Tr("日历与网络","Calendar & network"),"status"),
                    (Sk.Tr("天气与待办","Weather & tasks"),"weather"),
                    (Sk.Tr("纪念日与相册","Event & album"),"album")],s.DailyDemo,SetSimulatorDay));
        }
        for(int i=0;i<_boardLayout.Pages.Count;i++)
        {
            int page=i;
            Add(s.Tabs,b.Button(_boardLayout.Pages[i].TabTitle(i),()=>SwitchPage(page),i==_page?SkTone.Primary:SkTone.Ghost));
        }
        if (s.Live)
        {
            if (WantsMusic)
                Add(s.Tabs,b.Button(Sk.Tr("播放 / 暂停","Play / pause"),()=>_ = MusicButtonAsync(MusicCommand.Play),SkTone.Selected));
            bool rotate=s.AutoOverride ?? (!plan.Enabled || plan.Auto);
            Add(s.Tabs,b.Button(rotate?Sk.Tr("停止轮播","Stop rotation"):Sk.Tr("自动轮播","Auto rotate"),
                ()=>{s.AutoOverride=!rotate;_dwell=0;UpdateSimulatorChrome();},rotate?SkTone.Selected:SkTone.Ghost));
            Add(s.Tabs,b.Text(Sk.Tr("设置只读  ·  播放控制会操作本机","Read-only settings  ·  Real player controls"),12,480,Sk.Brush(t.Text2)));
            return;
        }
        Add(s.Tabs,b.Button(_playing?Sk.Tr("暂停示例","Pause demo"):Sk.Tr("模拟播放","Simulate play"),
            ()=>SimulateCommand(MusicCommand.Play),SkTone.Selected));
        Add(s.Tabs,b.Button(plan.Auto?Sk.Tr("停止轮播","Stop rotation"):Sk.Tr("自动轮播","Auto rotate"),
            ()=>{plan.Auto=!plan.Auto;_dwell=0;UpdateSimulatorChrome();},plan.Auto?SkTone.Selected:SkTone.Ghost));
        Add(s.Tabs,b.Text(Sk.Tr("滚轮翻页  ·  空格播放  ·  F8 截图","Wheel to browse  ·  Space to play  ·  F8 to save"),12,480,Sk.Brush(t.Text2)));
    }

    private void SetSimulatorDay(string id)
    {
        if(_simulation is not {} s)return;
        s.DailyDemo=id;
        AppSettings.Daily=id switch
        {
            "weather"=>new DayPlan{City="Demo",Tasks=[Sk.Tr("读完这一章","Finish reading"),Sk.Tr("浇花","Water plants"),Sk.Tr("散步","Take a walk")]},
            "album"=>new DayPlan{Date=DateTime.Today.AddDays(16),Photos=["sample"]},
            _=>new DayPlan()
        };
        SwitchPage(_page);
    }

    private void SetSimulatorPages(bool showAll)
    {
        var plan=AppSettings.Ambient;
        plan.IncludeUsage=showAll;
        var active=_boardPage?.Id;
        var pages=PanelLayout(_boardSettings!).Pages;
        SwitchPage(Math.Max(0,pages.FindIndex(p=>p.Id==active)));
    }

    private void SaveSimulatorImage()
    {
        if(_simulation is not {} s)return;
        var picker=new Microsoft.Win32.SaveFileDialog {Filter="PNG|*.png",DefaultExt="png",
            FileName=$"Reverie-{s.Width}x{s.Height}-{DateTime.Now:yyyyMMdd-HHmmss}.png"};
        if(picker.ShowDialog(this)!=true)return;
        try
        {
            using var target=File.Create(picker.FileName);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(SimulatorImage()));
            png.Save(target);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(this,Sk.Tr("截图未保存，请换一个文件夹重试。","Could not save. Try another folder."),"Reverie");
        }
    }

    // Render the design canvas directly, independent of desktop DPI and window zoom.
    private BitmapSource SimulatorImage()
    {
        var s=_simulation!;
        UpdateLayout();
        var bitmap=new RenderTargetBitmap(s.Width,s.Height,96,96,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using(var draw=visual.RenderOpen())
            draw.DrawRectangle(new VisualBrush(Root){Stretch=Stretch.Fill,ViewboxUnits=BrushMappingMode.Absolute,
                Viewbox=new Rect(0,0,Root.Width,Root.Height)},null,new Rect(0,0,s.Width,s.Height));
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
