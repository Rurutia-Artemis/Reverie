using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace ReverieWin;

/// <summary>One continuous window brush, including the title and caption buttons.</summary>
internal sealed class ThemedFrame : Grid
{
    private const int Caption = 32, Grip = 6;
    private readonly Window _window;
    private readonly Border _body = new();
    private readonly StackPanel _controls = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _title = new() { FontFamily = Sk.InterfaceFont, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Image _icon = new() { Source = SeaSunset.Icon, Width = 16, Height = 16, Margin = new Thickness(12,0,7,0) };
    private Button? _maximize;
    private bool _hotMax, _pressedMax;
    private SettingsTheme _theme = SettingsTheme.For("night");

    public static ThemedFrame? Attach(Window window)
    {
        // Keep the OS-provided buttons for Windows accessibility themes.
        if (SystemParameters.HighContrast) return null;
        var content = window.Content as UIElement;
        window.Content = null;
        var frame = new ThemedFrame(window);
        frame.Body = content;
        window.Content = frame;
        return frame;
    }

    internal UIElement? Body { set => _body.Child = value; }

    private ThemedFrame(Window window)
    {
        _window = window;
        bool resize = window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = resize ? Caption - Grip : Caption,
            ResizeBorderThickness = new Thickness(resize ? Grip : 0),
            GlassFrameThickness = new Thickness(0,1,0,0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(Caption) });
        RowDefinitions.Add(new RowDefinition());
        RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _icon, _title } });
        Children.Add(_controls);
        SetRow(_body, 1);
        Children.Add(_body);
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(HitTestCaption);
            if (OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))
            {
                int none = -2, round = 2;
                DwmSetWindowAttribute(handle, 34, ref none, sizeof(int)); // DWMWA_BORDER_COLOR
                DwmSetWindowAttribute(handle, 33, ref round, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE
            }
        };
        window.StateChanged += (_, _) =>
        {
            UpdateInsets(VisualTreeHelper.GetDpi(window));
            Refresh(_theme);
        };
        window.DpiChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, window)) UpdateInsets(e.NewDpi);
        };
    }

    private void UpdateInsets(DpiScale scale)
    {
        if (_window.WindowState != WindowState.Maximized) { Margin = default; return; }
        // The invisible resize frame extends beyond the monitor when maximized.
        // WPF's WindowResizeBorderThickness omits the padded part of that frame.
        const int SM_CXSIZEFRAME = 32, SM_CYSIZEFRAME = 33, SM_CXPADDEDBORDER = 92;
        uint dpi = (uint)Math.Round(scale.PixelsPerInchX);
        int pad = GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi);
        double x = (pad + GetSystemMetricsForDpi(SM_CXSIZEFRAME, dpi)) / scale.DpiScaleX;
        double y = (pad + GetSystemMetricsForDpi(SM_CYSIZEFRAME, dpi)) / scale.DpiScaleY;
        Margin = new Thickness(x,y,x,y);
    }

    internal void Refresh(SettingsTheme theme)
    {
        _theme = theme;
        _hotMax = false;
        _title.Text = _window.Title;
        _title.Foreground = theme.TextBrush;
        _controls.Children.Clear();
        if (_window.ResizeMode != ResizeMode.NoResize)
        {
            AddButton("\uE921", Sk.L("最小化","Minimize"), () => SystemCommands.MinimizeWindow(_window));
            if (_window.ResizeMode != ResizeMode.CanMinimize)
            {
                bool zoom = _window.WindowState == WindowState.Maximized;
                _maximize = zoom
                    ? AddButton("\uE923", Sk.L("还原","Restore"), () => SystemCommands.RestoreWindow(_window))
                    : AddButton("\uE922", Sk.L("最大化","Maximize"), () => SystemCommands.MaximizeWindow(_window));
            }
        }
        AddButton("\uE8BB", Sk.L("关闭","Close"), () => SystemCommands.CloseWindow(_window), close: true);
    }

    private Button AddButton(string glyph, string label, Action action, bool close = false)
    {
        var mark = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 10, Foreground = _theme.TextBrush, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        var face = new Border { Width = 46, Height = Caption, Background = Brushes.Transparent, Child = mark };
        var button = new Button { Content = face, Template = SkButton.BuildEmptyTemplate(), ToolTip = label, IsTabStop = false };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        AutomationProperties.SetName(button, label);
        button.MouseEnter += (_, _) =>
        {
            face.Background = close ? Sk.Brush(Sk.Hex("C42B1C")) : _theme.Ink08;
            if (close) mark.Foreground = Brushes.White;
        };
        button.MouseLeave += (_, _) =>
        {
            face.Background = Brushes.Transparent;
            mark.Foreground = _theme.TextBrush;
        };
        button.Click += (_, _) => action();
        _controls.Children.Add(button);
        return button;
    }

    private bool OverMax(Point screen) => _maximize is { IsLoaded:true, IsEnabled:true }
        && new Rect(_maximize.RenderSize).Contains(_maximize.PointFromScreen(screen));

    // Keep HTMAXBUTTON for Snap Layouts, but own the press: the native caption
    // tracker would draw a second system button at the OS's default coordinates.
    private IntPtr HitTestCaption(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCHITTEST = 0x84, WM_NCMOUSEMOVE = 0xA0, WM_NCMOUSELEAVE = 0x2A2, WM_MOUSEMOVE = 0x200;
        const int WM_NCLBUTTONDOWN=0xA1, WM_NCLBUTTONUP=0xA2, WM_NCLBUTTONDBLCLK=0xA3;
        const int WM_LBUTTONUP=0x202, WM_CAPTURECHANGED=0x215, WM_CANCELMODE=0x1F;
        const int HTSYSMENU = 3, HTMAXBUTTON = 9;
        static Point Position(IntPtr value) => new((short)value.ToInt64(), (short)(value.ToInt64() >> 16));
        if (msg is WM_NCLBUTTONDOWN or WM_NCLBUTTONDBLCLK && wParam == HTMAXBUTTON && OverMax(Position(lParam)))
        {
            handled = true;
            SetCapture(hwnd);
            _pressedMax = GetCapture()==hwnd;
            return IntPtr.Zero;
        }
        if (_pressedMax && msg is WM_CAPTURECHANGED or WM_CANCELMODE)
        {
            _pressedMax = false;
            if (msg==WM_CANCELMODE && GetCapture()==hwnd) ReleaseCapture();
        }
        if (_pressedMax && msg is WM_LBUTTONUP or WM_NCLBUTTONUP)
        {
            handled = true;
            _pressedMax = false;
            var screen = Position(lParam);
            if (msg == WM_LBUTTONUP)
            {
                var source = HwndSource.FromHwnd(hwnd);
                if (source?.CompositionTarget is { } target)
                    screen = _window.PointToScreen(target.TransformFromDevice.Transform(screen));
            }
            var click = GetCapture()==hwnd && OverMax(screen);
            if (GetCapture()==hwnd) ReleaseCapture();
            if (click) _maximize?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return IntPtr.Zero;
        }
        if (msg == WM_NCHITTEST && IsLoaded)
        {
            var screen = Position(lParam);
            var point = PointFromScreen(screen);
            if (point.Y < 0 || point.Y >= Caption) return IntPtr.Zero;
            if (_window.WindowState != WindowState.Maximized && point.Y < Grip) return IntPtr.Zero;
            if (OverMax(screen))
            {
                handled = true;
                return HTMAXBUTTON;
            }
            if (new Rect(_icon.RenderSize).Contains(_icon.PointFromScreen(screen)))
            {
                handled = true;
                return HTSYSMENU;
            }
        }
        if (msg is WM_NCMOUSEMOVE or WM_NCMOUSELEAVE or WM_MOUSEMOVE && _maximize?.Content is Border face)
        {
            bool hot = msg == WM_NCMOUSEMOVE && wParam == HTMAXBUTTON;
            if (hot != _hotMax)
            {
                _hotMax = hot;
                face.Background = hot ? _theme.Ink08 : Brushes.Transparent;
            }
        }
        return IntPtr.Zero;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
}
