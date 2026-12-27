#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    internal void CheckPanelTone(string folder)
    {
        if (!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("An unused test profile is required.");
        Directory.CreateDirectory(folder);
        AppSettings.Ambient = new AmbientPlan { Windowed = false };
        AppSettings.Theme = "butter";
        AppSettings.Language = "zh";
        var panel = new PanelMonitor("demo", "One", "1920 × 462", 0, 1440, 1920, 462, 96, 96, false);
        var other = panel with { Uuid = "Two" };
        var primary = panel with { Primary = true };
        var warm = new PanelTone(25, 0);
        _panelTarget = panel;
        RefreshPanelTone();
        Check(StageView.Effect == null, "no shader on unchanged display");
        Check(!AppSettings.SaveTone(primary, warm), "no profile on primary");
        Check(AppSettings.SaveTone(other, new PanelTone(-105, 999)), "save second screen");
        Check(AppSettings.ToneFor(other) == new PanelTone(-100, 100), "clamp tone");
        Check(AppSettings.ToneFor(panel) == default, "profile isolation");

        static RenderTargetBitmap Render(FrameworkElement view, int w, int h)
        {
            view.Measure(new Size(w,h));
            view.Arrange(new Rect(0,0,w,h));
            view.UpdateLayout();
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(view);
            return bmp;
        }
        static Color Pixel(BitmapSource image, int x, int y)
        {
            var buffer = new byte[4];
            image.CopyPixels(new Int32Rect(x, y, 1, 1), buffer, 4, 0);
            return Color.FromArgb(buffer[3], buffer[2], buffer[1], buffer[0]);
        }
        static Color Sample(PanelTone tone, Color input)
        {
            var view = new Border { Background = new SolidColorBrush(input), Effect = PanelToneEffect.Create(tone) };
            return Pixel(Render(view, 80, 80), 40, 40);
        }
        foreach (var tone in new[] { default, warm, new PanelTone(-100,0), new PanelTone(0,100),
                                      new PanelTone(0,-100), new PanelTone(100,100) })
        {
            var white = Sample(tone, Colors.White);
            var gain = tone.Gain;
            Check(Math.Abs(white.R - 255*gain.X) < 2 && Math.Abs(white.G - 255*gain.Y) < 2
                && Math.Abs(white.B - 255*gain.Z) < 2, $"RGB multiplier {tone}: got {white}");
            Check(Sample(tone, Colors.Black)==Colors.Black, "no light added in shadows");
            Check(Sample(tone, Color.FromArgb(128, 30, 80, 210)).A == 128, "preserve alpha");
        }
        var settings = new SettingsWindow(this);
        var panes = new SettingsPanes(new SkBuilder(SettingsTheme.For("butter"), () => {}), settings);
        var ui = panes.BuildPanelTone(panel);
        RenderTargetBitmap Capture(string name, int width = 824)
        {
            // Flush nested visibility changes before reading DesiredSize.
            // A detached WPF tree can still report its collapsed height here.
            ui.UpdateLayout();
            ui.Measure(new Size(width, double.PositiveInfinity));
            var image = Render(ui, width, (int)Math.Ceiling(ui.DesiredSize.Height));
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            enc.Save(file);
            return image;
        }
        void Click(string label)
        {
            var button = Descendants(ui).OfType<Button>().Single(b => AutomationProperties.GetName(b) == label);
            Check(button.IsEnabled, "enabled " + label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Border Reference() => Descendants(ui).OfType<Border>().Single(b =>
            AutomationProperties.GetName(b) == Sk.L("主屏原色对照卡", "Unadjusted reference chart"));
        Point[] SliderPositions() => Descendants(ui).OfType<SkSlider>()
            .Select(s => s.TransformToAncestor(ui).Transform(new Point())).ToArray();
        void CheckReference(BitmapSource image)
        {
            var reference = Reference();
            var panelChart = (Border)_toneChart!;
            var original = (UniformGrid)reference.Child;
            var adjusted = (UniformGrid)panelChart.Child;
            Check(reference.Visibility == Visibility.Visible && reference.ActualWidth >= image.PixelWidth - 42
                && reference.ActualHeight >= 180, "expanded reference spans the settings pane");
            Check(original.Columns == 8 && original.Rows == 2 && original.Children.Count == 16
                && adjusted.Columns == 8 && adjusted.Rows == 2 && adjusted.Children.Count == 16,
                "two charts have the same 8 by 2 arrangement");
            var center = reference.TransformToAncestor(ui)
                .Transform(new Point(reference.ActualWidth / 2, reference.ActualHeight / 2));
            Check(center.Y + reference.ActualHeight / 2 <= image.PixelHeight, "chart visible in full");
            Check(Pixel(image, (int)center.X, (int)center.Y) == ((SolidColorBrush)panelChart.Background).Color,
                "opaque neutral surround matches panel");
            for (int i = 0; i < 16; i++)
            {
                var patch = (Border)original.Children[i];
                var target = (Border)adjusted.Children[i];
                var point = patch.TransformToAncestor(ui)
                    .Transform(new Point(patch.ActualWidth / 2, patch.ActualHeight / 2));
                Check(Pixel(image, (int)point.X, (int)point.Y) == ((SolidColorBrush)target.Background).Color,
                    $"reference patch {i} stays uncorrected");
            }
        }
        Capture("tone-default");
        Check(Reference().Visibility == Visibility.Collapsed, "large reference starts closed");
        var sliderPositions = SliderPositions();
        Click("自定义");
        Check(_toneChart != null && StageView.Effect == null && AppSettings.ToneFor(panel) == default,
            "first custom click opens the chart without a fixed preset");
        Click("收起色卡");
        var firstSlider = Descendants(ui).OfType<SkSlider>().First();
        firstSlider.SetFromX(10 + (firstSlider.ActualWidth - 20) * .625);
        firstSlider.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0)
            { RoutedEvent = LostMouseCaptureEvent });
        Check(StageView.Effect is PanelToneEffect && AppSettings.ToneFor(panel) == warm, "user selected warmth");
        Check(ui.Effect == null, "reference is not tinted");
        Capture("tone-warm");
        Click("显示色卡");
        Check(_toneChart != null && Root.Children.Contains(_toneChart), "test chart in panel");
        CheckReference(Capture("tone-reference"));
        Check(SliderPositions().SequenceEqual(sliderPositions), "opening charts keeps sliders in place");
        Click("看原色 3 秒");
        Check(StageView.Effect == null && AppSettings.ToneFor(panel) == warm, "non-persistent comparison");
        var frame = new DispatcherFrame();
        var end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.3) };
        end.Tick += (_, _) => { end.Stop(); frame.Continue = false; };
        end.Start();
        Dispatcher.PushFrame(frame);
        Check(StageView.Effect is PanelToneEffect && _toneChart != null, "automatic return");
        Click("收起色卡");
        Check(_toneChart == null && Reference().Visibility == Visibility.Collapsed, "dismiss both charts");
        Click("显示色卡");
        var sliders = Descendants(ui).OfType<SkSlider>().ToList();
        Check(sliders.Count == 2, "two tone controls");
        for (int index=0; index<2; index++)
        {
            var slider=sliders[index];
            slider.SetFromX(10 + (slider.ActualWidth - 20) * (index==0 ? .70 : .45));
            Check(slider.Value == (index==0 ? 40 : -10), "continuous position");
            slider.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0)
                { RoutedEvent = LostMouseCaptureEvent });
        }
        Check(AppSettings.ToneFor(panel) == new PanelTone(40,-10), "interaction committed");
        CheckReference(Capture("tone-adjusted"));
        Check(SliderPositions().SequenceEqual(sliderPositions), "adjusting both sliders does not shift them");
        AppSettings.Load();
        Check(AppSettings.ToneFor(panel with { Uuid="ONE" }) == new PanelTone(40,-10), "load and match");
        Check(AppSettings.ToneFor(other) == new PanelTone(-100,100), "second profile preserved");
        Check(AppSettings.ToneFor(primary) == default && AppSettings.ToneFor(null) == default, "primary protection");
        _panelTarget = primary;
        RefreshPanelTone();
        Check(_toneChart == null && StageView.Effect == null && !PreviewPanelTone(panel, warm, true),
              "hotplug stops chart and old callbacks");
        _panelTarget = panel;
        AppSettings.Ambient.Windowed = true;
        RefreshPanelTone();
        Check(StageView.Effect == null, "window mode bypass");
        AppSettings.Ambient.Windowed = false;
        RefreshPanelTone();
        Check(StageView.Effect is PanelToneEffect, "restored display profile");
        Click("收起色卡");
        Click("恢复原色");
        Click("恢复原色");
        AppSettings.Load();
        Check(StageView.Effect == null && AppSettings.ToneFor(panel) == default, "reset and reload");
        Check(AppSettings.ToneFor(other) == new PanelTone(-100,100), "reset one profile only");
        AppSettings.Language = "en";
        ui = new SettingsPanes(new SkBuilder(SettingsTheme.For("pink"), () => { }), settings).BuildPanelTone(panel);
        Capture("tone-default-en", 680);
        sliderPositions = SliderPositions();
        Click("Custom");
        Check(AppSettings.ToneFor(panel) == new PanelTone(40,-10) && StageView.Effect is PanelToneEffect,
            "custom restores both values after repeated reset and reload");
        Check(AppSettings.CustomToneFor(other) == new PanelTone(-100,100) &&
            AppSettings.CustomToneFor(primary) == default, "custom is isolated per display");
        AppSettings.Load();
        Check(AppSettings.ToneFor(panel) == new PanelTone(40,-10), "custom remains active after reload");
        Click("Show chart");
        CheckReference(Capture("tone-reference-en", 680));
        Check(SliderPositions().SequenceEqual(sliderPositions), "stable controls in narrow English layout");
        Click("Original · 3s");
        ((FrameworkElement)Reference().Parent).RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        Check(_toneChart == null && StageView.Effect is PanelToneEffect, "leaving closes chart and restores saved tone");
        Console.WriteLine($"PASS {_checks} panel color checks");
    }
}
#endif
