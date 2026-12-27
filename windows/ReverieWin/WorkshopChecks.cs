#if CALIBRATION
using System.IO;
using System.Text.Json;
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
    // A real local library and Steam search are opt-in. Never subscribe, start WE or set a wallpaper.
    internal void CheckLibrary(string folder,string? example,string? favorites,bool previewOnly=false)
    {
        if(!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("Needs a fresh test profile");
        Directory.CreateDirectory(folder);
        WallpaperLibraryChecks.Run(folder,Check);
        var root=Path.Combine(folder,"updates-"+Guid.NewGuid().ToString("N"),"workshop","content","431960","3234");
        Directory.CreateDirectory(root);
        var json=Path.GetFullPath(Path.Combine(root,"project.json"));
        string file=Path.GetFullPath(Path.Combine(root,"new.mp4"));
        File.WriteAllText(json,"""{"type":"video","file":"new.mp4"}""");
        var plan=new AmbientPlan{Source="engine",FileName=Path.GetFullPath(Path.Combine(root,"old.mp4"))};
        Check(plan.UpdatedProject(false)==null,"do not swap a partially downloaded project");
        File.WriteAllText(file,"new data");
        plan.ResolveSavedProject();
        Check(plan.EngineVideo && plan.FileName==file,"saved selection survives renamed video");
        var before=plan.UpdatedProject(false);
        File.SetLastWriteTimeUtc(file,new DateTime(2039,1,1));
        Check(before!=null && before!=plan.UpdatedProject(false),"same path media updates detected");
        plan.Source="local";
        Check(plan.UpdatedProject(false)==null,"local files never follow Workshop updates");
        Check(Workshop.Profile("https://steamcommunity.com/id/sample/myworkshopfiles/?appid=431960")=="id/sample" &&
              Workshop.Profile("https://steamcommunity.com.invalid/id/sample")==null &&
              Workshop.Profile("file:///id/sample")==null,"public profile links only");
        Check(Workshop.ItemId(Workshop.ItemLink("12345"))=="12345" && Workshop.ItemId("12345?a=1")==null &&
              Workshop.Browse("a&l=other",2,false,true)!.Contains("a%26l%3Dother"),"encoded workshop links");
        Check(!Workshop.TrustedImage("http://images.steamusercontent.com/ugc/1") &&
            !Workshop.TrustedImage("https://other.invalid/ugc/1") &&
            !Workshop.TrustedImage("file:///images.steamusercontent.com/ugc/1"),"restricted thumbnails");
        var results=new[]{new{consumer_appid=431960,publishedfileid="42",title="Lake",tags=new[]{new{tag="Video"}}},
            new{consumer_appid=1,publishedfileid="43",title="Wrong",tags=new[]{new{tag="Scene"}}}};
        var data=JsonSerializer.Serialize(new{queries=new[]{new{state=new{data=new{total_pages=12,results}}}}});
        var html="<script id=\"valve-ssr-data\">"+JsonSerializer.Serialize(new{renderContext=new{queryData=data}})+"</script>";
        var page=Workshop.ParseBrowse(html);
        Check(page.Entries is [{Id:"42",Type:"video"}] && page.Pages==12,"server-rendered Steam search and app filter");
        var fav=Workshop.ParseFavorites("""
            <a data-appid="431960" data-publishedfileid="42"><img class="workshopItemPreviewImage " src="https://images.steamusercontent.com/ugc/123/"></a>
            <div class="workshopItemTitle ellipsis">Lake &amp; Moon</div><a href="?p=2"></a>
            <a data-appid="1" data-publishedfileid="1"></a>
            """,1);
        Check(fav.Entries is [{Title:"Lake & Moon",Id:"42"}] && fav.Pages==2,"public Steam favorites with paging");
        var stars=new WallpaperStars();
        var entry=page.Entries.Single();
        Check(stars.Toggle(entry) && new WallpaperStars().Has("42") && stars.Toggle(entry) && !new WallpaperStars().Has("42"),
            "persist local bookmarks independently");
        Console.WriteLine($"PASS {_checks} offline Workshop checks");
        if(favorites!=null)
        {
            var published=Workshop.ParseFavorites(File.ReadAllText(favorites),1);
            Check(published.Entries.Any(i=>i.Id!=i.Title && Workshop.TrustedImage(i.Preview)),"Steam favorites page format");
            Console.WriteLine("PASS public Steam favorites with titles and preview links");
        }
        if(example==null)return;
        // This executable pumps WPF without Application.Run. Match its normal event context.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        var catalog=WallpaperLibrary.Scan(default);
        Console.WriteLine($"Playable library {catalog.Count} ({catalog.Count(i=>i.Type=="video")} video, {catalog.Count(i=>i.Type=="scene")} scene)");
        var video=catalog.First(i=>i.Id==example && i.Type=="video");
        var picture=Task.Run(()=>Workshop.Thumbnail(video.Preview,true,default)).GetAwaiter().GetResult();
        Check(picture!=null && picture.IsFrozen,"decode the local project cover on a worker");
        if(Path.GetExtension(video.Preview).Equals(".gif",StringComparison.OrdinalIgnoreCase))
        {
            var bytes=File.ReadAllBytes(video.Preview);
            int end=Workshop.FrameEnd(bytes);
            Check(end>0 && end<bytes.Length && Workshop.FrameEnd(bytes.AsSpan(0,end-1))==0 &&
                Workshop.FrameEnd(bytes,4)>=end,
                "animated covers use whole frames only");
        }
        Check(WallpaperLibrary.FindProject(example)==video.Project,"relocate selected item by ID");
        AppSettings.Language="zh";AppSettings.Theme="pink";
        AppSettings.GlowFinish="aurora";
        AppSettings.Ambient=new AmbientPlan{Enabled=true,Windowed=true};
        var settings=new SettingsWindow(this){ShowActivated=false,ShowInTaskbar=false,Opacity=0,IsHitTestVisible=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-32000,Top=-32000};
        var card=settings.DetachedSettings();
        Calibration.PrepareOffscreen(settings);
        settings.Show();
        void Pump()
        {
            settings.Dispatcher.Invoke(()=>{},DispatcherPriority.ContextIdle);
            settings.UpdateLayout();
        }
        Button[] Buttons(string name)=>Descendants(card).OfType<Button>().Where(b=>AutomationProperties.GetName(b)==name).ToArray();
        void Click(string name)
        {
            Pump();
            var button=Buttons(name).Single();
            Check(button.IsEnabled,"active "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }
        void WaitFor(Func<bool> done,string reason)
        {
            var start=Environment.TickCount64;
            while(Environment.TickCount64-start<27000)
            {
                Pump();
                if(done())return;
                System.Threading.Thread.Sleep(30);
            }
            throw new InvalidOperationException(reason);
        }
        WorkshopPicker Picker()=>Descendants(card).OfType<WorkshopPicker>().Single();
        TextBox Field()=>Descendants(Picker()).OfType<TextBox>().Single();
        void Export(string name)
        {
            var bitmap=new RenderTargetBitmap((int)card.ActualWidth,(int)card.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(card);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream=File.Create(Path.Combine(folder,name+".png"));
            png.Save(stream);
        }
        try
        {
            Click("壁纸与轮播");Click("Wallpaper Engine");Click("壁纸库");
            WaitFor(()=>Buttons("用这张").Length>0,"library load");
            var viewport=Descendants(Picker()).OfType<ScrollViewer>().Single(v=>v.Content is System.Windows.Controls.Primitives.UniformGrid);
            Check(viewport.ScrollableHeight>0 && viewport.ComputedVerticalScrollBarVisibility==Visibility.Collapsed,
                "workshop results scroll without the Windows scrollbar");
            Click("下一页");Click("上一页");
            Field().Text=example;
            WaitFor(()=>Descendants(Picker()).OfType<Image>().Any(i=>i.Source!=null),"local thumbnail");
            Check(Buttons("用这张").Length==1,"local search selects exactly one");
            Click("加入本机收藏  ·  "+example);
            Click("本机收藏");
            WaitFor(()=>Descendants(Picker()).OfType<Image>().Any(i=>i.Source!=null),"starred preview");
            Export("starred");
            Click("用这张");
            WaitFor(()=>Descendants(card).OfType<AmbientSurface>().Any(s=>s.PlayingSilently),"library item plays muted");
            System.Threading.Thread.Sleep(450);Pump();
            Export("selected");
            Check(AppSettings.Ambient.Source=="lake","preview leaves live plan alone");
            var player=Descendants(card).OfType<AmbientSurface>().Single();
            Click("带时钟");
            var clock=Descendants(card).OfType<AmbientClock>().Single();
            Check(clock.IsVisible && player.PlayingSilently &&
                ReferenceEquals(player,Descendants(card).OfType<AmbientSurface>().Single()),
                "clock toggle keeps playing without a black frame");
            if(previewOnly)Export("clock-left");
            clock.MoveTo(new Point((clock.ActualWidth-clock.Bounds.Width)*.5,clock.Bounds.Top));
            Pump();
            Check(Math.Abs(clock.Bounds.Left+clock.Bounds.Width*.5-clock.ActualWidth*.5)<1 &&
                player.PlayingSilently,"clock centred on playing wallpaper");
            if(previewOnly)Export("clock-centre");
            clock.MoveTo(new Point(99999,clock.Bounds.Top));
            Pump();
            Check(clock.Bounds.Left>clock.ActualWidth/2 && player.PlayingSilently &&
                ReferenceEquals(player,Descendants(card).OfType<AmbientSurface>().Single()),
                "moving clock on the video keeps the current player");
            Export("clock-position");
            if(previewOnly)
            {
                Console.WriteLine($"PASS {_checks} local clock preview checks");
                return;
            }
            Click("壁纸库");Click("Steam 收藏");
            Check(Buttons("打开我的主页").Single().IsEnabled,"Steam profile link available");
            Export("profile-help");
            Field().Text="https://invalid.invalid/profiles/123";Click("读取收藏");
            Check(Descendants(Picker()).OfType<TextBlock>().Any(t=>t.Text.Contains("请填公开")),"invalid profile stays local");
            Click("创意工坊");Field().Text="lake";Click("搜索");
            WaitFor(()=>Buttons("去 Steam").Length>0,"Steam keyword results");
            WaitFor(()=>Descendants(Picker()).OfType<Image>().Count(i=>i.Source!=null)>=4,"Steam previews");
            var started=Environment.TickCount64;
            while(Environment.TickCount64-started<7000 && Descendants(Picker()).OfType<Image>().Take(9).Any(i=>i.Source==null))
            {
                Pump();System.Threading.Thread.Sleep(50);
            }
            Export("workshop");
            Console.WriteLine($"Loaded {Descendants(Picker()).OfType<Image>().Take(9).Count(i=>i.Source!=null)}/9 first covers");
            Console.WriteLine($"Workshop returned {Buttons("去 Steam").Length+Buttons("用这张").Length} items");
            Click("下一页");
            WaitFor(()=>Buttons("去 Steam").Length>0 && Buttons("上一页").Single().IsEnabled,"Steam next page");
            Click("‹   返回壁纸");
            Click("应用到屏幕");
            AppSettings.Load();
            Check(AppSettings.Ambient.EngineVideo && WallpaperLibrary.ProjectFor(AppSettings.Ambient.FileName)==video.Project &&
                AppSettings.Ambient.ClockX==1,"video and clock position saved after closing library");
            Console.WriteLine($"PASS {_checks} Workshop and library checks");
        }
        finally {settings.Close();}
    }
}
#endif
