using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ReverieWin;

/// <summary>
/// SwiftUI Panel paints a continuous shape, an inset hairline, and a shadow
/// behind the fill. Applying a WPF Effect to the whole Border also rasterizes
/// its labels, especially apparent at fractional panel scales.
/// </summary>
public sealed class PanelSurface : Border
{
    private static readonly DependencyProperty ShadowProperty = DependencyProperty.Register(
        "Shadow", typeof(DropShadowEffect), typeof(PanelSurface),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public PanelSurface()
    {
        Effect = null;
        BorderThickness = new Thickness(0);
        SetResourceReference(ShadowProperty, "CardShadow");
    }

    // Sample the Gaussian falloff only on the perimeter. Four strips and
    // quarter-circles avoid blurring a second bitmap of the full panel.
    private static readonly GradientStopCollection Falloff = MakeFalloff();
    private static GradientStopCollection MakeFalloff()
    {
        var stops = new GradientStopCollection();
        for (int i = 0; i <= 24; i++)
        {
            double t = i / 24d;
            double z = (t * 86 - 32) / 18;
            double coverage = 1 / (1 + Math.Exp(1.5976 * z + .07056 * z * z * z));
            stops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255 * coverage), 0, 0, 0), t));
        }
        stops.Freeze();
        return stops;
    }

    private static void DrawShadow(DrawingContext dc, double w, double h, DropShadowEffect shadow)
    {
        if (shadow.Opacity <= 0 || Services.AppSettings.CardShadowPercent==0 || w < 64 || h < 64) return;
        double radius = Math.Min(Services.AppSettings.CardRadius, Math.Min(w,h)/2);
        dc.PushOpacity(shadow.Opacity * Services.AppSettings.CardShadowPercent / 100d);
        dc.PushTransform(new TranslateTransform(0, shadow.ShadowDepth));
        double reach = 54+radius;
        for (int i = 0; i < 4; i++)
        {
            dc.PushTransform(new TranslateTransform(i is 1 or 2 ? w-radius : radius, i >= 2 ? h-radius : radius));
            dc.PushTransform(new RotateTransform(i * 90));
            dc.DrawRectangle(new RadialGradientBrush(Falloff)
            {
                Center = new Point(1,1), GradientOrigin = new Point(1,1), RadiusX = 1, RadiusY = 1
            }, null, new Rect(-reach,-reach,reach,reach));
            dc.DrawRectangle(new LinearGradientBrush(Falloff, new Point(0,1), new Point(0,0)), null,
                new Rect(0,-reach,(i % 2 == 0 ? w : h)-2*radius,reach));
            dc.Pop();
            dc.Pop();
        }
        dc.Pop();
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = RenderSize.Width, h = RenderSize.Height;
        if (w < 1 || h < 1) return;
        if (GetValue(ShadowProperty) is DropShadowEffect shadow) DrawShadow(dc, w, h, shadow);

        // Inset the stroke by half a pixel. A longer tangent produces the
        // feathered transition to a straight edge in Apple's continuous corners.
        const double a = .5;
        double b = w-a, d = h-a;
        double r = Math.Min(CornerRadius.TopLeft * Services.AppSettings.CardRadius / 32d * 1.3, Math.Min(w-1,h-1)/2);
        double q = r * .31;
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(a+r,a),true,true);
            g.LineTo(new Point(b-r,a),true,false);
            g.BezierTo(new Point(b-q,a),new Point(b,a+q),new Point(b,a+r),true,true);
            g.LineTo(new Point(b,d-r),true,false);
            g.BezierTo(new Point(b,d-q),new Point(b-q,d),new Point(b-r,d),true,true);
            g.LineTo(new Point(a+r,d),true,false);
            g.BezierTo(new Point(a+q,d),new Point(a,d-q),new Point(a,d-r),true,true);
            g.LineTo(new Point(a,a+r),true,false);
            g.BezierTo(new Point(a,a+q),new Point(a+q,a),new Point(a+r,a),true,true);
        }
        shape.Freeze();
        // Underpaint the translucent stroke so its outer half doesn't pick
        // up the page glow instead of the panel gradient.
        dc.DrawGeometry(Background, new Pen(Background,1), shape);
        dc.DrawGeometry(null, new Pen(BorderBrush,1), shape);
    }
}
