using Application = System.Windows.Application;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using ReverieWin.Services;

namespace ReverieWin;

public partial class App : Application
{
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int AddFontResourceEx(string name, int fl, IntPtr res);

    // The .NET CLI has no application manifest. Keep the UI thread on the
    // same per-monitor DPI setting as the regular Windows launcher.
    [DllImport("user32.dll", EntryPoint="SetThreadDpiAwarenessContext")]
    private static extern nint SetPanelDpiContext(nint value);
    private static bool FrameworkLaunch => string.Equals(Path.GetFileName(Environment.ProcessPath),
        "dotnet.exe", StringComparison.OrdinalIgnoreCase);

    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();

    // Only used when the user enables launch at login.
    internal static string? LoginCommand => Environment.ProcessPath is not { } exe ? null :
        FrameworkLaunch ? $"\"{exe}\" \"{typeof(App).Assembly.Location}\" --desktop" : $"\"{exe}\"";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args is ["--check-cloud-music-rail"])
        {
            Shutdown(NeteaseProgress.Diagnose());
            return;
        }
        if (FrameworkLaunch)
        {
            if (e.Args.Contains("--desktop")) FreeConsole();
            SetPanelDpiContext(-4);
        }
        base.OnStartup(e);
        bool live = e.Args.Contains("--simulator-live", StringComparer.OrdinalIgnoreCase);
        if (live || e.Args.Contains("--simulator", StringComparer.OrdinalIgnoreCase))
        {
            // Neither simulator owns the speaker, tray, desktop hooks or remote bridge.
            EventWaitHandle? wake = null;
            if (live)
            {
                wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ReverieWin.LivePreview", out var created);
                if (!created)
                {
                    wake.Set();
                    wake.Dispose();
                    Shutdown();
                    return;
                }
            }
            AppSettings.Simulation = true;
            var preview = new MainWindow(new SimulatorSession { Live = live });
            if (wake != null)
            {
                var waiter = ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => Dispatcher.InvokeAsync(() =>
                {
                    if (!preview.IsLoaded) return;
                    if (preview.WindowState == WindowState.Minimized) preview.WindowState = WindowState.Normal;
                    preview.Activate();
                }), null, Timeout.Infinite, false);
                preview.Closed += (_, _) => { waiter.Unregister(null); wake.Dispose(); };
            }
            MainWindow = preview;
            // WPF can clear Application.MainWindow before the Closed event. The simulator
            // owns this process and must exit even after its owner reference was cleared.
            preview.Closed += (_, _) => Shutdown();
            preview.Show();
            return;
        }
        AppSettings.Load();
        var hasFontBundle = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "Resources", "Fonts"));
        if (hasFontBundle) RegisterPrivateFonts();
        if (hasFontBundle && !TryResolveFont() && !AppSettings.FontInstalled)
        {
            var installed = InstallUserFonts(out var why);
            try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "font-boot.log"), "resolve=false install=" + installed + "\n" + why); } catch { }
            if (installed)
            {
                AppSettings.FontInstalled = true;
                if (AppSettings.TrySave())
                {
                    RestartWithArgs(e.Args);
                    Shutdown();
                    return;
                }
            }
        }

        var shotMode = Array.Exists(e.Args, a =>
            a.Equals("--shot", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--settings-shot", StringComparison.OrdinalIgnoreCase));
        bool completedSetup = false;
        if (!shotMode)
        {
            _instanceMutex = new Mutex(true, "ReverieWin.Panel.SingleInstance", out var createdNew);
            if (!createdNew)
            {
                // Already running in the tray: wake that instance and bring up its Settings window,
                // just like double-clicking a normal tray app's shortcut.
                try
                {
                    using var ev = EventWaitHandle.OpenExisting("ReverieWin.ShowSettings");
                    ev.Set();
                }
                catch { }
                Shutdown();
                return;
            }
            if (AppSettings.NeedsSetup)
            {
                // Commit the safe fallback before opening the wizard. Closing it, including
                // Esc or the title-bar X, never commits the wizard's draft or starts the panel.
                if (!AppSettings.TryBeginFirstRun(ScreenLocator.All()))
                {
                    MessageBox.Show(Sk.Tr("无法保存首次设置。请检查磁盘空间和文件夹写入权限后重新打开 Reverie。",
                        "Could not save initial settings. Check disk space and write permissions, then reopen Reverie."),
                        "Reverie", MessageBoxButton.OK, MessageBoxImage.Warning);
                    Shutdown();
                    return;
                }
                var setup = new AmbientSetup();
                MainWindow = setup;
                if (setup.ShowDialog() != true)
                {
                    Shutdown();
                    return;
                }
                completedSetup = true;
            }
            // Ignore secondary launches during first setup, including wake requests
            // that would otherwise be queued until the modal dispatcher returns.
            try
            {
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "ReverieWin.ShowSettings");
                var listener = new Thread(() =>
                {
                    while (_showEvent.WaitOne())
                    {
                        try { Dispatcher.BeginInvoke(new Action(() => (MainWindow as MainWindow)?.WakeFromTray())); }
                        catch { }
                    }
                }) { IsBackground = true, Name = "ReverieShowListener" };
                listener.Start();
            }
            catch { }
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Loaded += (_, _) => window.ApplyTypographyLive();
        window.Show();
        if (!shotMode) WindowsUpdates.Start();
        if (!completedSetup && !shotMode && e.Args.Contains("--settings")) window.OpenSettingsSoon();
        // First launch (including Windows auto-start) only shows the panel on the secondary display.
        // Settings opens from the tray menu, or with --settings / a second launch while already running.
    }

    private static bool TryResolveFont()
    {
        try
        {
            var family = new FontFamily("Alimama");
            var set = new FontFamily("AlimamaSet");
            return new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out _)
                && new Typeface(family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal).TryGetGlyphTypeface(out _)
                && new Typeface(set, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out _)
                && new Typeface(set, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal).TryGetGlyphTypeface(out _)
                && new Typeface(set, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal).TryGetGlyphTypeface(out _)
                && new Typeface(set, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal).TryGetGlyphTypeface(out _);
        }
        catch { return false; }
    }

    private static bool InstallUserFonts(out string why)
    {
        var reasons = new List<string>();
        var dir = Path.Combine(AppContext.BaseDirectory, "Resources", "Fonts");
        if (!Directory.Exists(dir)) { why = "no font dir"; return false; }
        var userFonts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
        try
        {
            Directory.CreateDirectory(userFonts);
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Fonts");
            reasons.Add("reg " + (key != null));
            var pairs = new[]
            {
                (file: "Alimama-Regular.ttf", name: "Alimama Regular"),
                (file: "Alimama-Bold.ttf", name: "Alimama Bold"),
                (file: "AlimamaRev-Regular.ttf", name: "AlimamaRev Regular"),
                (file: "AlimamaRev-SemiBold.ttf", name: "AlimamaRev SemiBold"),
                (file: "AlimamaRev-Bold.ttf", name: "AlimamaRev Bold"),
                (file: "AlimamaSet-Regular.ttf", name: "AlimamaSet Regular"),
                (file: "AlimamaSet-Medium.ttf", name: "AlimamaSet Medium"),
                (file: "AlimamaSet-SemiBold.ttf", name: "AlimamaSet SemiBold"),
                (file: "AlimamaSet-Bold.ttf", name: "AlimamaSet Bold"),
            };
            foreach (var (file, name) in pairs)
            {
                var src = Path.Combine(dir, file);
                if (!File.Exists(src)) { reasons.Add(file + " missing"); continue; }
                var dst = Path.Combine(userFonts, file);
                File.Copy(src, dst, true);
                key?.SetValue(name + " (TrueType)", dst);
                AddFontResourceEx(dst, 0x10, IntPtr.Zero);
                reasons.Add(file + " installed");
            }
        }
        catch (Exception ex) { reasons.Add("EX " + ex.Message); why = string.Join("; ", reasons); return false; }
        why = string.Join("; ", reasons);
        return true;
    }

    private static void RestartWithArgs(string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory };
            if (FrameworkLaunch)
            {
                psi.UseShellExecute=false;
                psi.CreateNoWindow=true;
                psi.ArgumentList.Add(typeof(App).Assembly.Location);
            }
            foreach (var a in args) psi.ArgumentList.Add(a);
            Process.Start(psi);
        }
        catch { }
    }

    private static void RegisterPrivateFonts()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Resources", "Fonts");
        var log = new List<string> { "font dir exists: " + Directory.Exists(dir) };
        if (Directory.Exists(dir))
        {
            foreach (var f in Directory.GetFiles(dir, "*.ttf"))
            {
                try
                {
                    var r = AddFontResourceEx(f, 0x10, IntPtr.Zero);
                    log.Add(Path.GetFileName(f) + " -> " + r);
                }
                catch (Exception ex) { log.Add(Path.GetFileName(f) + " EX " + ex.Message); }
            }
        }
        try
        {
            var family = new FontFamily("Alimama");
            var tf = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            log.Add("typeface Alimama Normal: " + tf.TryGetGlyphTypeface(out var g1));
            if (g1 != null) log.Add("  family=" + g1.FamilyNames.Values.FirstOrDefault() + " weight=" + g1.Weight);
            var tf2 = new Typeface(family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            log.Add("typeface Alimama Bold: " + tf2.TryGetGlyphTypeface(out var g2));
            if (g2 != null) log.Add("  family=" + g2.FamilyNames.Values.FirstOrDefault() + " weight=" + g2.Weight);
            var rev = new FontFamily("AlimamaRev");
            foreach (var (label, weight) in new[] { ("Normal", FontWeights.Normal), ("SemiBold", FontWeights.SemiBold), ("Bold", FontWeights.Bold) })
            {
                var tf3 = new Typeface(rev, FontStyles.Normal, weight, FontStretches.Normal);
                log.Add("typeface AlimamaRev " + label + ": " + tf3.TryGetGlyphTypeface(out var g3));
                if (g3 != null) log.Add("  family=" + g3.FamilyNames.Values.FirstOrDefault() + " weight=" + g3.Weight);
            }
        }
        catch (Exception ex) { log.Add("typeface EX " + ex.Message); }
        try { File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "font.log"), log); } catch { }
    }
}
