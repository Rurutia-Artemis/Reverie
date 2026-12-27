using System.Windows;
using System.Windows.Media;
using ReverieWin.Services;

namespace ReverieWin;

/// <summary>Upstream SettingsDesignKit.swift colour tables and derived brushes.</summary>
public sealed class SettingsTheme
{
    public string Id { get; }
    public bool Dark { get; }
    public Color Bg, PanelTop, PanelBottom, Inset, Text, Text2, Text3, Accent, AccentEnd;

    private SettingsTheme(string id, bool dark, string bg, string top, string bottom, string inset,
        string text, string text2, string text3, string accent, string accentEnd)
    {
        Id = id;
        Dark = dark;
        Bg = Hex(bg); PanelTop = Hex(top); PanelBottom = Hex(bottom); Inset = Hex(inset);
        Text = Hex(text); Text2 = Hex(text2); Text3 = Hex(text3);
        Accent = Hex(accent); AccentEnd = Hex(accentEnd);
    }

    public static SettingsTheme For(string backdrop)
    {
        var id = backdrop == "system" ? AppSettings.Resolve("system") : backdrop;
        return id switch
        {
            "light" => new SettingsTheme("light", false, "F7F2E8", "FFFDF8", "FBF6EE", "F0EAE0", "211D17", "5E554B", "5C5147", "E26A2C", "F58D54"),
            "butter" => new SettingsTheme("butter", false, "F3E6C4", "FFF9EB", "FCF2DA", "EDE0BC", "2B2114", "5D4E35", "594B37", "D96528", "F08A4B"),
            "pink" => new SettingsTheme("pink", false, "F5D9E3", "FFF6F9", "FCEBF1", "EFCEDB", "2D1922", "5D3747", "653E4E", "DF4B77", "F4789D"),
            _ => new SettingsTheme("night", true, "23201D", "2F2B26", "2A2622", "26221E", "F5F1E9", "CBC0B4", "C4B9AC", "FF824D", "FFA577"),
        };
    }

    public static Color Hex(string s)
    {
        s = s.TrimStart('#');
        if (s.Length == 8)
        {
            return Color.FromArgb(Convert.ToByte(s[..2], 16), Convert.ToByte(s[2..4], 16),
                Convert.ToByte(s[4..6], 16), Convert.ToByte(s[6..8], 16));
        }
        return Color.FromRgb(Convert.ToByte(s[..2], 16), Convert.ToByte(s[2..4], 16), Convert.ToByte(s[4..6], 16));
    }

    public static Color Alpha(Color c, double a) =>
        Color.FromArgb((byte)Math.Round(255 * Math.Clamp(a, 0, 1)), c.R, c.G, c.B);

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>Single window backdrop, shared by settings, theme swatches and setup.</summary>
    public static Brush WindowBrush(SettingsTheme t, double strength = 1, string? finish = null)
    {
        double amount = double.IsFinite(strength) ? Math.Clamp(strength, 0, 1) : 1;
        if (amount == 0) return t.BgBrush;
        finish ??= AppSettings.GlowFinish;
        if (finish != "classic") return BackdropFinish.Surface(t, finish, amount);

        // Swift's warm and cool radial lights, spread over opposite window corners.
        // Petal uses the exact stops and ground colour of the setup preview.
        var (ground, warm, cool, warmAlpha, coolAlpha) = t.Id switch
        {
            "pink"   => ("FBF6F6", "FFE3EC", "E6E1FF", 1d, 1d),
            "butter" => ("FCF4D9", "FF6A3D", "7B5CFF", .13, .11),
            "light"  => ("FEFAF3", "FF6A3D", "2F7BFF", .13, .11),
            _        => ("23201D", "FF6A3D", "7B5CFF", .14, .14)
        };

        var surface = new DrawingGroup();
        var bounds = new Rect(0, 0, 1, 1);
        using (var dc = surface.Open())
        {
            dc.DrawRectangle(Brush(Sk.Over(t.Bg, Hex(ground), amount)), null, bounds);
            void Light(string rgb, double opacity, Point center, double stop)
            {
                // A corner-centred ellipse reaches the farthest corner at sqrt(2).
                var color = Hex(rgb);
                var radius = Math.Sqrt(2) * stop;
                var ramp = new RadialGradientBrush(Alpha(color, opacity * amount), Alpha(color, 0))
                {
                    Center = center, GradientOrigin = center, RadiusX = radius, RadiusY = radius
                };
                dc.DrawRectangle(ramp, null, bounds);
            }
            Light(cool, coolAlpha, new Point(1, 1), .60);
            Light(warm, warmAlpha, new Point(0, 0), .55);
        }
        var result = new DrawingBrush(surface) { Stretch = Stretch.Fill };
        result.Freeze();
        return result;
    }

