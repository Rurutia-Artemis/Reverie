#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

public partial class SettingsWindow
{
    internal static void CheckTransparency(MainWindow host,string folder)
    {
        if (!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("Test settings required");
        Directory.CreateDirectory(folder);
        AppSettings.Theme="pink";
        AppSettings.Language="zh";
        AppSettings.GlowFinish="aurora";
        host.PrepareSettingsTest();
        Application.Current.MainWindow=host;
        const BoardProfile profile=BoardProfile.ultrawide;
        var window=new SettingsWindow(host);
        var card=window.FullStudio(WindowsPages.MeterId,true);
        int passed=0;
        void Check(bool ok,string test)
        {
            if(!ok)throw new InvalidOperationException(test);
            passed++;
        }
        void Layout(int width=1160, int height=760)
        {
            card.Measure(new Size(width,height));
            card.Arrange(new Rect(0,0,width,height));
            card.UpdateLayout();
        }
        void Capture(string name)
        {
            Layout();
            var bmp=new RenderTargetBitmap(1160,760,96,96,PixelFormats.Pbgra32);
            bmp.Render(card);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var stream=File.Create(Path.Combine(folder,name+".png"));
            png.Save(stream);
        }
        IEnumerable<T> Find<T>()=>MainWindow.Descendants(card).OfType<T>();
        SkSlider Slider(string name)=>Find<SkSlider>().Single(s=>AutomationProperties.GetName(s)==name);
        void Drag(string name,int value,Action? during=null)
        {
            Layout();
            var slider=Slider(name);
            Check(slider.ActualWidth>60,"usable slider "+name);
            slider.SetFromX(10+(slider.ActualWidth-20)*.15);
            slider.SetFromX(10+(slider.ActualWidth-20)*value/100);
            Check(ReferenceEquals(slider,Slider(name)) && slider.Value==value,"same slider throughout drag");
            during?.Invoke();
            slider.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=LostMouseCaptureEvent});
            Layout();
        }
        BoardWidget Budget()=>window._studioDraft!.EditLayout(profile).Pages.Single(p=>p.Id==WindowsPages.MeterId)
            .Widgets.Single(w=>w.Kind==WidgetKind.dshBudget);
        Grid Container()=>Find<Grid>().Single(g=>g.Tag is BoardWidget w && w.Kind==WidgetKind.dshBudget);
        Layout();
        Check(Budget().Config.CardOpacity==1 && Budget().Config.TileOpacity==1,"legacy layout opacity");
        var layer=(Grid)((Viewbox)Container().Children[0]).Child;
        Drag("底板透明度",72,()=>
        {
            Check(layer.Children[0].Opacity==.28 && layer.Children[1].Opacity==1 && layer.Opacity==1,"text stays opaque");
            Check(window._studioUndo.Count==0 && Budget().Config.CardTransparency==0,"no draft churn");
        });
        Check(window._studioUndo.Count==1 && Budget().Config.CardTransparency==72,"one drag one undo");
        Drag("整块透明度",20);
        Check(Budget().Config.Transparency==20 && Budget().Config.CardTransparency==72,"independent layers");
        Capture("tile-transparency");
        var saved=window._studioDraft!.Clone();
        Check(BoardDocument.ParseShareCode(saved.Code()!)?.Same(saved)==true,"share code round trip");
        window.StudioUndo(); Layout();
        Check(Budget().Config is {CardTransparency:72, Transparency:0},"undo");
        window.StudioRedo(); Layout();
        Check(window._studioDraft.Same(saved),"redo");
        Drag("积木盒透明度",65);
        Capture("box-transparency");
        Check(window._studioDraft.Same(saved) && BoardDocument.Restore()==null,"box independent from board");
        Check(BoardDocument.Save(saved),"apply draft");
        AppSettings.WidgetBoxTransparency=0;
        AppSettings.Load();
        Check(AppSettings.WidgetBoxTransparency==65 && BoardDocument.Restore()?.Same(saved)==true,"reload both");
        window._studioSelected=WindowsPages.Meter(profile).Widgets.Single(w=>w.Kind==WidgetKind.dshAccount).Id;
        window.RebuildAll();
        Drag("底板透明度",100,()=>
        {
            var panel=Find<PanelSurface>().Single(p=>p.Tag!=null);
            Check(panel.OpacityMask is LinearGradientBrush m && m.GradientStops[0].Color.A==0 &&
                m.GradientStops[1].Color.A==255,"shared bottom unchanged");
        });
        window._studioSelected=Budget().Id;
        window.RebuildAll();
        Drag("整块透明度",100);
        var hidden=((Viewbox)Container().Children[0]).Child;
        Check(!hidden.IsHitTestVisible && hidden.Opacity==0 && Container().IsHitTestVisible,"no invisible controls");
        Find<Button>().Single(x=>AutomationProperties.GetName(x)=="重置透明度").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Budget().Config is {CardTransparency:0,Transparency:0},"reset both");
        AppSettings.Language="en";
        window.RebuildAll();
        Layout(990,665);
        Check(Slider("Card transparency").ActualWidth>60 && Slider("Tile transparency").ActualWidth>60,"compact English");
        var damaged=new WidgetConfig {Transparency=-7,CardTransparency=107};
        Check(damaged is {Transparency:0,CardTransparency:100},"clamp invalid percent");
        var pets=WindowsPages.Pets(profile,false,false);
        pets.Widgets[2].Config.CardTransparency=42;
        var layout=WindowsPages.DefaultLayout(BoardPreset.auto,profile);
        layout.Pages[layout.Pages.FindIndex(p=>p.Id==WindowsPages.CooId)]=pets;
        var board=new BoardSettings();
        board.Save(layout,profile);
        WindowsPages.DetectedDragon=true;
        var duo=board.EditLayout(profile).Pages.Single(p=>p.Id==WindowsPages.CooId);
        Check(duo.Widgets.Any(w=>w.Kind==WidgetKind.cooDragon) &&
            duo.Widgets.Single(w=>w.Kind==WidgetKind.cooWhale).Config.CardTransparency==42,"adaptive Coo card");
        window.Close();
        Console.WriteLine($"PASS {passed} transparency checks");
    }
}
#endif
