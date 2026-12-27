#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json.Nodes;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    internal static void CheckLiveSimulator(string folder)
    {
        Directory.CreateDirectory(folder);
        var path=Path.Combine(AppSettings.FolderPath,"settings.json");
        AppSettings.Theme="pink";
        AppSettings.PageMode="both";
        AppSettings.CoverTint="none";
        AppSettings.Translation=true;
        AppSettings.LayoutCover=528;
        AppSettings.Ambient=new AmbientPlan
        {
            Enabled=true, Configured=true, IncludeUsage=true, Auto=true, MusicFirst=true,
            Order=[AmbientPlan.Clock,AmbientPlan.Music,WindowsPages.MeterId,WindowsPages.CooId,"original-quota","original-cost"]
        };
        Check(AppSettings.TrySave(),"seed isolated settings");
        string original=File.ReadAllText(path);
        AppSettings.Theme="night";
        AppSettings.Translation=false;
        AppSettings.LayoutCover=400;
        AppSettings.Ambient=new();
        var session=new SimulatorSession { Live=true };
        var w=new MainWindow(session);
        Calibration.PrepareOffscreen(w);
        w.Show();
        try
        {
            Check(!w._studioFixture && !w._demoSimulator && w._liveSimulator && !session.Tick.IsEnabled,"no sample ticker or studio data");
            Check(w._panelTarget==null && !w._remoteSettings.IsValueCreated && w._engineTarget==null,"no screen ownership or remote control");
            Check(w._hasLiveProfile && w._theme=="pink" && w._showTranslation && AppSettings.LayoutCover==528 && AppSettings.CoverTint=="none","loaded saved look");
            Check(w._boardLayout!.Pages.Count==6 && w._boardPage!.Id==AmbientPlan.Clock,"real schedule");
            Check(w._duration==TimeSpan.Zero && !w._playing && !w._smtc.Connected,"no fake track");
            Check(!AppSettings.UpdateCredential("dummy",null),"no credential changes");
            session.Inspect=true;
            w.UpdateSimulatorChrome();
            Check(session.Details?.Text.Contains("1920")==false,"no fake artwork");
            w.SetCompact(true);
            w.UpdateLayout();
            Check(session.Details?.Visibility==Visibility.Collapsed && session.Tabs.Visibility==Visibility.Collapsed &&
                w.SimulatorImage().PixelWidth==1920,"panel-only keeps canvas");
            w.SetCompact(false);
            Check(session.Controls.IsVisible && session.Details?.Visibility==Visibility.Visible,"restore toolbar");
            w.UpdateLayout();
            var ui=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
            ui.Render((Visual)w.Content);
            using(var file=File.Create(Path.Combine(folder,"live.png")))
            {
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(ui));
                png.Save(file);
            }
            for (int i=0;i<6;i++)
            {
                w.SwitchPage(i);
                Check(w.SimulatorImage() is {PixelWidth:1920,PixelHeight:462},"normal page "+i);
            }
            w.SwitchPage(1);
            Check(w._boardPage!.HasMusic,"saved music tab");
            session.AutoOverride=false;
            w._manualUntil=DateTime.MinValue;
            for(int i=0;i<90;i++)w.AmbientTick();
            Check(w._boardPage.HasMusic && AppSettings.Ambient.Auto,"pause rotation stays local");
            AppSettings.Save();
            Check(File.ReadAllText(path)==original,"no writes during interaction");
            var json=JsonNode.Parse(original)!;
            json["costScanAt"]=DateTime.Now;
            File.WriteAllText(path,json.ToJsonString());
            Check(AppSettings.ReadLive()==LiveSync.Unchanged,"ledger scan ignored");
            var plan=json["ambient"]!;
            plan["order"]=new JsonArray(AmbientPlan.Music,AmbientPlan.Clock);
            plan["includeUsage"]=false;
            json["theme"]="butter";
            json["translation"]=false;
            string changed=json.ToJsonString();
            File.WriteAllText(path,changed);
            w._preview.Begin(TimeSpan.FromSeconds(100));
            w.SyncLiveProfile(true);
            Check(w._theme=="pink" && w._forceLiveSync,"defer during seek");
            w.CancelPendingPosition();
            w.SyncLiveProfile(false);
            Check(w._theme=="butter" && !w._showTranslation && !AppSettings.UsageEnabled,"sync new settings");
            Check(w._boardPage!.HasMusic && w._page==0 && w.BoardPageCount()==2,"keep page by ID");
            Check(AppSettings.ReadLive()==LiveSync.Unchanged,"no rebuild when unchanged");
            File.WriteAllText(path,"{");
            w.SyncLiveProfile(true);
            Check(w._liveResult==LiveSync.Unreadable && w._theme=="butter","torn write leaves intact profile");
            File.Delete(path);
            w.SyncLiveProfile(true);
            Check(w._liveResult==LiveSync.Missing && !File.Exists(path),"never replace missing settings");
            File.WriteAllText(path,original);
            w._nextLiveSync=0;
            w.SyncLiveProfile(false);
            Check(w._theme=="pink" && w._boardPage!.HasMusic && w._page==1,"restore as soon as readable");
            Check(File.ReadAllText(path)==original,"no settings write on reload");
            w.CheckDraft(folder);
            Check(File.ReadAllText(path)==original,"editor is isolated");
            Console.WriteLine($"PASS {_checks} live simulator checks");
        }
        finally { w.Close(); }
    }
}
#endif
