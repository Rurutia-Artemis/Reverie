using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using ReverieWin.Services;

namespace ReverieWin;

/// <summary>Port of SettingsDesignKit.swift: shared controls, fonts and colour helpers.</summary>
public static class Sk
{
    public const string UiFontName = "Microsoft YaHei UI, Microsoft YaHei, Segoe UI";

    // The Swift settings UI uses FangYuanTi at fixed weights, independently of
    // the user's dashboard font. Use the existing private static faces on Windows.
    public static readonly FontFamily InterfaceFont = new(
        new Uri(System.IO.Path.Combine(AppContext.BaseDirectory, "Resources", "Fonts") + "\\"),
        "./#AlimamaSet, " + UiFontName);

    // Keep shadow effects on empty shapes. Applying an effect to a content host
    // makes WPF rasterize its entire subtree, softening text at fractional scale.
    public static Grid PanelSurface(SettingsTheme t, double radius, bool outline)
    {
        var canvas = new Grid { IsHitTestVisible=false };
        // SettingsGroup clips its background and shadows to the same rounded bounds.
        if (outline)
        {
            canvas.Children.Add(new Border { CornerRadius=new CornerRadius(radius),
                Background=t.PanelBrush, BorderBrush=Alpha(t.Text,.06), BorderThickness=new Thickness(1) });
            return canvas;
        }
        void Layer(double blur,double offset,double opacity)
        {
            canvas.Children.Add(new Border { CornerRadius=new CornerRadius(radius),
                Background=t.PanelBrush,
                Effect=new DropShadowEffect { Color=t.ShadowTint, BlurRadius=blur, Direction=270,
                    ShadowDepth=offset,Opacity=opacity,RenderingBias=RenderingBias.Quality } });
        }
        Layer(22,6,t.Dark ? .14 : .033);
        Layer(2,1,t.Dark ? .18 : .035);
        return canvas;
    }

    public static void FadeIn(UIElement target, int ms=160)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        target.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.68,1,TimeSpan.FromMilliseconds(ms))
        { FillBehavior=FillBehavior.Stop, EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut} });
    }

    /// <summary>Test-only override used by the off-screen renderer (never persisted).</summary>
    public static string? LanguageOverride;

    public static string L(string zh, string en) => (LanguageOverride ?? AppSettings.Language) == "en" ? en : zh;
    public static string Tr(string zh, string en) => L(zh, en);

    public static FontWeight Weight(int weight) =>
        weight >= 690 ? FontWeights.Bold : weight >= 630 ? FontWeights.SemiBold : weight >= 520 ? FontWeights.Medium : FontWeights.Normal;

    public static Color Hex(string s)
    {
        s = s.TrimStart('#');
        if (s.Length == 8)
        {
            return Color.FromArgb(byte.Parse(s[..2], System.Globalization.NumberStyles.HexNumber),
                byte.Parse(s[2..4], System.Globalization.NumberStyles.HexNumber),
                byte.Parse(s[4..6], System.Globalization.NumberStyles.HexNumber),
                byte.Parse(s[6..8], System.Globalization.NumberStyles.HexNumber));
        }
        return Color.FromRgb(byte.Parse(s[..2], System.Globalization.NumberStyles.HexNumber),
            byte.Parse(s[2..4], System.Globalization.NumberStyles.HexNumber),
            byte.Parse(s[4..6], System.Globalization.NumberStyles.HexNumber));
    }

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static Color AlphaColor(Color c, double a) =>
        Color.FromArgb((byte)Math.Round(255 * Math.Clamp(a, 0, 1)), c.R, c.G, c.B);

    public static SolidColorBrush Alpha(Color c, double a) => Brush(AlphaColor(c, a));

    /// <summary>Source-over composite of overlay over base.</summary>
    public static Color Over(Color baseC, Color overlay, double alpha)
    {
        double oa = alpha, ba = baseC.A / 255.0;
        double outA = oa + ba * (1 - oa);
        if (outA <= 0.0001) return Colors.Transparent;
        byte Ch(byte bc, byte oc) => (byte)Math.Round(Math.Clamp((oc * oa + bc * ba * (1 - oa)) / outA, 0, 255));
        return Color.FromArgb((byte)Math.Round(outA * 255), Ch(baseC.R, overlay.R), Ch(baseC.G, overlay.G), Ch(baseC.B, overlay.B));
    }

    public static TextBlock Tb(string text, double size, int weight, Brush fg, bool wrap = false)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = Weight(weight),
            FontFamily = InterfaceFont,
            Foreground = fg,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    public static LinearGradientBrush Wash(SettingsTheme t)
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(t.Accent, 0),
                new GradientStop(t.AccentEnd, 1),
            },
        };
        b.Freeze();
        return b;
    }
}

