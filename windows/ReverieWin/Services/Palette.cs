using Color = System.Windows.Media.Color;
using System.Windows.Media;

namespace ReverieWin.Services;

/// <summary>Four palettes mirroring upstream Theme.swift: night / light / butter / pink.</summary>
public sealed record Palette(
    string Id,
    bool IsLight,
    Color Bg,
    Color Text,
    Color Text2,
    Color Text3,
    Color PanelTop,
    Color PanelBottom,
    Color CapsuleTop,
    Color CapsuleBottom,
    Color Ink,
    double InkScale,
    Color Warn,
    Color PlayFill,
    Color PlayIcon,
    double PanelShadow)
{
    public bool Dark => !IsLight;
    public Color Like => Color.FromRgb(0xFF, 0x37, 0x5F);
    /// <summary>Upstream Theme.swift: butter/pink render as light on the music page (the cover supplies the backdrop).</summary>
    public Palette ForMusic => Id is "butter" or "pink" ? For("light") : this;
    /// <summary>Upstream: night black 0.35, light themes clear.</summary>
    public Color BottomShade => IsLight ? Color.FromArgb(0, 0, 0, 0) : Color.FromArgb(90, 0, 0, 0);
    /// <summary>Upstream: album glow strength (night 1.0, light 0.7).</summary>
    public double AlbumGlow => IsLight ? 0.7 : 1.0;

    /// <summary>Upstream Theme.swift: T.text = palette.isLight ? palette.text : T.customText (settings 夜读文字色).</summary>
    private static Color CustomTextColor()
    {
        var s = AppSettings.TextColor;
        if (string.IsNullOrWhiteSpace(s) || s.Length != 7 || s[0] != '#') return Color.FromRgb(0xF5, 0xF5, 0xF7);
        try
        {
            return Color.FromRgb(
                Convert.ToByte(s.Substring(1, 2), 16),
                Convert.ToByte(s.Substring(3, 2), 16),
                Convert.ToByte(s.Substring(5, 2), 16));
        }
        catch { return Color.FromRgb(0xF5, 0xF5, 0xF7); }
    }

    public static Palette For(string id)
    {
        var p = Raw(id);
        return p.IsLight ? p : p with { Text = CustomTextColor() };
    }

    private static Palette Raw(string id) => MacUI.Theme(id);
}
