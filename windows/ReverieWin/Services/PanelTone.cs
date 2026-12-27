using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace ReverieWin.Services;

// Relative corrections to the panel's native white. No measured Kelvin value is implied.
internal readonly record struct PanelTone(int Warmth, int Tint)
{
    internal PanelTone Normalized() => new(Math.Clamp(Warmth, -100, 100), Math.Clamp(Tint, -100, 100));

    internal Point3D Gain
    {
        get
        {
            var (warmth, tint) = Normalized();
            double warm = Math.Max(0, warmth) / 100d, cool = Math.Max(0, -warmth) / 100d;
            double green = Math.Max(0, -tint) / 100d, magenta = Math.Max(0, tint) / 100d;
            return new((1 - .32 * cool) * (1 - .20 * green),
                       (1 - .12 * warm - .08 * cool) * (1 - .20 * magenta),
                       (1 - .36 * warm) * (1 - .20 * green));
        }
    }
}

// Apply one RGB multiplication to the final WPF surface. No screen capture, monitor
// gamma change, added light in blacks, or per-frame CPU pass. See Resources/PanelTone.hlsl.
internal sealed class PanelToneEffect : ShaderEffect
{
    private static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(PanelToneEffect), 0);
    private static readonly DependencyProperty GainProperty =
        DependencyProperty.Register("Gain", typeof(Point3D), typeof(PanelToneEffect),
            new UIPropertyMetadata(new Point3D(1,1,1), PixelShaderConstantCallback(0)));

    private static readonly Lazy<PixelShader> Shader = new(() =>
    {
        var shader = new PixelShader { UriSource = new Uri("pack://application:,,,/ReverieWin;component/Resources/PanelTone.ps") };
        shader.Freeze();
        return shader;
    });

    // Required for WPF Freezable cloning.
    public PanelToneEffect()
    {
        PixelShader = Shader.Value;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(GainProperty);
    }

    internal static PanelToneEffect? Create(PanelTone tone)
    {
        if (tone == default) return null;
        var effect = new PanelToneEffect();
        effect.SetValue(GainProperty, tone.Gain);
        return effect;
    }

    internal static void Apply(UIElement surface, PanelTone tone)
    {
        if (tone != default && surface.Effect is PanelToneEffect effect && !effect.IsFrozen)
            effect.SetValue(GainProperty, tone.Gain);
        else
            surface.Effect = Create(tone);
    }
}