public enum SkTone { Ghost, Primary, Selected, Danger, Plain }

public static class SkButton
{
    /// <summary>SettingsButtonStyle: 32-high capsule buttons with hover/pressed states.</summary>
    public static Button Make(UIElement content, Action click, SkTone tone, SettingsTheme t,
        double height = 32, double padding = 14, double? width = null, bool enabled = true, bool alignLeft = false)
    {
        var fill = tone switch
        {
            SkTone.Primary => enabled ? t.Text : t.Text.WithAlpha(0.07),
            SkTone.Ghost => t.Text.WithAlpha(0.07),
            SkTone.Selected => t.Accent.WithAlpha(0.13),
            SkTone.Danger => t.Danger.WithAlpha(0.10),
            _ => Colors.Transparent,
        };
        var fg = tone switch
        {
            SkTone.Primary => enabled ? t.OnPrimary : t.Text2,
            SkTone.Selected => t.AccentText,
            SkTone.Danger => t.Danger,
            _ => t.Text,
        };
        var hoverInk = tone == SkTone.Primary ? t.OnPrimary : t.Text;
        var hover = Sk.Over(fill, hoverInk, 0.045);
        var pressed = Sk.Over(fill, t.Text, 0.10);
        var hoverOverlay = Sk.Over(Colors.Transparent, hoverInk, 0.045);
        var pressedOverlay = Sk.Over(Colors.Transparent, t.Text, 0.10);

        if (content is TextBlock tb) { tb.Foreground = Sk.Brush(fg); tb.FontFamily = Sk.InterfaceFont; tb.VerticalAlignment = VerticalAlignment.Center; }
        if (content is Control c) c.Foreground = Sk.Brush(fg);

        var btn = new Button
        {
            Content = content,
            Cursor = System.Windows.Input.Cursors.Hand,
            FocusVisualStyle = null,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
        };
        if (width.HasValue) btn.Width = width.Value;

        var root = new Grid { Width = width ?? double.NaN };
        var bd = new Border
        {
            Name = "bd",
            Background = Sk.Brush(fill),
            CornerRadius = new CornerRadius(height / 2),
            Padding = new Thickness(padding, 0, padding, 0),
            BorderThickness = tone == SkTone.Selected ? new Thickness(1) : new Thickness(0),
            BorderBrush = tone == SkTone.Selected ? Sk.Alpha(t.Accent, 0.55) : Brushes.Transparent,
            MinHeight = height,
            Height = height,
            RenderTransformOrigin = new Point(0.5, 0.5),
            Child = new ContentPresenter
            {
                Content = content,
                HorizontalAlignment = alignLeft ? HorizontalAlignment.Left : HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var scale = new ScaleTransform(1, 1);
        bd.RenderTransform = scale;
        var overlay = new Border
        {
            Name = "ov",
            CornerRadius = new CornerRadius(height / 2),
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
        };
        root.Children.Add(bd);
        root.Children.Add(overlay);

        // Host the real visual tree (root) as the button content, rendered by an empty template.
        btn.Content = root;
        btn.Template = BuildEmptyTemplate();

        btn.IsEnabled = enabled;
        if (!enabled) root.Opacity = 0.45;

        btn.MouseEnter += (_, _) =>
        {
            if (!btn.IsEnabled) return;
            overlay.Background = Sk.Brush(hoverOverlay);
        };
        btn.MouseLeave += (_, _) => overlay.Background = Brushes.Transparent;
        btn.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (!btn.IsEnabled) return;
            overlay.Background = Sk.Brush(pressedOverlay);
            AnimateScale(scale, 0.97);
        };
        btn.PreviewMouseLeftButtonUp += (_, _) =>
        {
            overlay.Background = btn.IsMouseOver ? Sk.Brush(hoverOverlay) : Brushes.Transparent;
            AnimateScale(scale, 1);
        };
        btn.Click += (_, _) => { if (btn.IsEnabled) click(); };
        return btn;
    }

    internal static ControlTemplate BuildEmptyTemplate()
    {
        var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var factory = new FrameworkElementFactory(typeof(ContentPresenter));
        factory.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(System.Windows.Controls.Button.ContentProperty));
        tpl.VisualTree = factory;
        return tpl;
    }

