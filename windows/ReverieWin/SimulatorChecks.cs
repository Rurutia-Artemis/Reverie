#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;
namespace ReverieWin;

public partial class MainWindow
{
    internal static void CheckSimulator(string folder)
    {
        Directory.CreateDirectory(folder);
        var session=new SimulatorSession();
        var w=new MainWindow(session);
        Calibration.PrepareOffscreen(w);
        void Write(BitmapSource image,string name)
        {
            using var file=File.Create(Path.Combine(folder,name+".png"));
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            png.Save(file);
        }
        w.Show();
        session.Tick.Stop();
        try
        {
            Check(w._boardLayout?.Pages.Count>=6,"Sample pages");
            Check(w._panelTarget==null && !w._remoteSettings.IsValueCreated,"Isolated");
            Check(w._boardPage?.Id==AmbientPlan.Clock,"clock starts");
            w.SimulateCommand(MusicCommand.Play);
            Check(w._boardPage?.HasMusic==true && w._playing,"music focus");
            w._preview.Begin(w._duration);
            w._preview.Move(125,500);
            w.CommitPositionAsync().GetAwaiter().GetResult();
            Check(Math.Abs(w.BdPosition().TotalSeconds-61.5)<1,"seek");
            w.SimulateCommand(MusicCommand.Play);
            var pos=w.BdPosition();
            w.FollowMusic(true,Environment.TickCount64+5100);
            Check(w._boardPage?.Id==AmbientPlan.Clock && !w._playing && w.BdPosition()==pos,"pause returns without losing position");
            foreach(var dim in SimulatorSession.Sizes)
            {
                session.Size=dim;
                w.RefreshSimulator();
                for(int page=0;page<w.BoardPageCount();page++)
                {
                    w.SwitchPage(page);
                    if(w._outgoing is {} last) w.Root.Children.Remove(last);
                    w.UpdateLayout();
                    var bmp=w.SimulatorImage();
                    var label=$"{dim.W}x{dim.H}-{w._boardPage!.Id}";
                    Check(bmp.PixelWidth==dim.W && bmp.PixelHeight==dim.H,label);
                    byte[] bytes=new byte[dim.W*dim.H*4];bmp.CopyPixels(bytes,dim.W*4,0);
                    Check(bytes[3]!=0 && bytes.Where((b,i)=>i%256==0).Distinct().Take(8).Count()==8,"nonempty "+label);
                    if(dim.W==1920 && dim.H==462 || page==1 || dim.W==480)Write(bmp,label);
                }
            }
            w.SwitchPage(0);
            w.Width=1120;w.Height=495;
            session.Size=SimulatorSession.Sizes[0];
            w.RefreshSimulator();
            w.UpdateLayout();
            var ui=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
            ui.Render((Visual)w.Content);
            Write(ui,"simulator");
            w.SetSimulatorPages(false);
            Check(w.BoardPageCount()==3 && w._boardLayout!.Pages.All(p=>!AmbientPlan.IsUsage(p)),"everyday sample");
            w.SwitchPage(2);
            foreach(var (id,kind) in new[]{("weather",WidgetKind.weather),("album",WidgetKind.photos),("status",WidgetKind.network)})
            {
                w.SetSimulatorDay(id);
                Check(w._boardPage!.Widgets.Any(v=>v.Kind==kind),"demo "+id);
                Write(w.SimulatorImage(),"daily-"+id);
            }
            w.SwitchPage(0);
            w.SetSimulatorPages(true);
            Check(w.BoardPageCount()==7,"back to full set");
            int children=w.Root.Children.Count;
            for(int i=0;i<70;i++)
            {
                w.SwitchPage(i%7);
                w.UpdateLayout();
                Check(w.Root.Children.Count<=children+3 && w._boardTickers.Count<50,"bounded page visuals and callbacks");
            }
            w.SwitchPage(0);
            Check(w.Root.Children.Count==children,"restore root visual count");
            Check(AppSettings.TrySave() && !File.Exists(Path.Combine(AppSettings.FolderPath,"settings.json")),"no save");
            Console.WriteLine($"PASS {_checks} simulator checks");
        }
        finally { w.Close(); }
    }
}
#endif
