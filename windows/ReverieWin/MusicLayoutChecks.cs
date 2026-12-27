#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    // Exercise the single-row transport separately. The normal ultrawide music
    // page has two rows and never exercised the clipped mixed preset.
    internal void CheckMusicLayout(string folder)
    {
        Directory.CreateDirectory(folder);
        AppSettings.Theme = _theme = "pink";
        AppSettings.Language = "zh";
        ApplyTheme();
        _studioFixture = _playing = true;
        _lyrics = StudioLyrics();
        _lyricIdx = 2;
        foreach (var (width,height) in new[] { (1920,462), (1920,480), (480,1920), (2304,528), (2560,720), (1920,1080),
                     (800,600), (720,720), (480,800), (1080,1920) })
        foreach (var preset in new[] { BoardPreset.allInOne, BoardPreset.auto })
        foreach (bool preview in new[] { true, false })
        {
            var canvas = BoardCanvas.FromScreen(width,height);
            var layout = BoardLayout.Official(preset,canvas.Profile);
            var page = layout.Pages.First();
            var widget = page.Widgets.Single(w=>w.Kind == WidgetKind.musicControls);
            var engine = new MagneticGridEngine(layout.Grid,canvas.Width,canvas.Height);
            var frame = engine.WidgetFrame(widget);
            var label = $"{width}x{height} {preset} {(preview ? "studio" : "panel")}";
            var palette = Palette.For(_theme).ForMusic;
            var panel = preview ? RenderStudioWidget(widget,frame,page,engine,canvas,true)
                : Bd2BuildWidget(widget,frame,palette,new BdCtx { Page=page,Engine=engine,Canvas=canvas,P=palette });
            double zoom = (preview ? 987 : width) / canvas.Width;
            var size = new Size(frame.Width*zoom,frame.Height*zoom);
            var view = new Viewbox { Child=panel, Width=size.Width, Height=size.Height, Stretch=Stretch.Fill };
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            var parts = Descendants(panel).OfType<FrameworkElement>().ToArray();
            var buttons = parts.OfType<Border>().Where(b=>b.Cursor == Cursors.Hand && b.Width == b.Height).ToArray();
            Rect Bounds(FrameworkElement part) => part.TransformToAncestor(view).TransformBounds(new Rect(part.RenderSize));
            if (preset == BoardPreset.allInOne && preview)
            {
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width*2),(int)Math.Ceiling(size.Height*2),
                    192,192,PixelFormats.Pbgra32);
                var surface = new DrawingVisual();
                using (var dc = surface.RenderOpen())
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(255,246,249)),null,new Rect(size));
                bitmap.Render(surface);
                bitmap.Render(view);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(folder,$"mixed-{width}x{height}.png"));
                encoder.Save(file);
            }
            var area = new Rect(size);
            area.Inflate(.5,.5);
            Check(buttons.Length == 4 && buttons.All(b=>b.ActualHeight >= 25 && area.Contains(Bounds(b))),
                $"{label} all four buttons fully visible: {string.Join(" / ",buttons.Select(Bounds))}, frame {size}");
            foreach (var button in buttons)
            {
                var box = Bounds(button);
                // InputHitTest requires a shown window. Check hit geometry in
                // the detached tree without issuing any real media commands.
                var hit = VisualTreeHelper.HitTest(view,new Point(box.X + box.Width/2, box.Bottom - box.Height*.1))?.VisualHit;
                Check(button.IsHitTestVisible && hit != null && (hit == button || button.IsAncestorOf(hit)),
                    $"{label} lower part of button responds");
            }
            var labels = parts.OfType<TextBlock>().Where(t=>t.Text.Length>0).ToArray();
            Check(labels.All(t=>area.Contains(Bounds(t))), $"{label} clock, title and times fit");
            var scrub = parts.OfType<Grid>().SingleOrDefault(g=>g.Cursor==Cursors.Hand);
            if (frame.Height >= 185 || frame.Width >= 520)
                Check(scrub != null && area.Contains(Bounds(scrub)) && Bounds(scrub).Bottom < buttons.Min(b=>Bounds(b).Top),
                    $"{label} scrubber above buttons");
            _boardTickers.Clear();
        }
        Console.WriteLine($"PASS {_checks} music layout checks");
    }
}
#endif
