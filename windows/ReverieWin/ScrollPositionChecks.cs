#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

public partial class SettingsWindow
{
    internal static void CheckScrollPosition(MainWindow host)
    {
        if (!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("Scroll checks require an unused calibration profile");
        var app = Application.Current;
        var previous = (app.MainWindow, AppSettings.Ambient, AppSettings.Language, AppSettings.QuotaShowUsed, AppSettings.QuotaSelected);
        AppSettings.Language = "zh";
        AppSettings.Ambient = new AmbientPlan { Enabled = true, IncludeUsage = true, Windowed = true };
        AppSettings.QuotaShowUsed = false;
        AppSettings.QuotaSelected = new();
        var w = new SettingsWindow(host)
        {
            ShowActivated = false, ShowInTaskbar = false, Opacity = 0, IsHitTestVisible = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000
        };
        try
        {
            var card = w.DetachedSettings();
            Calibration.PrepareOffscreen(w);
            w.Show();
            void Layout()
            {
                w.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                w.UpdateLayout();
            }
            Button Find(string label) => MainWindow.Descendants(card).OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == label);
            void Click(string label)
            {
                Find(label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
            }
            static void Check(bool ok, string step)
            {
                if (!ok) throw new InvalidOperationException("Settings scroll failed at " + step);
            }
            Layout();
            Click("额度与消费");
            Click("管理账本");
            var viewport = w._paneScroll!;
            var used = Find("显示已用");
            viewport.ScrollToVerticalOffset(used.TranslatePoint(new Point(), viewport).Y - 100);
            Layout();
            double position = viewport.VerticalOffset;
            Check(position > 0, "initial scroll");
            void AssertPosition(string step)
            {
                Check(Math.Abs(w._paneScroll!.VerticalOffset - position) < 1, step);
                Check(w.LedgersExpanded && Find("收起账本").IsEnabled, step + " ledger disclosure");
            }

            Click("显示已用");
            Check(AppSettings.QuotaShowUsed && Find("显示已用").Content is Grid, "used selection");
            AssertPosition("show used");
            Click("显示剩余");
            Check(!AppSettings.QuotaShowUsed && Find("显示剩余").Content is Grid, "left selection");
            AssertPosition("show left");
            var chip = MainWindow.Descendants(w._paneScroll!).OfType<Grid>()
                .First(g => g.Parent is WrapPanel && MainWindow.Descendants(g).OfType<TextBlock>().Any(t => t.Text == "余额"));
            chip.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            Layout();
            Check(AppSettings.QuotaSelected.Count > 0 && !AppSettings.QuotaSelected.Contains("dsh.balance"), "remove quota item");
            AssertPosition("quota item");
            int count = w.RebuildCount;
            w.OnQuotaUpdated();
            w.OnQuotaUpdated();
            Layout();
            Check(w.RebuildCount == count + 2, "consecutive background refreshes");
            AssertPosition("background refresh");
            Click("外观与字体");
            Check(w._paneScroll!.VerticalOffset == 0, "other pane starts at top");
            Click("额度与消费");
            Check(w._paneScroll!.VerticalOffset == 0 && !w.LedgersExpanded, "no stale viewport on navigation");
            Console.WriteLine($"Quota display, items and refresh retained {position:0.#} DIP. Navigation starts at the top.");

            Click("账号与接口");
            var outer = w._paneScroll!;
            outer.ScrollToBottom();
            Layout();
            double pageOffset = outer.VerticalOffset;
            ScrollViewer ProviderList() => MainWindow.Descendants(card).OfType<ScrollViewer>().Single(s => s.Name == "ProviderList");
            var list = ProviderList();
            TextBox Search() => MainWindow.Descendants((Grid)ProviderList().Parent).OfType<TextBox>().Single();
            var search = Search();
            double searchTop = search.TranslatePoint(new Point(), outer).Y;
            Check(list.ScrollableHeight > 0 && list.ComputedVerticalScrollBarVisibility == Visibility.Collapsed,
                "provider viewport has overflow and no visible bar");
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                { RoutedEvent = Mouse.MouseWheelEvent };
            list.RaiseEvent(wheel);
            Layout();
            Check(wheel.Handled && (SystemParameters.WheelScrollLines == 0 || list.VerticalOffset > 0),
                "wheel scrolls provider list");
            list.ScrollToBottom();
            Layout();
            Grid LastProvider() => ((StackPanel)list.Content).Children.OfType<Grid>().Last();
            var last = LastProvider();
            double lastY = last.TranslatePoint(new Point(), list).Y;
            Check(lastY >= 0 && lastY + last.ActualHeight <= list.ActualHeight + 1,
                "last provider is fully visible");
            last.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            Layout();
            Check(w.SelectedExtraProvider == SettingsPanes.ExtraCatalog[^1].Id &&
                Math.Abs(list.VerticalOffset - list.ScrollableHeight) < 1, "select last provider without jumping");
            search.Text = "kimi";
            Layout();
            Check(list.VerticalOffset == 0 && MainWindow.Descendants(list).OfType<TextBlock>().Any(t => t.Text == "Kimi Code"),
                "filtered result is visible from the top");
            Check(ReferenceEquals(search, Search()) && w.ExtraSearch == "kimi" && search.Text == "kimi" &&
                Math.Abs(search.TranslatePoint(new Point(), outer).Y - searchTop) < 1 &&
                Math.Abs(outer.VerticalOffset - pageOffset) < 1, "search stays in place while filtering");
            w.OnQuotaUpdated();
            Layout();
            Check(Search().Text == "kimi", "search survives account refresh");
            Console.WriteLine("Provider wheel, last row selection, fixed search field and refresh passed.");
        }
        finally
        {
            (app.MainWindow, AppSettings.Ambient, AppSettings.Language, AppSettings.QuotaShowUsed, AppSettings.QuotaSelected) = previous;
            w.Close();
        }
    }
}
#endif
