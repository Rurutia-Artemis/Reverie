#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace ReverieWin;

public partial class MainWindow
{
    internal void CheckQuotaRings(string dir)
    {
        if (!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("Quota rings require an unused calibration profile");
        Directory.CreateDirectory(dir);
        AppSettings.Language = "zh";
        AppSettings.QuotaShowUsed = false;
        PrepareSettingsTest();
        var canvas = BoardCanvas.FromScreen(1920,462);
        var engine = new MagneticGridEngine(MagneticGrid.Standard(canvas.Profile),canvas.Width,canvas.Height);
        var palette = Palette.For(_theme);
        var page = new BoardPage();
        var ctx = new BdCtx { Page=page, Engine=engine, Canvas=canvas, P=palette };
        BoardWidget Tile(int col, string provider)
        {
            var widget = new BoardWidget {
                Kind=provider=="dsh" ? WidgetKind.dshBudget : WidgetKind.quotaProvider,
                Config=new WidgetConfig { Provider=provider }, Surface=WidgetSurface.card,
                Slot=new GridSlot { Col=col, Row=0, ColSpan=5, RowSpan=2 }
            };
            page.Widgets.Add(widget);
            return widget;
        }
        var codex=Tile(1,"codex");
        var anti=Tile(6,"antigravity");
        var budget=Tile(11,"dsh");
        QuotaCard Weekly(string key,double used) => new() {
            Kind=QuotaValueKind.Percent, ProviderKey=key, Id=key+".weekly", Title="每周",
            Used=used, WindowMinutes=10080, ResetsAt=DateTime.Now.AddDays(6)
        };
        var weekly=Weekly("codex",56);
        _allGroups = [
            new() {Key="codex",Title=QuotaProviders.DisplayName("codex"),Cards=[weekly],ShowModeBadge=false,PlanBadge="Pro"},
            new() {Key="antigravity",Title=QuotaProviders.DisplayName("antigravity"),ShowModeBadge=false,PlanBadge="Pro",
                Cards=[Weekly("antigravity",32),new() {Kind=QuotaValueKind.Percent,ProviderKey="antigravity",
                    Id="antigravity.fiveHour",Title="5 小时",Used=58,WindowMinutes=300,ResetsAt=DateTime.Now.AddHours(2)}]}
        ];
        _lastUsage.Dsh.AccountDebits=new() { [DateTime.Today]=365m };
        AppSettings.DshDailyBudget=0;
        AppSettings.DshMonthlyBudget=60;
        var stage=new Canvas { Width=canvas.Width,Height=canvas.Height,
            Background=new SolidColorBrush(Color.FromRgb(246,217,230)) };
        Rect Bounds(FrameworkElement el,UIElement root) =>
            el.TransformToAncestor(root).TransformBounds(new Rect(el.RenderSize));
        void Inspect(BoardWidget widget,int count,string number,bool capture=false)
        {
            Rect frame=engine.Frame(widget.Slot);
            double expected=count==1 ? 222.6 : frame.Width-384;
            foreach(bool preview in new[]{false,true})
            {
                string id=$"{widget.Config.Provider} rings={count} preview={preview}";
                var tile=preview ? RenderStudioWidget(widget,frame,page,engine,canvas)
                    : Bd2BuildWidget(widget,frame,palette,ctx);
                tile.Measure(frame.Size);
                tile.Arrange(new Rect(frame.Size));
                tile.UpdateLayout();
                var tracks=Descendants(tile).OfType<Ellipse>().Where(t=>t.Stroke!=null)
                    .OrderByDescending(t=>t.Width).ToArray();
                Check(tracks.Length==count,id+" count");
                var outer=Bounds(tracks[0],tile);
                Check(Math.Abs(outer.Width-expected)<1 && Math.Abs(outer.Height-expected)<1,id+" outer diameter");
                Check(Math.Abs(tracks[0].StrokeThickness-(count==1 ? 39.2 : expected*34/296))<.1,id+" stroke");
                var readout=Descendants(tile).OfType<TextBlock>().Single(t=>t.Text==number);
                var text=Bounds(readout,tile);
                Check(Math.Abs(text.Left+text.Width/2-outer.Left-outer.Width/2)<2,id+" centered");
                Check(text.Width<=tracks[^1].Width-2*tracks[^1].StrokeThickness-12,id+" number inset");
                Check(readout.FontSize>=(number=="100" ? 44 : 65),id+" readable number");
                var legend=Descendants(tile).OfType<TextBlock>().Where(t=>t.Text=="每周" || t.Text.StartsWith("本月 ")).First();
                var label=Bounds(legend,tile);
                Check(label.Left>outer.Right+24 && label.Right<frame.Width,id+" legend");
                if(preview && capture)
                {
                    Canvas.SetLeft(tile,frame.X);
                    Canvas.SetTop(tile,frame.Y);
                    stage.Children.Add(tile);
                }
            }
        }
        Inspect(codex,1,"44",true);
        Inspect(anti,2,"68",true);
        Inspect(budget,1,"0",true);
        weekly.Used=0;
        _lastUsage.Dsh.AccountDebits[DateTime.Today]=0;
        Inspect(codex,1,"100");
        Inspect(budget,1,"100");
        AppSettings.DshDailyBudget=30;
        Inspect(budget,2,"100");
        Check(Math.Abs(QuotaLayout.TileRings(1,658,true).Frame-222.6)<.01,"Swift Codex with Credits");
        Check(Math.Abs(QuotaLayout.TileRings(2,659).Frame-275)<.01,"Swift dual ring");
        Check(Math.Abs(QuotaLayout.TileRings(1,832).Frame-222.6)<.01,"single item stays compact in wide tile");
        var screen=new Viewbox { Child=stage, Stretch=Stretch.Uniform };
        screen.Measure(new Size(1920,462));
        screen.Arrange(new Rect(0,0,1920,462));
        screen.UpdateLayout();
        var image=new RenderTargetBitmap(1920,462,96,96,PixelFormats.Pbgra32);
        image.Render(screen);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var file=File.Create(Path.Combine(dir,"quota-rings.png"));
        png.Save(file);
        Console.WriteLine($"PASS {_checks} quota ring checks");
    }
}
#endif
