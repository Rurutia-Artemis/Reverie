using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

// --panel-check and --responsiveness use transparent test windows. Never run App.OnStartup, access real
// accounts, poll media, register hotkeys, install fonts or save preferences.
internal static class Calibration
{
    // WPF queues Startup in the Application constructor. The nested dispatcher
    // used for responsiveness must never wake or initialize a real tray app.
    private sealed class IsolatedApp : App
    {
        protected override void OnStartup(StartupEventArgs e) { }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    // WPF Opacity=0 can still flash a black non-layered HWND. Keep the first
    // paint outside the desktop and cloak before Show, including native chrome
    // and dialogs that center or maximize themselves after Loaded.
    internal static void PrepareOffscreen(Window window)
    {
        window.ShowActivated = window.ShowInTaskbar = false;
        window.Opacity = 0;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -32000;
        const int DWMWA_CLOAK = 13, DWMWA_CLOAKED = 14, DWM_CLOAKED_APP = 1;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        int on = 1;
        if (DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref on, sizeof(int)) != 0 ||
            DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int flags, sizeof(int)) != 0 ||
            (flags & DWM_CLOAKED_APP) == 0)
            throw new InvalidOperationException("Cannot cloak test window. Aborting before Show.");
    }

    [STAThread]
    public static void Main(string[] args)
    {
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (args is ["--check-cloud-music-rail"])
        {
            Environment.ExitCode=NeteaseProgress.Diagnose();
            return;
        }
        var app = new IsolatedApp();
        app.InitializeComponent();
        var fonts = new Uri(Path.Combine(AppContext.BaseDirectory, "Resources", "Fonts") + "\\");
        if(File.Exists(Path.Combine(fonts.LocalPath,"AlimamaRev-Regular.ttf")))
            app.Resources["UsageFont"] = new FontFamily(fonts, "./#AlimamaRev");
        var window = new MainWindow(offline: true);
        try
        {
            if (args[0]=="--live-simulator") MainWindow.CheckLiveSimulator(args[1]);
            else if (args[0]=="--daily") window.CheckDaily(args[1]);
            else if (args[0]=="--desk") window.CheckDesk(args[1]);
            else if (args[0]=="--motion") window.CheckMotion();
            else if (args[0]=="--simulator-check") MainWindow.CheckSimulator(args[1]);
            else if (args[0]=="--responsiveness") SettingsWindow.CheckResponsive(window);
            else if (args[0]=="--caption") SettingsWindow.CheckCaption(window,args[1]);
            else if (args[0]=="--scroll-position") SettingsWindow.CheckScrollPosition(window);
            else if (args[0]=="--music-rest") window.CheckMusicRest();
            else if (args[0]=="--music-layout") window.CheckMusicLayout(args[1]);
            else if (args[0]=="--transparency") SettingsWindow.CheckTransparency(window,args[1]);
            else if (args[0]=="--panel-check") window.CheckPanelPlacement();
            else if (args[0]=="--storage") window.CheckStorage();
            else if (args[0]=="--first-run") FirstRunChecks.Run();
            else if (args[0]=="--wizard-dialogs") FirstRunChecks.Dialogs();
            else if (args[0]=="--inline-settings") window.CheckInlineSettings(args[1]);
            else if (args[0]=="--framing") window.CheckFraming(args[1]);
            else if (args[0]=="--scene-framing") window.CheckSceneFraming(args[1],args.ElementAtOrDefault(2));
            else if (args[0]=="--music-tint") window.CheckMusicTint(args[1]);
            else if (args[0]=="--quota-rings") window.CheckQuotaRings(args[1]);
            else if (args[0]=="--parity") window.CheckArtParity(args[1]);
            else if (args[0]=="--shared-quota") SharedQuotaChecks.Run();
            else if (args[0]=="--artwork") AlbumArtChecks.Run().GetAwaiter().GetResult();
            else if (args[0]=="--tone") window.CheckPanelTone(args[1]);
            else if (args[0]=="--finishes") window.CheckFinishes(args[1]);
            else if (args[0]=="--engine-video") window.CheckEngineVideo(args[1]);
            else if (args[0]=="--library") window.CheckLibrary(args[1],args.ElementAtOrDefault(2),args.ElementAtOrDefault(3));
            else if (args[0]=="--clock-preview") window.CheckLibrary(args[1],args[2],null,previewOnly:true);
            else if (args[0]=="--wallpaper-check")
            {
                var selections=WallpaperEngine.CurrentAsync().GetAwaiter().GetResult();
                Console.WriteLine($"Running={WallpaperEngine.Running} supported={selections.Count} videos={selections.Count(f=>f.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase))}");
            }
            else window.Calibrate(args[0]);
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
        finally
        {
            // Monitor auto-selection can persist a test preference even outside --storage.
            var dir=AppSettings.FolderPath;
            if (Path.GetFileName(dir).StartsWith("check-") && Directory.Exists(dir))
            {
                File.Delete(Path.Combine(dir,"settings.json"));
                if(!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
        }
    }
}

public partial class SettingsWindow
{
    internal static void CheckResponsive(MainWindow host)
    {
        AppSettings.Theme="pink";
        host.PrepareSettingsTest();
        Application.Current.MainWindow=host;
        var s=new SettingsWindow {ShowActivated=false,ShowInTaskbar=false,Opacity=0,WindowStartupLocation=WindowStartupLocation.Manual};
        int changes=0,layouts=0,trees=0,inputs=0;
        var root=s.ContentHost.Children[0];
        s.DpiChanged+=(_,e)=>{if(++changes<=3)Console.WriteLine($"dpi {e.OriginalSource?.GetType()} {e.OldDpi.DpiScaleX} -> {e.NewDpi.DpiScaleX}");};
        s.LayoutUpdated+=(_,_)=>{layouts++; if(s.ContentHost.Children.Count>0 && s.ContentHost.Children[0]!=root){trees++;root=s.ContentHost.Children[0];}};
        Calibration.PrepareOffscreen(s);
        s.Show();
        if(s._pane!=SettingsPane.Studio){s._pane=SettingsPane.Studio;s.RebuildAll();}
        var frame=new System.Windows.Threading.DispatcherFrame();
        var timer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Send){Interval=TimeSpan.FromMilliseconds(100)};
        var watch=System.Diagnostics.Stopwatch.StartNew();
        timer.Tick+=(_,_)=>{
            if(watch.ElapsedMilliseconds>=2300){frame.Continue=false;return;}
            s.Dispatcher.InvokeAsync(()=>inputs++,System.Windows.Threading.DispatcherPriority.Input);
        };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        timer.Stop();
        Console.WriteLine($"scale={VisualTreeHelper.GetDpi(s).DpiScaleX} rebuilds={s.RebuildCount} dpiEvents={changes} layouts={layouts} trees={trees} inputTicks={inputs}");
        if(s.RebuildCount>4 || trees>3 || inputs<5) throw new InvalidOperationException("Studio did not settle");
        foreach(var (label,count) in new[]{("通用",10),("日常",10),("DeepSeek",6),("Coo",5)})
        {
            List<Button> Buttons()=>MainWindow.Descendants(s).OfType<Button>().ToList();
            string NameOf(Button b)=>System.Windows.Automation.AutomationProperties.GetName(b);
            var group=Buttons().Single(b=>NameOf(b)=="积木分类 "+label);
            group.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            s.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);
            s.UpdateLayout();
            var bounds=new Rect(s.Card.RenderSize);
            var tiles=Buttons().Where(b=>NameOf(b).StartsWith("添加") && b.ActualHeight>48).ToList();
            var areas=tiles.Select(b=>b.TransformToAncestor(s.Card).TransformBounds(new Rect(b.RenderSize))).ToList();
            bool Hidden(Button b)
            {
                for(DependencyObject node=b;node!=s;node=VisualTreeHelper.GetParent(node))
                    if(node is UIElement el && el.Visibility!=Visibility.Visible)return true;
                return !b.IsVisible;
            }
            if(tiles.Count!=count || tiles.Any(Hidden) || areas.Any(a=>!bounds.Contains(a)))
                throw new InvalidOperationException($"Unexpected gallery bounds {label} ({tiles.Count}) in {bounds}, {s.WindowState}, window={s.IsVisible}, visible {tiles.Count(b=>b.IsVisible)}, {string.Join(" / ",areas)}");
            Console.WriteLine($"{label} {count} tiles inside window");
        }
        s.Close();
    }

    internal SettingsWindow(MainWindow host)
    {
        InitializeComponent();
        _host = host;
        FilterAmbientTabs();
        _t = SettingsTheme.For("night");
    }
    internal FrameworkElement MeterStudioPreview()
    {
        _studioScreen="ultrawide";
        _studioPageId=WindowsPages.MeterId;
        _studioDraft=new BoardSettings();
        return BuildStudioPane();
    }
    internal FrameworkElement FullStudio(string id, bool inspect=false)
    {
        _studioScreen="ultrawide"; _studioDraft=new BoardSettings();_studioPageId=id;
        _pane=id=="appearance" ? SettingsPane.Appearance : SettingsPane.Studio;
        if (inspect) _studioSelected=WindowsPages.Meter(BoardProfile.ultrawide).Widgets.First(w=>w.Kind==WidgetKind.dshBudget).Id;
        RebuildAll();
        return Card;
    }

    internal FrameworkElement DetachedSettings()
    {
        _host=null;
        _pane=SettingsPane.Appearance;
        Application.Current.MainWindow=this; // disable all live callbacks during this isolated test
        RebuildAll();
        return Card;
    }
    internal bool ShowingWallpaper => _pane==SettingsPane.Wallpaper;
    internal bool DshSelected => _pane==SettingsPane.Studio && _studioPageId==WindowsPages.MeterId;

    internal FrameworkElement BudgetPreview() => new SettingsPanes(new SkBuilder(_t, () => { }),this).Build(SettingsPane.Quota);
}
public partial class MainWindow
{
    internal void CheckInlineSettings(string folder)
    {
        if (!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("A new test profile is required");
        AppSettings.Theme="pink";
        AppSettings.Ambient=new AmbientPlan{Enabled=true,Windowed=true};
        AppSettings.TargetDisplay="saved-panel";
        var settings=new SettingsWindow(this);
        var card=settings.DetachedSettings();
        int windows=Application.Current.Windows.Count;
        void Layout(int width=1160,int height=760)
        {
            card.Measure(new Size(width,height));
            card.Arrange(new Rect(0,0,width,height));
            card.UpdateLayout();
        }
        string Label(Button b)=>System.Windows.Automation.AutomationProperties.GetName(b);
        List<Button> Buttons()=>Descendants(card).OfType<Button>().ToList();
        void Click(string name)
        {
            Layout();
            var action=Buttons().SingleOrDefault(b=>Label(b)==name);
            Check(action?.IsEnabled==true,"Missing action "+name);
            action!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            Check(Application.Current.Windows.Count==windows && !Application.Current.Windows.OfType<AmbientSetup>().Any(),
                "No new window when clicking "+name);
        }
        void Capture(string name)
        {
            Layout(980,640);
            var actions=Buttons();
            Check(actions.All(b=>!Label(b).Contains("下一步") && !Label(b).Contains("桌搭与轮播")),"No wizard in daily settings");
            foreach(var label in new[]{"壁纸","轮播","应用到屏幕","试放 30 秒","撤销修改","恢复经典页面"})
            {
                var button=actions.Single(b=>Label(b)==label);
                var bounds=button.TransformToAncestor(card).TransformBounds(new Rect(button.RenderSize));
                Check(bounds.Width>10 && new Rect(card.RenderSize).Contains(bounds),"Small window fits "+label);
            }
            Layout();
            var img=new RenderTargetBitmap(1600,1048,132.4,132.4,PixelFormats.Pbgra32);
            img.Render(card);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
            Directory.CreateDirectory(folder);
            using var file=File.Create(Path.Combine(folder,"settings-"+name+".png"));
            enc.Save(file);
        }
        try
        {
            Click("壁纸与轮播");
            Check(settings.ShowingWallpaper && Buttons().All(b=>Label(b)!="额度与消费"),"Non-AI sidebar");
            Capture("wallpaper");
            Click("轮播");
            Capture("rotation");
            Click("壁纸");
            Click("安静时钟");
            Click("屏幕与通用");
            settings.ShowRotation();
            Layout();
            Check(settings.ShowingWallpaper && Descendants(card).OfType<TextBlock>().Any(t=>t.Text=="自动轮播"),"Direct rotation shortcut");
            Check(AppSettings.Ambient.Order.Count==3,"A draft is not applied while changing panes");
            Click("应用到屏幕");
            AppSettings.Load();
            Check(AppSettings.Ambient.Order is [AmbientPlan.Clock,AmbientPlan.Wall] && AppSettings.Ambient.Windowed &&
                !AppSettings.NeedsSetup && !AppSettings.UsageEnabled,"Apply within Settings persists on reload");
            Click("壁纸");
            Click("只看音乐");
            Click("撤销修改");
            Click("应用到屏幕");
            Check(AppSettings.Ambient.Order is [AmbientPlan.Clock,AmbientPlan.Wall],"Revert discards uncommitted changes");
            Click("氛围模式");
            Click("应用到屏幕");
            Click("恢复经典页面");
            Check(!AppSettings.Ambient.Enabled && AppSettings.Ambient.Windowed && Buttons().Any(b=>Label(b)=="额度与消费"),
                "Classic restores existing sidebar and preserves window mode");
            Click("启用并应用");
            Check(AppSettings.Ambient.Order.Count==3 && !AppSettings.UsageEnabled,"Restoring a saved schedule never adds ledger pages");
            Click("屏幕与通用");
            settings.SelectDisplay("saved-panel");
            Check(!AppSettings.Ambient.Windowed && AppSettings.Ambient.Enabled,"Target change leaves schedule enabled");
            settings.SelectDisplay(SettingsWindow.WindowChoice);
            AppSettings.Load();
            Check(AppSettings.Ambient.Windowed && AppSettings.TargetDisplay=="saved-panel","Window mode remembers prior display");
        }
        finally {settings.Close();}
        Console.WriteLine($"PASS {_checks} inline settings checks");
    }

    private static int _checks;
    private static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException(description);
        _checks++;
    }

