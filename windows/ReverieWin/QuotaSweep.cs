using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReverieWin;

/// <summary>
/// WPF lacks SwiftUI's angular gradient. Keep the arc and caps vector, mapping
/// only their color field to an image. The same gradient fits any ring size.
/// </summary>
internal static class QuotaSweep
{
    private const int Size = 128;
    private static readonly double[] Turns = CreateTurns();
    // Used only by the WPF UI thread. Bound the number of historical values
    // retained as the providers' percentages change.
    private static readonly Dictionary<(Color, Color, double), BitmapSource> Maps = new();

    private static double[] CreateTurns()
    {
        var turns = new double[Size * Size];
        for (int i = 0; i < turns.Length; i++)
        {
            double x = i % Size - (Size - 1) * .5, y = i / Size - (Size - 1) * .5;
            turns[i] = (1 + Math.Atan2(x, -y) / Math.Tau) % 1;
        }
        return turns;
    }

    internal static Brush Brush(Color start, Color end, double fraction, double frame)
    {
        var key = (start, end, Math.Round(fraction, 4));
        if (!Maps.TryGetValue(key, out var map))
        {
            var ramp = ProviderArt.Brush(start, end, new Point(), new Point(0,1)).GradientStops
                .Select(stop => (stop.Offset, stop.Color)).ToArray();
            var pixels = new byte[Turns.Length * 4];
            for (int i = 0; i < Turns.Length; i++)
            {
                // In the unpainted sector extend each endpoint over its round cap.
                double value = Turns[i] > (1 + fraction) / 2 ? 0 : Math.Min(1, Turns[i] / fraction);
                int j = 1;
                while (j + 1 < ramp.Length && ramp[j].Offset < value) j++;
                var a = ramp[j-1]; var b = ramp[j];
                double k = (value - a.Offset) / (b.Offset - a.Offset);
                static byte Blend(byte a, byte b, double t) => (byte)Math.Round(a + (b-a)*t);
                pixels[i*4] = Blend(a.Color.B,b.Color.B,k);
                pixels[i*4+1] = Blend(a.Color.G,b.Color.G,k);
                pixels[i*4+2] = Blend(a.Color.R,b.Color.R,k);
                pixels[i*4+3] = 255;
            }
            map = BitmapSource.Create(Size,Size,96,96,PixelFormats.Bgra32,null,pixels,Size*4);
            map.Freeze();
            if (Maps.Count >= 24) Maps.Remove(Maps.Keys.First());
            Maps.Add(key, map);
        }
        return new ImageBrush(map)
        {
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0,0,frame,frame)
        };
    }
}
