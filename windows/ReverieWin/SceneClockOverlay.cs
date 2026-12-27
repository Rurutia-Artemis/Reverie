using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

// DWM draws a live scene above its destination's WPF content. Keep only the
// clock in a separate, click-through surface owned by that destination.
internal sealed class SceneClockOverlay : IDisposable
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    private const int OverlayStyles = WsExTransparent | WsExToolWindow | WsExNoActivate;
    private const int WsExLayered = 0x00080000, WmDisplayChange = 0x007E;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Bounds bounds);

    private readonly Window _owner, _window;
    private readonly PanelMonitor _screen;
    private readonly AmbientClock _clock;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _disposed;
    internal void Avoid(Rect[] pets)=>_clock.Avoid(pets);

    private SceneClockOverlay(Window owner, PanelMonitor screen, AmbientPlan plan, string theme)
    {
        _owner = owner;
        _screen = screen;
        var canvas = BoardCanvas.FromScreen(screen.Width, screen.Height);
        _clock = new AmbientClock(plan, canvas, Palette.For(theme).Text)
        {
            Width = canvas.Width, Height = canvas.Height
        };
        _window = new Window
        {
            Title = "Reverie · Scene clock", Owner = owner, Topmost = owner.Topmost,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true, Background = Brushes.Transparent, Opacity = 0,
            ShowInTaskbar = false, ShowActivated = false, Focusable = false, IsHitTestVisible = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = owner.Left, Top = owner.Top, Width = owner.ActualWidth, Height = owner.ActualHeight,
            Content = new Viewbox
            {
                Child = _clock, Stretch = Stretch.Fill,
                Effect = PanelToneEffect.Create(AppSettings.ToneFor(screen))
            }
        };
        _window.Closed += OnClosed;
        _owner.Closed += OnOwnerClosed;
        _owner.IsVisibleChanged += OwnerVisibilityChanged;
        _owner.StateChanged += OwnerChanged;
        _timer.Tick += Tick;
    }

    internal static SceneClockOverlay? Open(Window owner, PanelMonitor screen, AmbientPlan plan, string theme)
    {
        if (screen.Primary || !owner.IsVisible || owner.WindowState == WindowState.Minimized) return null;
        SceneClockOverlay? overlay = null;
        try
        {
            overlay = new SceneClockOverlay(owner, screen, plan, theme);
            var hwnd = new WindowInteropHelper(overlay._window).EnsureHandle();
            HwndSource.FromHwnd(hwnd)?.AddHook(overlay.WndProc);
            EnablePassThrough(hwnd);
            if (overlay.ShowOnTarget()) return overlay;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or COMException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
        overlay?.Dispose();
        return null;
    }

    private bool Aligned(Window window) =>
        GetWindowRect(new WindowInteropHelper(window).Handle, out var r) &&
        _screen.MatchesBounds(r.Left, r.Top, r.Right, r.Bottom);

    // WPF hit testing alone would still intercept clicks over the digits.
    private static void EnablePassThrough(IntPtr hwnd)
    {
        int style = GetWindowLong(hwnd, GwlExStyle);
        if ((style & OverlayStyles) != OverlayStyles)
            SetWindowLong(hwnd, GwlExStyle, style | OverlayStyles);
    }

    private bool ShowOnTarget()
    {
        if (!Aligned(_owner) || !ScreenLocator.All().Contains(_screen)) return false;
        _window.Opacity = 0;
        if (!_window.IsVisible) _window.Show();
        var hwnd = new WindowInteropHelper(_window).Handle;
        EnablePassThrough(hwnd);
        const int required = OverlayStyles | WsExLayered;
        if ((GetWindowLong(hwnd, GwlExStyle) & required) != required ||
            !MainWindow.PlaceOnDisplay(_window, _screen)) return false;
        _clock.RefreshTime(DateTime.Now);
        _window.Opacity = 1;
        _timer.Start();
        return true;
    }

    internal void Place()
    {
        if (!_disposed) _clock.Place();
    }

    private void Tick(object? sender, EventArgs args)
    {
        if (!Aligned(_owner) || !Aligned(_window)) { Dispose(); return; }
        _clock.RefreshTime(DateTime.Now);
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmDisplayChange && !_disposed)
        {
            // Never leave the clock visible on the primary screen during hotplug.
            _window.Opacity = 0;
            _window.Dispatcher.InvokeAsync(() => OwnerChanged(null, EventArgs.Empty));
        }
        return IntPtr.Zero;
    }

    private void OwnerVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) =>
        OwnerChanged(sender, EventArgs.Empty);

    private void OnOwnerClosed(object? sender, EventArgs args) => Dispose();

    private void OwnerChanged(object? sender, EventArgs args)
    {
        if (_disposed) return;
        if (!_owner.IsVisible || _owner.WindowState == WindowState.Minimized)
        {
            _timer.Stop();
            _window.Hide();
        }
        else if (!ShowOnTarget()) Dispose();
    }

    private void OnClosed(object? sender, EventArgs args)
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= Tick;
        _owner.Closed -= OnOwnerClosed;
        _owner.IsVisibleChanged -= OwnerVisibilityChanged;
        _owner.StateChanged -= OwnerChanged;
        _window.Closed -= OnClosed;
    }

    public void Dispose()
    {
        if (_disposed) return;
        OnClosed(this, EventArgs.Empty);
        _window.Close();
    }
}