    internal void PrepareSettingsTest(){_theme="pink";ApplyTheme();}
    internal MainWindow(bool offline)
    {
        InitializeComponent();
        _boardSettings = new BoardSettings();
    }

    internal void CheckPanelPlacement()
    {
        const string variable="REVERIE_MONITOR";
        var previous=Environment.GetEnvironmentVariable(variable);
        var target=ScreenLocator.Pick() ?? throw new InvalidOperationException("No auxiliary panel");
        Check(!target.Primary && target.Width>10,"secondary display");
        AllowsTransparency=true;
        Opacity=0;
        ShowActivated=false;
        IsHitTestVisible=false;
        try
        {
            // A test-only window, no global hooks, media polling or service startup.
            // Match the production no-activate panel style. In particular, a live
            // panel's window evictor must not mistake a dotnet test for another app.
            SourceInitialized+=(_,_)=>{
                var h=new System.Windows.Interop.WindowInteropHelper(this).Handle;
                SetWindowLong(h,GWL_EXSTYLE,GetWindowLong(h,GWL_EXSTYLE)|WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE);
                System.Windows.Interop.HwndSource.FromHwnd(h)!.AddHook(WndProc);
            };
            Calibration.PrepareOffscreen(this);
            Show();
            var hwnd=new System.Windows.Interop.WindowInteropHelper(this).Handle;
            bool Aligned()=>GetWindowRect(hwnd,out var r) && target.MatchesBounds(r.Left,r.Top,r.Right,r.Bottom);
            ApplyTheme();
            SyncPanel(true);
            GetWindowRect(hwnd,out var start);
            Check(Aligned() && IsVisible,$"initial physical bounds {start.Left},{start.Top} {start.Right-start.Left}x{start.Bottom-start.Top}, target {target.Left},{target.Top} {target.Width}x{target.Height}, state={WindowState} visible={IsVisible}");
            Check(SetWindowPos(hwnd,IntPtr.Zero,target.Left+5,target.Top,target.Width-5,target.Height,
                SWP_NOZORDER|SWP_NOACTIVATE) && !Aligned(),"test offset");
            // Refuse both positioning attempts while the real HWND remains five
            // pixels inside the soundbar. It must keep showing the current page.
            var source=System.Windows.Interop.HwndSource.FromHwnd(hwnd)!;
            int rejected=0;
            nint DelayResize(nint h, int msg, nint w, nint p, ref bool handled)
            {
                if (msg == 0x46 && p != 0) // WM_WINDOWPOSCHANGING
                {
                    int flagsOffset=2*IntPtr.Size+4*sizeof(int);
                    int flags=System.Runtime.InteropServices.Marshal.ReadInt32(p,flagsOffset);
                    System.Runtime.InteropServices.Marshal.WriteInt32(p,flagsOffset,flags|3);
                    rejected++;
                }
                return 0;
            }
            source.AddHook(DelayResize);
            try
            {
                RunSelfCheck();
                Check(rejected>=2 && !Aligned() && !_panelHiddenForDisplay && IsVisible &&
                    IsWindowVisible(hwnd) && _panelTarget==target,"failed alignment on an attached display must not hide it");
                Check(!ScreenLocator.OnSelectedDisplay(hwnd,target with {Primary=true}) &&
                      !ScreenLocator.OnSelectedDisplay(hwnd,target with {Device="missing"}) &&
                      !ScreenLocator.OnSelectedDisplay(hwnd,target with {Uuid="mismatch"}),
                    "a different monitor may not satisfy the fallback");
            }
            finally { source.RemoveHook(DelayResize); }
            RunSelfCheck();
            Check(Aligned(),"self check restores physical bounds");
            var oldContext=ChangeTestDpi(-2); // system-aware callback on a mixed-DPI desktop
            try
            {
                RunSelfCheck();
                Check(_panelTarget==target && !_panelHiddenForDisplay && IsVisible,
                    "system-aware checks use physical target pixels");
            }
            finally { ChangeTestDpi(oldContext); }
            Check(Aligned(),"no drift after a scaled callback");
            const uint SWP_HIDEWINDOW = 0x0080;
            Check(SetWindowPos(hwnd,IntPtr.Zero,target.Left,target.Top,target.Width,target.Height,
                SWP_NOZORDER|SWP_NOACTIVATE|SWP_HIDEWINDOW) && !IsWindowVisible(hwnd), "hide the test handle at correct bounds");
            _released=true;
            RunSelfCheck();
            Check(!IsWindowVisible(hwnd), "respect deliberate panel release");
            _released=false;
            RunSelfCheck();
            Check(IsWindowVisible(hwnd) && Aligned(), "restore a hidden native window without moving it to the primary");
            Hide();
            Check(!IsVisible && !IsWindowVisible(hwnd), "hide both WPF and its native handle");
            RunSelfCheck();
            Check(IsVisible && IsWindowVisible(hwnd) && Aligned(), "restore WPF and its handle together");
            // Flush only the dispatcher, without running a periodic self-check.
            void Flush() => Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);
            Flush();
            const int SW_HIDE = 0;
            for(int n=0;n<4;n++)
            {
                ShowWindow(hwnd,SW_HIDE);
                Check(!IsWindowVisible(hwnd) && _revealQueued,"native hide schedules a visibility check");
                Flush();
                Check(IsWindowVisible(hwnd) && Aligned() && GetForegroundWindow()!=hwnd,
                    "native hide recovers without a timer or activation");
            }
            ShowWindow(hwnd,SW_HIDE);
            _released=true;
            Flush();
            Check(!IsWindowVisible(hwnd),"queued reveal respects a later tray release");
            _released=false;
            RunSelfCheck();
            ShowWindow(hwnd,SW_HIDE);
            Environment.SetEnvironmentVariable(variable,"REVERIE_TEST_MISSING");
            Flush();
            Check(!IsWindowVisible(hwnd),"queued reveal respects a missing monitor");
            Environment.SetEnvironmentVariable(variable,previous);
            RunSelfCheck();
            Check(Aligned() && IsWindowVisible(hwnd),"fresh self-check recovers on the same screen");
            SwitchPage(1);
            Check(_boardPage?.Id==WindowsPages.MeterId,"DSH page");
            SwitchPage(2);
            Check(_boardPage?.Id==WindowsPages.CooId,"Coo page");
            Environment.SetEnvironmentVariable(variable,"REVERIE_TEST_MISSING");
            RunSelfCheck();
            Check(!IsVisible && _panelHiddenForDisplay,"hide on simulated disconnect");
            Environment.SetEnvironmentVariable(variable,previous);
            RunSelfCheck();
            Check(Aligned() && IsVisible && !_panelHiddenForDisplay && _boardPage?.Id==WindowsPages.CooId,"restore Coo after reconnect");
            Check(!_remoteSettings.IsValueCreated && RemoteBridge is null,"no pairing store");
            Console.WriteLine($"PASS {_checks} placement checks {target.Width}x{target.Height} dpi={VisualTreeHelper.GetDpi(this).DpiScaleX}");
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable,previous);
            Close();
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint="SetThreadDpiAwarenessContext")]
    private static extern nint ChangeTestDpi(nint value);

    internal static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    internal void CheckStorage()
    {
        var dir=AppSettings.FolderPath;
        Check(!Directory.Exists(dir) && Path.GetFileName(dir).StartsWith("check-"),"isolated test path");
        var path=Path.Combine(dir,"credentials.dat");
        var legacy=Path.Combine(dir,"credentials.json");
        var settings=Path.Combine(dir,"settings.json");
        try
        {
            const string sample="not-a-real-key-1234567890";
            var view=new SettingsWindow(this);
            var panel=view.DetachedSettings();
            void Layout()
            {
                panel.Measure(new Size(1160,760));
                panel.Arrange(new Rect(0,0,1160,760));
                panel.UpdateLayout();
            }
            Layout();
            Check(view.Host==null,"no live refresh");
            void InvokeNavigation(string caption)
            {
                var button=Descendants(panel).OfType<Button>().Single(b=>
                    System.Windows.Automation.AutomationProperties.GetName(b)==caption);
                // Keep this test synchronous. Pumping the dispatcher also starts the tray app.
                Check(button.IsEnabled,"navigation enabled "+caption);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
            }
            InvokeNavigation("版式工作台");
            Check(Descendants(panel).OfType<TextBlock>().Any(t=>t.Text=="积木盒"),"studio opened via rail");
            InvokeNavigation("DeepSeek");
            Check(view.DshSelected,"DSH selected via tab");
            InvokeNavigation("外观与字体");
            Check(Descendants(panel).OfType<SkSwatchPreview>().Count()==5,"appearance opened via rail");
            InvokeNavigation("额度与消费");
            Check(Descendants(panel).OfType<TextBlock>().Any(t=>t.Text=="DeepSeek API Key"),"quota opened via rail");
            var input=Descendants(panel).OfType<PasswordBox>().Single();
            Button ButtonFor(string caption) => Descendants(panel).OfType<Button>().Single(b=>Descendants(b).OfType<TextBlock>().Any(t=>t.Text==caption));
            void Click(string caption)
            {
                var btn=ButtonFor(caption);
                Check(btn.IsEnabled,"enabled: "+caption);
                btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
            }
            input.Password=sample;
            Click("保存并刷新");
            Check(File.Exists(path),"UI save "+AppSettings.CredentialIssue);
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(sample) && !File.ReadAllText(settings).Contains(sample),"no plaintext in either file");
            Check(AppSettings.EnabledExtraProviders.Contains("deepseek"),"enabled after save");
            AppSettings.Load();
            Check(AppSettings.ExtraCredentials["deepseek"].ApiKey==sample,"reloaded");
            Check(Descendants(panel).OfType<PasswordBox>().Single().Password=="","draft cleared");
            var other=new ExtraCredential {ApiKey="simulated-other"};
            Check(AppSettings.UpdateCredential("other",other),"second provider");
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                AppSettings.Load();
                Check(AppSettings.CredentialIssue?.Stage==AppSettings.SaveStage.Read,"locked startup read");
                Descendants(panel).OfType<PasswordBox>().Single().Password="new-example";
                Click("保存并刷新");
                Check(Descendants(panel).OfType<TextBlock>().Any(t=>t.Text.Contains("文件被占用")),"actionable error");
                Check(view.DraftFor("deepseek").ApiKey=="new-example" && AppSettings.ExtraCredentials["deepseek"].ApiKey==sample,"preserve draft and original");
            }
            Click("保存并刷新");
            Check(AppSettings.CredentialIssue==null && AppSettings.ExtraCredentials["deepseek"].ApiKey=="new-example","retry after lock");
            Click("清除凭证");
            AppSettings.Load();
            Check(!AppSettings.ExtraCredentials.ContainsKey("deepseek") && AppSettings.ExtraCredentials["other"].ApiKey==other.ApiKey,"selective removal");
            File.WriteAllBytes(path,[4,5,6]);
            Check(!AppSettings.UpdateCredential("test",other) && File.ReadAllBytes(path).SequenceEqual(new byte[]{4,5,6}),"preserve unreadable file");
            File.Delete(path);
            File.WriteAllText(legacy,"""{"old":{"apiKey":"dummy-old"}}""",Encoding.UTF8);
            Check(AppSettings.UpdateCredential("test",other) && AppSettings.ExtraCredentials["old"].ApiKey=="dummy-old","legacy UTF8 BOM preserved");
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(legacy)).Contains("dummy-old"),"legacy protected");
            const string musicSample="session=dummy-music-only";
            File.WriteAllText(settings,"{\"neteaseCookie\":\""+musicSample+"\"}");
            AppSettings.Load();
            Check(AppSettings.NeteaseCookie==musicSample,"read legacy music credential");
            using(var locked=new FileStream(legacy,FileMode.Open,FileAccess.Read,FileShare.None))
                Check(!AppSettings.TrySave() && File.ReadAllText(settings).Contains(musicSample),"locked vault keeps legacy session intact");
            Check(AppSettings.TrySave() && !File.ReadAllText(settings).Contains(musicSample) &&
                !Encoding.UTF8.GetString(File.ReadAllBytes(legacy)).Contains(musicSample),"protected music migration");
            AppSettings.Load();
            Check(AppSettings.NeteaseCookie==musicSample && AppSettings.ExtraCredentials.ContainsKey("old"),"music and provider coexist");
            Check(!AppSettings.SaveMusicCookie("x\r\ny") && !AppSettings.SaveMusicCookie("   ") && AppSettings.NeteaseCookie==musicSample,"invalid cookie rejected");
            Check(AppSettings.SaveMusicCookie("session=dummy-replaced"),"replace music session");
            AppSettings.Load();
            Check(AppSettings.NeteaseCookie=="session=dummy-replaced","reload music session");
            Check(AppSettings.SaveMusicCookie(null) && AppSettings.NeteaseCookie=="" &&
                AppSettings.ExtraCredentials.ContainsKey("old"),"clear only music");
            Check(AppSettings.SaveMusicCookie(musicSample),"seed legacy session");
            InvokeNavigation("音乐播放");
            Check(!Descendants(panel).OfType<PasswordBox>().Any(),"no new music credential entry");
            using(var locked=new FileStream(legacy,FileMode.Open,FileAccess.Read,FileShare.None))
                Check(!AppSettings.SaveMusicCookie(null)&&AppSettings.NeteaseCookie==musicSample,"keep locked legacy value");
            Click("清除");
            AppSettings.Load();
            Check(AppSettings.NeteaseCookie=="" && AppSettings.ExtraCredentials.ContainsKey("old"),"clear via music settings");
            Check(!Directory.EnumerateFiles(dir,"*.tmp").Any(),"no leftover staging files");
            Console.WriteLine($"PASS {_checks} isolated storage checks");
        }
        finally
        {
            foreach(var file in new[]{path,legacy,settings}) File.Delete(file);
            if(Directory.Exists(dir)) Directory.Delete(dir);
        }
    }

    private static void CheckWindowEviction()
    {
        const long framed = 0x14C70000, normal = 0x00200100;
        Check(WindowEvictor.ShouldMove("ReverieWin", "Reverie 设置", framed, normal, true, true), "move the live settings window");
        Check(!WindowEvictor.ShouldMove("ReverieWin", "ReverieWin", framed, normal, true, false), "protect panel");
        Check(!WindowEvictor.ShouldMove("ReverieWin", "Reverie · 试放", framed, normal, true, false), "protect wallpaper trial");
        Check(!WindowEvictor.ShouldMove("ReverieWin", "Reverie 设置", framed, normal, false, false), "other instance protected");
        Check(WindowEvictor.ShouldMove("Coopanion", "Coopanion", framed, normal, false, false), "regular Coopanion window");
        Check(!WindowEvictor.ShouldMove("Coopanion", "Cortico 桌宠", 0x14000000, 0x002800A8, false, false), "pet canvas protected");
        Check(!WindowEvictor.ShouldMove("Coopanion", "Coopanion", 0x14000000, normal, false, false), "borderless pet protected");
        Check(!WindowEvictor.ShouldMove("Coopanion", "Overlay", framed, 0x00080000, false, false), "layered pet protected");
        Check(!WindowEvictor.ShouldMove("App", "Cortico 桌宠", framed, normal, false, false), "named pet protected");
        Check(WindowEvictor.ShouldMove("App", "Window", framed, normal, false, false), "other app unchanged");
        var main = new WindowEvictor.WindowRect(0, 0, 2560, 1384);
        foreach (int offset in new[] {343, 640})
        {
            var panel = new WindowEvictor.WindowRect(offset, 1440, 1920, 462);
            var start = new WindowEvictor.WindowRect(546,192,1468,997);
            var edge = WindowEvictor.AtEdge(start, new(546,597,1468,997), panel, false);
            Check(edge.Bottom == 1440 && edge.Left == 546 && edge.Height == 997, "block without moving after release");
            Check(WindowEvictor.AtEdge(edge, new(594,444,1468,997), panel, false).Left == 594,
                "allow lateral motion at an edge");
            Check(WindowEvictor.AtEdge(edge, new(546,444,1468,997), panel, false).Bottom == 1440,
                "one pixel over the edge");
            Check(WindowEvictor.AtEdge(edge,start,panel,false).Equals(start), "leave edge freely");
            Check(WindowEvictor.AtEdge(start, new(546,192,1468,1321),panel,true) is { Top:192, Bottom:1440 },
                "resize keeps top anchored");
            Check(WindowEvictor.AtEdge(start, new(-1050,1435,900,700),panel,false).Top == 1435,
                "non-target area stays free");
            var right = new WindowEvictor.WindowRect(panel.Right, 1490, 222, 200);
            var left = new WindowEvictor.WindowRect(panel.Left - 222,1490,222,200);
            var below = new WindowEvictor.WindowRect(800,panel.Bottom,222,200);
            Check(WindowEvictor.AtEdge(left, new(panel.Left-100,1490,222,200),panel,false).Right == panel.Left,
                "panel on the right");
            Check(WindowEvictor.AtEdge(right, new(panel.Right-100,1490,222,200),panel,false).Left == panel.Right,
                "panel on the left");
            Check(WindowEvictor.AtEdge(below, new(810,panel.Bottom-55,222,200),panel,false).Top == panel.Bottom,
                "panel above");
            var settings = new WindowEvictor.WindowRect(-97, 634, 1468, 988);
            var ordinary = new WindowEvictor.WindowRect(1120, 600, 1260, 966);
            Check(WindowEvictor.OnTarget(settings,panel) && WindowEvictor.OnTarget(ordinary,panel), "partial overlaps detected");
            var a = WindowEvictor.Relocate(settings,panel,main);
            var b = WindowEvictor.Relocate(ordinary,panel,main);
            Check(a.Left == 0 && a.Bottom == main.Bottom && a.Width == settings.Width, "clamp left and bottom");
            Check(b.Left == ordinary.Left && b.Bottom == main.Bottom && b.Height == ordinary.Height, "preserve horizontal position");
            Check(!WindowEvictor.OnTarget(a,panel) && !WindowEvictor.OnTarget(b,panel), "both moved off panel");
            Check(!WindowEvictor.OnTarget(new(800,1000,500,448),panel), "ignore eight-pixel invisible frame");
            var stranded = WindowEvictor.Relocate(new(offset + 760, 1571, 400, 200),panel,main);
            Check(stranded.Left == 1080 && stranded.Top == 592, "retain proportional placement on full overlap");
        }
    }

    internal void Calibrate(string folder)
    {
        Directory.CreateDirectory(folder);
        CheckWindowEviction();
        CheckPlayerStability();
        CheckWallpaperFiles(folder);
        CheckAmbient(folder);
        CheckPetLedgers(folder);
        foreach(var profile in Enum.GetValues<BoardProfile>())
        {
            var old=WindowsPages.DefaultLayout(BoardPreset.auto,profile);
            var stock=new BoardSettings();
            var originalTrio=WindowsPages.Pets(profile,true,true);
            var samplePets=new UsageSnapshot { Whale=new(), Dragon=new(){ Available=true }, GeminiPet=new() };
            var shown=WindowsPages.VisiblePets(originalTrio,profile,old.Grid,samplePets);
            Check(shown.Widgets.Count==4 && shown.Widgets[2].Kind==WidgetKind.cooDragon && originalTrio.Widgets.Count==6,
                "only identified pet visible "+profile);
            samplePets.GeminiPet.Available=true;
            shown=WindowsPages.VisiblePets(originalTrio,profile,old.Grid,samplePets);
            Check(shown.Widgets.Count==5 && shown.Widgets[3].Kind==WidgetKind.cooGemini,"no whale ledger "+profile);
            var empty=WindowsPages.VisiblePets(originalTrio,profile,old.Grid,new());
            Check(empty.Widgets.Count==3 && empty.Widgets[^1].Kind==WidgetKind.cooHistory,"no pet placeholders "+profile);
            var customPets=originalTrio.Clone();
            customPets.Widgets[0].Config.CustomTitle="keep";
            shown=WindowsPages.VisiblePets(customPets,profile,old.Grid,samplePets);
            Check(shown.Widgets.Count==5 && shown.Widgets[0].Config.CustomTitle=="keep" && customPets.Widgets.Count==6,
                "unavailable custom pets hidden without changing layout "+profile);
            WindowsPages.DetectedGemini=true;
            Check(old.Valid(profile) && old.Pages[2].Same(WindowsPages.Pets(profile,false,false)),"solo "+profile);
            Check(WindowsPages.Pets(profile).Same(WindowsPages.Pets(profile,false,true)),"Gemini without Dragon "+profile);
            WindowsPages.DetectedDragon=true;
            Check(WindowsPages.Pets(profile).Same(WindowsPages.Pets(profile,true,true)),"detected third pet "+profile);
            AppSettings.GeminiLedger="";
            Check(WindowsPages.Pets(profile).Same(WindowsPages.Pets(profile,true,false)),"explicitly disconnected third pet "+profile);
            AppSettings.GeminiLedger=null;
            WindowsPages.DetectedGemini=false;
            old.Pages[0].Widgets[0].Config.CustomTitle="test";
            stock.Save(old,profile);
            AppSettings.GeminiLedger="sample";
            var expanded=stock.EditLayout(profile);
            Check(expanded.Valid(profile) && expanded.Pages[2].Same(WindowsPages.Pets(profile,true,true)),"stock trio "+profile);
            old.Pages[2].Widgets[0].Config.CustomTitle="Keep";
            stock.Save(old,profile);
            Check(stock.EditLayout(profile).Pages[2].Same(old.Pages[2]),"edited pet page retained "+profile);
            expanded.Pages[2].Widgets[1].Config.CustomTitle="Keep";
            stock.Save(expanded,profile);
            AppSettings.GeminiLedger=null;
            WindowsPages.DetectedDragon=false;
            Check(BoardSettings.Parse(stock.Code())!.EditLayout(profile).Pages[2].Same(expanded.Pages[2]),"trio custom round trip "+profile);
        }
        var date = new DateTime(2026, 12, 16);
        var desktop=new PanelMonitor("main","primary","main",0,0,1280,720,144,144,true);
        var barMonitor=new PanelMonitor("bar","id-bar","Aux",-1920,120,1920,462,120,120,false);
        var otherPanel=barMonitor with {Uuid="other",Width=800,Height=480,Name="Small"};
        Check(ScreenTarget.Resolve([desktop],null,"")==null,"no primary fallback");
        Check(ScreenTarget.Resolve([desktop,barMonitor],"ID-BAR","")==barMonitor,"same display after case change");
        Check(ScreenTarget.Resolve([desktop,otherPanel],"id-bar","")==null,"missing pinned panel stays hidden");
        Check(ScreenTarget.Resolve([desktop,otherPanel],null,"Aux")==null,"missing named display stays hidden");
        Check(ScreenTarget.Resolve([desktop,barMonitor,otherPanel],"id-bar","")==barMonitor,"replug with other small display");
        Check(ScreenTarget.Resolve([barMonitor with {Primary=true}],"id-bar","")==null,"target promoted to primary");
        Check(ScreenTarget.Resolve([barMonitor with {Width=0}],null,"")==null,"ignore transitional mode");
        foreach(uint dpi in new uint[]{96,120,144,192})
        {
            var scaled=barMonitor with {DpiX=dpi,DpiY=dpi};
            Check(scaled.MatchesBounds(-1920,120,0,582) && !scaled.MatchesBounds(-1920,120,0,580),"physical pixel bounds "+dpi);
        }
        const string fx = "<Envelope xmlns='urn:ecb'><Cube><Cube time='2026-12-15'><Cube currency='USD' rate='1.1'/><Cube currency='CNY' rate='7.59'/></Cube></Cube></Envelope>";
        Check(ExchangeRate.Parse(fx,date)==(date.AddDays(-1),6.9m),"ECB cross rate");
        Check(ExchangeRate.Parse(fx.Replace("1.1","0"),date)==null && ExchangeRate.Parse("bad",date)==null,"reject invalid rates");
        Check(ExchangeRate.Parse(fx,date.AddDays(-2))==null && ExchangeRate.Parse(fx,date.AddDays(12))==null,"reject future or stale quote");
        _duration=TimeSpan.FromSeconds(200);
        _estAnchor=_anchorPos=TimeSpan.FromSeconds(12);
        _playing=false;
        _preview.Begin(_duration);
        _preview.Move(300,400);
        Check(BdPosition()==TimeSpan.FromSeconds(150),"drag updates before release");
        _preview.Release(Environment.TickCount64);
        _preview.Observe(TimeSpan.Zero,Environment.TickCount64);
        var rebuilt=Bd2Progress(Palette.For("pink"),FontFamily,10);
        rebuilt.Measure(new Size(400,90));
        rebuilt.Arrange(new Rect(0,0,400,90));
        rebuilt.UpdateLayout();
        _boardTickers.Last()();
        var knob=Descendants(rebuilt).OfType<System.Windows.Shapes.Ellipse>().Single();
        Check(Math.Abs(knob.Margin.Left+knob.Width/2-300)<1,"progress reset on rebuild: "+knob.Margin.Left);
        var labels=Descendants(rebuilt).OfType<TextBlock>().Select(t=>t.Text).ToArray();
        Check(labels.SequenceEqual(new[]{"2:30","-0:50"}),"elapsed and remaining painted during seek");
        ProgressRow.Measure(new Size(400,20));
        ProgressRow.Arrange(new Rect(0,0,400,20));
        UpdateProgress();
        Check(Math.Abs(ProgressFill.Width-300)<1 && ElapsedText.Text=="2:30" && RemainText.Text=="-0:50","classic uses actual track width");
        _preview.Reset();
        _boardTickers.Last()();
        Check(Math.Abs(knob.Margin.Left+knob.Width/2-24)<1,"restore player on cancel");
        bool stable=true;
        for(int i=1;i<=40;i++)
        {
            int width = i%2==0 ? 640 : 320;
            int seconds = 1+(i*79)%196;
            _preview.Begin(_duration);
            _preview.Move(seconds,200);
            _preview.Release(Environment.TickCount64);
            _preview.Observe(TimeSpan.Zero,Environment.TickCount64);
            _boardTickers.Clear();
            var progress=Bd2Progress(Palette.For("night"),FontFamily,i%2==0?10:5);
            progress.Measure(new Size(width,90));
            progress.Arrange(new Rect(0,0,width,90));
            progress.UpdateLayout();
            _boardTickers.Last()();
            var circle=Descendants(progress).OfType<System.Windows.Shapes.Ellipse>().Single();
            stable &= Math.Abs(circle.Margin.Left+circle.Width/2-width*seconds/200.0)<1;
            stable &= Descendants(progress).OfType<TextBlock>().First().Text==FormatTime(TimeSpan.FromSeconds(seconds));
        }
        Check(stable,"40 consecutive seeks across widget rebuilds");
        _preview.Reset();
        var seek=new SeekPreview();
        seek.Begin(_duration);
        seek.Move(-20,300);
        Check(seek.Position==TimeSpan.Zero,"left edge");
        seek.Move(360,300);
        Check(seek.Position==_duration,"right edge");
        seek.Move(75,300);
        var ticket=seek.Release(100);
        seek.Observe(TimeSpan.FromSeconds(135),900);
        Check(seek.Active && seek.Position==TimeSpan.FromSeconds(50),"rewind stays at 0:50 until the player reports back");
        seek.Observe(TimeSpan.Zero,1100);
        Check(seek.Active && seek.Position==TimeSpan.FromSeconds(50),"ignore placeholder zero");
        seek.Observe(null,3100);
        Check(seek.Active && seek.Position==TimeSpan.FromSeconds(50),"hold without confirmation");
        seek.Observe(TimeSpan.FromSeconds(50),3120);
        Check(!seek.Active,"confirmed by player");
        seek.Begin(_duration);
        seek.Move(200,400);
        int nextSeek=seek.Release(4000);
        seek.Failed(ticket);
        seek.Observe(TimeSpan.FromSeconds(50),4800);
        Check(seek.Active && seek.Position.TotalSeconds==100,"old response cannot affect new drag");
        seek.Failed(nextSeek);
        Check(!seek.Active,"explicit rejection");
        seek.Begin(_duration);
        seek.Move(45,180);
        seek.Release(5000);
        seek.Observe(null,9999);
        Check(seek.Active && seek.Position.TotalSeconds==50,"hold through final millisecond");
        seek.Observe(TimeSpan.Zero,10100);
        Check(!seek.Active,"timeout returns to player");
        var first = new SeekDispatch();
        seek.Begin(_duration);
        seek.Move(50,200);
        var firstId = seek.Release(1000,first);
        first.MarkSent(101180);
        var latestDispatch = new SeekDispatch();
        seek.Begin(_duration);
        seek.Move(51,200);
        seek.Release(1300,latestDispatch);
        seek.Failed(firstId);
        seek.Observe(TimeSpan.FromSeconds(50),1350,101200);
        Check(seek.Active && seek.Position.TotalSeconds==51,"50 -> 51 pending: earlier seek cannot confirm before dispatch");
        latestDispatch.MarkSent(101600);
        seek.Observe(TimeSpan.FromSeconds(50),1800,101200);
        Check(seek.Active,"late old event must not release adjacent target");
        seek.Observe(TimeSpan.FromSeconds(51),1850,101599);
        Check(seek.Active,"even identical target before actual mouse-down is stale");
        seek.Observe(TimeSpan.FromSeconds(51),1900);
        Check(seek.Active,"SMTC position or missing event clock cannot acknowledge NetEase");
        seek.Observe(TimeSpan.FromSeconds(51),1950,101625);
        Check(!seek.Active,"current NetEase receipt resumes motion");
        seek.Begin(_duration);
        seek.Move(0,200);
        var zero = new SeekDispatch();
        seek.Release(2000,zero);
        zero.MarkSent(102270);
        seek.Observe(TimeSpan.Zero,2400,102000);
        Check(seek.Active,"old zero is not a rewind confirmation");
        seek.Observe(TimeSpan.Zero,2500,102270);
        Check(!seek.Active,"fresh explicit zero is valid");
        seek.Begin(_duration);
        seek.Move(50,200);
        seek.Release(3000,new SeekDispatch());
        seek.Observe(null,8000);
        Check(!seek.Active,"missing dispatch cannot hold forever");
        Check(NeteaseElog.EventUptime(41000100,41000700,1000900,1000000)==41000100,"native clock includes sleep");
        Check(NeteaseElog.EventUptime(41000800,41000700,1000900,1000000)==null,"reject future receipt");
        Check(NeteaseElog.EventUptime(100,41000700,1000900,1000000)==null,"wrong boot clock is not evidence");
        Check(NeteaseElog.EventUptime(100,(1L<<32)+200,1000900,1000000)==(1L<<32)+100,"32-bit clock wrap");
        _playing=true;
        _anchorPos=TimeSpan.FromSeconds(135);
        _anchorUtc=DateTime.UtcNow;
        _preview.Begin(_duration);
        _preview.Move(100,400);
        _preview.Release(Environment.TickCount64-3000);
        _preview.Observe(null,Environment.TickCount64);
        UpdateProgress();
        Check(BdPosition().TotalSeconds==50 && ElapsedText.Text=="0:50" && RemainText.Text=="-2:30","playing still holds the slider and both labels");
        _anchorPos=TimeSpan.FromSeconds(51.5);
        _anchorUtc=DateTime.UtcNow;
        _preview.Observe(TimeSpan.FromSeconds(50),Environment.TickCount64);
        Check(!_preview.Active && BdPosition().TotalSeconds>=51.5,"sync live position after acknowledgement");
        _playing=false;
        _duration=_estAnchor=_anchorPos=TimeSpan.Zero;
        _boardTickers.Clear();
        Check(LyricsService.LyricUri(17).EndsWith("id=17&lv=-1&tv=-1"),"request uncached original and translated LRC");
        using (var lrcFixture = System.Text.Json.JsonDocument.Parse("""
            {"lrc":{"version":1,"lyric":"[00:04.321]Test"},"tlyric":{"lyric":"[00:04.321]测试"}}
            """))
            Check(LyricsService.ReadSyncedLines(lrcFixture.RootElement) is [{Text:"Test",Tr:"测试",Time:4.321}],
                "version one text and translation share a timestamp");
        using (var lrcFixture = System.Text.Json.JsonDocument.Parse("""
            {"lrc":{"version":1,"lyric":"[00:00.000]Example"},"tlyric":null}
            """))
            Check(LyricsService.ReadSyncedLines(lrcFixture.RootElement) is [{Text:"Example",Tr:""}],
                "an empty translation block cannot suppress original text");
        Check(NeteaseProgress.RenderPoint(1225,858,1323,940,1654,1175)==((1072<<16)|1531),
            "minimized Chromium pointer is in physical renderer pixels");
        Check(NeteaseProgress.RenderPoint(1225,838,1323,940,1324,940)==((838<<16)|1225),
            "fractional rounding does not scale ordinary player input");
        Check(NeteaseRail.Matches(new(0,836,1324,4),new(0,823,1324,30),1228,1324,940,280.51/302.92,12),
            "immersive progress bar matches the current song");
        foreach (double receipt in new[]{279.350,279.652})
        {
            var railReceipt=new SeekDispatch();
            seek.Begin(TimeSpan.FromSeconds(302.92));
            seek.Move(280.51,302.92);
            seek.Release(2400,railReceipt);
            railReceipt.MarkSent(110000);
            seek.Observe(TimeSpan.FromSeconds(receipt),2500,109999);
            Check(seek.Active,"do not accept an old minimized-player receipt");
            seek.Observe(TimeSpan.FromSeconds(receipt),2600,110020);
            Check(seek.LastResult==SeekResult.Confirmed,"accept a reserved-tail NetEase seek");
        }
        var progressLine = new NeteaseRail.Box(0,857,1323,3);
        var hitRegion = new NeteaseRail.Box(0,847,1323,23);
        Check(NeteaseRail.Matches(progressLine,hitRegion,935,1323,940,108.19/153,12),
            "minimized Cloud Music exposes separate full rail and hit area");
        Check(!NeteaseRail.Matches(progressLine,new(244,90,1039,3230),935,1323,940,108.19/153,12),
            "reject stale playlist hit during Chromium relayout");
        Check(!NeteaseRail.Matches(progressLine,hitRegion,700,1323,940,108.19/153,12) &&
              !NeteaseRail.Matches(progressLine,hitRegion with {Y=805},935,1323,940,108.19/153,12),
            "reject wrong playhead or misaligned click area");
        Check(NeteaseRail.Matches(new(0,823,1323,5),new(0,813,1323,25),530,1323,940,.4,10),
            "follow a relocated, resized timeline without a version rule");
        Check(NeteaseProgress.SameSurface(1323,940,1324,940,120),"CloudMusic at 125% with pixel rounding");
        Check(!NeteaseProgress.SameSurface(1323,940,1654,1175,120) &&
              !NeteaseProgress.SameSurface(1000,700,0,0,96),"reject parked or differently scaled renderer");
        using (var strip = new System.Drawing.Bitmap(1000,160))
        {
            void Rail(int center)
            {
                using var g = System.Drawing.Graphics.FromImage(strip);
                g.FillRectangle(System.Drawing.Brushes.Coral,0,center-1,400,3);
                g.FillRectangle(System.Drawing.Brushes.Gainsboro,400,center-1,600,3);
            }
            Check(NeteaseProgress.FindRail(strip,120,.4)==null,"no press on blank renderer");
            Rail(57);
            Check(NeteaseProgress.FindRail(strip,120,.4)==57,"detect standard playback line");
            Check(NeteaseProgress.FindRail(strip,120,.7)==null &&
                  NeteaseProgress.FindRail(strip,120,double.NaN)==null,"playback time must agree");
            Rail(85);
            Check(NeteaseProgress.FindRail(strip,120,.4)==null,"ambiguous controls must not be clicked");
            using (var g = System.Drawing.Graphics.FromImage(strip)) g.Clear(System.Drawing.Color.Black);
            Rail(79);
            Check(NeteaseProgress.FindRail(strip,96,.4)==79,"follow a moved rail at 100%");
            using (var g = System.Drawing.Graphics.FromImage(strip)) g.FillRectangle(System.Drawing.Brushes.White,580,50,400,60);
            Check(NeteaseProgress.FindRail(strip,96,.4)==null,"dialog obscuring playback line");
        }
        var gate=new SeekGate();
        int oldSeek=gate.Next(),latest=gate.Next();
        Check(!gate.Current(oldSeek) && gate.Current(latest),"only last seek");
        gate.Cancel();
        Check(!gate.Current(latest),"skip cancels seek");
        Check(SeekGate.Clamp(TimeSpan.FromSeconds(100),TimeSpan.FromSeconds(90))==TimeSpan.FromSeconds(89),"seek avoids end of track");
        var sample = """{"todayUsage":3,"history":{"2026-12-01":20,"2026-12-15":5},"events":[{"day":"2026-12-01","model":"old","cost":20},{"day":"2026-12-15","model":"new","cost":5}]}""";
        var d = new UsageBucket();
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(sample)))
            UsageService.ParseDsh(stream, d, date);
        Check(d.TodayCost == 3 && d.WeekCost == 8 && d.DayCosts[date] == 3 && d.Last7[6] == 3, "today missing in history");
        Check(!d.Models.ContainsKey("old") && d.MonthModels["old"] == 20, "month model split");
        Check(d.ModelBreakdown(false, 8).Sum(x => x.Value) == 8, "unclassified amount");
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes("""{"date":"2026-12-15","todayUsage":3}""")))
        {
            var stale = new UsageBucket();
            UsageService.ParseDsh(stream, stale, date);
            Check(stale.TodayCost == 0 && stale.Last7[5] == 3 && stale.WeekCost == 3, "no stale midnight carry");
        }
        var temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".json");
        try
        {
            AppSettings.WriteSettings(temp, [1]);
            AppSettings.WriteSettings(temp, [2]);
            Check(File.ReadAllBytes(temp).SequenceEqual(new byte[] { 2 }), "settings replace");
        }
        finally { File.Delete(temp); }
        Check(d.ModelBreakdown(false, 2).Single().Value == 2, "model mismatch");
        var cards = BuildQuotaCards("dsh", d, "paygo", date);
        Check(cards.All(c => c.Kind != QuotaValueKind.Percent), "no balance, no synthetic percent");
        d.HasBalance = true; d.Balance = 2;
        cards = BuildQuotaCards("dsh", d, "paygo", date);
        Check(cards.First().Remaining == 20 && cards.All(c => c.Fast(date) is null), "no imaginary pace");
        Check(SpendSummary.WeekChange([d]) is null, "no baseline");
        d.PrevWeekCost = 4;
        Check(SpendSummary.WeekChange([d]) == 1, "week delta");
        Check(SpendSummary.WeekChange([d, new() { Currency = "USD", WeekCost = 1 }]) is null, "no mixed delta");
        Check(QuotaLayout.Widths([1,2,2], 2008, 16).Widths.SequenceEqual(new double[] {524,725,727}), "Swift width allocation");
        Check(QuotaLayout.Widths([1], 2008, 16).LeadingInset == 588, "one card centered");
        Check(BoardCanvas.FromScreen(1920,462).Width == 2194, "speaker canvas");
        Check(BdIsPeakAt(date.AddHours(9)) && !BdIsPeakAt(date.AddHours(12)) && BdIsPeakAt(date.AddHours(14)) && !BdIsPeakAt(date.AddHours(18)), "configured boundaries");

        Check(BdPeakCountdown(new DateTime(2027,1,1), out _) == "", "expired tariff suppressed");
        Check(BdPeakCountdown(new DateTime(2026,12,31,20,0,0), out _) == "", "unknown next tariff suppressed");
        foreach (var profile in Enum.GetValues<BoardProfile>())
        {
            var bs = new BoardSettings();
            var layout = bs.EditLayout(profile);
            Check(layout.Pages.Count == 5 && layout.Pages[2].Id==WindowsPages.CooId && layout.Valid(profile) && layout.Pages[1].Widgets.Count(w=>w.Kind.IsDsh())==5, profile + " dual default");
            Check(bs.LayoutFor(profile).Pages.Count == 3, "old layout unmodified");
            var original = layout.Pages[2].Clone();
            layout.Pages[1].Widgets[0].Config.CustomTitle = "TEST";
            bs.Save(layout, profile);
            Check(BoardDocument.ValidateAll(bs) && BoardDocument.ParseShareCode(bs.Code()!) != null, profile+" DSH share code");
            var restored = BoardSettings.Parse(bs.Code())!.EditLayout(profile);
            Check(restored.Pages[1].Widgets[0].Config.CustomTitle == "TEST" && restored.Pages[2].Same(original), profile + " independent edits");
            restored.Pages.RemoveAt(2);
            bs.Save(restored,profile);
            Check(BoardSettings.Parse(bs.Code())!.EditLayout(profile).Pages.Count==4 && bs.EditLayout(profile).Pages.All(p=>p.Id!=WindowsPages.CooId),"deletion retained");
            Check(WindowsPages.DefaultLayout(BoardPreset.allInOne, profile).Pages.Count==1, "preserve all-in-one");
        }
        var ledgers = new UsageSnapshot();
        UsageService.AccumulateSessions(ledgers, new CostScanResult { Rows = [
            new() { Day=20261216, Provider=CostProvider.Claude, Model="a", Usd=11, Requests=3 },
            new() { Day=20261216, Provider=CostProvider.Codex, Model="b", Usd=7 },
            new() { Day=20261216, Provider=CostProvider.Antigravity, Model="c", Usd=4 }] }, date);
        Check(ledgers.Claude.TodayCost==11 && ledgers.Claude.TodayCalls==3 && ledgers.Codex.WeekCost==7 &&
            ledgers.Antigravity.WeekCost==4 && ledgers.Gemini.WeekCost==0, "source attribution");
        // With no Claude Code install, a cached Antigravity row must still populate Spend.
        var agSessions = new CostScanResult { HasAntigravitySource=true, Rows = [
            new() { Day=20261216, Provider=CostProvider.Antigravity, Model="claude-opus-5-5", Usd=12, Requests=2, Input=17, Output=3 },
            new() { Day=20261210, Provider=CostProvider.Antigravity, Model="claude-sonnet-5-5", Usd=3, Requests=1 },
            new() { Day=20261209, Provider=CostProvider.Antigravity, Model="claude-opus-5-5", Usd=6 },
            new() { Day=20261216, Provider=CostProvider.Antigravity, Model="gemini-4-neon", Usd=5 },
            new() { Day=20261216, Provider=CostProvider.Antigravity, Model="gpt-6.3-astra", Usd=1 }] };
        var spend = new UsageSnapshot();
        UsageService.AccumulateSessions(spend, agSessions, date);
        var claude = spend.Claude;
        Check(claude.Available && claude.IsEstimate && claude.TodayCost==12 &&
            claude.TodayCalls==2 && claude.TodayTokens==20, "Antigravity Claude without native CLI");
        Check(claude.WeekCost==15 && claude.PrevWeekCost==6 && claude.Last7.SequenceEqual([3d,0,0,0,0,0,12]) &&
            claude.Models["Opus 5.5"]==12 && claude.Models["Sonnet 5.5"]==3 &&
            claude.MonthModels["Opus 5.5"]==18, "Claude week, previous week, month and model detail");
        Check(spend.Antigravity.WeekCost==5 && spend.Antigravity.Models.Count==1 &&
            spend.Codex.WeekCost==1 && spend.Gemini.WeekCost==0 &&
            agSessions.Rows.All(r=>r.Provider==CostProvider.Antigravity), "Claude, GPT and Gemini split, raw source stays intact");
        Check(claude.Display(7).DayCosts.Values.Sum()+spend.Antigravity.Display(7).DayCosts.Values.Sum()+spend.Codex.Display(7).DayCosts.Values.Sum()==27*7,
            "monthly converted total counts each request once");
        agSessions.Rows.Add(new() { Day=20261216, Provider=CostProvider.Claude, Model="claude-opus-5-5", Usd=2, Requests=1 });
        var combined = new UsageSnapshot();
        UsageService.AccumulateSessions(combined, agSessions, date);
        Check(combined.Claude.TodayCalls==3 && combined.Claude.WeekCost==17 && combined.Claude.Models["Opus 5.5"]==14 &&
            combined.Antigravity.WeekCost==5, "combine local Claude and Antigravity once");
        var ledger = UsageService.ReadLocal(bucket => { bucket.Available=true; bucket.TodayCost=7; }, new(), new(), date);
        var saved = UsageService.ReadLocal(_=>throw new IOException(),new(),ledger,date.AddHours(1));
        Check(saved.Stale && saved.TodayCost==7 && !ledger.Stale && saved.ReadAt==date,"locked ledger retains timestamp");
        var midnight = UsageService.ReadLocal(_=>throw new IOException(),new(),saved,date.AddDays(1));
        Check(midnight.Stale && !midnight.Available && midnight.TodayCost==0, "don't reuse yesterday");
        var longLine = new string('x',65535)+"试验";
        var complete = longLine+"\n明细\n";
        var bytes = Encoding.UTF8.GetBytes(complete+"partial");
        var lines = new List<string>();
        var offset = UsageService.ReadCompleteLines(new MemoryStream(bytes),bytes.Length, lines.Add);
        Check(offset==Encoding.UTF8.GetByteCount(complete) && lines.SequenceEqual([longLine,"明细"]),"UTF-8 at chunk boundary");
        var more = Encoding.UTF8.GetBytes(complete+"partial-row\n");
        using var continuation = new MemoryStream(more) { Position=offset };
        var consumed = UsageService.ReadCompleteLines(continuation,more.Length-offset,lines.Add);
        Check(consumed+offset==more.Length && lines.Count==3 && lines[2]=="partial-row","resume without double count");
        var account = new UsageBucket();
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes("""{"accounting":{"books":{}},"todayUsage":12,"events":[{"ts":1234,"day":"2026-12-16","cost":4,"model":"a"},{"ts":1234,"day":"2026-12-16","cost":4,"model":"a"},{"ts":5678,"day":"2026-12-16","cost":1,"model":"b"}]}""")))
            UsageService.ParseDsh(stream, account,date);
        Check(account.WeekCost==5 && account.TodayCost==5 && account.TodayCalls==2 && account.AccountDebits![date]==12, "account debit separate from unique events");
        var debits=account.AccountLedger(date);
        Check(debits.TodayCost==12 && debits.WeekCost==12 && debits.Models.Count==0,"account total excludes events");
        Check(!new UsageBucket{TodayCost=123,Available=true}.AccountLedger(date).Available,"no local substitution");
        debits.DayCosts[date.AddDays(-2)]=8;
        debits.DayCosts[date.AddDays(-3)]=50;
        Check(debits.CalendarWeek(date)==20 && debits.CalendarWeek(date.AddDays(4))==20 &&
            debits.CalendarWeek(date.AddDays(5))==0,"Monday through Sunday");
        var byDay = new Dictionary<string,UsageService.DayAgg>();
        var bill = """{"ts":"2026-12-16T00:00:00+08:00","model":"test","attempt":{"id":"a","responseId":"z","charges":[{"amount":3,"quote":{"currency":"CNY"}},{"amount":0.1,"quote":{"currency":"USD"}}]}}""";
        UsageService.AccumulateCooLine(bill,byDay);
        UsageService.AccumulateCooLine(bill,byDay);
        UsageService.AccumulateCooLine("""{"ts":"2026-12-16T00:10:00+08:00","model":"test","attempt":{"charges":[{"amount":null,"quote":{"currency":"CNY"}}]}}""",byDay);
        Check(UsageService.Overlap(byDay,byDay) && !UsageService.Overlap(byDay,new()),"copied ledger rejected");
        var tmpDir=Directory.CreateTempSubdirectory("ReveriePets").FullName;
        var firstPet=Path.Combine(tmpDir,"whale.jsonl");
        var secondPet=Path.Combine(tmpDir,"usage.jsonl");
        var petCache=Path.Combine(tmpDir,"cache.json");
        try
        {
            var row=bill.Replace("2026-12-16",DateTime.Today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)).Replace("T00:00:00+08:00","T12:00:00");
            File.WriteAllText(firstPet,row+"\n");
            File.WriteAllText(secondPet,row+"\n");
            var service=new UsageService(firstPet,petCache);
            UsageSnapshot ReadPair(string? path)
            {
                var snapshot=new UsageSnapshot{At=DateTime.Now};
                service.ReadPets(snapshot,new(),path);
                return snapshot;
            }
            var one=ReadPair(null);
            Check(!one.DragonLinked && one.Coo.Display(7).TodayCost==3.7m,"one local ledger");
            var duplicate=ReadPair(secondPet);
            Check(duplicate.OverlappingLedgers && !duplicate.Dragon.Available && duplicate.Coo.TodayCost==3,"copied file excluded");
            ReadPair(null);
            File.WriteAllText(secondPet,row.Replace("\"z\"","\"other\"")+"\n");
            var pair=ReadPair(secondPet);
            Check(pair.DragonLinked && pair.Dragon.Available && pair.Coo.Display(7).TodayCost==7.4m &&
                pair.Whale!.TodayCost==3 && pair.Dragon.TodayCost==3,"two ledgers, CNY and USD once");
            File.AppendAllText(secondPet,row.Replace("\"z\"","\"third\"")+"\n");
            Check(ReadPair(secondPet).Coo.Display(7).TodayCost==11.1m && ReadPair(secondPet).Coo.TodayCost==9m,"incremental refresh");
            File.Delete(secondPet);
            Check(ReadPair(secondPet).Coo.TodayCost==3m && ReadPair(null).Coo.TodayCost==3m,"disconnected pet");
            var cross=new UsageBucket { AccountDebits=new() { [new(2026,12,31)]=11, [new(2027,1,1)]=3, [new(2027,1,2)]=8 } };
            var jan=new DateTime(2027,1,1);
            Check(cross.AccountLedger(jan).CalendarWeek(jan)==14 && cross.AccountLedger(jan).TodayCost==3,"week spanning year, future excluded");
        }
        finally
        {
            foreach(var path in new[]{firstPet,secondPet,petCache}) File.Delete(path);
            Directory.Delete(tmpDir);
        }
        // The two records are just after midnight in UTC+8. On a UTC runner
        // they belong to the previous day, exactly as they would for a user.
        var instant = new DateTimeOffset(2026,12,16,0,0,0,TimeSpan.FromHours(8));
        var localDay = TimeZoneInfo.ConvertTime(instant,TimeZoneInfo.Local)
            .ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        Check(byDay.Count==1 && byDay.ContainsKey(localDay),"ledger uses the local date of the event");
        var agg = byDay[localDay];
        var sameMoment = new Dictionary<string,UsageService.DayAgg>();
        UsageService.AccumulateCooLine(bill.Replace("2026-12-16T00:00:00+08:00","2026-12-15T16:00:00Z"),sameMoment);
        Check(sameMoment.Count==1 && sameMoment.ContainsKey(localDay),"equivalent UTC and offset timestamps share a day");
        Check(agg.Cny==3 && agg.GeminiUsd==0.1m && agg.Unpriced==1, "currency and retry accounting");
        var coo = new UsageBucket { TodayCost=agg.Cny, OtherUsd=new() { Currency="USD",TodayCost=agg.GeminiUsd } };
        Check(SpendSummary.Sum([account,coo],b=>b.TodayCost)==new SpendSummary(8,0.1m), "secondary USD included once");
        var eventData=J.Root("""{"rate_limits":{"limit_id":"codex","primary":{"window_minutes":300,"used_percent":12,"resets_at":1797414844},"secondary":{"window_minutes":10080,"used_percent":60,"resets_at":1797954940}}}""")!.Value;
        var seenAt=DateTimeOffset.FromUnixTimeSeconds(1797414844).LocalDateTime.AddHours(-2);
        var reading=CodexReading.FromEvent(eventData,seenAt)!;
        Check(reading.Active(seenAt).Count==2 && reading.Active(seenAt).First().UsedPercent==12,"local Codex quota");
        Check(reading.Active(seenAt.AddHours(3)).Single().WindowMinutes==10080 && reading.Active(seenAt.AddDays(2)).Count==0,"skip expired quotas");
        CostScanner.CheckSpendCopies(folder);
        var tokenDay = new DateTime(2026, 12, 2);
        var tokenScan = new CostScanResult { Rows = [
            new() { Provider=CostProvider.Antigravity, Model="claude-opus-5-5", Day=20261202, Input=125, CacheRead=70, CacheWrite=3, Output=2, Usd=999 },
            new() { Provider=CostProvider.Codex, Model="gpt-6.3-astra", Day=20261130, Input=400, Output=50, Usd=1 },
            new() { Provider=CostProvider.Codex, Model="gpt-6.3-astra", Day=20261125, Input=100, Usd=1 },
            new() { Provider=CostProvider.Codex, Model="gpt-6.3-astra", Day=20261203, Input=555, Usd=1 },
            new() { Provider=CostProvider.Antigravity, Model="gemini-4-neon", Day=20261201, Output=1, Usd=9 }
        ]};
        tokenScan.UnpricedTokens.Add(new() { Provider=CostProvider.Codex, Model="gpt-unknown", Day=20261202, Input=20 });
        var tokensOnly = new UsageSnapshot();
        UsageService.AccumulateSessions(tokensOnly,tokenScan,tokenDay);
        var local = new[] {tokensOnly.ClaudeTokens,tokensOnly.GptTokens,tokensOnly.GeminiTokens};
        Check(SpendSummary.Sum(local,b=>b.WeekCost).TokenCount==671 && SpendSummary.Sum(local,b=>b.TodayCost).TokenCount==220,
            "local counters include cache, output and unpriced models exactly once");
        Check(Pricing.DisplayName("codex-auto-review") == (AppSettings.Language=="en" ? "Auto review" : "自动审核"),
            "local automatic review has a readable label without a platform prefix");
        Check(local[0].Models["Opus 5.5"]==200 && local[1].MonthModels.Values.Sum()==20 && local[1].PrevWeekCost==100 &&
            local[1].Last7.Sum()==470 && local[2].DayCosts.Values.Sum()==1,"per-family, month, daily and previous-week tokens");
        Check(local.All(b=>b.Display(7)==b && !b.IsEstimate) && tokensOnly.Codex.WeekCost==1 &&
            MacUI.CompactTokens(2475114045)=="2.48B" && MacUI.CompactTokens(700)=="700","no exchange or prices applied to tokens");
        var fixture = Path.Combine(folder,"synthetic-"+Guid.NewGuid().ToString("N")+".jsonl");
        try
        {
            var cache = new CostCache();
            bool unknown=false;
            const string counter = """{"timestamp":"2026-12-16T10:00:00+08:00","type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{"total_tokens":120},"last_token_usage":{"input_tokens":100,"cached_input_tokens":70,"output_tokens":20,"reasoning_output_tokens":10}}}}""";
            File.WriteAllText(fixture,"""{"type":"turn_context","payload":{"model":"gpt-6.3-astra"}}"""+"\n"+counter+"\n");
            void Scan() => CostScanner.ScanJsonl(new FileInfo(fixture),CostProvider.Codex,folder,cache,ref unknown);
            Scan();
            File.AppendAllText(fixture, counter+"\n"+counter.Replace("120","240"));
            Scan();
            var state=cache.Files.Values.Single();
            Check(state.RepeatedUsage==1 && state.Rows.Single().Tokens==120,"skip repeated totals across refresh and incomplete last line");
            File.AppendAllText(fixture,"\n");
            Scan(); Scan();
            var row=state.Rows.Single();
            Check(row.Tokens==240 && row.Input==60 && row.CacheRead==140 && row.Output==40 && row.Requests==2 && !unknown, "Codex cached input and reasoning counted once");
            Check(Math.Abs(row.Usd-0.002136)<1e-10,"local tariffs applied once");
        }
        finally { File.Delete(fixture); }
        var encrypted = AppSettings.ProtectCredentials(new(){["test"]=new(){ ApiKey="dummy-credential" }});
        Check(!Encoding.UTF8.GetString(encrypted).Contains("dummy-credential") && AppSettings.DecodeCredentials(encrypted)["test"].ApiKey=="dummy-credential","per-user credential protection");
        Check(AppSettings.DecodeCredentials(Encoding.UTF8.GetBytes("""{"test":{"apiKey":"legacy"}}"""))["test"].ApiKey=="legacy","legacy read");
        var defaults = _boardSettings;
        _boardSettings = new BoardSettings();
        foreach(var profile in Enum.GetValues<BoardProfile>())
        {
            var old = WindowsPages.Legacy(BoardLayout.Official(BoardPreset.auto,profile),profile);
            _boardSettings.Save(old,profile);
            Check(_boardSettings.EditLayout(profile).Pages.Count==5, "stock migration");
            old.Pages[1].Widgets[0].Config.ShowWeekday = !old.Pages[1].Widgets[0].Config.ShowWeekday;
            old.Pages[1].TrackMode = BoardTrackMode.grid;
            _boardSettings.Save(old,profile);
            Check(_boardSettings.EditLayout(profile).Pages.Count==5, "custom retained");
        }
        AppSettings.YuanPerDollar=0;
        var s = new UsageSnapshot { At = DateTime.Now };
        void Fill(UsageBucket b, int k, decimal balance)
        {
            b.Available = b.HasBalance = true; b.Balance = balance;
            for (int i=0; i<7; i++)
            {
                var value = k * (i+1) / 4m;
                b.Last7[i] = (double)value;
                b.DayCosts[DateTime.Today.AddDays(i-6)] = value;
                b.WeekCost += value;
                if (i==6) b.TodayCost = value;
            }
            b.Models["deepseek-flash"] = b.WeekCost * 0.6m;
            b.Models["deepseek-v4-pro"] = b.WeekCost * 0.4m;
            b.MonthModels = new(b.Models);
            b.PrevWeekCost = b.WeekCost * 0.8m;
        }
        Fill(s.Dsh, 12, 36); Fill(s.Coo, 4, 28);
        s.Coo.Model="deepseek-v4-flash";
        s.Gemini.Available = true; s.Gemini.WeekCost = 999;
        _lastUsage = s;
        _theme = "pink";
        ApplyTheme();
        var items = (Dictionary<string,List<QuotaItem>>)typeof(QuotaStore).GetField("_items",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(_quotaStore)!;
        void Seed(string key, int week, int hours)
        {
            items[key] = [
                QuotaItem.PercentItem(key+".weekly", key, "每周", week, 10080, DateTime.Now.AddDays(5)),
                QuotaItem.PercentItem(key+".fiveHour", key, "5 小时", hours, 300, DateTime.Now.AddHours(3))
            ];
        }
        var priorBadge = AppSettings.CodexPlanLabel;
        var localAt = DateTime.Now.AddMinutes(-2);
        s.CodexQuota = new CodexReading(localAt, null, new QuotaWindow(42,localAt.AddDays(1)));
        AppSettings.CodexPlanLabel="Pro";
        ApplyUsage(s);
        UsageGroup GptGroup() => _allGroups.Single(g=>g.Key=="codex");
        Check(GptGroup().PlanBadge=="Pro" && GptGroup().QuotaHint?.Contains(localAt.ToString("HH:mm"))==true &&
            GptGroup().Cards.Single().Used==42, "local quota must update readings without replacing the plan");
        Check(WidgetBadge(new WidgetConfig { ShowPlanBadge=true },GptGroup())=="Pro" &&
            WidgetBadge(new WidgetConfig { ShowPlanBadge=false },GptGroup())==null,"snapshot respects widget badge choice");
        AppSettings.CodexPlanLabel="-";
        ApplyUsage(s);
        Check(GptGroup().PlanBadge==null && GptGroup().QuotaHint!=null, "hidden plan stays hidden when using local data");
        AppSettings.CodexPlanLabel=priorBadge;
        s.CodexQuota=null;
        Seed("codex",31,22);
        ApplyUsage(s);
        Check(GptGroup().QuotaHint==null, "snapshot hint clears after refresh");
        Check(SpendBuckets()[2]==s.Codex && BdWeekChange() == 0.25, "Codex selection excludes hidden provider");
        Check(BoardPageCount() == 5, "five pages");
        SwitchPage(2);
        Check(_original && _usageGroups.Select(g=>g.Key).SequenceEqual(["claude","codex","antigravity"]), "original order");
        Check(_usageGroups.Select(g=>g.Title).SequenceEqual(["Claude","GPT","Gemini"]), "quota model families, including missing data");
        Check(_usageGroups[2].Cards.Single().Kind == QuotaValueKind.Missing, "no Coopanion substitution");
        GotoRole(BoardPageRole.cost,2);
        Check(TodaySpend().TokenCount==0 && TodaySpend().Symbol=="" && BdTodayOrNull() is null,
            "empty local usage stays unit-safe, never presented as a zero payment");
        Check(SpendSummary.Sum([s.Claude,s.Codex,s.Antigravity],b => b.TodayCost).Currency=="USD",
            "native USD ledgers stay USD at zero");
        Check(SpendProviders().Select(p=>p.Name).SequenceEqual(["Claude","GPT","Gemini"]) &&
            s.Dsh.Label=="DeepSeek", "Spend uses the same family names as quota and local ledger");
        Check(QuotaProviders.Cli.Select(QuotaProviders.CliExe).SequenceEqual(["claude","codex","agy"]),
            "display names do not change account commands");
        Check(_page == 4 && SpendBuckets().SequenceEqual([s.ClaudeTokens,s.GptTokens,s.GeminiTokens]), "original usage to original token series");
        _spendMonth = true;
        ClickTab(3);
        Check(_page == 3 && !_spendMonth && !_original, "separate period");
        SwitchPage(-1);
        Check(_page == 4 && _spendMonth, "wrap backwards");
        _spendMonth = false;
        SwitchPage(5);
        Check(_page == 0, "wrap forwards");
        foreach (var mode in new[]{"original","dsh"})
        {
            AppSettings.PageMode = mode;
            SwitchPage(1);
            Check(BoardPageCount()==3 && _original==(mode=="original") && HoverTabs.Children.Count==3, mode+" only");
        }
        AppSettings.PageMode = "both";
        Seed("claude", 62, 18);
        Seed("antigravity", 46, 9);
        ApplyUsage(s);
        void Render(int width, int height, int page, string name)
        {
            Width=width; Height=height;
            UpdateCanvasForWindow();
            SwitchPage(page);
            ApplySpend();
            UpdateClock();
            var size = new Size(width, height);
            StageView.Measure(size);
            StageView.Arrange(new Rect(size));
            StageView.UpdateLayout();
            var image = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            image.Render(StageView);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(folder,name+".png"));
            enc.Save(file);
            Check(file.Length > 8000, name);
            Check(_boardVisible == (width != 2304 || _boardPage!.TrackMode==BoardTrackMode.grid), "grid or classic " + name);
        }
        AppSettings.DshThird = "claude";
        ApplyUsageLive();
        Render(1920,462,1,"third-claude");
        Check(_usageGroups[2].Key=="claude" && SpendBuckets()[2]==s.Claude &&
            Descendants(_boardLayer!).OfType<TextBlock>().Any(t=>t.Text=="Claude"), "manual provider in both pages");
        AppSettings.DshThird = "codex";
        s.Dsh.AccountDebits=new(s.Dsh.DayCosts);
        AppSettings.DshDailyBudget = 20;
        AppSettings.DshMonthlyBudget = 120;
        ApplyUsage(s);
        Render(1920,462,1,"budget");
        var preview = new SettingsWindow(this).BudgetPreview();
        var theme = SettingsTheme.For("night");
        var panel = new Border { Width=850, Height=494, Padding = new Thickness(24), Background = Sk.Brush(theme.Bg), Child = preview };
        panel.Measure(new Size(850,494));
        panel.Arrange(new Rect(0,0,850,494));
        panel.UpdateLayout();
        var bmp = new RenderTargetBitmap(850,494,96,96,PixelFormats.Pbgra32);
        bmp.Render(panel);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using (var file = File.Create(Path.Combine(folder,"settings.png"))) png.Save(file);
        Check(Descendants(panel).OfType<TextBlock>().Any(t=>t.Text=="分页预设"), "settings page built");
        Check(Descendants(panel).OfType<Border>().Count(tile => tile.Child is TextBlock { Text: "C" } &&
            tile.Background is LinearGradientBrush icon && icon.GradientStops.Select(stop => stop.Color).SequenceEqual(
                new[] { Sk.Hex("087E82"), Sk.Hex("3563CD"), Sk.Hex("814AC6"), Sk.Hex("C23C70") })) == 1,
            "only the Coopanion settings icon has the original four-color gradient");
        Check(Descendants(panel).OfType<PasswordBox>().Count()==1,"masked API entry");
        var toggleLedgers=Descendants(panel).OfType<Button>().Single(button=>
            System.Windows.Automation.AutomationProperties.GetName(button)=="管理账本");
        foreach(var label in new[]{"收起账本","管理账本"})
        {
            toggleLedgers.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.UpdateLayout();
            Check(System.Windows.Automation.AutomationProperties.GetName(toggleLedgers)==label &&
                Descendants(toggleLedgers).OfType<TextBlock>().Any(tb=>tb.Text==label),"ledger disclosure "+label);
        }
        Check(Descendants(panel).OfType<Button>().Any(b=>b.IsEnabled && Descendants(b).OfType<TextBlock>().Any(t=>t.Text=="保存并刷新")),"save button available on first entry");
        var other = _boardLayout!.Pages[2];
        int callbacks = _boardTickers.Count;
        var engine = new MagneticGridEngine(_boardLayout.Grid,_boardCanvas.Width,_boardCanvas.Height);
        foreach (var w in other.Widgets) RenderStudioWidget(w,engine.Frame(w.Slot),other,engine,_boardCanvas);
        Check(callbacks == _boardTickers.Count && !_original && _usageGroups[0].Key=="dsh" && _page==1,"studio isolated");
        Check(Descendants(_boardLayer!).OfType<TextBlock>().Any(t=>t.Text.Contains("超额")), "overspend label");
        Render(2304,528,1,"classic-budget");
        Check(Descendants(UsageTiles).OfType<TextBlock>().Any(t=>t.Text.Contains("超额")), "classic budget");
        s.Dsh.AccountDebits=null;
        AppSettings.DshDailyBudget = AppSettings.DshMonthlyBudget = 0;
        ApplyUsage(s);
        Render(1920,462,1,"usage");
        Render(1920,462,3,"spend");
        Check(Descendants(_boardLayer!).OfType<TextBlock>().Any(t=>t.Text=="暂无账本数据"),"missing ledger distinct from zero");
        var delta = Descendants(_boardLayer!).OfType<TextBlock>().Single(t => t.Text == "+25%");
        var bounds = delta.TransformToAncestor(_boardLayer!).TransformBounds(new Rect(delta.RenderSize));
        Check(bounds.Top > 230 && bounds.Bottom < 394 && bounds.Height > 24, "delta fits above clock");
        var name = Descendants(_boardLayer!).OfType<TextBlock>().Single(t => t.Text == "DeepSeek");
        var typeface = new Typeface(name.FontFamily,name.FontStyle,name.FontWeight,name.FontStretch);
        double nameWidth = new FormattedText(name.Text, System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, typeface,name.FontSize,Brushes.Black,1).Width;
        Check(nameWidth <= name.ActualWidth + 1, "full DSH heading");
        Render(2304,528,3,"classic");
        Check(SpendRingHero.TranslatePoint(new Point(), Root) == new Point(272,24) && SpendRingHero.ActualWidth == 464, "classic left panel");
        Check(SpendRingCards.TranslatePoint(new Point(), Root) == new Point(752,24) && SpendRingCards.ActualWidth == 1528, "classic right panel");
        AppSettings.CostStyle = "rank";
        Render(1920,462,3,"rank");
        AppSettings.CostStyle = "trend";
        Render(1920,462,3,"trend");
        AppSettings.CostStyle = "ring";
        s.Codex.Available = true;
        s.Codex.WeekCost=12; s.Codex.TodayCost=2; s.Codex.Last7[5]=10; s.Codex.Last7[6]=2;
        s.Codex.Models["Example"] = 12;
        var data = BdCostDataFor(new());
        Check(data.Total == 112 && data.Summary.Dollars == 12 && data.DayTotals.Sum() == 112, "separate currency ring and daily series");
        Check(TodaySpend() == new SpendSummary(28,2), "separate today's costs");
        Render(1920,462,3,"mixed");
        var monthButton=Descendants(_boardLayer!).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="BoardMonth");
        monthButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(_spendMonth && !_originalMonth,"month button on the live board");
        var weekButton=Descendants(_boardLayer!).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="BoardWeek");
        weekButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!_spendMonth,"restore week button");
        Render(2304,528,3,"classic-mixed");
        Check(SpendTotal.Text == "¥112.00" && SpendTotalLabel.Text.Contains("$12.00"), "classic split");
        s.Coo.OtherUsd = new UsageBucket { Currency = "USD", WeekCost=0.68m, Available=true };
        s.Coo.UnpricedWeek = 12;
        var dual = BdCostDataFor(new());
        Check(dual.Summary.Dollars==12.68m && dual.Total==112 && dual.DayTotals.Sum()==112,"secondary currency not counted in yuan series");
        Check(dual.Providers[1].Note.Contains("0.68") && dual.Providers[1].Note.Contains("12"),"separate USD and missing charges annotation");
        s.Coo.OtherUsd=null;
        s.Coo.UnpricedWeek=0;
        Render(1280,720,3,"landscape");
        Render(1024,768,3,"square");
        Render(720,1280,3,"portrait");
        _spendMonth = true;
        s.Codex.GeminiDayCosts[DateTime.Today] = 2;
        s.Codex.MonthModels["Example"] = 2;
        Render(1920,462,3,"month");
        _spendMonth = false;

        // Original Swift Fixtures.swift, cost example. The local clock, weekday labels
        // and Windows palette are deliberately left as rendered by the Windows code.
        _theme = "light";
        _lastUsage = new UsageSnapshot();
        AppSettings.Names = new();
        void Example(UsageBucket b, double[] daily, Dictionary<string,decimal> models)
        {
            b.Available = true;
            b.Currency = "USD"; b.Last7 = daily; b.Models = models;
            b.WeekCost = models.Values.Sum(); b.PrevWeekCost = b.WeekCost / 1.12m;
            b.TodayCost = (decimal)daily[6];
        }
        Example(_lastUsage.Claude,[48,61,52,70,66,74,41.3],new(){["Opus 5.5"]=186.4m,["Sonnet 5"]=92.7m,["Opus 5"]=78.3m,["Fable 5.1"]=54.9m});
        Example(_lastUsage.Codex,[9,16,12,18,14,17,10.3],new(){["GPT-6 Astra"]=61.2m,["GPT-5.6 Luna"]=17.8m,["GPT-6 Luna"]=10.4m,["其他"]=6.9m});
        Example(_lastUsage.Antigravity,[0.4,0.8,0.6,1,4.2,3.4,2.6],new(){["Gemini 4 Neon"]=12.6m,["Gemini 3.5 Flash Lite"]=0.4m});
        var (tokenSample,_) = StudioNumbers();
        foreach (var (target,source) in new[] {(_lastUsage.ClaudeTokens,tokenSample.ClaudeTokens),
            (_lastUsage.GptTokens,tokenSample.GptTokens),(_lastUsage.GeminiTokens,tokenSample.GeminiTokens)})
        {
            Example(target,source.Last7,source.Models);
            target.Currency = UsageBucket.TokenUnit;
            target.MonthModels = source.MonthModels;
            target.DayCosts = source.DayCosts;
        }
        _lastUsage.At = DateTime.Now;
        ApplyTheme();
        Render(2304,528,4,"swift-data");
        Render(1920,462,4,"original-spend");
        Render(1920,462,2,"original-usage");
        _lastUsage.Dsh = s.Dsh;
        _lastUsage.Coo = s.Coo;
        ApplyUsage(_lastUsage);
        void ClickTab(int index) => ((Button)HoverTabs.Children[index]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ClickTab(1);
        Check(_page==1 && !_original && _usageGroups[2].Key=="codex", "toggle to DSH usage");
        Render(1920,462,1,"dsh-usage");
        Check(Descendants(_boardLayer!).OfType<TextBlock>().Count(t=>t.Text=="按量")==2,"both metered badges");
        var previousLanguage=Sk.LanguageOverride;
        Sk.LanguageOverride="en";
        Check(AppSettings.BillingLabel("dsh")=="Metered" && AppSettings.BillingLabel("coo")=="Metered","English metered badges");
        Sk.LanguageOverride=previousLanguage;
        UsageToday_Click(this,new RoutedEventArgs());
        Check(_page==3 && TodaySpend().Yuan==28 && TodaySpend().Dollars==10.3m,"today keeps DSH provider");
        Render(1920,462,3,"dsh-spend");
        ClickTab(4);
        Check(_page==4 && _original && TodaySpend().Yuan==0, "toggle to original spend");
        Check(SpendTotal.Text == "52.2M" && SpendCompare.Text == "+12%" && TodaySpend().TokenCount == 5420000, "Swift layout in tokens");
        Check(SpendCompareBlock.Visibility == Visibility.Visible && SpendCompare.ActualHeight > 30, "classic comparison visible");
        _boardSettings = defaults;
        AppSettings.YuanPerDollar=7.1m;
        AppSettings.DshDailyBudget=20;
        AppSettings.DshMonthlyBudget=120;
        s.Dsh.AccountDebits=new(s.Dsh.DayCosts);
        s.Dsh.TodayCalls=318; s.Dsh.TodayTokens=1250138;
        ApplyUsageLive();
        Render(1920,462,4,"plans-yuan");
        Check(TodaySpend().TokenCount==5420000 && _lastUsage.Codex.TodayCost==10.3m,"tokens never change with FX or mutate USD");
        Check(SpendBuckets()[1].Models["GPT-6 Astra"]==6120000 && SpendBuckets()[1].Last7[6]==1030000,"series and models in tokens");
        Check(coo.Display(7).TodayCost==3.7m && coo.Display(7).OtherUsd==null, "merge USD once");
        Render(2304,528,4,"plans-classic");
        Check(SpendTotal.Text==MacUI.CompactTokens(SpendBuckets().Sum(x=>x.WeekCost)),"hero shows local tokens");
        Render(1920,462,3,"plans-quota");
        SwitchPage(4);
        ClickTab(1);
        Check(_page==1 && _boardPage?.Id==WindowsPages.MeterId, "subscription cost to DSH");
        Render(1920,462,1,"meter");
        Check(TodaySpend().Yuan==21m && BdCostDataFor(new()).Providers.Single().Key=="dsh","meter scope on generic widgets");
        var words = Descendants(_boardLayer!).OfType<TextBlock>().Select(t=>t.Text).ToList();
        Check(words.Contains("按量") && !words.Contains("Subscription"),"DSH page uses billing badge");
        Check(words.Contains("¥21.00") && words.Any(x=>x.Contains("超额")) && !words.Any(x=>x.Contains("GPT") || x.Contains("Coopanion")),"DSH only");
        Check(DeepSeekFunds(s.Dsh).Value=="¥36.00","snapshot fallback");
        AppSettings.EnabledExtraProviders.Add("deepseek");
        using var balances = System.Text.Json.JsonDocument.Parse("""{"balance_infos":[{"currency":"CNY","total_balance":"0.00"},{"currency":"USD","total_balance":"10.00"}]}""");
        items["deepseek"]=ExtraParse.Deepseek(balances.RootElement);
        Check(DeepSeekFunds(s.Dsh).Value=="¥0.00  /  ≈¥71.00","official balances, no addition");
        _quotaStore.Invalidate("deepseek");
        Check(DeepSeekFunds(s.Dsh).Value=="¥36.00","no cached prior account");
        AppSettings.EnabledExtraProviders.Clear();
        _theme="night"; ApplyTheme();
        Render(1920,462,1,"meter-dark");
        var studio = new Border { Width=900, Height=695, Padding = new Thickness(12), Background=Sk.Brush(theme.Bg), Child = new SettingsWindow(this).MeterStudioPreview() };
        studio.Measure(new Size(900,695));
        studio.Arrange(new Rect(0,0,900,695));
        studio.UpdateLayout();
        var previewImage = new RenderTargetBitmap(900,695,96,96,PixelFormats.Pbgra32);
        previewImage.Render(studio);
        var previewEncoder = new PngBitmapEncoder();
        previewEncoder.Frames.Add(BitmapFrame.Create(previewImage));
        using(var file = File.Create(Path.Combine(folder,"meter-studio.png"))) previewEncoder.Save(file);
        Check(Descendants(studio).OfType<TextBlock>().Any(t=>t.Text=="DeepSeek 趋势"), "DSH widgets available in studio");
        Render(2304,528,1,"meter-classic");
        Render(1280,720,1,"meter-landscape");
        Render(1024,768,1,"meter-square");
        Render(720,1280,1,"meter-portrait");
        var meter=WindowsPages.Meter(BoardProfile.ultrawide);
        var previous=WindowsPages.PreviousMeter(BoardProfile.ultrawide);
        var oldLayout=WindowsPages.DefaultLayout(BoardPreset.auto,BoardProfile.ultrawide);
        oldLayout.Pages[1]=previous;
        var migration=new BoardSettings();
        migration.Save(oldLayout,BoardProfile.ultrawide);
        Check(migration.EditLayout(BoardProfile.ultrawide).Pages[1].Same(meter),"stock DSH migration");
        previous.Widgets[0].Config.CustomTitle="custom";
        Check(migration.EditLayout(BoardProfile.ultrawide).Pages[1].Same(previous),"older edited DSH retained");
        var kindsSeen=new HashSet<string>();
        foreach(var group in new[]{"通用","日常","Coo","DeepSeek"})
        {
            var tab=Descendants(studio).OfType<Button>().Single(x=>System.Windows.Automation.AutomationProperties.GetName(x)=="积木分类 "+group);
            tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            studio.UpdateLayout();
            var tiles=Descendants(studio).OfType<Button>().Where(btn=>
                System.Windows.Automation.AutomationProperties.GetName(btn).StartsWith("添加") &&
                Descendants(btn).OfType<Image>().Any(im=>im.Source!=null)).ToList();
            int count=group=="通用"?10:group=="Coo"?5:group=="日常"?10:6;
            Check(tiles.Count==count,"real thumbnails "+group);
            Check(tiles.All(btn=>btn.TranslatePoint(new Point(0,btn.ActualHeight),studio).Y<=studio.ActualHeight
                && btn.ActualHeight>=75),"whole gallery cards "+group);
            foreach(var tile in tiles) kindsSeen.Add(System.Windows.Automation.AutomationProperties.GetName(tile));
        }
        Check(kindsSeen.Count==WidgetKinds.All.Length,"all original and custom widgets available without duplicates");
        Check(!_remoteSettings.IsValueCreated && RemoteBridge is null,"offline calibration leaves pairing store unopened");
        var compact=new SettingsWindow(this).FullStudio(WindowsPages.MeterId);
        compact.Measure(new Size(980,640));
        compact.Arrange(new Rect(0,0,980,640));compact.UpdateLayout();
        var compactTiles=Descendants(compact).OfType<Button>().Where(btn=>
            System.Windows.Automation.AutomationProperties.GetName(btn).StartsWith("添加") &&
            Descendants(btn).OfType<Image>().Any(im=>im.Source!=null)).ToList();
        Check(compactTiles.Count==6 && compactTiles.All(btn=>btn.ActualHeight>=50 &&
            btn.TranslatePoint(new Point(btn.ActualWidth,btn.ActualHeight),compact) is {X:<=980,Y:<=640}),"compact DSH gallery fully visible");
        Check(_boardTickers.Count < 20 && _lastUsage.Dsh.TodayCost==21 && _lastUsage.Codex.TodayCost==10.3m,"no fixture state leaked");
        void StudioShot(string id,string name,bool inspect=false)
        {
            var panel=new SettingsWindow(this).FullStudio(id,inspect);
            if(name.StartsWith("studio-daily-",StringComparison.Ordinal))
            {
                panel.Measure(new Size(1160,760)); panel.Arrange(new Rect(0,0,1160,760)); panel.UpdateLayout();
                var daily=Descendants(panel).OfType<Button>().Single(btn=>
                    System.Windows.Automation.AutomationProperties.GetName(btn)=="积木分类 日常");
                daily.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            panel.Measure(new Size(1160,760));panel.Arrange(new Rect(0,0,1160,760));panel.UpdateLayout();
            var img=new RenderTargetBitmap(1600,1048,132.4,132.4,PixelFormats.Pbgra32);
            img.Render(panel);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
            using var file=File.Create(Path.Combine(folder,name+".png"));enc.Save(file);
            Check(file.Length>30000,"studio "+name);
            var actions=Descendants(panel).OfType<Button>().Select(System.Windows.Automation.AutomationProperties.GetName).ToList();
            if(name.StartsWith("studio-daily-",StringComparison.Ordinal))
                Check(actions.Contains("添加天气") && actions.Contains("添加专注计时") && actions.Contains("添加月历") && actions.Contains("添加电脑状态"),
                    "daily group selected");
            if(id=="appearance")
            {
                Check(Descendants(panel).OfType<SkSwatchPreview>().Count()==5,"five theme previews");
                Check(actions.Count(a=>a.StartsWith("质感 · ")) == 4,"four material options");
                Check(actions.Contains("纸白") && actions.Contains("夜读") && actions.Contains("淡粉"),"theme names");
                return;
            }
            Check(actions.Contains("版式工作台") && actions.Contains("DeepSeek") && actions.Contains("Usage"),"studio navigation "+name);
            if(!inspect)
            {
                Check(actions.Contains("积木分类 通用") && actions.Contains("积木分类 Coo") && actions.Contains("积木分类 DeepSeek"),"widget groups "+name);
                if(id==WindowsPages.MeterId) Check(actions.Contains("添加DeepSeek 模型"),"model thumbnail "+name);
                Check(Descendants(panel).OfType<TextBlock>().Any(t=>t.Text.Contains("缩略图为示例")),"sample label "+name);
            }
        }
        foreach(string tint in new[]{"light","butter","night","pink"})
        {
            AppSettings.Theme=_theme=tint;ApplyTheme();
            Check(StudioCover().IsFrozen && ReferenceEquals(StudioCover(),
                tint=="pink" ? StudioMoon.Value : StudioSun.Value), "theme specific album fixture "+tint);
            Render(1920,462,1,"dsh-"+tint);
            Check(HoverTabs.Children.OfType<Button>().Select(btn=>btn.Content.ToString()).SequenceEqual(["Music","DeepSeek","Coo","Usage","Spend"]),"live tabs "+tint);
            Check(Descendants(_boardLayer!).OfType<TextBlock>().Any(t=>t.Text=="30"),"monthly ring "+tint);
            Render(1920,462,2,"coo-"+tint);
            Check(TodaySpend().Yuan==7m && BdCostDataFor(new()).Providers.Single().Key=="coo","Coo only "+tint);
            var petText=Descendants(_boardLayer!).OfType<TextBlock>().Select(t=>t.Text).ToList();
            Check(petText.Contains("桌宠一") && !petText.Contains("桌宠二") && !petText.Contains("尚未接入"),"solo pet "+tint);
            Render(1920,462,3,"quota-"+tint);
            Render(1920,462,4,"cost-"+tint);
            Render(1920,462,0,"clock-"+tint);
            StudioShot(WindowsPages.MeterId,"studio-"+tint);
            if(tint is "night" or "light") StudioShot("original-quota","studio-daily-"+tint);
            StudioShot("appearance","appearance-"+tint);
            if(tint=="light")StudioShot("original-quota","studio-usage");
        }
        StudioShot(WindowsPages.CooId,"studio-coo");
        _lastUsage.Whale=s.Coo;
        _lastUsage.DragonLinked=true;
        WindowsPages.DetectedDragon=true;
        Fill(_lastUsage.Dragon,2,0);
        _lastUsage.Dragon.Model="gpt-5";
        _lastUsage.Coo=UsageService.CombinePets(s.Coo,_lastUsage.Dragon);
        ApplyUsageLive();
        Render(1920,462,2,"coo-pair");
        var bars=Descendants(_boardLayer!).OfType<Canvas>().Where(c=>c.Height==19 && c.ToolTip is string).ToList();
        Check(bars.Count==7 && bars[0].ToolTip!.ToString()!.Contains("¥10.50") &&
            bars.All(c => ((Canvas)c.Children[0]).Children.Count==2), "seven daily stacked pet bars");
        Check(TodaySpend().Yuan==10.5m && _lastUsage.Whale.TodayCost==7m,"two pets independent sum");
        AppSettings.GeminiLedger="sample";
        _lastUsage.GeminiPetLinked=true;
        Fill(_lastUsage.GeminiPet,1,0);
        _lastUsage.GeminiPet.Model="gemini-2.5-flash";
        _lastUsage.Coo=UsageService.CombinePets(_lastUsage.Coo,_lastUsage.GeminiPet);
        ApplyUsageLive();
        Render(1920,462,2,"coo-trio");
        var trioText=Descendants(_boardLayer!).OfType<TextBlock>().Select(t=>t.Text).ToList();
        Check(new[]{"deepseek-v4-flash","gpt-5","gemini-2.5-flash"}.All(trioText.Contains),"actual models visible per pet");
        Check(new[]{"桌宠一","桌宠二","桌宠三"}.All(name=>trioText.Count(x=>x==name)>=2) &&
            !trioText.Contains("Gemini") && WidgetKinds.Title(WidgetKind.cooGemini)=="桌宠三开销",
            "pet slots on cards, chart legend and widget box");
        var slotLanguage=Sk.LanguageOverride;
        try
        {
            Sk.LanguageOverride="en";
            Check(WidgetKind.cooGemini.PetName()=="Pet 3" && WidgetKinds.Title(WidgetKind.cooGemini)=="Pet 3 spend",
                "third pet slot in English");
        }
        finally { Sk.LanguageOverride=slotLanguage; }
        var stacks=Descendants(_boardLayer!).OfType<Canvas>().Where(c=>c.Height==19 && c.ToolTip is string).ToList();
        Check(stacks.Count==7 && stacks.All(c=>((Canvas)c.Children[0]).Children.Count==3) && TodaySpend().Yuan==12.25m,"three priced pets in daily chart");
        Check(stacks.All(c=>c.ToolTip is string hint && hint.Contains("桌宠三")), "third pet in daily tooltip");
        foreach(bool light in new[]{true,false})
        {
            var blue=ProviderArt.Pet(light,"deepseek-v4-flash");
            Check(blue.C1.B>blue.C1.R && blue!=ProviderArt.Dsh(light) && blue!=ProviderArt.Pet(light,"gpt-5") &&
                ProviderArt.Pet(light,"unknown")==ProviderArt.Coo(light),"model brand separation");
        }
        StudioShot(WindowsPages.CooId,"studio-trio");
        AppSettings.GeminiLedger=null;
        WindowsPages.DetectedDragon=false;
        Render(1920,462,1,"account-after-pair");
        Check(TodaySpend().Yuan==21m,"pet sum not added to account");
        StudioShot(WindowsPages.MeterId,"studio-selected",true);
        StudioShot("music","studio-music");
        foreach(var dpi in new[]{1.0,1.25,1.5,2.0})
        {
            var thumbnail=StudioThumbnail(WidgetKind.dshBudget,dpi);
            Check(Math.Abs(thumbnail.Height-68)<.5 && thumbnail.PixelHeight>=135*dpi,"scaled thumbnail "+dpi);
        }
        AppSettings.DshDailyBudget=AppSettings.DshMonthlyBudget=0;
        Render(1920,462,1,"no-budget");
        Check(Descendants(_boardLayer!).OfType<TextBlock>().Any(t=>t.Text=="未设置"),"no invented budget");
        var now=DateTime.Now;
        items["claude"]=[QuotaItem.PercentItem("claude.weekly","claude","每周",40,10080,now.AddMinutes(3060)),
            QuotaItem.PercentItem("claude.row.fable","claude","Fable 每周",78,10080,now.AddMinutes(3060))];
        items["codex"]=[QuotaItem.PercentItem("codex.weekly","codex","每周",31,10080,now.AddMinutes(5230)),
            QuotaItem.BalanceItem("codex.credits","codex","Credits",61386,"余额")];
        items["antigravity"]=[QuotaItem.PercentItem("antigravity.fiveHour","antigravity","5 小时",18,300,now.AddMinutes(130)),
            QuotaItem.PercentItem("antigravity.weekly","antigravity","每周",46,10080,now.AddMinutes(4020))];
        AppSettings.QuotaSelected=["claude.weekly","claude.row.fable","codex.weekly","codex.credits","antigravity.fiveHour","antigravity.weekly"];
        AppSettings.ClaudePlanLabel="Ultra";
        AppSettings.CodexPlanLabel="Pro";
        AppSettings.AntigravityPlanLabel="Ultra";
        AppSettings.YuanPerDollar=0;
        AppSettings.Theme=_theme="night"; ApplyTheme();ApplyUsage(_lastUsage);
        Render(2304,528,3,"reference-usage");
        AppSettings.Theme=_theme="light";ApplyTheme();ApplyUsage(_lastUsage);
        Render(2304,528,4,"reference-spend");
        StudioShot("original-quota","studio-usage");
        foreach(bool light in new[]{true,false})
        {
            var cooColors=ProviderColors("coo",light);
            Check(NumberBrush(cooColors.C1,cooColors.C2,light) is LinearGradientBrush brush && brush.GradientStops.Count==2,"Coo neutral");
            Check(new[]{"gpt-5","OpenAI/o3","codex-mini"}.All(id=>ProviderArt.Pet(light,id)==ProviderColors("codex",light)),"GPT silver violet");
            Check(ProviderArt.Pet(light,"gemini-2.5-flash")==ProviderColors("antigravity",light),"Gemini Antigravity violet");
            var dsh=ProviderColors("dsh",light);
            Check(dsh==ProviderArt.Dsh(light) && Math.Abs(dsh.C1.R-dsh.C1.B)<15,"DSH neutral palette");
            Check(ProviderColors("codex",light)==ProviderArt.Codex(light,"codex.weekly"),"Codex silver violet");
        }
        AppSettings.PageMode="dsh";
        SwitchPage(1);
        Check(BoardPageCount()==3 && !_original && HoverTabs.Children.Count==3,"DSH only mode");
        var wizard=new AmbientSetup(new PanelMonitor("sample","sample","Reverie",0,0,1920,462,96,96,false));
        string[] names={"display","content","rotation","trial"};
        for(int i=0;i<names.Length;i++)
        {
            var ui=wizard.Sample(i);
            var size=new Size(1056,790);
            ui.Measure(size);ui.Arrange(new Rect(size));ui.UpdateLayout();
            var pic=new RenderTargetBitmap(1056,790,96,96,PixelFormats.Pbgra32);
            pic.Render(ui);
            var welcomePng=new PngBitmapEncoder();
            welcomePng.Frames.Add(BitmapFrame.Create(pic));
            using var f=File.Create(Path.Combine(folder,"welcome-"+names[i]+".png"));
            welcomePng.Save(f);
            Check(f.Length>30000,"welcome "+names[i]);
        }
        foreach(var (choice,moon) in new[]{("淡粉",true),("奶黄",false),("纸白",false),("跟随系统",false),("夜读",false)})
        {
            var ui=wizard.Sample(0);
            var size=new Size(1056,790);
            ui.Measure(size);ui.Arrange(new Rect(size));ui.UpdateLayout();
            var button=Descendants(ui).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==choice);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var result=(FrameworkElement)wizard.Content;
            result.Measure(size);result.Arrange(new Rect(size));result.UpdateLayout();
            Check(Descendants(result).OfType<AmbientSurface>().Single().Moonlit==moon &&
                Descendants(result).OfType<TextBlock>().Any(t=>t.Text.Contains(moon?"湖上月色":"海上日落")),
                "first-run preview follows theme "+choice);
            if(moon)
            {
                var pic=new RenderTargetBitmap(1056,790,96,96,PixelFormats.Pbgra32);
                pic.Render(result);
                var pinkPreview=new PngBitmapEncoder();
                pinkPreview.Frames.Add(BitmapFrame.Create(pic));
                using var f=File.Create(Path.Combine(folder,"welcome-pink.png"));pinkPreview.Save(f);
            }
        }
        wizard.Close();
        var originalPlan=AppSettings.Ambient;
        try
        {
            AppSettings.Ambient=new AmbientPlan{Enabled=true};
            InitBoard();
            Render(1920,462,0,"ambient-sunset");
            Check(_ambientSurface is {Moonlit:false} && _boardPage?.Id==AmbientPlan.Wall,"ambient sunset page");
            // The player remains available for manual visits, even on an idle panel.
            int clockIndex=PanelLayout(_boardSettings!).Pages.FindIndex(p=>p.Id==AmbientPlan.Clock);
            Check(clockIndex==2 && BoardPageCount()==3, "idle schedule keeps the music page");
            Render(1920,462,clockIndex,"ambient-clock");
            Check(_ambientTime!=null && _boardPage?.Id==AmbientPlan.Clock,"ambient clock page");
            AppSettings.Theme=_theme="pink";ApplyTheme();
            Render(1920,462,0,"ambient-lake");
            Check(_ambientSurface is {Moonlit:true},"pink wallpaper switches to moon");
            AppSettings.Ambient.Style="tile";
            Render(1920,462,clockIndex,"ambient-tile");
            Check(_ambientTime!=null && _ambientBase?.Visibility==Visibility.Collapsed,"clock beside tile");
        }
        finally{AppSettings.Ambient=originalPlan;}
        Console.WriteLine($"PASS {_checks} checks");
    }
}
