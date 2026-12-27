using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    private DispatcherTimer? _typoTimer;

    /// <summary>Debounced live application of the Typeface settings (weight / roundness).</summary>
    public void RequestTypographyLive()
    {
        _typoTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        _typoTimer.Tick -= OnTypoTick;
        _typoTimer.Tick += OnTypoTick;
        _typoTimer.Stop();
        _typoTimer.Start();
    }

    private void OnTypoTick(object? sender, EventArgs e)
    {
        _typoTimer?.Stop();
        ApplyTypographyLive();
    }

    /// <summary>Apply the current Typeface settings to the panel immediately.</summary>
    public void ApplyTypographyLive()
    {
        try
        {
            int adj = (int)Math.Round(AppSettings.FontWeightAdjust);
            int bevel = Math.Clamp((int)Math.Round(AppSettings.FontBevel), 1, 100);
            if (LiveFonts.TryGet(adj, bevel) is not null)
            {
                ApplyFontFamilyLive(LiveFonts.FamilyName(adj, bevel));
                return;
            }
            LiveFonts.RequestBuild(adj, bevel, family =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    int a2 = (int)Math.Round(AppSettings.FontWeightAdjust);
                    int b2 = Math.Clamp((int)Math.Round(AppSettings.FontBevel), 1, 100);
                    if (a2 != adj || b2 != bevel) return;
                    if (LiveFonts.Get(family) is not null) ApplyFontFamilyLive(family);
                }));
            });
        }
        catch { }
    }


    private void ApplyFontFamilyLive(string family)
    {
        FontFamily composed;
        try
        {
            composed = LiveFonts.Compose(family, AppSettings.JapaneseFont);
        }
        catch (Exception)
        {
            return;
        }
        var app = Application.Current;
        if (app is not null)
        {
            app.Resources["UsageFont"] = composed;
            app.Resources["JpFont"] = composed;
        }
        Resources["UsageFont"] = composed;
        Resources["JpFont"] = composed;
        try
        {
            if (_boardVisible) ReloadBoardFromSettings();
            else
            {
                ApplyUsageLive();
                try { ApplySpend(); } catch { }
            }
        }
        catch { }
    }
}
