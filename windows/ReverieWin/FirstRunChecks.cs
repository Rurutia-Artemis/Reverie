#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using ReverieWin.Services;

namespace ReverieWin;

// Run as a dedicated calibration process. No native window, device enumeration or startup.
internal static class FirstRunChecks
{
    // Reproduce each exit path in a private WPF dispatcher. No real panel is started.
    internal static void Dialogs()
    {
        var dir=AppSettings.FolderPath;
        if (!Path.GetFileName(dir).StartsWith("check-") || Directory.Exists(dir))
            throw new InvalidOperationException("Wizard checks require an unused test profile.");
        foreach(var action in new[]{"cancel","escape","close","apply"})
        {
            AppSettings.NeedsSetup=true;
            if(!AppSettings.TryBeginFirstRun([]))throw new InvalidOperationException("Cannot start test setup");
            var wizard=new AmbientSetup();
            Calibration.PrepareOffscreen(wizard);
            Exception? failure=null;
            void Click(string name)
            {
                wizard.UpdateLayout();
                var button=MainWindow.Descendants(wizard).OfType<Button>()
                    .Single(b=>AutomationProperties.GetName(b)==name);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            wizard.Loaded+=(_,_)=>wizard.Dispatcher.InvokeAsync(()=>{
                try
                {
                    switch(action)
                    {
                        case "cancel": Click("取消");break;
                        case "escape":
                            wizard.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(wizard),
                                Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});
                            break;
                        case "close": wizard.Close();break;
                        case "apply":
                            // Use window mode, including on machines without a bar display.
                            if(MainWindow.Descendants(wizard).OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="选择"))
                            {
                                var windowMode=MainWindow.Descendants(wizard).OfType<Button>()
                                    .Last(b=>AutomationProperties.GetName(b) is "选择" or "已选择");
                                windowMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            }
                            Click("4   体验"); Click("应用到屏幕");break;
                    }
                    if(wizard.IsVisible)throw new InvalidOperationException("The wizard remained open");
                }
                catch(Exception ex) {failure=ex;wizard.Close();}
            });
            bool saved=wizard.ShowDialog()==true;
            if(failure!=null)throw new InvalidOperationException(action,failure);
            AppSettings.Load();
            if(saved!=(action=="apply") || AppSettings.NeedsSetup || AppSettings.UsageEnabled ||
                !AppSettings.Ambient.Windowed || AppSettings.Ambient.Order.Count!=(saved?3:1))
                throw new InvalidOperationException("Unexpected setup state after "+action);
            Console.WriteLine("PASS wizard "+action+" and reload");
        }
    }

    internal static void Run()
    {
        static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }

        var dir = AppSettings.FolderPath;
        if (!Path.GetFileName(dir).StartsWith("check-", StringComparison.Ordinal) || Directory.Exists(dir))
            throw new InvalidOperationException("First-run checks require a new calibration folder.");
        var path = Path.Combine(dir, "settings.json");
        var primary = new PanelMonitor("desktop","main","Main",0,0,1920,1080,96,96,true);
        var second = primary with { Primary = false, Uuid = "desktop-2" };
        var panel = second with { Uuid = "bar", Height = 462 };

        AppSettings.Load();
        Check(AppSettings.NeedsSetup && AppSettings.TryBeginFirstRun([primary, second]), "first run starts once");
        AppSettings.Load(); // Closing the wizard without applying does not write its draft.
        Check(!AppSettings.NeedsSetup && !AppSettings.UsageEnabled && AppSettings.Ambient is
            { Windowed: true, Order: [AmbientPlan.Clock], Source: "lake", FileName: "" },
            "cancel leaves a clock window and no usage collection");

        var previous = File.ReadAllBytes(path);
        Check(!AppSettings.TryBeginFirstRun([panel]) && File.ReadAllBytes(path).SequenceEqual(previous),
            "subsequent launch cannot reset preferences");

        // The initial font installer persists setupPending before restarting.
        AppSettings.FontInstalled = true;
        AppSettings.NeedsSetup = true;
        Check(AppSettings.TrySave(), "font restart state saved");
        AppSettings.Load();
        var original = AppSettings.Ambient;
        using (var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Check(!AppSettings.TryBeginFirstRun([panel]) && AppSettings.NeedsSetup &&
                ReferenceEquals(original, AppSettings.Ambient), "locked settings preserve pending setup");
        Check(AppSettings.TryBeginFirstRun([primary, panel]), "setup after font restart");
        AppSettings.Load();
        Check(AppSettings.FontInstalled && !AppSettings.NeedsSetup && !AppSettings.UsageEnabled &&
            AppSettings.Ambient is { Windowed: false, Order: [AmbientPlan.Clock] },
            "clock-only fallback accepts a small secondary display");

        AppSettings.Ambient = new AmbientPlan { Enabled = true, IncludeUsage = true, Order = [AmbientPlan.Music] };
        Check(AppSettings.TrySave(), "confirmed plan saved");
        AppSettings.Load();
        Check(!AppSettings.NeedsSetup && AppSettings.UsageEnabled && AppSettings.Ambient.Order is [AmbientPlan.Music],
            "confirmed plan survives relaunch");

        const string legacy = """{"theme":"butter","targetDisplay":"remembered","boardLayout":"custom"}""";
        File.WriteAllText(path, legacy);
        AppSettings.Load();
        Check(!AppSettings.NeedsSetup && !AppSettings.TryBeginFirstRun([panel]) &&
            AppSettings.Theme == "butter" && AppSettings.TargetDisplay == "remembered" &&
            AppSettings.BoardLayout == "custom" && File.ReadAllText(path) == legacy,
            "upgrade does not rewrite classic settings");
        File.WriteAllText(path, "{");
        AppSettings.Load();
        Check(!AppSettings.NeedsSetup && !AppSettings.TryBeginFirstRun([panel]) &&
            !AppSettings.TrySave() && File.ReadAllText(path) == "{", "malformed settings protected");
    }
}
#endif
