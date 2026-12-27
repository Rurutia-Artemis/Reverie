using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

public sealed partial class SettingsPanes
{
    internal FrameworkElement BuildPanelTone(PanelMonitor display)
    {
        var tone = AppSettings.ToneFor(display);
        var group = new StackPanel();
        var host = _w.Host;
        var chartTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        var compareTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        bool dirty = false, saveFailed = false;
        var status = _b.Text("", 13, 480, Sk.Brush(T.Text2), true);
        var warmthValue = _b.Text("", 14, 560);
        var tintValue = _b.Text("", 14, 560);
        SkSlider warmthSlider = null!, tintSlider = null!;

        void RenewChart()
        {
            if (!chartTimer.IsEnabled) return;
            chartTimer.Stop();
            chartTimer.Start();
        }

        Button ActionButton(string label, Action action, SkTone style = SkTone.Ghost)
        {
            var button = _b.Button(label, action, style);
            AutomationProperties.SetName(button, label);
            return button;
        }

        FrameworkElement Slider(bool warmth, string title, string low, string high, TextBlock value)
        {
            int Get() => warmth ? tone.Warmth : tone.Tint;
            void Change(double v)
            {
                tone = warmth ? tone with { Warmth = (int)v } : tone with { Tint = (int)v };
                dirty = true;
                compareTimer.Stop();
                RenewChart();
                Paint();
            }

            var row = _b.SliderRow(Get(), -100, 100, false, low, high, Change);
            var slider = row.Children.OfType<SkSlider>().Single();
            if (warmth) warmthSlider = slider;
            else tintSlider = slider;
            slider.Focusable = true;
            AutomationProperties.SetName(slider, title);
            slider.LostMouseCapture += (_, _) => { RenewChart(); Commit(); };
            slider.KeyDown += (_, e) =>
            {
                int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 5 : 1;
                int? next = e.Key switch
                {
                    Key.Left => Get() - step, Key.Right => Get() + step,
                    Key.Home => -100, Key.End => 100, Key.Space => 0, _ => null
                };
                if (next == null) return;
                Change(Math.Clamp(next.Value, -100, 100));
                Commit();
                e.Handled = true;
            };
            value.Width = 42;
            value.TextAlignment = TextAlignment.Right;
            value.VerticalAlignment = VerticalAlignment.Center;
            return _b.Item(title, trailing: _b.HStack(14, row, value));
        }

        var chartText = _b.Text("", 13, 640);
        var compareText = _b.Text("", 13, 640);
        var chart = SkButton.Make(chartText, () => { }, SkTone.Ghost, T);
        var compare = SkButton.Make(compareText, () => { }, SkTone.Ghost, T);
        var sample = ToneChart.Build(.16);
        var reference = ToneChart.Build(.5);
        chart.Click += (_, _) =>
        {
            if (chartTimer.IsEnabled) chartTimer.Stop();
            else chartTimer.Start();
            Paint();
        };
        compare.Click += (_, _) =>
        {
            RenewChart();
            if (compareTimer.IsEnabled) compareTimer.Stop();
            else compareTimer.Start();
            Paint();
        };
        sample.Width = 164;
        sample.Height = 40;
        sample.CornerRadius = new CornerRadius(4);
        var guide = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        guide.Children.Add(_b.Text(L("主屏参考色", "Reference colors"), 15, 560));
        guide.Children.Add(status);
        var tools = _b.HStack(8, sample, chart, compare);
        var top = new DockPanel { Margin = new Thickness(20, 12, 20, 12), MinHeight = 40 };
        DockPanel.SetDock(tools, Dock.Right);
        top.Children.Add(tools);
        top.Children.Add(guide);
        group.Children.Add(top);
        group.Children.Add(_b.Hairline());
        group.Children.Add(Slider(true, L("冷暖", "Temperature"), L("冷", "Cool"), L("暖", "Warm"), warmthValue));
        group.Children.Add(_b.Hairline());
        group.Children.Add(Slider(false, L("色调", "Tint"), L("绿", "Green"), L("紫", "Pink"), tintValue));

        // Expand below the controls so opening or timing out the chart never
        // moves the sliders. Only the speaker's copy passes through StageView.
        reference.Height = 196;
        reference.Margin = new Thickness(20, 0, 20, 20);
        reference.CornerRadius = new CornerRadius(10);
        AutomationProperties.SetName(reference, L("主屏原色对照卡", "Unadjusted reference chart"));
        group.Children.Add(reference);

        void Paint()
        {
            bool comparing = compareTimer.IsEnabled, showing = chartTimer.IsEnabled;
            bool live = host?.PreviewPanelTone(display, comparing ? default : tone, showing) == true;
            if (!live)
            {
                chartTimer.Stop();
                compareTimer.Stop();
                comparing = showing = false;
            }
            sample.Visibility = showing ? Visibility.Collapsed : Visibility.Visible;
            reference.Visibility = showing ? Visibility.Visible : Visibility.Collapsed;
            chartText.Text = showing ? L("收起色卡", "Hide chart") : L("显示色卡", "Show chart");
            compareText.Text = comparing ? L("返回校色", "Resume") : L("看原色 3 秒", "Original · 3s");
            AutomationProperties.SetName(chart, chartText.Text);
            AutomationProperties.SetName(compare, compareText.Text);
            chart.IsEnabled = live;
            compare.IsEnabled = live && tone != default;
            chart.Opacity = live ? 1 : .45;
            compare.Opacity = compare.IsEnabled ? 1 : .45;
            status.Text = saveFailed ? L("保存失败，请重试", "Save failed. Please retry.")
                : !live ? L("恢复副屏后生效", "Applies when the panel resumes.")
                : comparing ? L("副屏正在显示原色", "Panel shows original colors")
                : showing ? L("对照两块屏幕的白色和灰阶调整，主屏保持原色。", "Match whites and grays. The reference stays unchanged.")
                : host?.NativeWallpaperVisible == true ? L("原生场景不参与校色", "Native scenes are unaffected.")
                : L("白色偏蓝时，向暖调节", "If white looks blue, try Warm.");
            status.Foreground = Sk.Brush(saveFailed ? T.Danger : T.Text2);
            warmthValue.Text = tone.Warmth.ToString("+0;-0;0");
            tintValue.Text = tone.Tint.ToString("+0;-0;0");
            warmthSlider.Value = tone.Warmth;
            tintSlider.Value = tone.Tint;
        }

        void Commit(bool original = false)
        {
            if (!dirty) return;
            dirty = false;
            saveFailed = !AppSettings.SaveTone(display, tone, original);
            if (saveFailed) tone = AppSettings.ToneFor(display);
            Paint();
        }
        void SetOriginal(bool original)
        {
            RenewChart();
            compareTimer.Stop();
            var value = original ? default : AppSettings.CustomToneFor(display);
            if (!original && value == tone)
            {
                // A new profile starts at neutral. Let the user choose both values.
                chartTimer.Start();
                Paint();
                warmthSlider.Focus();
                return;
            }
            tone = value;
            dirty = true;
            Commit(original);
        }

        chartTimer.Tick += (_, _) =>
        {
            if (warmthSlider.IsMouseCaptured || tintSlider.IsMouseCaptured) return;
            chartTimer.Stop();
            Paint();
        };
        compareTimer.Tick += (_, _) => { compareTimer.Stop(); Paint(); };
        group.Unloaded += (_, _) =>
        {
            chartTimer.Stop();
            compareTimer.Stop();
            host?.PreviewPanelTone(display, AppSettings.ToneFor(display), false);
        };
        var actions = _b.HStack(8,
            ActionButton(L("恢复原色", "Reset"), () => SetOriginal(true)),
            ActionButton(L("自定义", "Custom"), () => SetOriginal(false), SkTone.Primary));
        Paint();
        return _b.Section(L("副屏校色", "Panel color"), L("仅此屏幕 · 自动保存", "Saved per display"),
            actions, _b.Group(group));
    }
}
