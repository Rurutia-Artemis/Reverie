#if CALIBRATION
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;
namespace ReverieWin;

public partial class MainWindow
{
    private sealed class ReleaseFeed(params string[] pages) : HttpMessageHandler
    {
        int next;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(request.RequestUri?.AbsoluteUri!=$"https://api.github.com/repos/DUOROUNAI/Reverie/releases?per_page=30&page={next+1}")
                throw new InvalidOperationException("Unexpected update URL");
            return Task.FromResult(new HttpResponseMessage {Content=new StringContent(pages[next++])});
        }
    }

    private static void CheckWindowsReleases()
    {
        const string release="""
        {"tag_name":"windows-v0.2.0","published_at":"2026-01-01T00:00:00Z","draft":false,"prerelease":false,
         "assets":[{"name":"Reverie-0.2.0-win-x64.exe","state":"uploaded","size":123}]}
        """;
        var current=new Version(0,2,0);
        var feed="["+release+"]";
        Check(WindowsUpdates.FindLatest(feed,current,false)==null,"stable already installed");
        Check(WindowsUpdates.FindLatest(feed,current,true)=="0.2.0","preview to release");
        Check(WindowsUpdates.FindLatest(feed,new Version(0,1,0),false)=="0.2.0","Windows release");
        foreach(var (oldValue,newValue) in new[]{
            ("windows-v","v"),("windows-v0.2.0","windows-v0.2.1"),("0.2.0","00.2.0"),
            ("0.2.0","0.2.0-preview.3"),("0.2.0","0.1.99"),("uploaded","new"),
            ("123","0"),("123","\"123\""),("prerelease\":false","prerelease\":true"),
            ("draft\":false","draft\":true"),("published_at","created_at"),(".exe",".exe.sha256"),("win-x64","win-arm64")})
            Check(WindowsUpdates.FindLatest(feed.Replace(oldValue,newValue),current,true)==null,"reject "+newValue+" for "+oldValue);
        var previews="["+string.Join(",",Enumerable.Repeat(release.Replace("0.2.0","2.0.0-preview.1"),30))+"]";
        var first="["+string.Join(",",Enumerable.Repeat(release.Replace("0.2.0","0.9.0"),30))+"]";
        var second="["+release.Replace("0.2.0","0.10.1")+","+release.Replace("0.2.0","0.3.0")+"]";
        using var http=new HttpClient(new ReleaseFeed(previews,first,second));
        Check(WindowsUpdates.LatestAsync(http,current,false,CancellationToken.None).GetAwaiter().GetResult()=="0.10.1",
            "numeric Windows release order across pages");
    }

    internal void CheckDesk(string folder)
    {
        Directory.CreateDirectory(folder);
        CheckWindowsReleases();
        var date=new DateTime(2026,9,25,10,0,0);
        Check(BoardCanvas.FromScreen(480,1920).Height==2880,"Swift portrait aspect ratio");
        Check(new MacUI.DeskFit(560,440).Tier==MacUI.TierKind.large &&
            new MacUI.DeskFit(329,289).Tier==MacUI.TierKind.small &&
            new MacUI.DeskFit(149,528).Tier==MacUI.TierKind.narrow,"DeskFit boundaries");
        var sample=new UsageGroup{Key="test",Title="Test",Cards=[
            new(){Kind=QuotaValueKind.Percent,ResetsAt=date.AddHours(3)},
            new(){Kind=QuotaValueKind.Percent,ResetsAt=date.AddMinutes(7)},
            new(){Kind=QuotaValueKind.Percent,ResetsAt=date.AddMinutes(7)},
            new(){Kind=QuotaValueKind.Percent,ResetsAt=date.AddMinutes(8),Title="duplicate"},
            new(){Kind=QuotaValueKind.Balance,ResetsAt=date.AddMinutes(1)},
            new(){Kind=QuotaValueKind.Percent,ResetsAt=date.AddMinutes(-4)}]};
        Check(Upcoming([sample],date).Select(x=>x.At).SequenceEqual([date.AddMinutes(1),date.AddMinutes(7),date.AddHours(3)]),"future, unique, ordered resets");
        var weather=DayWeather.Parse("Demo","""{"current":{"temperature_2m":21,"apparent_temperature":19,"relative_humidity_2m":60,"weather_code":2},"daily":{"temperature_2m_max":[22,23,24,25,26],"temperature_2m_min":[16,17,18,19,20],"precipitation_probability_max":[15],"time":["2026-09-25"]}}""");
        Check(weather.Highs.Length==5&&weather.Lows?[4]==20&&weather.FirstDay==date.Date&&weather.Humidity==60&&weather.Feels==19&&weather.Rain==15&&weather.Code==2,"five-day weather");
        WidgetKind[] kinds=[WidgetKind.systemStatus,WidgetKind.weather,WidgetKind.resetCountdown,WidgetKind.focusTimer,WidgetKind.monthCalendar];
        Check(kinds.All(k=>k.IsDesk()&&k.DefaultSurface()==WidgetSurface.card) && !WidgetKind.resetCountdown.IsDaily(),"desk visibility and surfaces");
        var providers=AppSettings.EnabledExtraProviders;
        try
        {
            foreach(var profile in Enum.GetValues<BoardProfile>())
            {
                AppSettings.EnabledExtraProviders=[];
                var fresh=BoardLayout.Official(BoardPreset.allInOne,profile);
                Check(fresh.Pages.Single().Widgets.Any(x=>x.Kind==WidgetKind.quotaProvider&&x.Config.Provider=="codex"),"GPT when unlinked");
                AppSettings.EnabledExtraProviders=["deepseek"];
                var saved=BoardLayout.Official(BoardPreset.allInOne,profile);
                Check(saved.Pages.Single().Widgets.Any(x=>x.Kind==WidgetKind.quotaProvider&&x.Config.Provider=="deepseek"),"keep connected source");
            }
        }
        finally {AppSettings.EnabledExtraProviders=providers;}
        _studioFixture=true;
        CheckPerformanceTiles();
        var layout=new BoardLayout {Grid=MagneticGrid.Standard(BoardProfile.ultrawide),Pages=[new BoardPage()]};
        for(int i=0;i<5;i++)layout.Pages[0].Widgets.Add(BoardLayout.Widget(kinds[i],i==0?0:5+3*(i-1),0,i==0?5:3,2));
        var model=new BoardSettings();model.Save(layout,BoardProfile.ultrawide);
        Check(model.Code() is string code && BoardDocument.ParseShareCode(code)?.LayoutFor(BoardProfile.ultrawide).Pages.First().Widgets.Select(w=>w.Kind).SequenceEqual(kinds)==true,"v0.2 widget identifiers");
        void Shot(string name,int width,int height,int[] spans,bool liveFrame)
        {
            var palette=Palette.For(_theme);
            // RootView and UpdateCanvasForWindow lay out the logical board before
            // scaling the whole stage. The thin/small stress cases are already in board units.
            var board=liveFrame ? BoardCanvas.FromScreen(width,height) : BoardCanvas.Thumbnail(width,height);
            var canvas=new Canvas {Width=board.Width,Height=board.Height,Background=new SolidColorBrush(palette.Bg)};
            foreach(var key in Resources.Keys)canvas.Resources[key]=Resources[key];
            var background=new Grid{Width=board.Width,Height=board.Height};
            PaintBoardLight(background,palette,board);
            canvas.Children.Add(background);
            var grid=new MagneticGridEngine(layout.Grid,board.Width,board.Height);
            var labels=new HashSet<string>();
            double x=12,gap=12,space=(width-2*x-gap*4)/spans.Sum();
            for(int i=0;i<5;i++)
            {
                var item=layout.Pages[0].Widgets[i];
                var frame=liveFrame?grid.WidgetFrame(item):new Rect(x,12,space*spans[i],height-24);
                double cell=frame.Width,ch=frame.Height;
                var tile=(DeskTile)DayWidget(item,cell,ch,palette);
                if(liveFrame)
                {
                    var fit=new MacUI.DeskFit(cell,ch);
                    Check(fit.Full && (i==0 ? fit.Tier==MacUI.TierKind.large : fit.Tier==MacUI.TierKind.tall),
                        $"five-card layout tier {name} {item.Kind}");
                    tile.LabelsForCheck=labels;
                }
                tile.Now=date;tile.Rows=DeskTile.Examples(date);tile.Weather=DeskTile.Example(date);
                if(liveFrame)
                {
                    double expected=(board.Width-48-16*16)/17.0;
                    Check(Math.Abs(frame.Width-(expected*spans[i]+(spans[i]-1)*16))<.001 &&
                        frame.Top==24 && frame.Height==480,"Swift widget frame "+i);
                }
                var ui=Bd2Shell(item,cell,ch,tile);
                Canvas.SetLeft(ui,frame.Left);Canvas.SetTop(ui,frame.Top);canvas.Children.Add(ui);
                x+=cell+gap;
            }
            var stage=new Viewbox {Stretch=Stretch.Uniform, Child=canvas, Width=width, Height=height};
            stage.Measure(new(width,height));stage.Arrange(new Rect(0,0,width,height));stage.UpdateLayout();
            var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bmp.Render(stage);
            if(liveFrame)
            {
                Check(labels.Contains("处理器") && labels.Contains("14 线程") &&
                    labels.Any(s=>s.Contains(" / 48 GB")) && labels.Any(s=>s.Contains('↓') && s.Contains('↑')),
                    "full system readings "+name);
                Check(new[]{"体感","湿度","降水概率"}.All(labels.Contains),"full weather readings "+name);
            }
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var stream=File.Create(Path.Combine(folder,name+".png"));encoder.Save(stream);
            Check(stream.Length>5000,"render "+name);
        }
        foreach(var theme in new[]{"night","light","pink","butter"}){
            AppSettings.Theme=_theme=theme;ApplyTheme();
            Shot("desk-"+theme,2304,528,[5,3,3,3,3],true);
            Shot("soundbar-"+theme,1920,462,[5,3,3,3,3],true);
        }
        AppSettings.Language="en";
        Shot("desk-small",1110,219,[1,1,1,1,1],false);
        Shot("desk-medium",1930,242,[1,1,1,1,1],false);
        Shot("desk-thin",605,150,[1,1,1,1,1],false);
        Shot("desk-wide",3200,504,[1,1,1,1,1],false);
        Console.WriteLine($"PASS {_checks} desk checks");
    }

    private void CheckPerformanceTiles()
    {
        var item=BoardLayout.Widget(WidgetKind.performance,0,0,4,2);
        int ticks=_boardTickers.Count;
        HashSet<string> Read(int width,int height,MachineReading value,bool title=true)
        {
            item.Config.ShowTitle=title;
            var tile=(DeskTile)DayWidget(item,width,height,Palette.For(_theme));
            tile.Machine=value;
            tile.LabelsForCheck=new();
            tile.Measure(new(width,height));
            tile.Arrange(new(0,0,width,height));
            tile.UpdateLayout();
            new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32).Render(tile);
            return tile.LabelsForCheck;
        }
        foreach(var (width,height) in new[]{(110,140),(110,480),(236,232),(236,480),(488,232),(488,480),(912,480)})
        {
            var labels=Read(width,height,new(Cpu:0,Gpu:100,Memory:52));
            Check(new[]{"CPU","GPU","内存","0%","100%","52%"}.All(labels.Contains),"performance readings "+width+"x"+height);
            var blank=Read(width,height,new(),false);
            Check(blank.Contains("—") && !blank.Any(s=>s.Contains('%') || s.Contains("FPS") || s.Contains("°C")),"no synthetic readings");
        }
        item.Config.CustomTitle="自定义";
        var invalid=Read(488,480,new(Cpu:-1,Gpu:101,Memory:double.NaN,RamGb:64,Temperature:double.PositiveInfinity,Fps:-10));
        Check(invalid.Contains("—") && !invalid.Any(s=>s.Contains('%') || s.Contains("GB") || s.Contains("FPS") || s.Contains("°C")),
            "no invalid readings or derived capacity");
        var fractional=Read(488,480,new(Memory:25.78125,RamGb:64));
        Check(fractional.Contains("26%") && fractional.Contains($"{16.5:0.#} / 64 GB"),"capacity uses unrounded bytes");
        var full=Read(488,480,DeskTile.SamplePerformance);
        Check(new[]{"自定义","60 FPS","24%","36%","52%"}.All(full.Contains) && full.Any(s=>s.Contains("47 °C")),"hardware details");
        Check(!Read(488,480,DeskTile.SamplePerformance,false).Contains("自定义") && ticks==_boardTickers.Count,"preview isolated");
    }
}
#endif
