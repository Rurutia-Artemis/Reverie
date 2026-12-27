using Color = System.Windows.Media.Color;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReverieWin.Services;

/// <summary>
/// Pulls a usable accent colour out of the cover art so every track repaints the panel,
/// the way Reverie recolours itself per song.
/// </summary>
public static class ColorSampler
{
    public static Color Accent(BitmapSource source)
    {
        try
        {
            const int sample = 24;
            var scaled = new TransformedBitmap(source, new ScaleTransform(
                sample / (double)source.PixelWidth,
                sample / (double)source.PixelHeight));
            var bitmap = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);

            int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
            var buffer = new byte[w * h * 4];
            bitmap.CopyPixels(buffer, w * 4, 0);

            double r = 0, g = 0, b = 0, weight = 0;
            for (int i = 0; i < buffer.Length; i += 4)
            {
                double bb = buffer[i], gg = buffer[i + 1], rr = buffer[i + 2];
                double max = Math.Max(rr, Math.Max(gg, bb));
                double min = Math.Min(rr, Math.Min(gg, bb));
                double sat = max <= 0 ? 0 : (max - min) / max;
                double lum = (0.299 * rr + 0.587 * gg + 0.114 * bb) / 255.0;
                if (lum < 0.08 || lum > 0.96) continue;

                double wgt = 0.25 + sat * 1.75;
                r += rr * wgt;
                g += gg * wgt;
                b += bb * wgt;
                weight += wgt;
            }

            if (weight <= 0) return Color.FromRgb(0x5B, 0x8C, 0xFF);

            var color = Color.FromRgb((byte)(r / weight), (byte)(g / weight), (byte)(b / weight));
            return Lift(color);
        }
        catch
        {
            return Color.FromRgb(0x5B, 0x8C, 0xFF);
        }
    }

    public sealed record AlbumPalette(Color Glow, Color Glow2, Color ProgressStart, Color ProgressEnd, Color? Accent2);

    /// <summary>
    /// Upstream AlbumPaletteExtractor.extract — 24×24 sample, 12 hue buckets weighted by s·b²,
    /// top bucket gives glow/progress colours, second (hue far enough, weight > top·0.15) gives accent2.
    /// Returns null for greyscale covers (caller falls back to neutral).
    /// </summary>
    public static AlbumPalette? Album(BitmapSource source)
    {
        try
        {
            const int side = 24;
            var scaled = new TransformedBitmap(source, new ScaleTransform(
                side / (double)source.PixelWidth,
                side / (double)source.PixelHeight));
            var bitmap = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
            var buffer = new byte[w * h * 4];
            bitmap.CopyPixels(buffer, w * 4, 0);
            var bw = new double[12];
            var bh = new double[12];
            var bs = new double[12];
            var bb = new double[12];
            for (int i = 0; i < buffer.Length; i += 4)
            {
                double b = buffer[i] / 255.0, g = buffer[i + 1] / 255.0, r = buffer[i + 2] / 255.0;
                double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                double d = max - min;
                double s = max <= 0 ? 0 : d / max;
                double hue = 0;
                if (d > 0)
                {
                    if (max == r) hue = ((g - b) / d) % 6;
                    else if (max == g) hue = (b - r) / d + 2;
                    else hue = (r - g) / d + 4;
                    hue /= 6;
                    if (hue < 0) hue += 1;
                }
                double weight = s * max * max + 0.001;
                int k = Math.Min(11, (int)(hue * 12));
                bw[k] += weight;
                bh[k] += hue * weight;
                bs[k] += s * weight;
                bb[k] += max * weight;
            }
            var ranked = new List<(int idx, double w)>();
            for (int k = 0; k < 12; k++) if (bw[k] > 0.01) ranked.Add((k, bw[k]));
            ranked.Sort((x, y) => y.w.CompareTo(x.w));
            if (ranked.Count == 0 || ranked[0].w <= 0.3) return null;

            Color Col(int k, double sat, double bri)
            {
                double hue = (bh[k] / bw[k]) % 1.0;
                if (hue < 0) hue += 1;
                double s = Math.Clamp(bs[k] / bw[k] * sat, 0.35, 1.0);
                return FromHsb(hue, s, bri);
            }
            var top = ranked[0];
            (int idx, double w)? secondHit = null;
            for (int i = 1; i < ranked.Count; i++)
            {
                if (Math.Abs(ranked[i].idx - top.idx) >= 2 && ranked[i].w > top.w * 0.15)
                {
                    secondHit = ranked[i];
                    break;
                }
            }
            var second = secondHit ?? top;
            return new AlbumPalette(
                Col(top.idx, 1.1, 0.95),
                Col(second.idx, 0.9, 0.5),
                Col(top.idx, 1.0, 1.0),
                Col(top.idx, 0.45, 1.0),
                secondHit is { } sh ? Col(sh.idx, 1.0, 1.0) : null);
        }
        catch
        {
            return null;
        }
    }

    private static Color FromHsb(double h, double s, double v)
    {
        double c = v * s;
        double hp = (h * 6) % 6;
        double x = c * (1 - Math.Abs(hp % 2 - 1));
        double r = 0, g = 0, b = 0;
        if (hp < 1) { r = c; g = x; }
        else if (hp < 2) { r = x; g = c; }
        else if (hp < 3) { g = c; b = x; }
        else if (hp < 4) { g = x; b = c; }
        else if (hp < 5) { r = x; b = c; }
        else { r = c; b = x; }
        double m = v - c;
        return Rgb(r + m, g + m, b + m);
    }

    /// <summary>Pushes the colour towards a vivid, readable accent (never muddy grey).</summary>
    private static Color Lift(Color c)
    {
        var hsl = ToHsl(c);
        var sat = Math.Clamp(hsl.S * 1.35 + 0.18, 0.35, 0.92);
        var light = Math.Clamp(hsl.L, 0.52, 0.72);
        return FromHsl(hsl.H, sat, light);
    }

    private static (double H, double S, double L) ToHsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2;
        if (Math.Abs(max - min) < 1e-6) return (0, 0, l);

        double d = max - min;
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        return (h / 6, s, l);
    }

    private static Color FromHsl(double h, double s, double l)
    {
        if (s <= 0) return Rgb(l, l, l);
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        double p = 2 * l - q;
        return Rgb(Hue(p, q, h + 1.0 / 3), Hue(p, q, h), Hue(p, q, h - 1.0 / 3));
    }

    private static double Hue(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 1.0 / 2) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }

    private static Color Rgb(double r, double g, double b) => Color.FromRgb(
        (byte)Math.Clamp(r * 255, 0, 255),
        (byte)Math.Clamp(g * 255, 0, 255),
        (byte)Math.Clamp(b * 255, 0, 255));
}
