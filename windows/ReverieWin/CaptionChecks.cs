#if CALIBRATION
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

public partial class SettingsWindow
{
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendCaptionMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    internal static void CheckCaption(MainWindow host, string folder)
    {
        if (!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("Test settings required");
        Directory.CreateDirectory(folder);
        host.PrepareSettingsTest();
        Application.Current.MainWindow = host;
        AppSettings.Language = "zh";
        AppSettings.Theme = "pink";
        AppSettings.GlowFinish = "aurora";
        var w = new SettingsWindow { ShowActivated=false, ShowInTaskbar=false, Opacity=0 };
        w._pane = SettingsPane.Appearance;
        w.RebuildAll();
        Calibration.PrepareOffscreen(w);
        w.Show();
        try
        {
            if (SystemParameters.HighContrast)
            {
                if (w.Content is ThemedFrame) throw new InvalidOperationException("Expected system caption");
                return;
            }
            var root = (ThemedFrame)w.Content;
            var hwnd = new WindowInteropHelper(w).Handle;
            void Flush()
            {
                w.Dispatcher.Invoke(()=>{},DispatcherPriority.ContextIdle);
                w.UpdateLayout();
            }
            Button Find(string name) => MainWindow.Descendants(root).OfType<Button>()
                .Single(b=>AutomationProperties.GetName(b)==name);
            void Click(string name)
            {
                Find(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Flush();
            }
            void Require(bool ok, string what)
            {
                if (!ok) throw new InvalidOperationException(what);
            }
            void Hit(double x,double y, int expected)
            {
                var p = root.PointToScreen(new Point(x,y));
                int xy = ((int)p.X & 65535) | ((int)p.Y << 16);
                var result = SendCaptionMessage(hwnd,0x84,0,xy);
                Require(result==expected,$"Caption hit {x},{y} returned {result}, expected {expected}");
            }
            void PressMax(bool releaseInside)
            {
                var screen = root.PointToScreen(new Point(root.ActualWidth-69, 16));
                var origin = w.PointToScreen(default);
                static int Pack(double x,double y) => ((int)x & 65535) | ((int)y << 16);
                SendCaptionMessage(hwnd,0xA1,9,Pack(screen.X,screen.Y));
                SendCaptionMessage(hwnd,0x202,0,releaseInside ? Pack(screen.X-origin.X,screen.Y-origin.Y) : Pack(100,150));
                Flush();
            }
            void Draw(string name)
            {
                Flush();
                Require(w.Card.Background==Brushes.Transparent && root.Background!=null,"Duplicate background");
                var dpi=VisualTreeHelper.GetDpi(root);
                int width=(int)Math.Round(root.ActualWidth*dpi.DpiScaleX);
                int height=(int)Math.Round(root.ActualHeight*dpi.DpiScaleY);
                var frame=new RenderTargetBitmap(width,height,dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
                frame.Render(root);
                var enc=new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(frame));
                using var file=File.Create(Path.Combine(folder,"caption-"+name+".png"));
                enc.Save(file);
                Console.WriteLine($"{name} at {root.PointToScreen(new Point())} {width}x{height}");
            }
            Draw("pink");
            double right=root.ActualWidth;
            Hit(170,15,2); // drag area
            Hit(170,1,12); // top resize border
            Hit(20,16,3); // icon
            Hit(right-69,15,9); // Windows snap
            Hit(right-23,15,1); // WPF close
            Hit(right-115,15,1); // WPF minimize
            AppSettings.Theme="night";
            w.RebuildAll();
            Draw("night");
            AppSettings.GlowStrength=0;
            w.ApplyWindowGlow();
            Require(root.Background is SolidColorBrush && w.Card.Background==Brushes.Transparent,"Solid caption");
            AppSettings.GlowStrength=.82;
            w.ApplyWindowGlow();
            PressMax(false);
            Require(w.WindowState==WindowState.Normal,"Drag outside must cancel maximize");
            PressMax(true);
            Require(w.WindowState==WindowState.Maximized,"Maximize");
            Draw("max");
            var area=System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
            var origin=root.PointToScreen(new Point());
            var end=root.PointToScreen(new Point(root.ActualWidth,root.ActualHeight));
            Require(origin.X>=area.Left-1 && origin.Y>=area.Top-1 && end.X<=area.Right+1 && end.Y<=area.Bottom+1,
                "Caption should stay within maximized work area");
            Hit(root.ActualWidth-69,15,9);
            PressMax(true);
            Require(w.WindowState==WindowState.Normal,"Restore");
            Click("最小化");
            Require(w.WindowState==WindowState.Minimized,"Minimize");
            w.WindowState=WindowState.Normal;
            Flush();
            Click("关闭");
            Require(!w.IsVisible,"Close");
            Console.WriteLine("PASS shared surface, title controls, hit targets and window states");
        }
        finally { if (w.IsVisible) w.Close(); }
    }
}
#endif
