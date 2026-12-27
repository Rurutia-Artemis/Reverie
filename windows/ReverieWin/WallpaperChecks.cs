#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    // Explicit opt-in integration check. Only read currently selected wallpapers.
    // Exercise the real buttons and the muted preview in an isolated WPF profile.
    internal void CheckEngineVideo(string fileName)
    {
        if(!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("Engine test needs a fresh temporary profile");
        AppSettings.Ambient=new AmbientPlan { Enabled=true, Windowed=true };
        var settings=new SettingsWindow(this) { ShowActivated=false,ShowInTaskbar=false,
            Opacity=0,IsHitTestVisible=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-32000,Top=-32000 };
        var card=settings.DetachedSettings();
        Calibration.PrepareOffscreen(settings);
        settings.Show();
        void Pump()
        {
            settings.Dispatcher.Invoke(()=>{},DispatcherPriority.ContextIdle);
            settings.UpdateLayout();
        }
        Button[] Buttons(string text)=>Descendants(card).OfType<Button>().Where(
            b=>AutomationProperties.GetName(b)==text).ToArray();
        void Click(string text,int index=0)
        {
            Pump();
            var buttons=Buttons(text);
            Check(index>=0 && buttons.Length>index && buttons[index].IsEnabled,"Engine preview action "+text);
            buttons[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }
        void WaitFor(Func<bool> test,string message)
        {
            long start=Environment.TickCount64;
            do
            {
                Pump();
                if(test())return;
                System.Threading.Thread.Sleep(25);
            } while(Environment.TickCount64-start<12000);
            throw new InvalidOperationException(message);
        }
        AmbientSurface View()=>Descendants(card).OfType<AmbientSurface>().Single();
        void Verify()
        {
            Check(Buttons("Wallpaper Engine").Single().Content is Grid &&
                Buttons("本地文件").Single().Content is Border && Buttons("读取当前").Length==1,
                "Wallpaper Engine stays selected alongside the video controls");
            WaitFor(()=>View().PlayingSilently,"The selected video did not start in the muted player");
        }
        try
        {
            Click("壁纸与轮播");Click("Wallpaper Engine");Click("读取当前");
            WaitFor(()=>Buttons("用这张").Length>0,"No readable Engine selections");
            var choices=Buttons("用这张");
            int index=Array.FindIndex(choices,b=>{
                for(FrameworkElement? el=b;el!=null;el=el.Parent as FrameworkElement)
                {
                    if(el is Grid && Descendants(el).OfType<Button>().Count(c=>AutomationProperties.GetName(c)=="用这张")==1
                        && Descendants(el).OfType<TextBlock>().Any(t=>t.Text.Equals(fileName,StringComparison.OrdinalIgnoreCase)))return true;
                }
                return false;
            });
            Check(index>=0,"The requested media was not among current Engine selections");
            Click("用这张",index);Verify();
            var slider=Descendants(card).OfType<SkSlider>().Single();
            var scroll=Descendants(card).OfType<ScrollViewer>().Single(s=>Descendants(s).Contains(slider));
            Check(slider.TranslatePoint(new Point(0,slider.ActualHeight),scroll).Y<=scroll.ViewportHeight,
                $"After Engine selection the slider fits in the window, scrollable height {scroll.ScrollableHeight}");
            Check(slider.IsEnabled && View().CanPanVertically,"video has vertical overscan");
            var player=View();
            foreach(double value in new[]{0,.25,.5,.75,1,.37})
            {
                slider.SetFromX(10+value*(slider.ActualWidth-20));Pump();
                Check(ReferenceEquals(View(),player) && View().PlayingSilently && Math.Abs(View().Framing-value)<.001,
                    "video stays active during framing");
            }
            Click("轮播");Click("壁纸");Verify();
            Click("应用到屏幕");Verify();
            AppSettings.Load();
            Check(AppSettings.Ambient is { Source:"engine",EngineVideo:true,EngineScene:false,Windowed:true } &&
                Math.Abs(AppSettings.Ambient.Focus-.37)<.001 && Path.GetFileName(AppSettings.Ambient.LocalFile)==fileName,
                "Engine video and focus persisted together");
            Console.WriteLine($"PASS {_checks} Engine video checks, including muted playback and reload");
        }
        finally { settings.Close(); }
    }

    // File validation only. Never launch Wallpaper Engine or change a monitor.
    internal void CheckWallpaperFiles(string folder)
    {
        CheckWallpaperResources();
        var dir=Directory.CreateDirectory(Path.Combine(folder,"check-wallpaper-"+Guid.NewGuid().ToString("N"))).FullName;
        var project=Path.Combine(dir,"project.json");
        var scene=Path.Combine(dir,"scene.pkg");
        var video=Path.Combine(dir,"movie file.mp4");
        bool Accepts(string content)
        {
            File.WriteAllText(project,content);
            return WallpaperEngine.Supports(project);
        }
        try
        {
            File.WriteAllBytes(scene,[]);
            File.WriteAllBytes(video,[]);
            Check(WallpaperEngine.Supports(scene) && WallpaperEngine.Supports(video),
                "local WE scene and video");
            var map=new { profile=new { general=new { desktop=new { selectedwallpapers=new{
                first=new{file=video}, second=new{file=video},third=new{file=scene},other=new{file="https://example.invalid/v.mp4"} } } } } };
            using var stream=new MemoryStream(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(map));
            Check(WallpaperEngine.ReadSelections(stream).SequenceEqual([video,scene]),"local WE selections only, no duplicates");
            Check(Accepts("""{"type":"Scene","file":"scene.json"}""") &&
                Accepts("""{"type":"video","file":"movie file.mp4"}"""),"WE project files");
            Check(WallpaperEngine.TryResolve(project,out var media) && media==video,"WE video project resolves to its own file");
            var legacy=new AmbientPlan{Enabled=true,Source="engine",FileName=project}.Normalized();
            legacy.ResolveSavedProject();
            Check(legacy.Source=="engine" && legacy.EngineVideo && legacy.LocalFile==video,
                "saved WE video project retains its origin and gains framing");
            Check(!Accepts("""{"type":"application","file":"program.exe"}""") &&
                !Accepts("""{"type":"web","file":"index.html"}"""),"reject executable and web projects");
            Check(!Accepts("""{"type":"scene","file":"../outside.json"}""") &&
                !Accepts("""{"type":"video","file":"https://example.invalid/movie.mp4"}""") &&
                !Accepts("{"),"reject malformed projects and paths outside the project");
            Check(!WallpaperEngine.Supports(@"\\invalid\path\scene.pkg") &&
                !WallpaperEngine.Supports("movie file.mp4"),"WE requires an absolute local file");
        }
        finally
        {
            File.Delete(project);
            File.Delete(scene);
            File.Delete(video);
            Directory.Delete(dir);
        }
    }

    // No external process, display, Steam state or real wallpaper is needed.
    private static void CheckWallpaperResources()
    {
        using var bytes = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2,1,96,96,PixelFormats.Bgr32,
            null,new byte[] {1,2,3,0,4,5,6,0},8)));
        encoder.Save(bytes);
        bytes.Position=0;
        var source = new BitmapImage();
        source.BeginInit();
        source.CacheOption = BitmapCacheOption.OnLoad;
        source.StreamSource = bytes;
        source.EndInit();
        source.Freeze();
        var tile=WorkshopPicker.CacheableCover(source);
        Check(tile is WriteableBitmap {IsFrozen:true, PixelWidth:2, PixelHeight:1} &&
              WorkshopPicker.CacheableCover(tile)==tile, "library stores detached pixels only");

        using var cancel = new CancellationTokenSource();
        using var entered = new ManualResetEventSlim(false);
        using var resume = new ManualResetEventSlim(false);
        var abandoned = WallpaperEngine.ReadFrameAsync(() =>
        {
            entered.Set();
            resume.Wait(5000);
            return null;
        },cancel.Token);
        try
        {
            Check(entered.Wait(3000),"simulated scene capture started");
            cancel.Cancel();
            bool cancelled=false;
            try { abandoned.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { cancelled=true; }
            Check(cancelled && WallpaperEngine.ReadFrameAsync(()=>tile,default).GetAwaiter().GetResult()==null,
                "cancelled caller cannot start a second blocked capture");
        }
        finally { resume.Set(); }
        Check(SpinWait.SpinUntil(()=>WallpaperEngine.ReadFrameAsync(()=>tile,default).GetAwaiter().GetResult()==tile,3000),
            "preview capture resumes when the original worker releases its resources");
    }
}
#endif