    private static void AnimateScale(ScaleTransform sc, double to)
    {
        var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 120 : 0))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        sc.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        sc.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    public static Color WithAlpha(this Color c, double a) =>
        Color.FromArgb((byte)Math.Round(255 * Math.Clamp(a, 0, 1)), c.R, c.G, c.B);
}

/// <summary>SettingsSwitch: track + animated knob.</summary>
public sealed class SkToggle : Grid
{
    private readonly Border _onLayer;
    private readonly Border _knob;
    private readonly TranslateTransform _knobOffset;
    private readonly SettingsTheme _t;
    private readonly Action<bool> _change;
    private readonly double _width, _height;
    public bool Value { get; private set; }

    public SkToggle(bool on, Action<bool> change, SettingsTheme t, double width = 44, double height = 26, bool enabled = true)
    {
        _t = t; _change = change; _width = width; _height = height; Value = on;
        Width = width; Height = height;
        Cursor = enabled ? Cursors.Hand : Cursors.Arrow;
        Background = Brushes.Transparent;
        IsEnabled = enabled;
        if (!enabled) Opacity = 0.5;

        var track = new Border { CornerRadius = new CornerRadius(height / 2), Background = Sk.Alpha(t.Text, 0.14) };
        _onLayer = new Border
        {
            CornerRadius = new CornerRadius(height / 2),
            Background = Sk.Wash(t),
            Opacity = on ? 1 : 0,
        };
        var knobSize = height - 4;
        _knob = new Border
        {
            Width = knobSize,
            Height = knobSize,
            CornerRadius = new CornerRadius(knobSize / 2),
            Background = Sk.Brush(on || !t.Dark ? t.Knob : t.Text),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2),
            Effect = new DropShadowEffect
            {
                Color = t.ShadowTint, BlurRadius = 4, ShadowDepth = 1, Direction = 270, Opacity = 0.22,
            },
        };
        _knobOffset = new TranslateTransform(on ? width - height : 0, 0);
        _knob.RenderTransform = _knobOffset;
        Children.Add(track);
        Children.Add(_onLayer);
        Children.Add(_knob);
        MouseLeftButtonDown += (_, e) =>
        {
            if (!IsEnabled) return;
            e.Handled = true;
            SetValue(!Value, true);
        };
    }

    public void SetValue(bool v, bool notify)
    {
        if (Value == v) return;
        Value = v;
        var to = v ? _width - _height : 0;
        var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        _knobOffset.BeginAnimation(TranslateTransform.XProperty, anim);
        var op = new DoubleAnimation(v ? 1 : 0, TimeSpan.FromMilliseconds(160));
        _onLayer.BeginAnimation(OpacityProperty, op);
        var white = Sk.Brush(v || !_t.Dark ? _t.Knob : _t.Text);
        _knob.Background = white;
        if (notify) _change(v);
    }
}

/// <summary>SettingsSlider: custom-drawn track, gradient fill, 20px knob and optional step ticks.</summary>
public sealed class SkSlider : FrameworkElement
{
    private readonly SettingsTheme _t;
    private readonly double _min, _max;
    private readonly bool _steps;
    private readonly Action<double> _change;
    private double _value;
    private bool _drag;

    public SkSlider(double value, double min, double max, bool steps, SettingsTheme t, Action<double> change)
    {
        _t = t; _min = min; _max = max; _steps = steps; _change = change;
        _value = value;
        Height = 24;
        Cursor = Cursors.Hand;
        Focusable = false;
        SnapsToDevicePixels = true;
    }

    public double Value
    {
        get => _value;
        set { _value = Math.Clamp(value, _min, _max); InvalidateVisual(); }
    }

    // Tick marks and input precision are independent. Zero allows a continuous range.
    public double Step { get; set; } = 1;

    private double Fraction => _max > _min ? (_value - _min) / (_max - _min) : 0;