    public static LinearGradientBrush Gradient(Color a, Color b, bool diagonal = false)
    {
        var g = new LinearGradientBrush
        {
            StartPoint = diagonal ? new Point(0, 0) : new Point(0, 0.5),
            EndPoint = diagonal ? new Point(1, 1) : new Point(1, 0.5),
        };
        g.GradientStops.Add(new GradientStop(a, 0));
        g.GradientStops.Add(new GradientStop(b, 1));
        g.Freeze();
        return g;
    }

    public static LinearGradientBrush VerticalGradient(Color a, Color b)
    {
        var g = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
        };
        g.GradientStops.Add(new GradientStop(a, 0));
        g.GradientStops.Add(new GradientStop(b, 1));
        g.Freeze();
        return g;
    }

    // ---- derived tokens (SettingsDesignKit.swift)
    public Brush BgBrush => Brush(Bg);
    public Brush PanelBrush => Gradient(PanelTop, PanelBottom,diagonal:true);
    public Brush InsetBrush => Brush(Inset);
    public Brush TextBrush => Brush(Text);
    public Brush Text2Brush => Brush(Text2);
    public Brush Text3Brush => Brush(Text3);
    public Brush Ink06 => Brush(Alpha(Text, 0.07));
    public Brush Ink08 => Brush(Alpha(Text, 0.08));
    public Brush SelectionFill => Brush(Alpha(Accent, 0.13));
    public Brush HoverFill => Brush(Alpha(Text, 0.045));
    public Brush HairlineBrush => Brush(Alpha(Text, 0.07));
    public Brush BorderBrush => Brush(Alpha(Text, 0.10));
    public Brush Wash => Gradient(Accent, AccentEnd);
    public Color OnPrimaryColor => Dark ? Bg : PanelTop;
    public Brush OnPrimaryBrush => Brush(OnPrimaryColor);
    public Color AccentTextColor => Id switch
    {
        "night" => Hex("FFA577"),
        "pink" => Hex("8B1D42"),
        "butter" => Hex("843114"),
        _ => Hex("923713"),
    };
    public Brush AccentTextBrush => Brush(AccentTextColor);
    public Color DangerColor => Id switch
    {
        "light" => Hex("8F2230"),
        "butter" => Hex("851E2A"),
        "pink" => Hex("7E182B"),
        _ => Hex("FFA8AA"),
    };
    public Brush DangerBrush => Brush(DangerColor);
    public Brush DangerFill => Brush(Alpha(DangerColor, 0.10));
    public Brush RaisedBrush => Brush(Dark ? Hex("46403A") : PanelTop);
    public Brush OkBrush => Brush(Dark ? Hex("7FD796") : Hex("2F8A4E"));
    public Brush KnobBrush => Brushes.White;
    public Brush SwatchRing => Brush(Alpha(Colors.Black, 0.12));
    public Brush ShadowTintBrush => Brush(Dark ? Colors.Black : Hex("503719"));

    // colour aliases used by the Swift-mirroring settings kit
    public Color ShadowTint => Dark ? Colors.Black : Hex("503719");
    public Color Knob => Colors.White;
    public Color Danger => DangerColor;
    public Color OnPrimary => OnPrimaryColor;
    public Color AccentText => AccentTextColor;
    public Color Ok => Dark ? Hex("7FD796") : Hex("2F8A4E");
    public Color Raised => Dark ? Hex("46403A") : PanelTop;
}

public enum SettingsPane { Studio, Appearance, Music, Quota, Account, Screen, Wallpaper, Daily }

public enum StatusTone { Ok, Warn, Idle }
