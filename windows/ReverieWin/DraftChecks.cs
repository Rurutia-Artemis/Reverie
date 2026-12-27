#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;
namespace ReverieWin;

public partial class MainWindow
{
    private void CheckDraft(string folder)
    {
        var start=_boardSettings!.Clone();
        var seek=new SeekPreview();
        seek.Begin(TimeSpan.FromSeconds(100));seek.Move(33,100);
        var dispatch=new SeekDispatch();
        int firstRequest=seek.Release(2000,dispatch);
        dispatch.MarkSent(2030);
        seek.Observe(TimeSpan.FromSeconds(33),2040,2029);
        Check(seek.Active && seek.LastResult==SeekResult.None,"ignore stale seek during health checks");
        seek.Observe(TimeSpan.FromSeconds(33),2250,2040);
        Check(!seek.Active && seek.LastResult==SeekResult.Confirmed && seek.ResponseMs==250,"age is measured until confirmation");
        seek.Begin(TimeSpan.FromSeconds(100));seek.Move(50,100);
        seek.Release(3000);seek.Failed(firstRequest);
        Check(seek.Active,"stale rejection ignored");
        seek.Observe(null,8000);
        Check(seek.LastResult==SeekResult.TimedOut,"timeout reported correctly");
        seek.Begin(TimeSpan.FromSeconds(100));seek.Failed(seek.Release(9000));
        Check(seek.LastResult==SeekResult.Rejected,"failed seek distinguished");
        var main=new PanelMonitor("desktop","main","Main",0,0,1920,1080,96,96,true);
        var bar=new PanelMonitor("usb","bar","USB",0,1080,1920,462,96,96,false);
        Check(!RememberedPanelPresent([main,bar],"main") && !RememberedPanelPresent([main,bar],"usb"),"ignore primary and recycled adapter names");
        Check(RememberedPanelPresent([main,bar],"BAR") && !RememberedPanelPresent([main],"bar") &&
            !RememberedPanelPresent([main,bar],""),"reconnect only to stable saved ID");
        BeginDraft();
        try
        {
            var d=_draftPanel!;
            Check(d!=null && _boardPage!.HasMusic && _draftOverlay?.Children.Count>0,"live editing uses actual music grid");
            var id=_boardPage!.Id;
            var page=d!.Current.EditLayout(d.Profile).Pages.First(p=>p.Id==id);
            var first=page.Widgets.First(w=>w.Slot.ColSpan>=2);
            var edited=d.Change(id,first.Id,-1,0,ResizeAxis.Horizontal,false);
            Check(edited!=null && d.Set(edited) && d.Dirty,"resize a widget");
            Check(d.Current.EditLayout(d.Profile).Pages.Single(p=>p.Id==id).Widgets.Single(w=>w.Id==first.Id).Slot.ColSpan==
                first.Slot.ColSpan-1,"shrink by a single column");
            RefreshDraft();
            var shifted=d.Change(id,first.Id,1,0,null,false);
            Check(shifted!=null && d.Set(shifted),"shift into free space");
            RefreshDraft();
            Check(d.SaveSlot(0),"save work layout");
            var after=d.Current.Clone();
            var before=d.Baseline;
            Check(!before.Same(after) && before.Same(start),"baseline untouched");
            DraftStep(false);DraftStep(false);
            Check(!d.Dirty && d.CanRedo,"undo drag and resize");
            DraftStep(true);
            Check(d.Current.Same(edited),"redo resize");
            Check(d.LoadSlot(0) && d.Current.Same(after),"recall local layout");
            Check(!d.LoadSlot(1) && d.Current.Same(after),"empty slot does not replace");
            File.WriteAllText(d.Slot(2),"{");
            Check(!d.LoadSlot(2) && d.Current.Same(after),"malformed slot does not replace");
            RefreshDraft();
            var doc=new StudioTransfer(1920,462,id,after.Code()!,StudioTransfer.Revision());
            doc.Publish();
            Check(StudioTransfer.Take()==doc && StudioTransfer.Take()==null,"consume a draft exactly once");
            Check(SettingsWindow.CheckDraftImport(doc,after),"import to workbench as an unsaved change");
            var pair=CaptureDraftPair();
            Check(pair!=null && pair.Value.Before.PixelWidth==1920 && pair.Value.After.PixelHeight==462 &&
                _draftOverlay!=null && !_comparingDraft && _boardPage?.Id==id,"compare then restore editor");
            var a=new byte[1920*462*4];var b=new byte[a.Length];
            pair!.Value.Before.CopyPixels(a,1920*4,0);pair.Value.After.CopyPixels(b,1920*4,0);
            Check(!a.AsSpan().SequenceEqual(b),"before and after are different renderings");
            UpdateLayout();
            var ui=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
            ui.Render((Visual)Content);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(ui));
            using(var file=File.Create(Path.Combine(folder,"editor.png")))png.Save(file);
            for(int i=0;i<8;i++)RefreshDraft();
            Check(Root.Children.OfType<System.Windows.Controls.Canvas>().Count(c=>System.Windows.Controls.Panel.GetZIndex(c)==1000)==1,
                "only one editing layer");
            _manualUntil=DateTime.MinValue;
            for(int i=0;i<40;i++)RotateTick(null,EventArgs.Empty);
            Check(_boardPage?.Id==id,"editing does not rotate");
            d.Set(start);
            EndDraft();
            Check(_draftPanel==null && _draftOverlay==null && _boardSettings!.Same(start),"exit leaves saved layout");
        }
        finally {_draftPanel=null;ClearDraftOverlay();}
    }
}

public partial class SettingsWindow
{
    internal static bool CheckDraftImport(StudioTransfer item,BoardSettings expected)
    {
        var host=new MainWindow(offline:true);
        host.PrepareSettingsTest();
        var settings=new SettingsWindow(host);
        try
        {
            settings._pane=SettingsPane.Studio;
            AppSettings.Simulation=false;
            return settings.ReceiveDraft(item) && settings._studioDraft!.Same(expected) &&
                settings._studioUndo.Count==1 && !StudioApplied().Same(expected);
        }
        finally
        {
            AppSettings.Simulation=true;
            settings.Close();
            host.Close();
        }
    }
}
#endif