    private double TrackWidth => Math.Max(1, ActualWidth - 20);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, y = ActualHeight / 2;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var track = Sk.AlphaColor(_t.Text, 0.10);
        var trackBrush = Sk.Brush(track);
        dc.DrawRoundedRectangle(trackBrush, null, new Rect(10, y - 3, TrackWidth, 6), 3, 3);
        if (_steps)
        {
            int count = (int)Math.Round(_max - _min);
            if (count > 0)
            {
                for (int i = 0; i <= count; i++)
                {
                    double x = 10 + TrackWidth * i / count;
                    dc.DrawEllipse(Sk.Alpha(_t.Text, 0.22), null, new Point(x, y), 2, 2);
                }
            }
        }
        double fx = Math.Max(0, TrackWidth * Fraction);
        if (fx > 0.5)
        {
            var wash = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            wash.GradientStops.Add(new GradientStop(_t.Accent, 0));
            wash.GradientStops.Add(new GradientStop(_t.AccentEnd, 1));
            wash.Freeze();
            dc.DrawRoundedRectangle(wash, null, new Rect(10, y - 3, fx, 6), 3, 3);
        }
        var kx = 10 + TrackWidth * Fraction;
        dc.DrawEllipse(Sk.Alpha(_t.ShadowTint, 0.22), null, new Point(kx, y + 1.2), 11, 11);
        dc.DrawEllipse(Sk.Brush(_t.Knob), null, new Point(kx, y), 10, 10);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!IsEnabled || !CaptureMouse()) return;
        if (Focusable) Focus();
        _drag = true;
        SetFromX(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_drag) return;
        SetFromX(e.GetPosition(this).X);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_drag) return;
        _drag = false;
        SetFromX(e.GetPosition(this).X);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _drag = false;
        base.OnLostMouseCapture(e);
    }

    internal void SetFromX(double x)
    {
        var f = Math.Clamp((x - 10) / TrackWidth, 0, 1);
        var raw = _min + f * (_max - _min);
        var v = Step > 0 ? _min + Step * Math.Round((raw - _min) / Step) : raw;
        if (Math.Abs(v - _value) < 0.0001) return;
        _value = Math.Clamp(v, _min, _max);
        InvalidateVisual();
        _change(_value);
    }
}

/// <summary>Builder facade creating children of the settings window in the active theme.</summary>
public sealed class SkBuilder
{
    public SettingsTheme T { get; }
    public Action Rebuild { get; }

    public SkBuilder(SettingsTheme t, Action rebuild) { T = t; Rebuild = rebuild; }

    public TextBlock Text(string s, double size = 15, int weight = 480, Brush? fg = null, bool wrap = false) =>
        Sk.Tb(s, size, weight, fg ?? Sk.Brush(T.Text), wrap);

    public string L(string zh, string en) => Sk.L(zh, en);

    public Border Group(UIElement child, bool clip = true, Grid? backdrop = null)
    {
        var surface=new Grid();
        surface.Children.Add(backdrop ?? Sk.PanelSurface(T,20,true));
        var body=new Border {Child=child};
        if(clip) body.SizeChanged+=(_,e)=>body.Clip=new RectangleGeometry(new Rect(e.NewSize),20,20);
        surface.Children.Add(body);
        return new Border {Child=surface};
    }

    public Border Inset(UIElement child, double radius = 14, double padding = 0)
    {
        return new Border
        {
            CornerRadius = new CornerRadius(radius),
            Background = Sk.Brush(T.Inset),
            Padding = new Thickness(padding),
            Child = child,
        };
    }

