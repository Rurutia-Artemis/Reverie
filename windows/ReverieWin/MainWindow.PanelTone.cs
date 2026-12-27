using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    private FrameworkElement? _toneChart;

    private PanelMonitor? ToneTarget =>
        WindowMode || _released || _panelHiddenForDisplay || _shotPath != null || _closingPanel
            ? null : _panelTarget is { Primary: false } screen ? screen : null;

    private void RefreshPanelTone()
    {
        SetToneChart(false);
        PanelToneEffect.Apply(StageView, AppSettings.ToneFor(ToneTarget));
    }

    // A pane may still have capture when a display is unplugged. Never send
    // its drag updates (or its delayed comparison reset) to the new display.
    internal bool PreviewPanelTone(PanelMonitor display, PanelTone tone, bool chart)
    {
        if (ToneTarget != display) return false;
        PanelToneEffect.Apply(StageView, tone);
        SetToneChart(chart);
        return true;
    }

    private void SetToneChart(bool visible)
    {
        if (visible == (_toneChart != null)) return;
        if (visible)
        {
            _toneChart = ToneChart.Build();
            Panel.SetZIndex(_toneChart, 10);
            Root.Children.Add(_toneChart);
        }
        else
        {
            Root.Children.Remove(_toneChart!);
            _toneChart = null;
        }
        UpdateEngineViewport();
    }

    internal bool NativeWallpaperVisible => _engineShown;
}

internal static class ToneChart
{
    // Render the same patches at both ends. The settings reference always
    // remains uncorrected, independent of theme and of the user's wallpaper.
    private static readonly uint[] Patches =
    [
        0xFFFFFF, 0xF2F2F2, 0xCCCCCC, 0x999999, 0x666666, 0x333333, 0x161616, 0x000000,
        0xFFF8E9, 0xFFE5B3, 0xFFAF8A, 0xF2A8BA, 0xC6B6F4, 0x8AB8EF, 0x74CBCE, 0xACDFB3
    ];

    // The charcoal surround matters as much as the patches. A translucent
    // settings card would let the current theme bias the reference colors.
    internal static Border Build(double scale = 1)
    {
        var grid = new UniformGrid { Columns = 8, Rows = 2, Margin = new Thickness(16 * scale) };
        foreach (uint rgb in Patches)
            grid.Children.Add(new Border
            {
                Background = Sk.Brush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)),
                Margin = new Thickness(4 * scale), CornerRadius = new CornerRadius(12 * scale)
            });
        return new Border
        {
            Background = Sk.Brush(Color.FromRgb(32, 32, 32)), Child = grid, IsHitTestVisible = false
        };
    }
}
