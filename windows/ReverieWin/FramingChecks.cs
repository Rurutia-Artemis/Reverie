#if CALIBRATION
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    private void CheckClockShading(BoardCanvas canvas)
    {
        // Sample actual composited alpha over a transparent surface. Probe just
        // outside the digits so the test is independent of the time and font.
        var plan=new AmbientPlan{Style="behind"};
        var clock=new AmbientClock(plan,canvas,Colors.Black);
        var size=new Size(canvas.Width,canvas.Height);
        clock.Measure(size);
        clock.Arrange(new Rect(size));
        int w=(int)size.Width,h=(int)size.Height;
        RenderTargetBitmap Draw(double x,double y=.5)
        {
            plan.ClockX=x; plan.ClockY=y;
            clock.Place();
            clock.UpdateLayout();
            var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            bmp.Render(clock);
            return bmp;
        }
        static int Alpha(RenderTargetBitmap bmp,int x,int y)
        {
            var pixel=new byte[4];
            bmp.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
            return pixel[3];
        }
        var left=Draw(0);
        var right=Draw(1);
        Check(Alpha(left,1,1)>170 && Alpha(left,w-2,1)==0 &&
            Alpha(right,w-2,1)>170 && Alpha(right,1,1)==0,"edge fades stay on their own sides");
        var midway=Draw(.14);
        Check(Math.Abs(2*Alpha(midway,1,1)-Alpha(left,1,1))<4,"edge fades gradually during a drag");
        var centre=Draw(.5);
        int probe=(int)(clock.Bounds.Left-clock.Bounds.Width*.08);
        Check(Alpha(centre,w/2,1)<3 && Alpha(centre,w/2,h-2)<3 &&
            Alpha(centre,1,h/2)==0 && Alpha(centre,w-2,h/2)==0,"centred clock leaves wallpaper margins clear");
        Check(Alpha(centre,probe,h/2) is >15 and <78,"soft local shading near digits");
        var top=Draw(.5,0);
        var bottom=Draw(.5,1);
        Check(Alpha(top,probe,h/4)>Alpha(bottom,probe,h/4)+10,"shading follows vertical movement");
        var middleLeft=Draw(.34);
        var middleRight=Draw(.66);
        Check(Alpha(middleLeft,(int)(w*.34),2)<4 && Alpha(middleRight,(int)(w*.66),2)<4,
            "no full-height stripe off centre");
    }

    internal void CheckFraming(string folder)
    {
        if (!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("Framing requires an unused calibration profile");
        string sample = Path.Combine(Directory.CreateDirectory(folder).FullName, $"focus-{Guid.NewGuid():N}.png");
        var app = Application.Current;
        var previous = (app.MainWindow, AppSettings.Ambient, AppSettings.Language, AppSettings.NeedsSetup);
        SettingsWindow? settings = null;
        try
        {
            // Every row encodes its own coordinate in green. Red and blue identify
            // our fixture while the async decoder is still showing the default lake.
            var rows = new byte[256 * 256 * 3];
            for (int i = 0; i < rows.Length; i += 3)
            {
                rows[i] = 239;
                rows[i+1] = (byte)(i / (256 * 3));
                rows[i+2] = 17;
            }
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(256, 256, 96, 96, PixelFormats.Rgb24,
                null, rows, 256 * 3)));
            using (var file = new FileStream(sample, FileMode.CreateNew, FileAccess.Write)) png.Save(file);

            AppSettings.Language = "zh";
            AppSettings.Ambient = new AmbientPlan
            {
                Enabled = true, Windowed = true, Source = "local", FileName = sample, Focus = .5, Style = "behind"
            };
            settings = new SettingsWindow(this)
            {
                ShowActivated = false, ShowInTaskbar = false, Opacity = 0, IsHitTestVisible = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000
            };
            var card = settings.DetachedSettings();
            Calibration.PrepareOffscreen(settings);
            settings.Show(); // AmbientSurface decodes only when its visual tree is loaded.
            void Layout()
            {
                settings.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                settings.UpdateLayout();
            }
            void Click(string caption)
            {
                Layout();
                var button = Descendants(card).OfType<Button>()
                    .Single(b => AutomationProperties.GetName(b) == caption);
                Check(button.IsEnabled, "enabled " + caption);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
            }
            SkSlider Slider() => Descendants(card).OfType<SkSlider>().Single();
            void Verify(double focus)
            {
                Layout();
                Check(Math.Abs(Slider().Value - focus) < .001, $"framing knob at {focus}");
                var surface = Descendants(card).OfType<AmbientSurface>().Single();
                int w = (int)surface.ActualWidth, h = (int)surface.ActualHeight;
                Check(w > h && h > 0 && surface.IsLoaded, "wide local wallpaper preview");
                var timer = Stopwatch.StartNew();
                var pixel = new byte[4];
                do
                {
                    Layout();
                    if (surface.FellBack || timer.ElapsedMilliseconds > 5000)
                        throw new InvalidOperationException($"Local preview did not load at {focus}");
                    var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(surface);
                    bitmap.CopyPixels(new Int32Rect(w/2, h/2, 1, 1), pixel, 4, 0);
                    if (Math.Abs(pixel[2]-239) <= 2 && Math.Abs(pixel[0]-17) <= 2) break;
                    System.Threading.Thread.Sleep(10);
                } while (true);
                // Independent of AmbientSurface.Crop. A square filling a wide
                // preview has exactly (width - height) rows available to pan.
                double expected = 255 * (focus * (w-h) + h*.5) / w;
                Check(Math.Abs(pixel[1]-expected) <= 3,
                    $"framing {focus} displayed row {pixel[1]}, expected {expected:0.0}");
            }

            Click("壁纸与轮播");
            bool Selected(string label)=>Descendants(card).OfType<Button>()
                .Single(b=>AutomationProperties.GetName(b)==label).Content is Grid;
            Check(Selected("保留两页"),"both pages are kept without promising rotation during idle hold");
            Verify(.5);
            // Force overflow independently of the host monitor's size and DPI.
            var viewport = Descendants(card).OfType<ScrollViewer>().Single(s => Descendants(s).Contains(Slider()));
            viewport.MaxHeight = 200;
            Layout();
            Check(viewport.ScrollableHeight > 0 && viewport.ComputedVerticalScrollBarVisibility == Visibility.Collapsed
                && viewport.PanningMode == PanningMode.VerticalFirst, "touch scrolling without a visible scrollbar");
            viewport.ScrollToTop();
            Layout();
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                { RoutedEvent = Mouse.MouseWheelEvent };
            viewport.RaiseEvent(wheel);
            Layout();
            Check(wheel.Handled && (SystemParameters.WheelScrollLines == 0 || viewport.VerticalOffset > 0),
                "wheel still scrolls a frameless viewport");
            viewport.ScrollToBottom();
            Layout();
            Check(viewport.VerticalOffset == viewport.ScrollableHeight, "last wallpaper controls remain reachable");
            viewport.ScrollToTop();
            viewport.ClearValue(FrameworkElement.MaxHeightProperty);
            Layout();
            foreach (double focus in new[] { 0, .25, .5, .75, 1, .5, 0, .75 })
            {
                double prior = AppSettings.Ambient.Focus;
                var slider = Slider();
                Check(slider.ActualWidth > 20, "usable framing track");
                slider.SetFromX(10 + focus * (slider.ActualWidth-20));
                Verify(focus);
                if (prior is 0 or 1 && focus is > 0 and < 1)
                {
                    Click("轮播");
                    Click("壁纸");
                    Verify(focus);
                }
                Check(AppSettings.Ambient.Focus == prior, "draft does not apply during drag or tab change");
                Click("应用到屏幕");
                // Force a disk round trip. The default .5 must not mask a failed save.
                AppSettings.Ambient = new AmbientPlan { Focus = -1 };
                AppSettings.Load();
                Check(AppSettings.Ambient.LocalFile == sample && Math.Abs(AppSettings.Ambient.Focus-focus) < .001,
                    $"saved framing {focus}");
                Verify(focus);
            }
            Click("居中");
            Verify(.5);
            Check(Descendants(card).OfType<TextBlock>().Any(t => t.Text == "50%"), "center updates preview caption");
            Click("撤销修改");
            Verify(.75);

            // Route Apply through this offline panel. Its temporary profile has usage disabled.
            app.MainWindow=this;
            Click("带时钟");
            AmbientClock Clock()=>Descendants(card).OfType<AmbientClock>().Single();
            var clock=Clock();
            var initial=clock.Bounds;
            var canvas=BoardCanvas.FromScreen(1920,462);
            CheckClockShading(canvas);
            Check(Math.Abs(initial.Left-canvas.Width*.055)<.001 &&
                Math.Abs(initial.Top+initial.Height/2-canvas.Height/2)<.001, "legacy left-centred clock");
            var media=Descendants(card).OfType<AmbientSurface>().Single();
            clock.MoveTo(new Point(99999,-99999));
            Layout();
            var moved=clock.Bounds;
            Check(moved.Right<canvas.Width && moved.Left>canvas.Width/2 && moved.Top>=0 && moved.Top<initial.Top,
                "clock movement respects upper right edge");
            Check(ReferenceEquals(Clock(),clock) && ReferenceEquals(media,Descendants(card).OfType<AmbientSurface>().Single()) &&
                AppSettings.Ambient is {ClockX:0,ClockY:.5}, "moving the clock preserves player and edits only the draft");
            Click("时钟归位");
            Check(Clock().Bounds==initial,"reset clock without resetting wallpaper framing");
            clock.MoveTo(moved.TopLeft);
            Click("轮播");Click("壁纸");
            Check(Clock().Bounds==moved,"clock position survives navigation");
            Click("应用到屏幕");
            AppSettings.Ambient=new AmbientPlan();
            AppSettings.Load();
            Check(Math.Abs(AppSettings.Ambient.ClockX-1)<.001 && AppSettings.Ambient.ClockY==0 &&
                AppSettings.Ambient.Focus==.75,"clock and crop persist independently");
            Check(AppSettings.Ambient.Order is [AmbientPlan.Clock,AmbientPlan.Music] && Selected("带时钟")
                && _boardPage?.Id==AmbientPlan.Clock && _ambientTime!=null,"apply clock actually displays the clock page");
            var live=new AmbientClock(AppSettings.Ambient,canvas,Colors.Black);
            Check(!live.IsHitTestVisible && live.Bounds==moved,"live clock agrees with preview without capturing input");
            var tile=new AmbientClock(new AmbientPlan{Style="tile",ClockX=1,ClockY=1},canvas,Colors.Black);
            Check(tile.Bounds.Right<canvas.Width*.55 && tile.Bounds.Bottom<canvas.Height,"clock clears the wallpaper tile");
            Check(new AmbientPlan{ClockX=2,ClockY=double.NaN}.Normalized() is {ClockX:1,ClockY:.5},
                "clamp or default damaged clock positions");
            Click("氛围模式");
            Check(Selected("保留两页"),"presets and the mode switch agree");
            Click("仅壁纸");
            Check(Selected("仅壁纸") && !Clock().IsVisible && AppSettings.Ambient.WallpaperSelection==WallpaperPages.Clock,
                "wallpaper only changes the draft until apply");
            Click("轮播");
            Check(!Descendants(card).OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="时钟 上移"),
                "wallpaper only removes the clock from rotation");
            Click("壁纸"); Click("应用到屏幕");
            Check(_boardPage?.Id==AmbientPlan.Wall && _ambientTime==null && _boardLayer?.Children.Count==0,
                "apply removes the live clock immediately");
            AppSettings.Ambient=new AmbientPlan();
            AppSettings.Load();
            Check(AppSettings.Ambient.Order is [AmbientPlan.Wall,AmbientPlan.Music] &&
                AppSettings.Ambient.ClockX==1 && AppSettings.Ambient.Focus==.75,"wallpaper-only reload retains crop and clock position");
            Click("撤销修改");
            Check(Selected("仅壁纸") && !Clock().IsVisible,"reopened editor matches saved wallpaper only");
            Click("带时钟");
            Check(Clock().Bounds==moved,"reenabling a clock restores its original placement");
            Click("保留两页"); Click("应用到屏幕");
            Check(AppSettings.Ambient.WallpaperSelection==WallpaperPages.Both &&
                AppSettings.Ambient.Order.Count==3,"two separate pages remain available");
            Click("安静时钟");
            Check(Selected("两页轮播"),"no Music page means both pages rotate");
            AppSettings.Ambient.Auto=false;
            Click("撤销修改");
            Click("安静时钟");
            Check(Selected("保留两页"),"presets do not silently reactivate rotation");
            Click("氛围模式");
            Click("应用到屏幕");
            Check(!AppSettings.Ambient.Auto && AppSettings.Ambient.IdleWallpaper,
                "preserves manual navigation and idle preference on apply");
            Console.WriteLine($"PASS {_checks} local framing checks");
        }
        finally
        {
            settings?.Close();
            (app.MainWindow, AppSettings.Ambient, AppSettings.Language, AppSettings.NeedsSetup) = previous;
            File.Delete(sample);
        }
    }
}
#endif