    public FrameworkElement Section(string title, string? meta, FrameworkElement? trailing, UIElement content)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical };
        var head = new Grid { MinHeight = 32, Margin = new Thickness(0, 0, 0, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleTb = Text(title, 17, 640);
        titleTb.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(titleTb, 0);
        head.Children.Add(titleTb);
        if (!string.IsNullOrEmpty(meta))
        {
            var metaTb = Text(meta!, 13, 480, Sk.Brush(T.Text2));
            metaTb.Margin = new Thickness(12, 0, 0, 0);
            metaTb.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(metaTb, 1);
            head.Children.Add(metaTb);
        }
        if (trailing != null)
        {
            trailing.VerticalAlignment = VerticalAlignment.Center;
            trailing.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(trailing, 3);
            head.Children.Add(trailing);
        }
        stack.Children.Add(head);
        stack.Children.Add(content);
        return stack;
    }

    public Border Hairline(double leading = 20)
    {
        return new Border
        {
            Height = 1,
            Background = Sk.Alpha(T.Text, 0.07),
            Margin = new Thickness(leading, 0, 20, 0),
        };
    }

    public FrameworkElement Item(string title, string? detail = null, string? status = null, StatusTone tone = StatusTone.Ok,
        FrameworkElement? leading = null, FrameworkElement? trailing = null, double? minHeight = null, double padV = 0, bool wrapTitle = false)
    {
        var grid = new Grid { Margin = new Thickness(20, padV, 20, padV) };
        if (leading != null) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (trailing != null) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        int col = 0;
        if (leading != null)
        {
            leading.VerticalAlignment = VerticalAlignment.Center;
            leading.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetColumn(leading, col++);
            grid.Children.Add(leading);
        }
        var texts = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
        var titleTb = Text(title, 15, 560, wrap: wrapTitle);
        texts.Children.Add(titleTb);
        if (!string.IsNullOrEmpty(detail))
        {
            var d = Text(detail!, 13, 480, Sk.Brush(T.Text2), true);
            d.Margin = new Thickness(0, 3, 0, 0);
            texts.Children.Add(d);
        }
        if (!string.IsNullOrEmpty(status))
        {
            var s = Status(status!, tone);
            s.Margin = new Thickness(0, 3, 0, 0);
            s.HorizontalAlignment = HorizontalAlignment.Left;
            texts.Children.Add(s);
        }
        Grid.SetColumn(texts, col++);
        grid.Children.Add(texts);
        if (trailing != null)
        {
            trailing.VerticalAlignment = VerticalAlignment.Center;
            trailing.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(trailing, col);
            grid.Children.Add(trailing);
        }
        double minH = minHeight ?? (string.IsNullOrEmpty(detail) && string.IsNullOrEmpty(status) ? 52 : 56);
        grid.MinHeight = minH;
        return grid;
    }

    public StackPanel Status(string text, StatusTone tone)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var dotColor = tone switch
        {
            StatusTone.Ok => T.Ok,
            StatusTone.Warn => T.Accent,
            _ => T.Text.WithAlpha(0.28),
        };
        p.Children.Add(new Ellipse
        {
            Width = 7, Height = 7, Fill = Sk.Brush(dotColor),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
        });
        p.Children.Add(Text(text, 13, 560, Sk.Brush(tone == StatusTone.Warn ? T.AccentText : T.Text2)));
        return p;
    }

    // The original four-stop gradient belongs only to the settings icon.
    // Codex also uses a C, and Coo's charts keep their separate model colors.
    public Border CoopanionTile() => Tile("C", new LinearGradientBrush
    {
        StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
        GradientStops = new GradientStopCollection
        {
            new GradientStop(Sk.Hex("087E82"), 0),
            new GradientStop(Sk.Hex("3563CD"), .33),
            new GradientStop(Sk.Hex("814AC6"), .67),
            new GradientStop(Sk.Hex("C23C70"), 1),
        },
    }, 30);

    public Border Tile(string mark, string hexA, string hexB, double size = 30) =>
        Tile(mark, ProviderArt.Brush(Sk.Hex(hexA), Sk.Hex(hexB), new Point(0, 0), new Point(1, 1)), size);

    private static Border Tile(string mark, LinearGradientBrush b, double size)
    {
        b.Freeze();
        var tb = new TextBlock
        {
            Text = mark,
            FontSize = size * 0.46,
            FontWeight = FontWeights.Bold,
            FontFamily = Sk.InterfaceFont,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return new Border
        {
            Width = size, Height = size,
            CornerRadius = new CornerRadius(size * 0.3),
            Background = b,
            Child = tb,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    public Border TileSymbol(string symbol, double size = 30)
    {
        var p = new Path
        {
            Data = Geometry.Parse(symbol),
            Stroke = Sk.Brush(T.Text2),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Stretch = Stretch.Uniform,
            Width = size * 0.5,
            Height = size * 0.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return new Border
        {
            Width = size, Height = size,
            CornerRadius = new CornerRadius(size * 0.3),
            Background = Sk.Alpha(T.Text, 0.08),
            Child = p,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    public Button Button(string text, Action click, SkTone tone = SkTone.Ghost, double height = 32, double padding = 14,
        double? width = null, bool enabled = true, bool withIcon = false, string? iconData = null)
    {
        FrameworkElement content;
        if (withIcon)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = new Path
            {
                Data = Geometry.Parse(iconData ?? "M14,7 A6,6 0 1 1 9,2 M14,2 V7 H9"),
                Stretch = Stretch.Uniform, Width = 12, Height = 12,
                StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            icon.Stroke = Sk.Brush(tone == SkTone.Primary ? (enabled ? T.OnPrimary : T.Text2) : T.Text);
            sp.Children.Add(icon);
            sp.Children.Add(Text(text, 13, 640));
            content = sp;
        }
        else content = Text(text, 13, 640);
        return SkButton.Make(content, click, tone, T, height, padding, width, enabled);
    }

    public Button IconButton(string iconData, string tip, Action click, double size = 32)
    {
        var icon = new Path
        {
            Data = Geometry.Parse(iconData),
            Stretch = Stretch.Uniform, Width = 13, Height = 13,
            Stroke = Sk.Brush(T.Text), StrokeThickness = 1.45,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var b = SkButton.Make(icon, click, SkTone.Ghost, T, size, 0, size);
        b.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(b,tip);
        return b;
    }

    public SkToggle Switch(bool value, Action<bool> change, double width = 44, double height = 26, bool enabled = true) =>
        new(value, v => { change(v); }, T, width, height, enabled);

    /// <summary>SettingsSegments. choices are (label, value).</summary>
    public Border Segments(IReadOnlyList<(string Label, string Value)> choices, string current, Action<string> pick,
        bool compact = false)
    {
        double controlH = compact ? 28 : 32;
        var outer = new Border
        {
            Background = Sk.Alpha(T.Text, 0.07),
            CornerRadius = new CornerRadius(controlH / 2),
            Padding = new Thickness(3),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, value) in choices)
        {
            bool on = value == current;
            FrameworkElement content;
            if (on)
            {
                var pill = new Grid { Height=controlH-6 };
                pill.Children.Add(new Border {
                    CornerRadius=new CornerRadius((controlH-6)/2),Background=T.RaisedBrush,
                    Effect=new DropShadowEffect {Color=T.ShadowTint,BlurRadius=3,ShadowDepth=1,
                        Direction=270,Opacity=T.Dark ? .35 : .14}
                });
                var tb=Text(label,13,640);
                tb.Margin=new Thickness(compact?9:12,0,compact?9:12,0);
                pill.Children.Add(tb);
                content=pill;
            }
            else
            {
                var tb = Text(label, 13, 560, Sk.Brush(T.Text2));
                var border = new Border
                {
                    CornerRadius = new CornerRadius((controlH - 6) / 2),
                    Background = Brushes.Transparent,
                    Padding = new Thickness(compact ? 9 : 12, 0, compact ? 9 : 12, 0),
                    Height = controlH - 6,
                    Child = tb,
                };
                border.MouseEnter += (_, _) => border.Background = Sk.Alpha(T.Text, 0.045);
                border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
                content = border;
            }
            var btn = new Button
            {
                Content = content,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                Template = SkButtonEmpty(),
            };
            System.Windows.Automation.AutomationProperties.SetName(btn,label);
            btn.Click += (_, _) => { if (!on) pick(value); };
            sp.Children.Add(btn);
        }
        outer.Child = sp;
        return outer;
    }

    public static ControlTemplate SkButtonEmpty()
    {
        var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var factory = new FrameworkElementFactory(typeof(ContentPresenter));
        factory.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(System.Windows.Controls.Button.ContentProperty));
        tpl.VisualTree = factory;
        return tpl;
    }

    public static readonly string ChevronDown = "M0,0 L4,4 L8,0";

    /// <summary>SettingsChoice: button + popup list.</summary>
    public Button Choice(string title, IReadOnlyList<(string Label, string Value)> choices, string current,
        Action<string> pick, string? display = null)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var currentLabel = display ?? choices.FirstOrDefault(c => c.Value == current).Label ?? current;
        sp.Children.Add(Text(currentLabel, 13, 640));
        sp.Children.Add(new Path
        {
            Data = Geometry.Parse(ChevronDown),
            Stroke = Sk.Brush(T.Text2), StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = 8, Height = 5, Stretch = Stretch.Uniform,
            Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        Button? btn = null;
        var popup = new Popup
        {
            Placement = PlacementMode.Bottom,
            PlacementTarget = null,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
            VerticalOffset = 6,
            HorizontalOffset = 0,
        };
        Border BuildPopup()
        {
            var list = new StackPanel { Orientation = Orientation.Vertical };
            foreach (var (label, value) in choices)
            {
                bool on = value == current;
                var grid = new Grid { MinWidth = 150 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var t = Text(label, 13, on ? 640 : 560, Sk.Brush(on ? T.AccentText : T.Text));
                t.HorizontalAlignment = HorizontalAlignment.Left;
                grid.Children.Add(t);
                if (on)
                {
                    var check = new Path
                    {
                        Data = Geometry.Parse("M0,4 L3,7 L8,0"),
                        Stroke = Sk.Brush(T.AccentText), StrokeThickness = 1.8,
                        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                        StrokeLineJoin = PenLineJoin.Round,
                        Width = 8, Height = 7, Stretch = Stretch.Uniform,
                        Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    };
                    Grid.SetColumn(check, 1);
                    grid.Children.Add(check);
                }
                var ob = SkButton.Make(grid, () => { popup.IsOpen = false; if (value != current) pick(value); },
                    on ? SkTone.Selected : SkTone.Plain, T, 30, 10, null, true, true);
                ob.Margin = new Thickness(0, 1, 0, 1);
                ob.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                list.Children.Add(ob);
            }
            UIElement body = list;
            if (choices.Count > 8)
                body = new ScrollViewer { Content = list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
            var border = new Border
            {
                Background = Sk.Brush(T.PanelTop),
                BorderBrush = Sk.Alpha(T.Text, 0.10),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(8),
                MinWidth = 180,
                Child = body,
                Effect = new DropShadowEffect { Color = T.ShadowTint, BlurRadius = 16, ShadowDepth = 4, Direction = 270, Opacity = 0.22 },
                Margin = new Thickness(8),
            };
            return border;
        }
        btn = SkButton.Make(sp, () => { popup.Child = BuildPopup(); popup.IsOpen = true; }, SkTone.Ghost, T, 32, 14);
        btn.ToolTip = title;
        popup.PlacementTarget = btn;
        // Attach popup to a hidden host so it stays alive with the window.
        popup.Opened += (_, _) => { };
        AttachPopup?.Invoke(popup);
        btn.Unloaded += (_, _) => popup.IsOpen = false;
        return btn;
    }

    public Action<Popup>? AttachPopup { get; set; }

    /// <summary>SettingsField: rounded inset text box with placeholder and optional leading icon.</summary>
    public Border Field(string placeholder, string value, Action<string> onChange, bool secure = false,
        double height = 36, double? width = null, bool withSearchIcon = false)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var border = new Border
        {
            Height = height,
            CornerRadius = new CornerRadius(12),
            Background = Sk.Brush(Sk.Over(T.PanelTop, T.Inset, 0.6)),
            BorderBrush = Sk.Alpha(T.Text, 0.13),
            BorderThickness = new Thickness(1),
            Width = width ?? double.NaN,
            Child = grid,
        };
        double leftPad = 12;
        if (withSearchIcon)
        {
            var icon = new Path
            {
                Data = Geometry.Parse("M7.2,1.5 A5.7,5.7 0 1 1 1.5,7.2 A5.7,5.7 0 0 1 7.2,1.5 Z M11.5,11.5 L15.5,15.5"),
                Stroke = Sk.Brush(T.Text3), StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Width = 12, Height = 12, Stretch = Stretch.Uniform,
                Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            grid.Children.Add(icon);
            leftPad = 0;
        }
        var ph = new TextBlock
        {
            Text = placeholder,
            FontFamily = new FontFamily(Sk.UiFontName),
            FontSize = 14,
            Foreground = Sk.Brush(T.Text3),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(leftPad + 12, 0, 12, 0),
            IsHitTestVisible = false,
            Visibility = string.IsNullOrEmpty(value) ? Visibility.Visible : Visibility.Collapsed,
        };
        Grid.SetColumn(ph, 1);
        grid.Children.Add(ph);

        if (secure)
        {
            var pb = new PasswordBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Sk.Brush(T.Text),
                CaretBrush = Sk.Brush(T.Text),
                SelectionBrush = Sk.Brush(T.Accent),
                FontFamily = new FontFamily(Sk.UiFontName),
                FontSize = 14,
                Padding = new Thickness(leftPad + 10, 0, 10, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Height = height - 2,
            };
            pb.PasswordChanged += (_, _) => { ph.Visibility = pb.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed; onChange(pb.Password); };
            if (!string.IsNullOrEmpty(value)) pb.Password = value;
            pb.GotFocus += (_, _) => border.BorderBrush = Sk.Brush(T.Accent);
            pb.LostFocus += (_, _) => border.BorderBrush = Sk.Alpha(T.Text, 0.13);
            Grid.SetColumn(pb, 1);
            grid.Children.Add(pb);
        }
        else
        {
            var tb = new TextBox
            {
                Text = value,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Sk.Brush(T.Text),
                CaretBrush = Sk.Brush(T.Text),
                SelectionBrush = Sk.Brush(T.Accent),
                FontFamily = new FontFamily(Sk.UiFontName),
                FontSize = 14,
                Padding = new Thickness(leftPad + 10, 0, 10, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Height = height - 2,
            };
            tb.TextChanged += (_, _) => { ph.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; onChange(tb.Text); };
            tb.GotFocus += (_, _) => border.BorderBrush = Sk.Brush(T.Accent);
            tb.LostFocus += (_, _) => border.BorderBrush = Sk.Alpha(T.Text, 0.13);
            Grid.SetColumn(tb, 1);
            grid.Children.Add(tb);
        }
        return border;
    }

    /// <summary>Slider row: [start label][track][end label].</summary>
    public Grid SliderRow(double value, double min, double max, bool steps, string startLabel, string endLabel,
        Action<double> onChange, Action<double>? liveLabel = null)
    {
        double labelWidth = AppSettings.Language == "en" ? 52 : 28;
        var g = new Grid { Width = 360, VerticalAlignment = VerticalAlignment.Center };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });

        var start = Text(startLabel, 13, 480, Sk.Brush(T.Text2));
        start.HorizontalAlignment = HorizontalAlignment.Right;
        start.TextTrimming = TextTrimming.None;
        start.ClipToBounds = false;
        Grid.SetColumn(start, 0);
        g.Children.Add(start);

        var slider = new SkSlider(value, min, max, steps, T, v => { onChange(v); liveLabel?.Invoke(v); });
        Grid.SetColumn(slider, 1);
        g.Children.Add(slider);

        var end = Text(endLabel, 13, 480, Sk.Brush(T.Text2));
        end.HorizontalAlignment = HorizontalAlignment.Left;
        end.Margin = new Thickness(0);
        end.TextTrimming = TextTrimming.None;
        Grid.SetColumn(end, 2);
        g.Children.Add(end);
        return g;
    }

    /// <summary>SettingsOrderChip: numbered chip when selected, dashed "+" chip when not.</summary>
    public FrameworkElement OrderChip(string title, int? order, Action click, bool enabled = true, bool muted = false)
    {
        bool selected = order.HasValue;
        var grid = new Grid { Height = 30, Margin = new Thickness(0, 0, 6, 6) };
        var bg = selected ? (muted ? Sk.AlphaColor(T.Text, 0.07) : Sk.AlphaColor(T.Accent, 0.13)) : Colors.Transparent;
        var border = new Border
        {
            CornerRadius = new CornerRadius(15),
            Background = Sk.Brush(bg),
        };
        grid.Children.Add(border);
        if (!selected)
        {
            var dashed = new Rectangle
            {
                RadiusX = 15, RadiusY = 15,
                Stroke = Sk.Alpha(T.Text, 0.22),
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 3, 3 },
                IsHitTestVisible = false,
            };
            grid.Children.Add(dashed);
        }
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (selected)
        {
            var circleFill = muted ? T.Text2 : T.AccentText;
            var num = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10),
                Background = Sk.Brush(circleFill),
                Child = new TextBlock
                {
                    Text = order!.Value.ToString(),
                    FontSize = 12, FontWeight = FontWeights.Bold, FontFamily = new FontFamily(Sk.UiFontName),
                    Foreground = Sk.Brush(T.OnPrimary), HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                Margin = new Thickness(0, 0, 6, 0),
            };
            sp.Children.Add(num);
            sp.Children.Add(Text(title, 13, 640, Sk.Brush(muted ? T.Text : T.AccentText)));
        }
        else
        {
            var plus = Text("+", 15, 560, Sk.Brush(T.Text3));
            plus.Width = 14;
            plus.TextAlignment = TextAlignment.Center;
            plus.Margin = new Thickness(0, 0, 6, 0);
            sp.Children.Add(plus);
            sp.Children.Add(Text(title, 13, 560, Sk.Brush(T.Text2)));
        }
        var host = new Border
        {
            Padding = new Thickness(selected ? 6 : 8, 0, 12, 0),
            Child = sp,
            CornerRadius = new CornerRadius(15),
        };
        grid.Children.Add(host);
        if (!enabled) grid.Opacity = 0.45;
        grid.Cursor = enabled ? Cursors.Hand : Cursors.Arrow;
        grid.MouseLeftButtonDown += (_, e) => { if (enabled) { e.Handled = true; click(); } };
        return grid;
    }

    public FrameworkElement ChipFlow(IEnumerable<FrameworkElement> chips, double maxWidth = 520, bool trailing = true)
    {
        var wrap = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            MaxWidth = maxWidth,
            HorizontalAlignment = trailing ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var c in chips) wrap.Children.Add(c);
        return wrap;
    }

    public StackPanel HStack(double spacing, params UIElement[] children)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < children.Length; i++)
        {
            if (i > 0)
            {
                if (children[i] is FrameworkElement fe) fe.Margin = new Thickness(spacing, fe.Margin.Top, fe.Margin.Right, fe.Margin.Bottom);
            }
            sp.Children.Add(children[i]);
        }
        return sp;
    }
}
