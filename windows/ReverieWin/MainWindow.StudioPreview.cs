using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    // Fixtures.swift and StudioWidgetBox.swift. The tile gallery renders examples
    // through the normal widget code, without polling any account or media service.
    private bool _studioFixture;
    private static (UsageSnapshot,List<UsageGroup>) StudioNumbers()
    {
        var sample = new UsageSnapshot { At = DateTime.Now.AddMinutes(-2) };
        void Fill(UsageBucket b, double[] days, params (string Name,decimal Cost)[] models)
        {
            b.Available=true;
            b.ReadAt=sample.At;
            if (!b.CountsTokens) b.Currency="CNY";
            b.Models=models.ToDictionary(m=>m.Name,m=>m.Cost);
            b.MonthModels=new(b.Models);
            b.WeekCost=models.Sum(m=>m.Cost);
            b.Last7=days;
            b.TodayCost=(decimal)days[^1];
            for(int i=0;i<7;i++) b.DayCosts[DateTime.Today.AddDays(i-6)]=(decimal)days[i];
        }
        Fill(sample.ClaudeTokens,[4800000,6100000,5200000,7000000,6600000,7400000,4130000],
            ("Opus 5.5",18640000),("Sonnet 5",9270000),("Opus 5",7830000),("Fable 5.1",5490000));
        Fill(sample.GptTokens,[900000,1600000,1200000,1800000,1400000,1700000,1030000],
            ("GPT-6 Astra",6120000),("GPT-5.6 Luna",1780000),("GPT-6 Luna",1040000),("其他",690000));
        Fill(sample.GeminiTokens,[40000,80000,60000,100000,420000,340000,260000],
            ("Gemini 4 Neon",1260000),("Gemini 3.5 Flash Lite",40000));
        Fill(sample.Dsh,[3,6,9,12,15,18,21],("deepseek-flash",50.4m),("deepseek-v4-pro",33.6m));
        sample.Dsh.AccountDebits=new(sample.Dsh.DayCosts);
        Fill(sample.Whale=new(),[1,2,1,3,2,4,1.8],("deepseek-flash",14.8m));
        Fill(sample.Dragon,[2,1,3,1,3,2,1.2],("gpt-5",13.2m));
        Fill(sample.GeminiPet,[1,2,1,2,1.5,1,1.7],("gemini-2.5-flash",10.2m));
        sample.Whale.Model="deepseek-flash";
        sample.Dragon.Model="gpt-5";
        sample.GeminiPet.Model="gemini-2.5-flash";
        sample.DragonLinked=sample.GeminiPetLinked=true;
        sample.Coo=UsageService.CombinePets(UsageService.CombinePets(sample.Whale,sample.Dragon),sample.GeminiPet);
        sample.Dsh.TodayCalls=318;sample.Dsh.TodayTokens=1250138;
        QuotaCard Weekly(string id,string name,double used) => new() { Id="claude."+id,ProviderKey="claude",Title=name,
            Kind=QuotaValueKind.Percent, Used=used,WindowMinutes=10080,ResetsAt=DateTime.Now.AddHours(51) };
        return (sample,[new UsageGroup{Key="claude",Title="Claude",ShowModeBadge=false,PlanBadge="Ultra",
            Cards=[Weekly("weekly",Sk.Tr("每周","Weekly"),40),Weekly("fable",Sk.Tr("Fable 每周","Fable weekly"),78)]}]);
    }

    private static List<LrcLine> StudioLyrics() => [
        new() {Text="潮が引いていく頃",Tr="潮水退去的时候"},
        new() {Text="僕はまだ同じ場所に",Tr="我还站在原来的地方"},
        new() {Text="七度目の夏を風が運んでいく",Tr="风把第七个夏天吹得很远"},
        new() {Text="君の返事が聞こえないほど遠く",Tr="远到听不见你的回答"},
        new() {Text="残ったのは海と灯台だけ",Tr="只剩下海和灯塔"} ];

    // The same immutable sample is used in the editable stage and the gallery.
    // Choose by the actual theme before the music text palette maps pink to light.
    private static readonly Lazy<DrawingImage> StudioMoon = new(() => DrawStudioCover(true));
    private static readonly Lazy<DrawingImage> StudioSun = new(() => DrawStudioCover(false));
    private ImageSource StudioCover() => (_theme == "pink" ? StudioMoon : StudioSun).Value;

    private static DrawingImage DrawStudioCover(bool moonlit)
    {
        var drawing = new DrawingGroup();
        using(var dc = drawing.Open())
        {
            if (moonlit)
            {
                // Use the wallpaper's landscape without animation. Preserve the
                // aspect ratio and center the moon at x=978 in the square crop.
                const double scale = 500d / 462;
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, 500, 500)));
                new MoonLake().Draw(dc, new Rect(250 - 978 * scale, 0, 1920 * scale, 500));
                dc.Pop();
            }
            else
            {
                var sky=new LinearGradientBrush {StartPoint=new Point(.5,0),EndPoint=new Point(.5,1)};
                string[] colors=["173F4B","3D7A80","E9875E","F5CFA0"];
                for(int i=0;i<4;i++) sky.GradientStops.Add(new GradientStop(SettingsTheme.Hex(colors[i]),i/3d));
                dc.DrawRectangle(sky,null,new Rect(0,0,500,311));
                dc.DrawEllipse(Sk.Brush(SettingsTheme.Hex("FFE7C2")),null,new Point(250,280),75,75);
                dc.DrawRectangle(new LinearGradientBrush(SettingsTheme.Hex("21505A"),SettingsTheme.Hex("0D2830"),90),null,new Rect(0,310,500,190));
                for(int i=0;i<6;i++)dc.DrawRoundedRectangle(Sk.Alpha(SettingsTheme.Hex("FFD9A8"),.55-i*.08),null,
                    new Rect(185+7.5*i,325+17*i,130-15*i,3),1.5,1.5);
            }
            var title = new FormattedText("S L O W   T I D E",System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,new Typeface("Georgia"),23,Brushes.FloralWhite,1);
            dc.DrawText(title,new Point((500-title.Width)/2,36));
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    internal UIElement StudioBackdrop(BoardPage page, BoardCanvas canvas, bool sample=false)
    {
        var p=Palette.For(_theme);
        if (page.HasMusic && (sample || !BdTrackPhase()))
        {
            var sky = new LinearGradientBrush {StartPoint=new Point(.5,0),EndPoint=new Point(.5,1)};
            string[] colors=_theme == "pink" ? ["D4C9E8","F8D3DE","F1D8E7","C6BFDF"]
                : p.IsLight ? ["D4C7BC","F8C7AD","E8CFC0","BBBABA"] : ["473D38","925238","654438","152A2D"];
            var tint = CurrentTint;
            for (int i=0; i<colors.Length; i++)
            {
                var sampleColor = SettingsTheme.Hex(colors[i]);
                var color = tint.Glow <= 1 ? MixColor(p.ForMusic.Bg, sampleColor, tint.Glow)
                    : MixColor(sampleColor, SettingsTheme.Hex(colors[1]), (tint.Glow-1)*.48);
                sky.GradientStops.Add(new GradientStop(color,i/3d));
            }
            var grid = new Grid {Width=canvas.Width,Height=canvas.Height,Background=sky};
            grid.Children.Add(new Border { Background = BackdropFinish.Album(p), IsHitTestVisible = false });
            AddDshSurface(grid,page,canvas);
            return BindStudioResources(grid);
        }
        return BindStudioResources(BdBoardBackground(page,p,canvas));
    }

    internal BitmapSource StudioThumbnail(WidgetKind kind,double dpiScale=1)
    {
        (int w,int h)=kind switch {
            WidgetKind.statusOverview or WidgetKind.clock => (320,256),
            WidgetKind.musicCover => (480,480), WidgetKind.musicControls => (680,480),
            WidgetKind.musicLyrics => (960,480), WidgetKind.costOverview => (500,504),
            WidgetKind.costDetail => (1000,504),
            WidgetKind.cooToday or WidgetKind.dshAccount or WidgetKind.dshToday or WidgetKind.dshModels or WidgetKind.dshTrend => (610,280),
            _ => (680,504)
        };
        var grid=new MagneticGrid{Columns=1,Rows=1,Margin=12,Gap=0};
        var engine=new MagneticGridEngine(grid,w,h);
        var widget=BoardLayout.Widget(kind,0,0,1,1);
        var page=new BoardPage {Id="thumb-"+kind,Source=kind.IsCoo()?"coo":kind.IsDsh()?"dsh":"original",Widgets=[widget]};
        var canvas=BoardCanvas.Thumbnail(w,h);
        var rect=engine.Frame(widget.Slot);
        var root=new Canvas {Width=w,Height=h};
        root.Children.Add(StudioBackdrop(page,canvas,true));
        var element=RenderStudioWidget(widget,rect,page,engine,canvas,true);
        Canvas.SetLeft(element,rect.X); Canvas.SetTop(element,rect.Y); root.Children.Add(element);
        double scale=Math.Min(132d/w,68d/h);
        // Two source pixels per physical pixel, even on a scaled display.
        double density=2*Math.Clamp(dpiScale,1,3);
        int px=(int)Math.Round(Math.Round(w*scale)*density), py=(int)Math.Round(Math.Round(h*scale)*density);
        var size=new Size(px/density,py/density);
        var view = new Viewbox {Width=size.Width,Height=size.Height,Stretch=Stretch.Fill,Child=root,UseLayoutRounding=false};
        TextOptions.SetTextFormattingMode(view,TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(view,TextRenderingMode.Grayscale);
        view.Measure(size);view.Arrange(new Rect(size));view.UpdateLayout();
        var bitmap=new RenderTargetBitmap(px,py,96*density,96*density,PixelFormats.Pbgra32);
        bitmap.Render(view); bitmap.Freeze();
        return bitmap;
    }
}
