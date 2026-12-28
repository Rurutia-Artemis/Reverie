using Path = System.IO.Path;
using TextCompositionEventArgs = System.Windows.Input.TextCompositionEventArgs;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WpfPath = System.Windows.Shapes.Path;
using System.Windows.Threading;
using Microsoft.Win32;
using ReverieWin.Services;

namespace ReverieWin;

/// <summary>
/// Windows port of Reverie's landscape stage
/// (<c>Stage.canvas 2304 x 528</c>): Music / Usage / Spend.
/// </summary>
public partial class MainWindow : Window
{
    // ------------------------------------------------------------ win32
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const int WM_HOTKEY = 0x0312;
    private const int HotkeyId = 0x5245;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int VK_Q = 0x51;
    private const int HotkeyPrev = HotkeyId + 1;
    private const int HotkeyNext = HotkeyId + 2;
    // Ctrl+Alt+Arrow is taken by Intel graphics (rotation) on this machine, so global page turn uses PgUp/PgDn.
    private const int VK_PRIOR = 0x21;
    private const int VK_NEXT = 0x22;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct PanelBounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle, out PanelBounds bounds);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr handle, int command);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    private const int WM_TRAYICON = 0x8002;
    private const uint NIM_ADD = 0;
    private const uint NIM_DELETE = 2;
    private const uint NIF_MESSAGE = 0x1;
    private const uint NIF_ICON = 0x2;
    private const uint NIF_TIP = 0x4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATAW data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hinst, string name, uint type, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint flags, UIntPtr id, string? text);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr hMenu, uint flags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    // ------------------------------------------------------------ state
    private readonly SmtcService _smtc = new();
    private readonly UsageService _usage = new();

    private readonly DispatcherTimer _frames = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _meta = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _usageTimer = new() { Interval = TimeSpan.FromSeconds(60) };
    private readonly QuotaStore _quotaStore = new();
    public QuotaStore Quota => _quotaStore;
    private readonly DispatcherTimer _rotate = new() { Interval = TimeSpan.FromSeconds(1) };
    private WindowEvictor? _evictor;
    private CursorFence? _cursorFence;

    private readonly string? _shotPath;
    private bool _forceIdle;
    private (int W, int H)? _sizeArg;
    private readonly string? _settingsShot;
    private readonly string? _settingsPage;
    private readonly string? _settingsLang;
    private readonly bool _lyricDemo =
        Environment.GetCommandLineArgs().Any(a => a.Equals("--lyric-demo", StringComparison.OrdinalIgnoreCase));
    // Original test copy for line wrapping, translation and timeline checks.
    private static readonly List<LrcLine> LyricDemoLines = new()
    {
        new LrcLine { Time = 0, Text = "Wet shoes on the cedar pier", Tr = "" },
        new LrcLine { Time = 10, Text = "Ferry lights drift by", Tr = "" },
        new LrcLine { Time = 20, Text = "A gull folds its wings", Tr = "海鸥收翅" },
        new LrcLine { Time = 30, Text = "I count the empty benches", Tr = "" },
        new LrcLine { Time = 40, Text = "You save a seat for dawn", Tr = "" },
    };
    private int _page;
    private bool _idleAutoSwitched;
    private int _idleReturnPage;
    private int _dwell;
    private DateTime _manualUntil = DateTime.MinValue;
    private UsageSnapshot _lastUsage = new();
    private TimeSpan _duration;
    private TimeSpan _anchorPos;
    private DateTime _anchorUtc;
    // Local clock fallback: some players (netease via SMTC) report a 0/0 timeline, so we advance
    // the playhead ourselves from the moment playback started / switched tracks.
    private TimeSpan _estAnchor;
    private DateTime _estUtc;
    private bool _estRunning;
    private bool _playing;
    private List<LrcLine>? _lyrics;
    private string _lyricsKey = "";
    private int _lyricIdx = -1;
    private string _theme = "night";
    private bool _showTranslation = false;
    private Color _accent = Color.FromRgb(0x5B, 0x8C, 0xFF);
    private ColorSampler.AlbumPalette? _album;
    private BitmapSource? _coverSource;
    private BitmapSource? _hdCover;
    private int _coverVersion;
    private readonly Dictionary<string,BitmapSource> _artCache = new();
    private CancellationTokenSource? _artRequest;
    private bool _hasBackdrop;
    private double _backdropLum = 0.5;
    private bool _polling;
    private string _logSongId="";
    private string _lastKey = "";
    private readonly List<string> _changeLog = new();

    public MainWindow()
    {
        _showTranslation = AppSettings.Translation;
        ReadArgs(ref _page, out _shotPath, out _sizeArg);
        var cliArgs = Environment.GetCommandLineArgs();
        for (int ai = 0; ai < cliArgs.Length - 1; ai++)
        {
            if (cliArgs[ai] == "--settings-shot") _settingsShot = cliArgs[ai + 1];
            if (cliArgs[ai] == "--settings-page") _settingsPage = cliArgs[ai + 1];
            if (cliArgs[ai] == "--settings-lang") _settingsLang = cliArgs[ai + 1];
        }
        Closed += OnClosed;
        _originalMonth = _dshMonth = AppSettings.MonthDefault;
        if (Environment.GetCommandLineArgs().Contains("--month")) _originalMonth = _dshMonth = true;
        InitializeComponent();
        Icon = new BitmapImage(new Uri("pack://application:,,,/Resources/icon.png"));
        RefreshBillingMenu();
        _panelTarget = PanelTarget();
        if (_panelTarget is { } rect)
        {
            Left = rect.Left;
            Top = rect.Top;
            Width = rect.Width;
            Height = rect.Height;
        }
        if (_sizeArg is { } snapSize)
        {
            Width = snapSize.W;
            Height = snapSize.H;
        }
        if (_shotPath is null && _settingsShot is null) Opacity = 0;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;

        BindPanelData();

        MouseLeftButtonDown += OnMouseDown;
        KeyDown += OnKeyDown;
    }

    private void BindPanelData()
    {
        _frames.Tick += OnFrame;
        _smtc.TrackChanged += BeginTrackCover;
        _smtc.ThumbnailChanged += ApplySystemCover;
        _smtc.TransportChanging += CancelPendingPosition;
        AttachProgress(ProgressRow, UpdateProgress);
        ProgressRow.SizeChanged += (_,_) => UpdateProgress();
        _meta.Tick += OnMeta;
        _clock.Tick += OnClock;
        _usageTimer.Tick += OnUsageTick;
        _quotaStore.Changed += OnQuotaChanged;
        _rotate.Tick += RotateTick;
        _petTimer.Tick += PollClockObstacles;
    }

    // ------------------------------------------------------------ boot

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        if (_shotPath is not null || _settingsShot is not null) return;
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        RegisterHotKey(hwnd, HotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_Q);
        RegisterHotKey(hwnd, HotkeyPrev, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_PRIOR);
        RegisterHotKey(hwnd, HotkeyNext, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_NEXT);
        if (_panelTarget is {} target && _sizeArg==null) PlacePanel(target);
    }

    private bool PlacePanel(PanelMonitor target) => PlaceOnDisplay(this,target) ||
        (!WindowMode && ScreenLocator.OnSelectedDisplay(new WindowInteropHelper(this).Handle,target));

    internal static bool PlaceOnDisplay(Window window,PanelMonitor target)
    {
        using var pixels = new ScreenLocator.PhysicalPixels();
        var hwnd=new WindowInteropHelper(window).Handle;
        if(hwnd==IntPtr.Zero)return false;
        // On a 125% → 100% move WPF can accept the new position but replace
        // the requested dimensions with the DPI suggestion during SetWindowPos.
        // Re-apply physical pixels once on the destination, without taking focus.
        for(int attempt=0;attempt<2;attempt++)
        {
            if(!SetWindowPos(hwnd,IntPtr.Zero,target.Left,target.Top,target.Width,target.Height,
                SWP_NOZORDER|SWP_NOACTIVATE))return false;
            if(GetWindowRect(hwnd,out var r) && target.MatchesBounds(r.Left,r.Top,r.Right,r.Bottom))return true;
        }
        return false;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_settingsShot is not null)
        {
            Visibility = Visibility.Hidden;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { SettingsWindow.RenderShot(_settingsShot, _settingsPage, _settingsLang); }
                catch (Exception ex)
                {
                    try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "settings-shot-err.txt"), ex.ToString()); } catch { }
                }
                Application.Current.Shutdown();
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            return;
        }
        if (_shotPath is null)
        {
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.PowerModeChanged += OnPowerChanged;
            DpiChanged += OnPanelDpiChanged;
            _displayTimer.Tick += OnDisplayTimer;
            _panelTarget = PanelTarget();
            _panelHiddenForDisplay = _panelTarget is not {} target || !PlacePanel(target);
            RefreshPanelTone();
            if (_panelHiddenForDisplay) Visibility = Visibility.Hidden;
            Opacity = 1;
        }
        _mode = DetectMode();
        InitBoard();
        _theme = AppSettings.Resolve(AppSettings.Theme);
        ApplyTheme();
        SwitchPage(StartPage(_page));
        UpdateClock();
        _frames.Start();
        if (_shotPath is not null && Array.IndexOf(Environment.GetCommandLineArgs(), "--idle") >= 0)
        {
            _forceIdle = true;
            ApplyTrack("", "", "", "", TimeSpan.Zero);
        }
        _meta.Start();
        _clock.Start();
        _usageTimer.Interval = TimeSpan.FromSeconds(Math.Max(15, AppSettings.UsageInterval));
        if(AppSettings.UsageEnabled) _usageTimer.Start();
        if (_shotPath is null)
        {
            _rotate.Start();
            InitTray();
            ListenForDraft();
            _selfCheck = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(2) };
            _selfCheck.Tick += (_, _) => RunSelfCheck();
            _selfCheck.Start();
        }
        _ = RefreshUsageAsync();

        if (_shotPath is not null)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(6500) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                WriteShot(_shotPath);
                Application.Current.Shutdown();
            };
            timer.Start();
        }

        ApplyLayout();
        if (_shotPath is null)
        {
            if(Environment.GetCommandLineArgs().Contains("--show-pet-clock"))
                Dispatcher.InvokeAsync(()=>WatchPetClock(),DispatcherPriority.ContextIdle);
            InstallWheelHook();
            PreviewMouseWheel += OnPreviewWheel;
            StartRemoteBridge();
            StartPanelHelpers();
        }
    }

    private void StopPanelData()
    {
        _closingPanel = true;
        _spectrum?.Dispose();
        DayWeather.Clear();
        _usageTimer.Stop();
        _rotate.Stop();
        _petTimer.Stop();
        _clock.Stop();
        StopAmbient();
        _smtc.CancelSeek();
        _smtc.TrackChanged -= BeginTrackCover;
        _smtc.ThumbnailChanged -= ApplySystemCover;
        _smtc.TransportChanging -= CancelPendingPosition;
        _artRequest?.Cancel();
        _meta.Stop();
        _frames.Stop();
        StopMotion();
        _quotaStore.Changed -= OnQuotaChanged;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        StopPanelData();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        DpiChanged -= OnPanelDpiChanged;
        _displayTimer.Stop();
        _selfCheck?.Stop();
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                var data = NewTrayData(hwnd);
                Shell_NotifyIconW(NIM_DELETE, ref data);
                UnregisterHotKey(hwnd, HotkeyId);
                UnregisterHotKey(hwnd, HotkeyPrev);
                UnregisterHotKey(hwnd, HotkeyNext);
            }
            if (_trayIcon != IntPtr.Zero) DestroyIcon(_trayIcon);
        }
        catch { }
        _trayIcon = IntPtr.Zero;
        _evictor?.Dispose();
        _evictor = null;
        _cursorFence?.Dispose();
        _cursorFence = null;
        UninstallWheelHook();
        StopRemoteBridge();
        // ShutdownMode is OnExplicitShutdown: closing the panel must really exit the process.
        Application.Current.Shutdown();
    }

    private readonly DispatcherTimer _displayTimer = new();
    private PanelMonitor? _panelTarget;
    private bool _closingPanel;
    private void OnDisplayChanged(object? s, EventArgs e) => SchedulePanelCheck(350);
    private void OnPowerChanged(object s, PowerModeChangedEventArgs e)
    {
        if (e.Mode==PowerModes.Resume) SchedulePanelCheck(1100);
    }
    private void OnPanelDpiChanged(object s, DpiChangedEventArgs e)
    {
        if(ReferenceEquals(e.OriginalSource,this)) SchedulePanelCheck(100);
    }
    private void SchedulePanelCheck(int ms)
    {
        if(Dispatcher.HasShutdownStarted) return;
        Dispatcher.InvokeAsync(()=>{
            if(_closingPanel) return;
            _displayTimer.Stop();
            _displayTimer.Interval = TimeSpan.FromMilliseconds(ms);
            _displayTimer.Start();
        });
    }
    private void OnDisplayTimer(object? sender, EventArgs e)
    {
        _displayTimer.Stop();
        SyncPanel(false);
    }

    private void SyncPanel(bool force, bool notifySettings=true)
    {
        if(_closingPanel || _shotPath is not null) return;
        if(_released)return;
        using var pixels = new ScreenLocator.PhysicalPixels();
        var target=PanelTarget();
        var hwnd=new WindowInteropHelper(this).Handle;
        bool measured=GetWindowRect(hwnd,out var bounds);
        bool aligned=target is {} current && measured &&
            current.MatchesBounds(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom);
        if (_tracePanel && (!IsWindowVisible(hwnd) || !aligned || !_panelTraceReported))
        {
            _panelTraceReported = true;
            TracePanel($"sync target={target?.Left},{target?.Top},{target?.Width}x{target?.Height} windowRect={bounds.Left},{bounds.Top},{bounds.Right-bounds.Left}x{bounds.Bottom-bounds.Top} measured={measured} aligned={aligned} primary={target?.Primary}");
        }
        // A rejected resize is not a disconnect. If Windows still places the
        // panel on the selected device, keep rendering and retry on the next tick.
        if (target is { } rect && (aligned || PlacePanel(rect)))
        {
            if (!_panelHiddenForDisplay) RestorePanelIfHidden(hwnd,rect);
            if(!force && !_panelHiddenForDisplay && _panelTarget==rect) return;
            _panelTarget=rect;
            if (_panelHiddenForDisplay)
            {
                _panelHiddenForDisplay = false;
                Visibility = Visibility.Visible;
                PlacePanel(rect);
                RestorePanelIfHidden(hwnd,rect);
            }
            _evictor?.ScanNow();
            RefreshCanvasAfterScreenChange();
        }
        else
        {
            if(_panelHiddenForDisplay && !force) return;
            _panelTarget=null;
            // Auxiliary screen unplugged: hide the panel and wait for it to return
            // (the tray icon stays available for settings / quit).
            _panelHiddenForDisplay = true;
            _spectrum?.Stop();
            _smtc.CancelSeek();
            CancelPendingPosition();
            HideEngine();
            Visibility = Visibility.Hidden;
        }
        RefreshPanelTone();
        _cursorFence?.Refresh();
        if(notifySettings)_settingsWindow?.OnPanelChanged();
    }

    private bool _panelHiddenForDisplay;
    private DispatcherTimer? _selfCheck;
    private bool _revealQueued;
    private readonly bool _tracePanel = Environment.GetEnvironmentVariable("REVERIE_TRACE_PANEL") == "1";
    private bool _panelTraceReported;
    private int _panelTraceCount;
    private void TracePanel(string reason)
    {
        if (!_tracePanel || _panelTraceCount++ >= 512) return;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            File.AppendAllText(Path.Combine(AppSettings.FolderPath,"panel-health.log"),
                $"{DateTime.Now:HH:mm:ss.fff} {Environment.ProcessId} {reason} native={IsWindowVisible(hwnd)} wpf={Visibility} state={WindowState} disconnected={_panelHiddenForDisplay} release={_released} window={WindowMode} closing={_closingPanel} timer={_displayTimer.IsEnabled} allow={MayRestorePanel} queued={_revealQueued}\n");
        }
        catch (Exception) { /* Diagnostic failures must not affect the display. */ }
    }

    private bool MayRestorePanel => !_closingPanel && !_released && !_panelHiddenForDisplay &&
        !_simulator && !WindowMode && _shotPath is null && _settingsShot is null &&
        !Dispatcher.HasShutdownStarted && WindowState == WindowState.Normal;

    private void RestorePanelIfHidden(IntPtr hwnd, PanelMonitor screen)
    {
        if (screen.Primary || !MayRestorePanel || IsWindowVisible(hwnd) || IsIconic(hwnd)) return;
        if (!ScreenLocator.OnSelectedDisplay(hwnd,screen)) return;
        // WPF and the native window can disagree after a shell hide. Use the
        // same no-activation show command as a manual resume, on the UI thread.
        if (Visibility != Visibility.Visible) Visibility = Visibility.Visible;
        if (!IsWindowVisible(hwnd))
        {
            const int SW_SHOWNOACTIVATE = 4;
            ShowWindow(hwnd,SW_SHOWNOACTIVATE);
            TracePanel("show");
        }
        if (IsWindowVisible(hwnd)) PlacePanel(screen);
    }

    // A hidden panel may no longer receive a rendering tick. Check after the
    // native hide completes, outside the message callback. Re-resolve the display
    // and recheck release/disconnect so an old message cannot reclaim a screen.
    private void QueuePanelReveal(IntPtr hwnd)
    {
        if (_revealQueued || !MayRestorePanel || _panelTarget is not {Primary:false}) return;
        _revealQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _revealQueued = false;
            TracePanel("dispatch");
            if (!MayRestorePanel || new WindowInteropHelper(this).Handle != hwnd ||
                IsWindowVisible(hwnd) || IsIconic(hwnd)) return;
            if (ScreenLocator.Peek() is {Primary:false} screen && _panelTarget == screen)
                RestorePanelIfHidden(hwnd,screen);
        }, DispatcherPriority.Normal);
    }

    // ------------------------------------------------------------ theme

    private enum StageMode { Dark, Light }

    private StageMode _mode = StageMode.Dark;
    private Color _themeText = Color.FromRgb(0xF5, 0xF5, 0xF7);

    private static StageMode DetectMode()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int v && v == 0) return StageMode.Dark;
        }
        catch
        {
            // fall through
        }
        return StageMode.Dark;
    }

    public void OpenSettingsSoon() => Dispatcher.BeginInvoke(OpenSettings);

    /// <summary>Called when the tray is clicked, or a second launch asks the running instance to surface.</summary>
    public void WakeFromTray() => OpenSettings();
    public void ApplyThemeLive()
    {
        _theme = AppSettings.Resolve(AppSettings.Theme);
        ApplyTheme();
    }

    // Adjust the current song in place. Reloading the layout here would cancel
    // an active drag and restart the page's rotation timer.
    internal void ApplyCoverTintLive()
    {
        if (CurrentTint.Enabled && _hasBackdrop && (_hdCover ?? _coverSource) is {} bestCover)
            UpdateBackdrop(bestCover);
        else
        {
            ApplyMusicBackdropShade();
            ApplyAlbumGlow();
            PublishRemote();
        }
        if (_boardVisible && _boardPage is { HasMusic:true } page && !BehindPage(page))
            RenderBoardCurrent();
    }

    public void ApplyLookLive()
    {
        try { ReloadBoardFromSettings(); } catch { }
    }
    public void ApplyLayoutLive() => ApplyLayout();
    public void ApplyUsageIntervalLive()
    {
        _usageTimer.Interval = TimeSpan.FromSeconds(Math.Max(15, AppSettings.UsageInterval));
        _ = RefreshUsageAsync();
    }
    public void ApplyBillingLive() => _ = RefreshUsageAsync();
    public void RunOnUi(Action action) => Dispatcher.BeginInvoke(action);
    public void ApplyTranslationLive()
    {
        _showTranslation = AppSettings.Translation;
        UpdateTranslationButton();
        try { SwitchPage(_page); } catch { }
    }
    public void ApplySpendPeriodLive(bool month)
    {
        _originalMonth = _dshMonth = month;
        ApplySpend();
        if (_boardVisible) RenderBoardCurrent();
    }
    public void ApplyCostStyleLive()
    {
        ApplySpend();
        if (_boardVisible) RenderBoardCurrent();
    }
    public void ForceSpendRefresh()
    {
        if(!AppSettings.UsageEnabled)return;
        AppSettings.CostScanAt = DateTime.Now;
        AppSettings.Save();
        _ = RefreshUsageAsync();
    }
    public void ForceUsageRefresh()
    {
        _ = RefreshUsageAsync();
        _ = _quotaStore.RefreshIfOldAsync(true);
    }
    public void ForceQuotaRefresh()
    {
        _ = RefreshRateAsync(true);
        _ = _quotaStore.RefreshIfOldAsync(true);
    }
    /// <summary>Re-render the usage page after settings such as item selection / show-used change.</summary>
    public void ApplyUsageLive()
    {
        if (_lastUsage.At > DateTime.MinValue)
        {
            ApplyUsage(_lastUsage);
            if (_boardVisible) RenderBoardCurrent();
        }
        else _ = RefreshUsageAsync();
    }
    internal void ApplyDisplayLive()
    {
        HideEngine();
        StartPanelHelpers();
        SyncPanel(true,notifySettings:false);
    }
    public void ApplyCursorFenceLive() => _cursorFence?.Refresh();
    internal void ApplyWindowGuardLive() => _evictor?.ScanNow();
    public void RepinPanel() => SyncPanel(true);

    /// <summary>Port of AppDelegate.runSelfCheck: re-assert the panel frame on the target display every 2s.</summary>
    private void RunSelfCheck()
    {
        if (_tracePanel && (_displayTimer.IsEnabled || _released || _closingPanel || DateTime.Now.Second<2)) TracePanel("tick");
        if(!_displayTimer.IsEnabled) SyncPanel(false);
    }

    private void RefreshCanvasAfterScreenChange()
    {
        if (_boardSettings is null) return;
        try { UpdateCanvasForWindow(); SwitchPage(_page); } catch { }
    }

    internal void ApplyFinishLive()
    {
        var p = Palette.For(_theme);
        Resources["PanelFinishBrush"] = BackdropFinish.Panel(p);
        Resources["AlbumFinishBrush"] = BackdropFinish.Album(p);
    }

    private void ApplyTheme()
    {
        var p = Palette.For(_theme);
        var dark = p.Dark;
        _themeText = p.Text;

        Resources["Ink"] = new SolidColorBrush(p.Text);
        Resources["Ink2"] = new SolidColorBrush(p.Text2);
        Resources["Ink3"] = new SolidColorBrush(p.Text3);
        Resources["Warn"] = new SolidColorBrush(p.Warn);
        Resources["Like"] = new SolidColorBrush(p.Like);
        Resources["CardBg"] = new LinearGradientBrush(
            new GradientStopCollection { new GradientStop(p.PanelTop, 0), new GradientStop(p.PanelBottom, 1) },
            new System.Windows.Point(0.5, 0), new System.Windows.Point(0.5, 1));
        var ink = p.Ink;
        byte InkA(double alpha) => (byte)Math.Round(255 * Math.Clamp(alpha * p.InkScale, 0, 1));
        Color InkC(double alpha) => Color.FromArgb(InkA(alpha), ink.R, ink.G, ink.B);
        Resources["InkTrack"] = new SolidColorBrush(InkC(0.10));
        Resources["InkTrackStrong"] = new SolidColorBrush(InkC(0.22));
        Resources["InkLine"] = new SolidColorBrush(InkC(0.10));
        Resources["InkPill"] = new SolidColorBrush(InkC(0.14));
        Resources["InkHover"] = new SolidColorBrush(InkC(0.08));
        Resources["CardBorder"] = new LinearGradientBrush(
            new GradientStopCollection { new GradientStop(InkC(0.13), 0), new GradientStop(InkC(0.03), 1) },
            new System.Windows.Point(0.5, 0), new System.Windows.Point(0.5, 1));
        Resources["CapsuleBg"] = new LinearGradientBrush(
            new GradientStopCollection { new GradientStop(p.CapsuleTop, 0), new GradientStop(p.CapsuleBottom, 1) },
            new System.Windows.Point(0.5, 0), new System.Windows.Point(0.5, 1));
        Resources["CapsuleBorder"] = new LinearGradientBrush(
            new GradientStopCollection { new GradientStop(InkC(0.14), 0), new GradientStop(InkC(0.03), 1) },
            new System.Windows.Point(0.5, 0), new System.Windows.Point(0.5, 1));
        Resources["CardShadow"] = new DropShadowEffect
        {
            Color = Colors.Black,
            Opacity = p.PanelShadow,
            BlurRadius = 36,
            ShadowDepth = 6,
            Direction = 270,
        };

        Background = new SolidColorBrush(p.Bg);
        Root.Background = new SolidColorBrush(p.Bg);
        ApplyFinishLive();

        PageMusic.Background = new SolidColorBrush(p.ForMusic.Bg);
        ApplyMusicBackdropShade();
        ApplyAlbumGlow();
        ClockText.Foreground = new SolidColorBrush(p.Text);
        var onCover = new SolidColorBrush(BdOnCover(p.ForMusic));
        ClockDateText.Foreground = TrackArtist.Foreground = AlbumText.Foreground = onCover;
        ClockDateText.FontWeight = TrackArtist.FontWeight = AlbumText.FontWeight = FontWeights.Normal;
        TrackTitle.Foreground = new SolidColorBrush(p.Text);
        AlbumText.Opacity = .8;
        IdleClock.Foreground = new SolidColorBrush(p.Text);
        IdleDate.Foreground = new SolidColorBrush(p.Text);
        IdleWeekday.Foreground = new SolidColorBrush(p.Text2);
        IdleHint.Foreground = new SolidColorBrush(p.Text2);
        IdlePanel.Background = new SolidColorBrush(p.Bg);
        IdleGlowWarm.Fill = GlowBrush(Color.FromRgb(0xFF, 0x6A, 0x3D), p.IsLight ? 0.13 : 0.14);
        IdleGlowCool.Fill = GlowBrush(Color.FromRgb(0x2F, 0x7B, 0xFF), p.IsLight ? 0.11 : 0.14);
        foreach (var element in new TextBlock[] { UsageToday, UsageClock, SpendToday, SpendClock, SpendTotal })
            element.Foreground = new SolidColorBrush(p.Text);
        foreach (var element in new TextBlock[] { UsageUpdated, UsageDate, SpendDate, SpendTotalLabel })
            element.Foreground = new SolidColorBrush(p.Text2);

        UsageGlowWarm.Fill = GlowBrush(Color.FromRgb(0xFF, 0x6A, 0x3D), p.IsLight ? 0.13 : 0.14);
        UsageGlowBlue.Fill = GlowBrush(Color.FromRgb(0x2F, 0x7B, 0xFF), p.IsLight ? 0.11 : 0.14);
        UsageGlowViolet.Fill = GlowBrush(Color.FromRgb(0x7B, 0x5C, 0xFF), p.IsLight ? 0.11 : 0.14);
        SpendGlowWarm.Fill = GlowBrush(Color.FromRgb(0xFF, 0x6A, 0x3D), p.IsLight ? 0.13 : 0.14);
        SpendGlowCool.Fill = GlowBrush(Color.FromRgb(0x2F, 0x7B, 0xFF), p.IsLight ? 0.11 : 0.14);

        foreach (var lyr in new[] { Lyric0, Lyric1, Lyric2, Lyric3, Lyric4 })
            lyr.Foreground = new SolidColorBrush(p.Text);
        LyricTr.Foreground = RemainText.Foreground = ElapsedText.Foreground = onCover;
        ProgressFill.Background = new SolidColorBrush(p.PlayFill);
        PlayButton.Background = new SolidColorBrush(p.PlayFill);
        PlayButton.Foreground = new SolidColorBrush(p.Dark ? Deep(_accent) : p.PlayIcon);
        PlayButton.Effect = new DropShadowEffect
        {
            Color = Colors.Black,
            Opacity = p.Dark ? 0.35 : 0.18,
            BlurRadius = 14,
            ShadowDepth = 6,
            Direction = 270,
        };
        foreach (var ghost in new[] { ListButton, PrevButton, NextButton })
        {
            ghost.Background = Brushes.Transparent;
            ghost.Foreground = new SolidColorBrush(p.Text);
        }
        PrevButton.Opacity = 0.92;
        NextButton.Opacity = 0.92;
        UpdateTranslationButton();
        CoverFrame.Background = new System.Windows.Media.LinearGradientBrush(
            System.Windows.Media.Color.FromRgb(
                (byte)Math.Min(255, ((Color)p.PanelTop).R + 10),
                (byte)Math.Min(255, ((Color)p.PanelTop).G + 10),
                (byte)Math.Min(255, ((Color)p.PanelTop).B + 12)),
            System.Windows.Media.Color.FromRgb(((Color)p.PanelBottom).R, ((Color)p.PanelBottom).G, ((Color)p.PanelBottom).B),
            new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
        RepaintBeat();
        SwitchPage(_page);
        if (_lastUsage.At > DateTime.MinValue) ApplyUsage(_lastUsage);
        PublishRemote();
    }

    private static Brush GlowBrush(Color c, double a)
    {
        const int N = 128;
        var pixels = new byte[N * N * 4];
        double cx = (N - 1) / 2.0;
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            double dx = (x - cx) / cx, dy = (y - cx) / cx;
            double r = Math.Min(1.0, Math.Sqrt(dx * dx + dy * dy));
            int i = (y * N + x) * 4;
            byte al = (byte)Math.Round(255 * a * (1 - r));
            pixels[i] = (byte)(c.B * al / 255); pixels[i + 1] = (byte)(c.G * al / 255);
            pixels[i + 2] = (byte)(c.R * al / 255); pixels[i + 3] = al;
        }
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(
            N, N, 96, 96, PixelFormats.Pbgra32, null, pixels, N * 4);
        bmp.Freeze();
        var brush = new ImageBrush(bmp) { Stretch = Stretch.Fill };
        brush.Freeze();
        return brush;
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag })
        {
            AppSettings.Theme = tag;
            AppSettings.Save();
            _theme = AppSettings.Resolve(tag);
            ApplyTheme();
            SwitchPage(_page);
        }
    }

    private static readonly Dictionary<string, string> BillingNames = new()
    {
        ["dsh"] = QuotaProviders.DisplayName("dsh"),
        ["coo"] = "Coopanion",
        ["gemini"] = QuotaProviders.DisplayName("gemini"),
    };

    private void Billing_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !tag.StartsWith("billing:")) return;
        var provider = tag["billing:".Length..];
        AppSettings.ToggleMode(provider);
        AppSettings.Save();
        RefreshBillingMenu();
        _ = RefreshUsageAsync();
    }

    private void Settings_Click(object sender, RoutedEventArgs e) { OpenSettings(); }

    private SettingsWindow? _settingsWindow;
    private IntPtr _trayIcon;

    private void OpenSettings()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }
        var window = new SettingsWindow { WindowStartupLocation = WindowStartupLocation.Manual };
        window.Left = (SystemParameters.PrimaryScreenWidth - window.Width) / 2;
        window.Top = (SystemParameters.PrimaryScreenHeight - window.Height) / 2;
        _settingsWindow = window;
        window.SourceInitialized += (_, _) =>
            (PresentationSource.FromVisual(window) as HwndSource)?.AddHook(GuardSettingsBounds);
        window.Closed += (_, _) =>
        {
            _settingsWindow = null;
            _theme = AppSettings.Resolve(AppSettings.Theme);
            ApplyTheme();
            _usageTimer.Interval = TimeSpan.FromSeconds(Math.Max(15, AppSettings.UsageInterval));
            ApplyLayout();
            ReloadBoardFromSettings();
            _ = RefreshUsageAsync();
        };
        window.Show();
    }

    private IntPtr GuardSettingsBounds(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        _evictor?.GuardSettings(hwnd, msg, lParam, ref handled) ?? IntPtr.Zero;

    private static void TrayLog(string text)
    {
        try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "tray.log"), DateTime.Now.ToString("HH:mm:ss") + " " + text + Environment.NewLine); } catch { }
    }

    /// <summary>Independent tray icon: settings and page switching without touching the panel.</summary>
    private void InitTray()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) { TrayLog("tray failed: hwnd=0"); return; }
            var icoPath = Path.Combine(AppContext.BaseDirectory, "Resources", "Reverie.ico");
            _trayIcon = LoadImage(IntPtr.Zero, icoPath, 1, 32, 32, 0x0010);
            if (_trayIcon == IntPtr.Zero) _trayIcon = LoadImage(IntPtr.Zero, icoPath, 1, 16, 16, 0x0010);
            var data = NewTrayData(hwnd);
            var ok = Shell_NotifyIconW(NIM_ADD, ref data);
            TrayLog("native tray add=" + ok + " err=" + Marshal.GetLastWin32Error() + " icon=" + _trayIcon + " exists=" + File.Exists(icoPath));
            if (ok)
            {
                // Keep the icon in the tray overflow (the "^" hidden-icons flyout), not pinned next to the clock.
                EnsureTrayInOverflow(0);
            }
        }
        catch (Exception ex)
        {
            TrayLog("tray failed: " + ex);
        }
    }

    private NOTIFYICONDATAW NewTrayData(IntPtr hwnd) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = hwnd,
        uID = 1,
        uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
        uCallbackMessage = (uint)WM_TRAYICON,
        hIcon = _trayIcon,
        szTip = "Reverie 音响副屏面板",
        szInfo = "",
        szInfoTitle = ""
    };

    private ContextMenu? _trayMenu;
    private DispatcherTimer? _trayMenuWatch;
    private long _trayMenuOpenedAt;

    private void ShowTrayMenu()
    {
        if (_trayMenu is null)
        {
            var menu = new ContextMenu();
            var set = new MenuItem { Header = "设置…" };
            set.Click += (_, _) => { menu.IsOpen = false; WakeFromTray(); };
            var quit = new MenuItem { Header = "退出 Reverie" };
            quit.Click += (_, _) => { menu.IsOpen = false; Close(); };
            menu.Items.Add(set);
            AddAmbientMenu(menu);
            menu.Items.Add(new Separator());
            menu.Items.Add(quit);
            _trayMenu = menu;
        }
        _trayMenu.PlacementTarget = this;
        _trayMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        _trayMenu.IsOpen = true;
        _trayMenuOpenedAt = Environment.TickCount64;
        // The panel window cannot take foreground, so WPF's own dismiss-on-outside-click never fires
        // here (same reason the WinForms menu stayed open). Poll the mouse buttons and close on any press.
        if (_trayMenuWatch is null)
        {
            _trayMenuWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            _trayMenuWatch.Tick += (_, _) =>
            {
                if (_trayMenu is not { IsOpen: true }) { _trayMenuWatch!.Stop(); return; }
                if (Environment.TickCount64 - _trayMenuOpenedAt < 220) return;
                if ((GetAsyncKeyState(0x01) & 0x8000) == 0 && (GetAsyncKeyState(0x02) & 0x8000) == 0) return;
                // Clicking a menu item is also a mouse-down; closing on that press would swallow
                // the click before MouseUp fires Click (退出 Reverie / 设置… did nothing). Only the
                // press outside the menu should dismiss it.
                if (CursorOverTrayMenu()) return;
                _trayMenu.IsOpen = false;
                _trayMenuWatch!.Stop();
            };
        }
        _trayMenuWatch.Start();
    }

    private bool CursorOverTrayMenu()
    {
        try
        {
            if (_trayMenu is not { IsLoaded: true } menu || menu.ActualWidth <= 0 || menu.ActualHeight <= 0) return false;
            if (!GetCursorPos(out var pt)) return false;
            var origin = menu.PointToScreen(new Point(0, 0));
            return new Rect(origin.X, origin.Y, menu.ActualWidth, menu.ActualHeight).Contains(pt.X, pt.Y);
        }
        catch { return false; }
    }

    /// <summary>
    /// Keep the tray icon in the overflow flyout (hidden icons). Windows 11 remembers a per-exe
    /// "IsPromoted" flag in NotifyIconSettings; clear it if an older build pinned the icon to the
    /// taskbar next to the clock. Retry briefly until Explorer has created the key after NIM_ADD.
    /// </summary>
    private void EnsureTrayInOverflow(int attempt)
    {
        if (attempt > 6) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(attempt == 0 ? 1000 : 1500) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (TryKeepTrayInOverflow()) return;
            EnsureTrayInOverflow(attempt + 1);
        };
        timer.Start();
    }

    private static bool TryKeepTrayInOverflow()
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\\NotifyIconSettings", true);
            if (root is null) return false;
            foreach (var name in root.GetSubKeyNames())
            {
                using var sub = root.OpenSubKey(name, true);
                var path = sub?.GetValue("ExecutablePath") as string ?? "";
                if (!path.EndsWith("ReverieWin.exe", StringComparison.OrdinalIgnoreCase)) continue;
                var current = sub!.GetValue("IsPromoted");
                if (current is int v && v == 0) return true;
                sub.SetValue("IsPromoted", 0, RegistryValueKind.DWord);
                TrayLog("overflow: " + name + " path=" + path);
                SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "TraySettings", 2, 1000, out _);
                return true;
            }
        }
        catch (Exception ex)
        {
            TrayLog("overflow failed: " + ex.Message);
        }
        return false;
    }

    /// <summary>Secondary-screen right-click menu was removed; billing is changed in Settings now.</summary>
    private void RefreshBillingMenu() { }

    // ------------------------------------------------------------ pages

    // SwitchPage / page navigation lives in MainWindow.Board.cs (board-aware).

    // ------------------------------------------------------------ hover chrome (HoverNav)
    private DispatcherTimer? _hoverHide;
    private bool _hoverShown;

    private static bool BoardRoleMatches(BoardPage p, BoardPageRole role)
    {
        if (p.Role == role) return true;
        if (p.Role != BoardPageRole.mixed) return false;
        return role switch
        {
            BoardPageRole.music => p.HasMusic,
            BoardPageRole.quota => p.Widgets.Any(w => w.Kind == WidgetKind.quotaProvider),
            BoardPageRole.cost => p.Widgets.Any(w => w.Kind is WidgetKind.costOverview or WidgetKind.costDetail),
            _ => false,
        };
    }

    private void UpdateHoverNav()
    {
        HoverTabs.Children.Clear();
        RefreshWallpaperButton();
        if (_simulator) UpdateSimulatorChrome();
        var pages = _boardLayout?.Pages;
        string[] names = pages?.Select((pg,i) => pg.TabTitle(i)).ToArray() ?? ["Music","Usage","Spend"];
        for (int i=0;i<names.Length;i++)
        {
            int target=i;
            var tab=new Button { Content=names[i], Style=(Style)FindResource(i==_page ? "NavTabActive":"NavTab"),
                FontWeight=i==_page ? FontWeights.Bold:FontWeights.Normal };
            tab.Click+=(_,e)=>{e.Handled=true; SwitchPage(target);};
            HoverTabs.Children.Add(tab);
        }
    }

    private void HoverZone_Enter(object sender, MouseEventArgs e)
    {
        _hoverHide?.Stop();
        SetHoverNav(true);
    }

    private void HoverZone_Leave(object sender, MouseEventArgs e)
    {
        if (_hoverHide is null)
        {
            _hoverHide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _hoverHide.Tick += (_, _) => { _hoverHide.Stop(); SetHoverNav(false); };
        }
        _hoverHide.Stop();
        _hoverHide.Start();
    }

    private void HoverZone_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void SetHoverNav(bool show)
    {
        if (_hoverShown == show) return;
        _hoverShown = show;
        UpdateEngineViewport();
        HoverNav.IsHitTestVisible = show;
        bool motion=SystemParameters.ClientAreaAnimation;
        var dur = TimeSpan.FromMilliseconds(motion ? 200 : 0);
        HoverNav.BeginAnimation(OpacityProperty,PageEase(show ? 1 : 0,dur));
        HoverNavShift.BeginAnimation(TranslateTransform.YProperty,PageEase(show || !motion ? 0 : -8,dur));
    }

    private static System.Windows.Media.Animation.DoubleAnimation PageEase(double to, TimeSpan duration) =>
        new(to,duration) { EasingFunction=new System.Windows.Media.Animation.QuadraticEase
            {EasingMode=System.Windows.Media.Animation.EasingMode.EaseOut} };

    private void HoverNavSettings_Click(object sender, RoutedEventArgs e) => OpenSettings();
    private void HoverNavQuit_Click(object sender, RoutedEventArgs e) => Close();

    private void RotateTick(object? sender, EventArgs e)
    {
        if (_draftPanel!=null)return;
        if(!_released && !_panelHiddenForDisplay && !_preview.Active)CheckWallpaperUpdate();
        if(_released || _panelHiddenForDisplay || ScenesTick())return;
        if(AppSettings.Ambient.Enabled){AmbientTick();return;}
        if (_simulation?.AutoOverride == false || _playing || _preview.Active) return;
        if (AppSettings.IdleShowsQuota && _idleAutoSwitched && !_forceIdle) return;
        if (DateTime.Now < _manualUntil) return;
        _dwell++;
        int span = CurrentPageRole() == BoardPageRole.music ? (_playing ? 42 : 18) : 26;
        if (_dwell >= span)
        {
            _dwell = 0;
            SwitchPage(_page + 1);
            _manualUntil = DateTime.MinValue;
        }
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            SwitchPage(_page + 1);
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------ clock

    private void UpdateClock()
    {
        var now = DateTime.Now;
        var culture = new CultureInfo("zh-CN");
        var time = now.ToString("HH:mm", culture);
        ClockText.Text = time;
        if(_ambientTime!=null)
        {
            _ambientTime.Text=time;
            if(_ambientTime.Parent is StackPanel clock && clock.Children[1] is TextBlock date)
                date.Text=AmbientLook.Date(now);
        }
        ClockDateText.Text = PanelDate(now);
        IdleClock.Text = time;
        IdleDate.Text = PanelDate(now, showWeekday:false);
        IdleWeekday.Text = PanelDate(now, showDate:false);
        SpendClock.Text = time;
        SpendDate.Text = ClockDateText.Text;
        UsageClock.Text = time;
        UsageDate.Text = ClockDateText.Text;
        UpdateUsageRail();
    }

    private void OnClock(object? sender, EventArgs e) => UpdateClock();

    // ------------------------------------------------------------ SMTC

    private async void OnMeta(object? sender, EventArgs e)
    {
        if (_forceIdle || _released || !WantsMusic) return;
        if (_polling) return;
        _polling = true;
        try
        {
            await _smtc.PollMetadataAsync();
            if (_closingPanel || _released || !WantsMusic) return;
            var (playing, position, duration, _) = _smtc.Playhead();
            if(_liveSimulator) ObservePlayer();
            TimeSpan? reportedPosition = duration > TimeSpan.Zero ? position : null;
            long? eventUptime = null;
            // 网易云 3.x 的 SMTC 时间线恒 0/0：位置/时长/播放态改从它自己的 elog 回放（NeteaseElog）。
            if (_smtc.HasTrack && _smtc.NeedsNetEaseRail)
            {
                reportedPosition = null;
                // Initial reads and file rollover can replay up to 16 MB. The
                // existing single-poll guard serializes this off the UI thread.
                var log = NeteaseElog.Instance;
                await Task.Run(log.Poll);
                if (_closingPanel || _released || !WantsMusic) return;
                var elog = log.Playhead();
                if (elog.ok && log.MatchesTrack(_smtc.Title, _smtc.Artist) && (!_smtc.Paused || !elog.playing))
                {
                    if (_logSongId.Length>0 && elog.songId.Length>0 && _logSongId!=elog.songId)
                    {
                        _smtc.CancelSeek();
                        CancelPendingPosition();
                    }
                    if (elog.songId.Length>0) _logSongId=elog.songId;
                    playing = elog.playing;
                    position = elog.position;
                    duration = elog.duration;
                    // The running log clock can cross the target without an actual seek.
                    reportedPosition = duration > TimeSpan.Zero ? log.ReportedSeek : null;
                    eventUptime = log.ReportedSeekUptime;
                }
            }
            else _logSongId="";
            Dispatcher.Invoke(() =>
            {
                var identity = _smtc.TrackKey;
                if (_smtc.Paused)
                {
                    playing = false;
                    if (duration <= TimeSpan.Zero && identity == _lastKey && _duration > TimeSpan.Zero)
                    {
                        position = BdPosition();
                        duration = _duration;
                    }
                }
                var previousPage = _boardPage;
                bool toggled = _playing!=playing;
                bool switched = _lastKey!=identity;
                if (toggled && !switched) _toggleAt=Environment.TickCount64;
                _playing = playing;
                FollowMusic(_smtc.HasTrack, Environment.TickCount64);
                // Upstream MusicPage: the right column is dimmed to 0.6 while paused.
                LyricColumn.Opacity = BeatColumn.Opacity = playing ? 1.0 : 0.6;
                _lastKey = identity;
                if (_smtc.HasTrack) _lastMusicApp = _smtc.PlayerId;
                ApplyTrack(identity, _smtc.Title, _smtc.Artist, _smtc.Album, duration);
                UpdateSpectrum();

                // Upstream idleChanged(): with "Show Usage when nothing plays" on, idle -> Usage page and back to Music when a track resumes.
                var idleNow = !_playing;
                if (_draftPanel==null && !AppSettings.Ambient.Enabled && AppSettings.IdleShowsQuota && !_forceIdle)
                {
                    if (idleNow && CurrentPageRole() == BoardPageRole.music && !_idleAutoSwitched)
                    {
                        _idleAutoSwitched = true;
                        _idleReturnPage = _page;
                        GotoRole(BoardPageRole.quota, 1);
                        _manualUntil = DateTime.MinValue;
                        _dwell = 0;
                    }
                    else if (!idleNow && _idleAutoSwitched)
                    {
                        _idleAutoSwitched = false;
                        if (CurrentPageRole() == BoardPageRole.quota) { SwitchPage(_idleReturnPage); _manualUntil = DateTime.MinValue; _dwell = 0; }
                    }
                }
                else
                {
                    _idleAutoSwitched = false;
                }

                if (!string.IsNullOrWhiteSpace(_smtc.Title))
                {
                    IdleHint.Visibility = Visibility.Collapsed;
                }
                else if (!string.IsNullOrWhiteSpace(_smtc.OtherAppName))
                {
                    IdleHint.Text = _smtc.OtherAppName + " 正在播放 · 副屏只显示允许的播放来源";
                    IdleHint.Visibility = Visibility.Visible;
                }
                else
                {
                    IdleHint.Visibility = Visibility.Collapsed;
                }

                if (duration > TimeSpan.Zero)
                {
                    _duration = duration;
                    _anchorPos = position;
                    _anchorUtc = DateTime.UtcNow;
                }
                else
                {
                    _duration = TimeSpan.Zero;
                }
                _preview.Observe(reportedPosition, Environment.TickCount64, eventUptime);
                PlayGlyph.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
                PauseGlyph.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
                if (toggled && !switched && PageMusic.IsVisible) FadeToggle(playing ? PauseGlyph : PlayGlyph,.25,1);
                if ((switched || toggled) && _boardVisible && ReferenceEquals(previousPage,_boardPage) &&
                    _boardPage is { HasMusic:true }) RenderBoardCurrent();
            });
            PublishRemote();
        }
        finally
        {
            _polling = false;
        }
    }

    private void ApplyTrack(string identity, string title, string artist, string album, TimeSpan duration)
    {
        var idle = string.IsNullOrWhiteSpace(title);
        var vis = idle ? Visibility.Collapsed : Visibility.Visible;
        IdlePanel.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        InfoColumn.Visibility = vis;
        CoverFrame.Visibility = vis;
        CoverGlow.Visibility = vis;
        TrackTitle.Visibility = vis;
        TrackArtist.Visibility = vis;
        AlbumText.Visibility = vis;
        if (idle)
        {
            TrackTitle.Text = "";
            TrackArtist.Text = "";
            AlbumText.Text = "";
            ClearBackdrop();
            CoverArt.Source = null;
            _lyricsKey = "";
            _lyricRequest++;
            _findingLyrics = false;
            _lyrics = null;
            _lyricIdx = -1;
            ClearLyrics();
            UpdateLyricRegion();
            return;
        }
        var lyricsKey = title + "\0" + artist;
        if (lyricsKey != _lyricsKey)
        {
            _titleAt=Environment.TickCount64;
            if (PageMusic.IsVisible && MotionVisible)
                foreach (var label in new[]{ TrackTitle, TrackArtist, AlbumText }) IntroduceLabel(label);
            _lyricsKey = lyricsKey;
            _estAnchor = TimeSpan.Zero;
            _estUtc = DateTime.UtcNow;
            _lyrics = null;
            _lyricIdx = -1;
            ClearLyrics();
            if (_lyricDemo)
            {
                _lyrics = LyricDemoLines;
                _lyricIdx = -1;
            }
            else if (title.Length > 0) _ = LoadLyricsAsync(title, artist);
        }

        TrackTitle.Text = title;
        TrackArtist.Text = string.IsNullOrWhiteSpace(artist) ? "未知歌手" : artist;
        AlbumText.Text = album == artist ? "" : album;
        UpdateLyricRegion();
    }

    private async Task LoadLyricsAsync(string title, string artist)
    {
        var key = title + "\0" + artist;
        var request = ++_lyricRequest;
        _findingLyrics = true;
        var lines = await LyricsService.FetchAsync(title, artist);
        if (_closingPanel || request != _lyricRequest || key != _lyricsKey) return;
        _findingLyrics = false;
        _lyrics = lines;
        _lyricIdx = -1;
        UpdateLyricRegion();
        UpdateLyrics(BdPosition());
        if (_boardVisible && _boardPage is { HasMusic:true }) RenderBoardCurrent();
        PublishRemote();
    }

    // ------------------------------------------------------------ beat bars (upstream MusicPage.MiddleBeat)
    // No lyrics (or right side = live spectrum): 44 capsule bars, height 220, gap 9, vertically centred
    // in the 960x528 column, horizontal gradient from the cover colour to its lighter/darker mix.

    private readonly List<Rectangle> _beatBars = new();
    private LinearGradientBrush? _beatBrush;
    private double _beatBarW;
    private long _beatLast;
    private AudioSpectrum? _spectrum;
    private float[]? _beatLevels;
    private string? _lastMusicRight;
    private bool _lastLyricsOn;

    private void UpdateLyricRegion()
    {
        var idle = string.IsNullOrWhiteSpace(TrackTitle.Text);
        var beat = ShowWaveform;
        LyricColumn.Visibility = !idle && !beat ? Visibility.Visible : Visibility.Collapsed;
        BeatColumn.Visibility = !idle && beat ? Visibility.Visible : Visibility.Collapsed;
        if (!idle && beat) UpdateBeat(TimeSpan.Zero);
    }

    /// <summary>Upstream AppDelegate listens to the playing music app only while the right column is
    /// the live spectrum. Windows adaptation: WASAPI loopback of the default output device, only
    /// while a whitelisted music player is actually playing and the user picked 真实频谱.</summary>
    private void UpdateSpectrum()
    {
        var on = !_panelHiddenForDisplay && !_released && !_closingPanel && WantsMusic && (AppSettings.MusicRight == "spectrum" || AppSettings.MusicRight == "visualizer")
                 && _playing
                 && !string.IsNullOrWhiteSpace(TrackTitle.Text)
                 && _smtc.PlayerId != null;
        if (on)
        {
            if (_spectrum is null)
            {
                _spectrum = new AudioSpectrum();
                _spectrum.LevelsChanged += levels => Dispatcher.BeginInvoke(() =>
                {
                    _beatLevels = levels;
                    if (BeatColumn.Visibility == Visibility.Visible) UpdateBeat(TimeSpan.Zero, true);
                    KickBoardBeat();
                });
            }
            _spectrum.Start();
        }
        else if (_spectrum is not null)
        {
            _spectrum.Stop();
            _beatLevels = null;
        }
    }

    private void BuildBeat()
    {
        if (_beatBars.Count > 0) return;
        const double gap = 9, h = 220;
        _beatBarW = (960 - gap * (44 - 1)) / 44.0;
        _beatBrush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 0),
            EndPoint = new Point(960, 0),
        };
        for (int i = 0; i < 44; i++)
        {
            var r = new Rectangle
            {
                Width = _beatBarW,
                Height = 8,
                Fill = _beatBrush,
                Opacity = 0.5,
            };
            Canvas.SetLeft(r, i * (_beatBarW + gap));
            Canvas.SetTop(r, (h - 8) / 2);
            BeatCanvas.Children.Add(r);
            _beatBars.Add(r);
        }
        RepaintBeat();
    }

    private void ApplySystemCover()
    {
        if (_smtc.Cover is not {} thumb || !BetterCover(thumb,_hdCover ?? _coverSource)) return;
        _coverSource = thumb;
        _hdCover = null;
        UseCover(thumb);
    }

    private static bool BetterCover(BitmapSource candidate, BitmapSource? previous) =>
        previous is null || Math.Min(candidate.PixelWidth,candidate.PixelHeight) >
            Math.Min(previous.PixelWidth,previous.PixelHeight);

    private void UseCover(BitmapSource cover)
    {
        _artTimeout?.Stop();
        RememberArtwork();
        CoverArt.Source = ToThumb(cover, 1024);
        _coverVersion++;
        UpdateBackdrop(cover);
        _album = ColorSampler.Album(cover);
        ApplyAccent(ColorSampler.Accent(cover));
        FadeArtwork();
        PublishRemote();
    }

    // Start as soon as the track is known, in parallel with Windows' thumbnail.
    private async void BeginTrackCover()
    {
        if (_previewTrack != _smtc.TrackKey)
        {
            CancelPendingPosition();
            _previewTrack = _smtc.TrackKey;
        }
        _artRequest?.Cancel();
        _artRequest?.Dispose();
        _artRequest = null;
        _hdCover = null;
        _coverSource = null;
        _artTimeout?.Stop();
        if (!_smtc.HasTrack || (!_smtc.HasArtwork && !_smtc.IsNetEase))
        {
            DiscardArtwork();
            return;
        }
        HoldArtwork();
        var key = _smtc.TrackKey;
        if (_artCache.Remove(key, out var cached))
        {
            _artCache.Add(key, cached);
            UseCover(_hdCover = cached);
            return;
        }
        var cancel = (_artRequest = new CancellationTokenSource()).Token;
        var hd = await LyricsService.FetchCoverAsync(_smtc.Title, _smtc.Artist, cancel, _smtc.Album);
        if (cancel.IsCancellationRequested || hd is null || _smtc.TrackKey != key ||
            !BetterCover(hd,_hdCover ?? _coverSource)) return;
        if (AlbumArt.Side(hd) >= AlbumArt.MinSide)
        {
            if (_artCache.Count >= 12) _artCache.Remove(_artCache.Keys.First());
            _artCache[key] = hd;
        }
        UseCover(_hdCover = hd);
    }

    private void RepaintBeat()
    {
        if (_beatBrush is null) return;
        var p = Palette.For(_theme).ForMusic;
        var ps = _album?.ProgressStart ?? Color.FromRgb(0xF5, 0xF5, 0xF7);
        var c1 = AccentOf(ps, p);
        var c2 = _album?.Accent2 is Color a2
            ? AccentOf(a2, p)
            : MixColor(c1, p.IsLight ? Color.FromRgb(0, 0, 0) : Color.FromRgb(255, 255, 255), 0.3);
        _beatBrush.GradientStops.Clear();
        _beatBrush.GradientStops.Add(new GradientStop(c1, 0));
        _beatBrush.GradientStops.Add(new GradientStop(c2, 1));
    }

    private void UpdateBeat(TimeSpan position, bool force = false)
    {
        BuildBeat();
        var now = Environment.TickCount64;
        if (!force && now - _beatLast < 200) return;
        _beatLast = now;
        if (BeatColumn.Visibility != Visibility.Visible) return;
        var light = Palette.For(_theme).ForMusic.IsLight;
        var t = DateTime.UtcNow.TimeOfDay.TotalSeconds;
        const double h = 220;
        for (int i = 0; i < _beatBars.Count; i++)
        {
            double v;
            if (!_playing) v = 0.06;
            else if (_beatLevels is { Length: >= 44 } lv && i < lv.Length) v = 0.06 + 0.94 * lv[i];
            else v = 0.25 + 0.75 * Math.Abs(Math.Sin(t * (1.3 + 0.17 * (i % 5)) + i * 0.9) * Math.Cos(t * 0.7 + i * 0.35));
            v = Math.Clamp(v, 0, 1);
            var bh = 8 + (h - 8) * v;
            var r = _beatBars[i];
            r.Height = bh;
            var rad = Math.Min(_beatBarW, bh) / 2;
            r.RadiusX = rad;
            r.RadiusY = rad;
            Canvas.SetTop(r, (h - bh) / 2);
            r.Opacity = light ? 0.6 + 0.4 * v : 0.4 + 0.55 * v;
        }
    }

    /// <summary>Upstream Theme.swift T.accent(_:) — map the cover colour onto a readable accent.</summary>
    private static Color AccentOf(Color c, Palette p)
    {
        var (h, s, b) = ToHsb(c);
        if (s < 0.08)
        {
            var g = p.IsLight ? 0.35 : 0.85;
            return Color.FromRgb((byte)(g * 255), (byte)(g * 255), (byte)(g * 255));
        }
        if (p.IsLight) return FromHsb(h, Math.Max(s, 0.55), Math.Min(b, 0.62));
        return FromHsb(h, Math.Clamp(s, 0.45, 0.85), Math.Max(b, 0.88));
    }

    private static (double h, double s, double b) ToHsb(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = ((g - b) / d) % 6;
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h *= 60;
            if (h < 0) h += 360;
        }
        return (h, max <= 0 ? 0 : d / max, max);
    }

    private static Color FromHsb(double h, double s, double v)
    {
        double c = v * s;
        double hp = (h % 360) / 60.0;
        double x = c * (1 - Math.Abs(hp % 2 - 1));
        double r = 0, g = 0, b = 0;
        if (hp < 1) { r = c; g = x; }
        else if (hp < 2) { r = x; g = c; }
        else if (hp < 3) { g = c; b = x; }
        else if (hp < 4) { g = x; b = c; }
        else if (hp < 5) { r = x; b = c; }
        else { r = c; b = x; }
        double m = v - c;
        return Color.FromRgb(
            (byte)Math.Clamp((r + m) * 255, 0, 255),
            (byte)Math.Clamp((g + m) * 255, 0, 255),
            (byte)Math.Clamp((b + m) * 255, 0, 255));
    }


    private void ClearLyrics()
    {
        _lyricCue?.Stop();
        Lyric0.Text = Lyric1.Text = Lyric2.Text = Lyric3.Text = Lyric4.Text = "";
        LyricTr.Text = "";
        LyricTr.Visibility = Visibility.Collapsed;
        Lyric0.Visibility = Lyric4.Visibility = Visibility.Visible;
        LyricCurrentBlock.Height = 126;
        UpdateTranslationButton();
    }

    private void UpdateLyrics(TimeSpan position)
    {
        if (_lyrics is null || _lyrics.Count == 0)
        {
            if (_lyricIdx != -1) { _lyricIdx = -1; ClearLyrics(); }
            return;
        }

        int idx = LineAt(_lyrics, position.TotalSeconds);
        if (_lyricDemo) idx = Math.Min(2, _lyrics.Count - 1);
        // Upstream MusicLyricColumn: `let idx = vm.currentLine ?? 0` — when the player reports no
        // timeline (Windows SMTC often gives 0/0) or we're before the first timestamp, show line 0.
        if (idx < 0) idx = 0;
        ScheduleLyricCue(idx, position);
        if (idx == _lyricIdx) return;
        bool slide = _lyricIdx >= 0 && idx == _lyricIdx + 1 && _playing && !_preview.Active && MotionVisible;
        var prior = slide && LyricColumn.IsVisible ? CaptureLines(LyricColumn) : null;
        _lyricIdx = idx;

        var slots = new[] { Lyric0, Lyric1, Lyric2, Lyric3, Lyric4 };
        var opacities = new[] { 0.22, 0.45, 1.0, 0.45, 0.22 };
        var lyricWidth = (LyricColumn.ActualWidth > 100 ? LyricColumn.ActualWidth : 920) - 8;
        for (int slot = 0; slot < 5; slot++)
        {
            int line = idx + (slot - 2);
            var block = slots[slot];
            block.Tag = line;
            block.BeginAnimation(OpacityProperty, null);
            block.RenderTransform = Transform.Identity;
            if (idx >= 0 && line >= 0 && line < _lyrics.Count)
            {
                block.Text = _lyrics[line].Text;
                block.Opacity = opacities[slot];
                block.FontWeight = slot == 2 ? FontWeights.Bold : FontWeights.Normal;
                if (slot == 2)
                {
                    // Upstream: current line keeps 70pt and shrinks down to 55% when too wide (lineLimit 1).
                    FitLyricSize(block, 70, 38.5, lyricWidth);
                    ResetScroll(block);
                }
                else
                {
                    // Upstream: other lines shrink down to 70% (lineLimit 1).
                    FitLyricSize(block, 44, 30.8, lyricWidth);
                    ResetScroll(block);
                }
            }
            else
            {
                block.Text = "";
            }
        }

        if (idx >= 0 && idx < _lyrics.Count)
        {
            var tr = _lyrics[idx].Tr;
            // Upstream: translation visible only when toggled on and non-empty; it adds 44px to the
            // current block (126 -> 170) and hides the outer (-2 / +2) lines so the column stays centered.
            bool showTr = !string.IsNullOrWhiteSpace(tr) && _showTranslation;
            LyricTr.Text = tr;
            LyricTr.Visibility = showTr ? Visibility.Visible : Visibility.Collapsed;
            LyricTr.Opacity = 0.75;
            LyricTr.FontSize = FitLyricSize(LyricTr, 32, 25.6, lyricWidth);
            Lyric0.Visibility = Lyric4.Visibility = showTr ? Visibility.Collapsed : Visibility.Visible;
            LyricCurrentBlock.Height = showTr ? 170 : 126;
        }
        else
        {
            LyricTr.Text = "";
            LyricTr.Visibility = Visibility.Collapsed;
            Lyric0.Visibility = Lyric4.Visibility = Visibility.Visible;
            LyricCurrentBlock.Height = 126;
        }
        if (prior != null)
        {
            LyricColumn.UpdateLayout();
            MoveLines(LyricColumn, prior);
        }
        if (_boardVisible)
            foreach (var tick in _gridLyrics) tick(slide);
        UpdateTranslationButton();
    }

    private static void ResetScroll(TextBlock block)
    {
        if (block.RenderTransform is TranslateTransform transform)
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.X = 0;
        }
        block.Width = double.NaN;
    }

    private static void ApplyLyricScroll(TextBlock block, double maxWidth)
    {
        // Kept for reference only: current-line overflow now shrinks the font (upstream lineLimit(1)+minimumScaleFactor).
    }

    private static double MeasureText(string text, TextBlock block)
    {
        var typeface = new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch);
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface,
            block.FontSize, Brushes.White, VisualTreeHelper.GetDpi(block).PixelsPerDip);
        return formatted.WidthIncludingTrailingWhitespace;
    }

    private static double FitLyricSize(TextBlock block, double baseSize, double minSize, double maxWidth)
    {
        if (string.IsNullOrEmpty(block.Text)) { block.FontSize = baseSize; return baseSize; }
        // Text width scales linearly with font size, so one ratio is enough. (A previous iterative
        // version jumped to minSize when convergence stalled just above maxWidth.)
        block.FontSize = baseSize;
        var w = MeasureText(block.Text, block);
        if (w <= maxWidth) return baseSize;
        var size = Math.Max(minSize, baseSize * maxWidth / w);
        // Check once more at the scaled size; leave a tiny safety margin for sub-pixel rounding.
        block.FontSize = size;
        var w2 = MeasureText(block.Text, block);
        if (w2 > maxWidth) size = Math.Max(minSize, size * maxWidth / w2 - 0.1);
        block.FontSize = size;
        return size;
    }


    // ------------------------------------------------------------ seek

    private readonly SeekPreview _preview = new();
    private Grid? _dragRow;
    private string _previewTrack = "";

    private void CancelPendingPosition()
    {
        CancelDrag();
        _preview.Reset();
    }

    private void CancelDrag()
    {
        if (_dragRow is not { } row) return;
        _dragRow = null;
        _preview.Reset();
        row.ReleaseMouseCapture();
    }

    private Border? _seekHint;
    private async Task ShowSeekHintAsync(SeekDispatch dispatch)
    {
        if (_seekHint != null) Root.Children.Remove(_seekHint);
        var hint = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(223,31,29,38)),
            CornerRadius = new CornerRadius(24), Padding = new Thickness(26,10,26,10),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0,22,0,0), IsHitTestVisible = false,
            Child = new TextBlock
            {
                FontSize = 25, Foreground = Brushes.White,
                Text = dispatch.AccessDenied ? Sk.Tr("系统未允许控制网易云，已取消跳转", "Cloud Music control unavailable")
                    : dispatch.Unreadable ? Sk.Tr("Windows 未提供网易云画面，已取消跳转", "Cloud Music window unavailable")
                    : Sk.Tr("未能确认网易云进度条，已取消跳转", "Could not verify the Cloud Music timeline")
            }
        };
        _seekHint = hint;
        System.Windows.Controls.Panel.SetZIndex(hint,10000);
        Root.Children.Add(hint);
        await Task.Delay(3200);
        if (_seekHint != hint) return;
        Root.Children.Remove(hint);
        _seekHint = null;
    }

    private async Task CommitPositionAsync()
    {
        if (_demoSimulator)
        {
            _anchorPos = _preview.Position;
            _anchorUtc = DateTime.UtcNow;
            _preview.Reset();
            return;
        }
        var dispatch = _smtc.NeedsNetEaseRail ? new SeekDispatch() : null;
        int request = _preview.Release(Environment.TickCount64, dispatch);
        if (!await _smtc.SeekAsync(_preview.Position, _preview.Duration, dispatch))
        {
            _preview.Failed(request);
            if (dispatch != null && _preview.LastResult==SeekResult.Rejected &&
                _previewTrack==_smtc.TrackKey && IsVisible)
                _ = ShowSeekHintAsync(dispatch);
        }
        else if (dispatch != null && _preview.Active && !_preview.Dragging)
            OnMeta(null, EventArgs.Empty);
    }

    // Shared by classic, compact and custom layouts. Mouse movement never sends a player command.
    private void AttachProgress(Grid row, Action redraw)
    {
        void Move(MouseEventArgs e)
        {
            _preview.Move(e.GetPosition(row).X, row.ActualWidth);
            redraw();
            e.Handled = true;
        }
        row.MouseLeftButtonDown += (_,e) =>
        {
            e.Handled = true;
            // Estimated lyric lengths are for display only. They cannot safely
            // position a player whose current track has no confirmed duration.
            if ((!_demoSimulator && !_smtc.CanSeek) || _duration<=TimeSpan.Zero || row.ActualWidth<=0 || !row.CaptureMouse()) return;
            _smtc.CancelSeek();
            _previewTrack = _smtc.TrackKey;
            _dragRow = row;
            _preview.Begin(_duration);
            Move(e);
        };
        row.MouseMove += (_,e) =>
        {
            if (_dragRow==row) Move(e);
        };
        row.MouseLeftButtonUp += (_,e) =>
        {
            if (_dragRow!=row) return;
            Move(e);
            _dragRow = null;
            row.ReleaseMouseCapture();
            if (_previewTrack==_smtc.TrackKey) _ = CommitPositionAsync();
            else _preview.Reset();
            redraw();
        };
        row.LostMouseCapture += (_,_) =>
        {
            if (_dragRow!=row) return;
            _dragRow = null;
            _preview.Reset();
            redraw();
        };
    }

    private void CoverArt_SizeChanged(object sender, EventArgs e) => UpdateCoverClip();

    private void UpdateCoverClip()
    {
        double w = CoverArt.ActualWidth, h = CoverArt.ActualHeight;
        if (w <= 1 || h <= 1) return;
        const double r = 32;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(0, 0), true, true);
            g.LineTo(new Point(w - r, 0), true, false);
            g.ArcTo(new Point(w, r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            g.LineTo(new Point(w, h - r), true, false);
            g.ArcTo(new Point(w - r, h), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            g.LineTo(new Point(0, h), true, false);
            g.LineTo(new Point(0, 0), true, false);
        }
        geo.Freeze();
        CoverArt.Clip = geo;
    }

    private void LyricColumn_Click(object sender, MouseButtonEventArgs e) => ToggleTranslation();

    private void LyricToggle_Click(object sender, RoutedEventArgs e) => ToggleTranslation();

    private void ToggleTranslation()
    {
        bool hasTr = _lyrics is not null && _lyrics.Any(l => !string.IsNullOrWhiteSpace(l.Tr));
        if (!hasTr) return;
        _showTranslation = !_showTranslation;
        AppSettings.Translation = _showTranslation;
        AppSettings.Save();
        bool showTr = _showTranslation && !string.IsNullOrWhiteSpace(LyricTr.Text);
        LyricTr.Visibility = showTr ? Visibility.Visible : Visibility.Collapsed;
        LyricTr.Opacity = 0.75;
        Lyric0.Visibility = Lyric4.Visibility = showTr ? Visibility.Collapsed : Visibility.Visible;
        LyricCurrentBlock.Height = showTr ? 170 : 126;
        UpdateTranslationButton(hasTr);
        PublishRemote();
    }

    private void UpdateTranslationButton(bool? hasTrOverride = null)
    {
        bool hasTr = hasTrOverride ?? (_lyrics is not null && _lyrics.Any(l => !string.IsNullOrWhiteSpace(l.Tr)));
        bool active = _showTranslation && hasTr;
        ListButton.IsEnabled = hasTr;
        ListButton.Opacity = hasTr ? 0.92 : 0.30;
        ListIcon.Fill = new SolidColorBrush(active ? OnBackground(_accent) : _themeText);
    }

    private void ApplyAccent(Color accent)
    {
        _accent = accent;
        var p = Palette.For(_theme);
        // Upstream: dark themes tint the white play button's glyph with the cover's deep colour;
        // light themes keep the dark glyph from the palette.
        PlayButton.Foreground = new SolidColorBrush(p.Dark ? Deep(accent) : p.PlayIcon);
        CoverGlow.Background = new SolidColorBrush(accent);
        if (CoverGlow.Effect is DropShadowEffect g) g.Color = accent;
        ApplyMusicBackdropShade();
        ApplyAlbumGlow();
        Lyric2.Effect = new DropShadowEffect
        {
            Color = accent,
            Opacity = 0.35,
            BlurRadius = 16,
            ShadowDepth = 0,
        };
        RepaintBeat();
        UpdateTranslationButton();
    }

    private static Color Deep(Color c) => Color.FromRgb(
        (byte)(c.R * 0.45), (byte)(c.G * 0.45), (byte)(c.B * 0.45));

    private Color OnBackground(Color c)
    {
        var p = Palette.For(_theme);
        if (p.Dark) return c;
        double lum = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
        if (lum <= 0.55) return c;
        double k = 1 - Math.Min(0.4, lum - 0.55);
        return Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
    }

    // ------------------------------------------------------------ frames

    private void OnFrame(object? sender, EventArgs e)
    {
        if(_released || _panelHiddenForDisplay || AmbientPlan.IsSpecial(_boardPage) && !_preview.Active)return;
        if (!_preview.Active && _boardPage is { HasMusic:false })
        {
            // Non-player widgets only need their own tickers, not lyric or spectrum layout.
            if (_boardVisible) BoardTick();
            return;
        }
        _frames.Stop();
        // Never let a delayed Windows metadata read freeze the local playhead
        // or keep the five-second preview alive indefinitely.
        if (_preview.Active && !_preview.Dragging) _preview.Observe(null, Environment.TickCount64);
        if (_lastMusicRight != AppSettings.MusicRight || _lastLyricsOn != AppSettings.Lyrics)
        {
            _lastMusicRight = AppSettings.MusicRight;
            _lastLyricsOn = AppSettings.Lyrics;
            UpdateLyricRegion();
            UpdateSpectrum();
        }
        var nowUtc = DateTime.UtcNow;
        TimeSpan elapsed;
        if (_duration > TimeSpan.Zero)
        {
            elapsed = _anchorPos;
            if (_playing) elapsed += nowUtc - _anchorUtc;
            if (elapsed > _duration) elapsed = _duration;
            _estAnchor = elapsed;
            _estUtc = nowUtc;
            _estRunning = _playing;
        }
        else
        {
            // No timeline reported (netease SMTC often sends 0/0): keep a local clock going so the
            // lyrics still scroll; pause freezes it and resume continues from the same spot.
            if (_playing)
            {
                if (!_estRunning) { _estRunning = true; _estUtc = nowUtc; }
                elapsed = _estAnchor + (nowUtc - _estUtc);
            }
            else
            {
                if (_estRunning) { _estAnchor += nowUtc - _estUtc; _estRunning = false; }
                elapsed = _estAnchor;
            }
        }
        if (_mode == StageMode.Dark)
        {
            UpdateProgress();
            if (_preview.Active && !_preview.Dragging) elapsed = _preview.Position;
            // Paused playback should still show the current lyric line (and the demo fixture).
            UpdateLyrics(elapsed);
            UpdateBeat(elapsed);
        }
        UpdateIdleBlur();
        if (_boardVisible) BoardTick();
        _frames.Start();
    }

    private void UpdateProgress()
    {
        double width = ProgressRow.ActualWidth;
        if (width <= 0) return;
        var total = BdDuration();
        var position = BdPosition();
        var taken = Math.Clamp(position.TotalSeconds / total.TotalSeconds, 0, 1);
        ProgressFill.Width = width * taken;
        ProgressKnob.Margin = new Thickness(width * taken - ProgressKnob.Width / 2, 0, 0, 0);
        var remain = total - position;
        if (remain < TimeSpan.Zero) remain = TimeSpan.Zero;
        ElapsedText.Text = FormatTime(position);
        RemainText.Text = "-" + FormatTime(remain);
    }

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");


    private void UpdateIdleBlur()
    {
        // keep the cover glow soft; the stage uses a static blur radius
    }

    // ------------------------------------------------------------ usage

    private bool _refreshingUsage;
    internal async Task RefreshRateAsync(bool force=false)
    {
        if(_released || !AppSettings.UsageEnabled)return;
#if !CALIBRATION
        if (await ExchangeRate.Update(force) && !_released && AppSettings.UsageEnabled)
        {
            ApplyUsageLive();
            _settingsWindow?.OnQuotaUpdated();
        }
#else
        await Task.CompletedTask;
#endif
    }

    private int _petLedgerRevision;
    internal void PetLedgersChanged()
    {
        // Old totals cannot be attributed to a newly selected pet. Keep the
        // default ledger visible while replacing the optional ones.
        _petLedgerRevision++;
        var snapshot=_lastUsage;
        _lastUsage=snapshot.WithoutLinkedPets();
        ApplyUsage(_lastUsage);
        ReloadBoardFromSettings();
        _ = RefreshUsageAsync();
    }

    private async Task RefreshUsageAsync()
    {
        if(_released || !AppSettings.UsageEnabled || _closingPanel)return;
        if (!_simulator) _ = RefreshRateAsync();
        if (_refreshingUsage) return;
        _refreshingUsage = true;
        // Read CLI quotas alongside the local ledgers. A long disk scan should
        // not delay the first quota request after launching the panel.
        _ = _quotaStore.RefreshIfOldAsync();
        try
        {
            UsageSnapshot snapshot;
            int revision;
            do
            {
                revision=_petLedgerRevision;
                snapshot=await Task.Run(() => _usage.Refresh());
            } while(revision!=_petLedgerRevision && !_closingPanel && !_released && AppSettings.UsageEnabled);
            if(_closingPanel || _released || !AppSettings.UsageEnabled) return;
            AppSettings.CostScanAt = DateTime.Now;
            AppSettings.Save();
            bool autoGemini=AppSettings.GeminiLedger==null && snapshot.GeminiPetLinked;
            bool autoDragon=AppSettings.DragonLedger==null && snapshot.DragonLinked;
            bool changed=WindowsPages.DetectedGemini!=autoGemini || WindowsPages.DetectedDragon!=autoDragon;
            WindowsPages.DetectedDragon=autoDragon;
            WindowsPages.DetectedGemini=autoGemini;
            ApplyUsage(snapshot);
            if(changed) ReloadBoardFromSettings();
        }
        catch
        {
            // the page keeps the last numbers
        }
        finally { _refreshingUsage = false; }
    }

    private void OnQuotaChanged()
    {
        try
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_lastUsage.At > DateTime.MinValue)
                {
                    ApplyUsage(_lastUsage);
                    if (_boardVisible) RenderBoardCurrent();
                }
                try { _settingsWindow?.OnQuotaUpdated(); } catch { }
            }));
        }
        catch { }
    }

    private void OnUsageTick(object? sender, EventArgs e)
    {
        _ = RefreshUsageAsync();
    }

    private static string Money(decimal value, string currency)
    {
        if (currency == UsageBucket.TokenUnit) return MacUI.CompactTokens(value);
        var symbol = currency == "USD" ? "$" : "¥";
        return symbol + value.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private static string Tokens(long tokens) => tokens >= 1_000_000
        ? (tokens / 1_000_000.0).ToString("0.0", CultureInfo.InvariantCulture) + "M"
        : tokens >= 1_000 ? (tokens / 1_000.0).ToString("0.0", CultureInfo.InvariantCulture) + "K" : tokens.ToString(CultureInfo.InvariantCulture);

    private static Color Readable(Color c)
    {
        double lum = 0.2126 * c.R / 255.0 + 0.7152 * c.G / 255.0 + 0.0722 * c.B / 255.0;
        return lum > 0.6 ? Color.FromRgb(0x11, 0x11, 0x14) : Colors.White;
    }

    private static Brush NumberBrush(Color c1, Color c2, bool isLight)
    {
        if ((c1,c2)==ProviderArt.Coo(isLight))
            return Gradient(c1,c2,new Point(0,0),new Point(1,0));
        return Gradient(isLight ? c1 : c2,c1,new Point(0,0),new Point(0,1));
    }

    private static Brush Gradient(Color a,Color b,Point start,Point end) =>
        ProviderArt.Brush(a,b,start,end);

    private static string Ago(int minutes)
    {
        if (minutes < 1) return "刚刚";
        if (minutes < 60) return minutes + " 分钟前";
        if (minutes < 48 * 60) return (minutes / 60) + " 小时前";
        return (minutes / 1440) + " 天前";
    }

    private static string WeekLeft()
    {
        var now = DateTime.Now;
        int daysFromMonday = ((int)now.DayOfWeek + 6) % 7;
        var nextMonday = now.Date.AddDays(7 - daysFromMonday);
        int mins = (int)Math.Max(0, Math.Floor((nextMonday - now).TotalMinutes));
        if (mins >= 1440) return $"{mins / 1440} 天 {mins % 1440 / 60} 小时";
        if (mins >= 60) return $"{mins / 60} 小时 {mins % 60} 分";
        return mins + " 分钟";
    }

    private void UsageToday_Click(object sender, RoutedEventArgs e) => GotoRole(BoardPageRole.cost, 2);

    private List<QuotaCard> _usageCards = new();

    private sealed class UsageGroup
    {
        public string Key = "";
        public string Title = "";
        public List<QuotaCard> Cards = new();
        public bool ShowModeBadge = true;
        public string? PlanBadge;
        public string? QuotaHint;
        public bool SharedPool;
        public string? ProblemText;
        public int StaleMinutes = -1;
    }

    private static QuotaCard QuotaCardFromItem(string key, QuotaItem it)
    {
        if (it.IsBalance && it.Unit == "USD" && AppSettings.YuanPerDollar > 0)
            return new QuotaCard { Id=it.Id, ProviderKey=key, Title=it.Title+Sk.Tr("（折算）"," (est.)"),
                Kind=QuotaValueKind.Balance, Amount=it.Amount*(double)AppSettings.YuanPerDollar, Unit="CNY" };
        if (it.IsBalance)
            return new QuotaCard { Id = it.Id, ProviderKey = key, Title = it.Title, Kind = QuotaValueKind.Balance, Amount = it.Amount, Unit = it.Unit };
        return new QuotaCard
        {
            Id = it.Id, ProviderKey = key, Title = it.Title, Kind = QuotaValueKind.Percent,
            Used = it.UsedPercent, WindowMinutes = it.WindowMinutes, ResetsAt = it.ResetsAt,
        };
    }

    private (Color C1, Color C2) QuotaColorsOf(QuotaCard card, bool isLight)
    {
        switch (card.ProviderKey)
        {
            case "dsh":
                return ProviderArt.Dsh(isLight);
            case "coo":
                return ProviderArt.Coo(isLight);
            case "claude":
                if (card.Id.EndsWith(".fiveHour")) return (Color.FromRgb(255,149,0), Color.FromRgb(255,200,98));
                if (card.Id.Length > 0 && !card.Id.EndsWith(".weekly")) return (Color.FromRgb(255,45,111), Color.FromRgb(255,122,162));
                return (Color.FromRgb(0xFF, 0x5A, 0x36), Color.FromRgb(0xFF, 0x9A, 0x6E));
            case "codex":
                return ProviderArt.Codex(isLight,card.Id);
            case "antigravity":
                if (card.Id.EndsWith(".fiveHour", StringComparison.Ordinal))
                    return isLight
                        ? (Color.FromRgb(0xB2, 0x3A, 0xE0), Color.FromRgb(0xDD, 0x8C, 0xF7))
                        : (Color.FromRgb(0xC8, 0x50, 0xF0), Color.FromRgb(0xF0, 0xA8, 0xFF));
                if (card.Id.EndsWith(".weekly", StringComparison.Ordinal))
                    return ProviderArt.Antigravity(isLight);
                return (Color.FromRgb(0x8E, 0x6C, 0xFF), Color.FromRgb(0xC9, 0xB8, 0xFF));
            default:
                return ProviderExtraColors(card.ProviderKey);
        }
    }

    private static readonly Dictionary<string, (Color C1, Color C2)> ExtraPalette = new()
    {
        ["deepseek"] = (Color.FromRgb(0x4D, 0x6B, 0xFE), Color.FromRgb(0x8F, 0xA8, 0xFF)),
        ["zai"] = (Color.FromRgb(0x3D, 0x63, 0xDD), Color.FromRgb(0x7E, 0x9B, 0xFF)),
        ["moonshot"] = (Color.FromRgb(0x16, 0xB8, 0xA6), Color.FromRgb(0x6F, 0xE3, 0xD2)),
        ["kimi"] = (Color.FromRgb(0x16, 0xB8, 0xA6), Color.FromRgb(0x6F, 0xE3, 0xD2)),
        ["minimax"] = (Color.FromRgb(0xE2, 0x4B, 0x4B), Color.FromRgb(0xFF, 0x8A, 0x7A)),
        ["alibaba"] = (Color.FromRgb(0xFF, 0x6A, 0x00), Color.FromRgb(0xFF, 0xA1, 0x4D)),
        ["doubao"] = (Color.FromRgb(0x4E, 0x6E, 0xF2), Color.FromRgb(0x8C, 0xA8, 0xFF)),
        ["mimo"] = (Color.FromRgb(0xFF, 0x69, 0x00), Color.FromRgb(0xFF, 0xA2, 0x5E)),
        ["sub2api"] = (Color.FromRgb(0x5B, 0x6C, 0xFF), Color.FromRgb(0x9B, 0xA8, 0xFF)),
        ["siliconflow"] = (Color.FromRgb(0x6E, 0x56, 0xCF), Color.FromRgb(0xA6, 0x90, 0xF0)),
        ["openrouter"] = (Color.FromRgb(0x64, 0x67, 0xF2), Color.FromRgb(0xA0, 0xA4, 0xFF)),
        ["chatbox"] = (Color.FromRgb(0x10, 0xA3, 0x7F), Color.FromRgb(0x5E, 0xD8, 0xB8)),
        ["tripo"] = (Color.FromRgb(0x6B, 0x5B, 0xFF), Color.FromRgb(0xA7, 0x9C, 0xFF)),
        ["zenmux"] = (Color.FromRgb(0x2E, 0x7D, 0x6B), Color.FromRgb(0x6F, 0xC4, 0xAE)),
        ["stepfun"] = (Color.FromRgb(0x3B, 0x5B, 0xFF), Color.FromRgb(0x8A, 0xA2, 0xFF)),
        ["longcat"] = (Color.FromRgb(0xF2, 0xB8, 0x24), Color.FromRgb(0xFF, 0xD9, 0x7A)),
        ["qwencloud"] = (Color.FromRgb(0x61, 0x5C, 0xED), Color.FromRgb(0x9F, 0x9B, 0xFF)),
        ["traecn"] = (Color.FromRgb(0x00, 0xA8, 0xFF), Color.FromRgb(0x7A, 0xD4, 0xFF)),
        ["qoder"] = (Color.FromRgb(0x5B, 0x3F, 0xE8), Color.FromRgb(0x9E, 0x8B, 0xFF)),
        ["workbuddy"] = (Color.FromRgb(0x2F, 0x6B, 0xFF), Color.FromRgb(0x7F, 0xA8, 0xFF)),
        ["manus"] = (Color.FromRgb(0x3B, 0x5B, 0xFF), Color.FromRgb(0x8A, 0xA2, 0xFF)),
    };

    private static (Color C1, Color C2) ProviderExtraColors(string key)
        => ExtraPalette.TryGetValue(key, out var v) ? v : (Color.FromRgb(0x8E, 0x6C, 0xFF), Color.FromRgb(0xC9, 0xB8, 0xFF));

    private (Color C1, Color C2) ProviderColors(string key, bool isLight)
    {
        var dummy = new QuotaCard { ProviderKey = key, Id = key + ".weekly" };
        return QuotaColorsOf(dummy, isLight);
    }

    private static Brush UnitBrush(Color c1, Color c2, bool isLight)
    {
        var c = isLight ? c1 : c2;
        return new SolidColorBrush(Color.FromArgb(204, c.R, c.G, c.B));
    }

    private List<QuotaCard> BuildQuotaCards(string key, UsageBucket b, string mode, DateTime now)
    {
        var list = new List<QuotaCard>();
        if (key == "gemini" || mode == "subscription")
        {
            // Subscription sources have no quota probe yet: weekly ring is missing, cost rows stay as balance rows.
            list.Add(new QuotaCard { Id = key + ".weekly", ProviderKey = key, Title = "每周", Kind = QuotaValueKind.Missing });
            if (b.Available && (b.WeekCost > 0 || b.TodayCost > 0 || b.Models.Count > 0))
                list.Add(new QuotaCard
                {
                    Id = key + ".cost", ProviderKey = key, Title = "本周", Kind = QuotaValueKind.Balance,
                    Amount = (double)b.WeekCost, Unit = b.Currency + " · 今日 " + b.TodayCalls + " 次",
                });
            foreach (var kv in b.Models.OrderByDescending(kv => kv.Value).Take(2))
                list.Add(new QuotaCard
                {
                    Id = key + ".model." + kv.Key, ProviderKey = key, Title = kv.Key, Kind = QuotaValueKind.Balance,
                    Amount = (double)kv.Value, Unit = Sk.Tr("近 7 天 · ","7 days · ") + (b.Currency == "USD" ? "$" : "¥"),
                });
            return list;
        }

        // Pay-as-you-go ledgers have no reset or weekly limit. Only show a ratio
        // when both amounts are known, and never apply subscription pace warnings.
        if (b.Available && b.HasBalance && b.Balance >= 0 && b.WeekCost >= 0 && b.WeekCost + b.Balance > 0)
        {
            list.Add(new QuotaCard
            {
                Id = key + ".weekly", ProviderKey = key,
                Title = AppSettings.QuotaShowUsed ? Sk.Tr("支出占比", "Spent share") : Sk.Tr("余额占比", "Balance share"),
                Kind = QuotaValueKind.Percent, Used = (double)(b.WeekCost / (b.WeekCost + b.Balance)) * 100,
            });
        }
        if (b.Available)
            list.Add(new QuotaCard { Id = key + ".cost", ProviderKey = key, Title = Sk.Tr("近 7 天", "Last 7 days"),
                Kind = QuotaValueKind.Balance, Amount = (double)b.WeekCost, Unit = b.Currency });
        else
            list.Add(new QuotaCard { Id = key + ".weekly", ProviderKey = key, Title = Sk.Tr("近 7 天", "Last 7 days"), Kind = QuotaValueKind.Missing });
        if (!b.Available)
            list.Add(new QuotaCard { Id = key + ".balance", ProviderKey = key, Title = "余额", Kind = QuotaValueKind.Missing, ForceRow = true });
        else if (b.HasBalance)
            list.Add(new QuotaCard
            {
                Id = key + ".balance", ProviderKey = key, Title = "余额", Kind = QuotaValueKind.Balance,
                Amount = (double)b.Balance, Unit = b.Currency,
            });
        foreach (var kv in b.Models.OrderByDescending(kv => kv.Value).Take(2))
            list.Add(new QuotaCard
            {
                Id = key + ".model." + kv.Key, ProviderKey = key, Title = kv.Key, Kind = QuotaValueKind.Balance,
                Amount = (double)kv.Value, Unit = Sk.Tr("近 7 天 · ","7 days · ") + (b.Currency == "USD" ? "$" : "¥"),
            });
        return list;
    }

    private void ApplyUsage(UsageSnapshot snapshot)
    {
        if(!AppSettings.UsageEnabled)return;
        var p = Palette.For(_theme);
        var font = (FontFamily)FindResource("UsageFont");
        var ink = (Brush)FindResource("Ink");
        var ink2 = (Brush)FindResource("Ink2");
        var ink3 = (Brush)FindResource("Ink3");
        var warn = (Brush)FindResource("Warn");
        var now = DateTime.Now;

        _lastUsage = snapshot;
        var groups = new List<UsageGroup>();
        var synthetic = new (string Key, UsageBucket Bucket)[] { ("dsh", MeterScope ? snapshot.Dsh.AccountLedger(DateTime.Today) : snapshot.Dsh), ("coo", snapshot.Coo.Display(AppSettings.YuanPerDollar)) };
        foreach (var (key, b) in synthetic)
        {
            var mode = AppSettings.Mode(key);
            var all = BuildQuotaCards(key, b, mode, now);
            if (key=="dsh" && MeterScope)
                all.AddRange(BuildQuotaCards(key,snapshot.Dsh,mode,now).Where(c=>c.Id.Contains(".model.")));
            var ids = key == "dsh" ? new[] { "dsh.week", "dsh.balance", "dsh.model" } : new[] { "coo.week", "coo.balance", "coo.model" };
            var selected = AppSettings.QuotaSelected;
            var order = selected.Count == 0 ? ids.ToList() : selected.Where(s => ids.Contains(s)).ToList();
            var picked = new List<QuotaCard>();
            foreach (var sid in order)
            {
                if (sid.EndsWith(".week", StringComparison.Ordinal))
                    picked.AddRange(all.Where(c => c.Id.EndsWith(".weekly", StringComparison.Ordinal) || c.Id.EndsWith(".cost", StringComparison.Ordinal)));
                else if (sid.EndsWith(".balance", StringComparison.Ordinal))
                    picked.AddRange(all.Where(c => c.Id.EndsWith(".balance", StringComparison.Ordinal)));
                else if (sid.EndsWith(".model", StringComparison.Ordinal))
                    picked.AddRange(all.Where(c => c.Id.Contains(".model.")));
            }
            if (picked.Count == 0) continue;
            groups.Add(new UsageGroup { Key = key, Title = AppSettings.NameOf(key, b.Label), Cards = picked,
                ShowModeBadge = true,
                ProblemText = b.Stale ? b.ReadAt is DateTime stamp ? Sk.Tr("上次 ", "As of ") + stamp.ToString("HH:mm") : Sk.Tr("未读到", "Unavailable") : null,
                StaleMinutes = b.Stale && b.ReadAt is DateTime t ? (int)Math.Max(0,(now-t).TotalMinutes) : -1 });
        }

        // Real quota sources: local CLIs (claude / codex / antigravity) and enabled extra providers.
        foreach (var provider in _quotaStore.ActiveProviders())
        {
            var readingForPanel = _quotaStore.ForPanel(provider, now);
            var items = readingForPanel.Items;
            DateTime? snapshotAt = null;
            if (provider == "codex" && snapshot.CodexQuota is { } reading &&
                _quotaStore.Problem(provider)?.Kind != "notLoggedIn" &&
                ((items?.Count ?? 0) == 0 || reading.At > _quotaStore.UpdatedAt(provider)))
            {
                var local = reading.Active(now);
                if (local.Count > 0)
                {
                    items = local;
                    snapshotAt = reading.At;
                }
            }
            if (items is null || items.Count == 0) continue;
            string groupKey = provider;
            var pickedItems = QuotaStore.PickSelected(provider, items);
            var cards = pickedItems.Select(it => QuotaCardFromItem(groupKey, it)).ToList();
            if (cards.Count == 0) continue;
            var problem = readingForPanel.Problem;
            // Snapshot freshness belongs to the reading, never to the user's plan badge.
            int? stale = readingForPanel.Stale;
            string? quotaHint = null;
            if (snapshotAt is DateTime at)
            {
                var age = now - at;
                stale = age > _quotaStore.StaleAfter ? (int)age.TotalMinutes : null;
                quotaHint = Sk.Tr("本机额度记录 · ", "Local quota snapshot · ") +
                    at.ToString(at.Date == now.Date ? "HH:mm" : "MM-dd HH:mm");
            }
            groups.Add(new UsageGroup
            {
                Key = groupKey,
                Title = readingForPanel.Shared ? readingForPanel.Title(provider) :
                    AppSettings.NameOf(groupKey, readingForPanel.Title(provider)),
                SharedPool = readingForPanel.Shared,
                Cards = cards,
                ShowModeBadge = false,
                PlanBadge = readingForPanel.Shared ? Sk.Tr("共享额度", "Shared") :
                    _quotaStore.PlanBadge(provider),
                QuotaHint = quotaHint,
                ProblemText = snapshotAt == null ? problem?.ShortText() : null,
                StaleMinutes = stale ?? -1,
            });
        }
        foreach (var key in new[] { "claude", "codex", "antigravity" })
        {
            if (groups.Any(g => g.Key == key)) continue;
            var (readingQuota, problem) = _quotaStore.MissingStatus(key);
            var message = readingQuota ? Sk.Tr("正在读取", "Reading quota") :
                problem?.Kind == "regionUnavailable" ? Sk.Tr("地区受限", "Region restricted") :
                problem?.Kind == "failed" ? Sk.Tr("等待重试", "Retry pending") : Sk.Tr("暂无额度", "No quota data");
            groups.Add(new UsageGroup {
                Key = key, Title = AppSettings.NameOf(key, QuotaProviders.DisplayName(key)),
                ProblemText = problem?.ShortText(), ShowModeBadge = false,
                Cards = [new QuotaCard { Id = key + ".missing", ProviderKey = key,
                    Title = message, Kind = QuotaValueKind.Missing }]
            });
        }
        _allGroups = groups;
        groups = CurrentGroups();
        _usageCards = groups.SelectMany(g => g.Cards).ToList();
        _usageGroups = groups;
        {
            var today = TodaySpend();
            UsageToday.Text = SpendBuckets().Any(b => b.Available) ? TodayText(today) : "—";
            UsageToday.FontSize = today.Mixed ? 21 : 34;
        }
        if (_boardVisible) BoardTick();

        UsageTiles.Children.Clear();
        const double cardsX = 272, cardsRight = 2280, gap = 16, cardTop = 24, cardHeight = 480;
        var (widths, inset) = QuotaLayout.Widths(groups.Select(g => g.Cards.Count).ToArray(), cardsRight - cardsX, gap);
        double x = cardsX + inset;
        for (int i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            var tile = BuildQuotaTile(g.Key, g.Title, g.Cards, widths[i], cardHeight,
                p, font, ink, ink2, ink3, warn, now, g.StaleMinutes, g.PlanBadge, g.ShowModeBadge, g.ProblemText, g.QuotaHint);
            Canvas.SetLeft(tile, x);
            Canvas.SetTop(tile, cardTop);
            UsageTiles.Children.Add(tile);
            x += widths[i] + gap;
        }
        UpdateUsageRail();
        ApplySpend();
    }

    private void UpdateUsageRail()
    {
        UsageTodayLabel.Text = Sk.Tr("今天","Today");
        UsageStaleLabel.Text = Sk.Tr("刷新失败","Refresh failed");
        var now = DateTime.Now;
        int updatedMinutes = _lastUsage.At > DateTime.MinValue
            ? (int)Math.Max(0, Math.Floor((now - _lastUsage.At).TotalMinutes)) : -1;
        int staleAfter = Math.Max(15, AppSettings.UsageInterval * 3 / 60);
        bool stale = updatedMinutes < 0 || updatedMinutes > staleAfter;
        if (stale)
        {
            UsageUpdated.Visibility = Visibility.Collapsed;
            UsageStaleRow.Visibility = Visibility.Visible;
            UsageStaleText.Visibility = Visibility.Visible;
            UsageStaleText.Text = updatedMinutes < 0 ? Sk.Tr("更新时间未知","No update yet") : Sk.Tr("已过期 ","Stale · ") + QuotaTime.Ago(updatedMinutes);
            UsageWarnRow.Visibility = Visibility.Collapsed;
        }
        else
        {
            UsageUpdated.Visibility = Visibility.Visible;
            UsageUpdated.Text = Sk.Tr("更新于 ","Updated ") + QuotaTime.Ago(updatedMinutes);
            UsageStaleRow.Visibility = Visibility.Collapsed;
            UsageStaleText.Visibility = Visibility.Collapsed;
            int fast = _usageCards.Count(c => c.Fast(now) == true);
            UsageWarnRow.Visibility = fast > 0 ? Visibility.Visible : Visibility.Collapsed;
            UsageWarn.Text = fast + Sk.Tr(" 项偏快"," ahead of pace");
        }
    }

    private Border BuildQuotaTile(string key, string title, List<QuotaCard> cards, double width, double height,
        Palette p, FontFamily font, Brush ink, Brush ink2, Brush ink3, Brush warn, DateTime now, int staleMinutes,
        string? planBadge = null, bool showModeBadge = true, string? problemText = null, string? quotaHint = null)
    {
        var (pc1, pc2) = ProviderColors(key, p.IsLight);
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // header (upstream ProviderTile.header)
        var header = new Grid { Height = 40 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = title, FontFamily = font, FontSize = 32, FontWeight = FontWeights.Bold,
            Foreground = ink, VerticalAlignment = VerticalAlignment.Center,
        });
        string? badgeLabel = showModeBadge ? AppSettings.BillingLabel(key) : planBadge;
        if (!string.IsNullOrEmpty(badgeLabel))
        {
            var badgeText = new TextBlock
            {
                Text = badgeLabel, FontFamily = font, FontSize = 24,
                FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Readable(pc2)),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12,0,12,0),
            };
            var badge = new Grid { Margin = new Thickness(12,0,0,0), VerticalAlignment = VerticalAlignment.Center };
            badge.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(15), Height = 30,
                Background = Gradient(pc2, pc1, new Point(0, 0), new Point(1, 1)),
                Effect = new DropShadowEffect { Color = pc1, Opacity = 0.35, BlurRadius = 24, ShadowDepth = 0 },
            });
            badge.Children.Add(badgeText);
            left.Children.Add(badge);
        }
        header.Children.Add(left);
        if (!string.IsNullOrEmpty(problemText))
        {
            var problemTb = new TextBlock
            {
                Text = problemText, FontFamily = font, FontSize = 24, FontWeight = FontWeights.Normal, Foreground = warn,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = Math.Max(120, width * 0.45),
            };
            if (!showModeBadge)
            {
                var source = _allGroups.Any(g => g.Key == key && g.SharedPool) ? "antigravity" : key;
                problemTb.ToolTip = _quotaStore.Problem(source)?.FullText(source);
            }
            Grid.SetColumn(problemTb, 1);
            header.Children.Add(problemTb);
        }
        else if (staleMinutes >= 0)
        {
            var staleText = new TextBlock
            {
                Text = staleMinutes < 0 ? Sk.Tr("更新时间未知","No update yet") : Sk.Tr("数据停在 ","Last data · ") + QuotaTime.Ago(staleMinutes + 1),
                FontFamily = font, FontSize = 24, FontWeight = FontWeights.Normal, Foreground = warn,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(staleText, 1);
            header.Children.Add(staleText);
        }
        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        var bodyHost = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,3,0,0) };
        var body = BuildQuotaBody(key, cards, width, p, font, ink, ink2, ink3, now);
        if (key is "dsh" or "coo" && cards.Count > 4)
            bodyHost.Children.Add(new Viewbox { Child = body, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly });
        else bodyHost.Children.Add(body);
        Grid.SetRow(bodyHost, 1);
        grid.Children.Add(bodyHost);

        UIElement? cycle = (UIElement?)BudgetFooter(key, font, ink2, warn) ?? BuildCycleBar(cards, width, p, font, ink, ink2, ink3, warn, now);
        if (cycle is not null)
        {
            Grid.SetRow(cycle, 2);
            grid.Children.Add(cycle);
        }

        var tile = new PanelSurface
        {
            Style = (Style)FindResource("Card"), Width = width, Height = height, Child = grid,
        };
        if (quotaHint != null) tile.ToolTip = quotaHint;
        if (staleMinutes >= 0) tile.Opacity = 0.8;
        return tile;
    }

    private UIElement BuildQuotaBody(string key, List<QuotaCard> cards, double width,
        Palette p, FontFamily font, Brush ink, Brush ink2, Brush ink3, DateTime now)
    {
        var ringCards = cards.Where(c => c.IsRing).ToList();
        var showUsed = AppSettings.QuotaShowUsed;
        bool isHero = cards.Count == 1 && ringCards.Count == 1;
        var m = QuotaLayout.TileRings(ringCards.Count, width, cards.Any(c => !c.IsRing));
        var ordered = ringCards.Select((c, i) => (c, i))
            .OrderBy(t => t.c.Id.EndsWith(".weekly", StringComparison.Ordinal) ? 0 : t.c.Id.EndsWith(".fiveHour", StringComparison.Ordinal) ? 9 : 5)
            .ThenBy(t => t.i).Select(t => t.c).ToList();

        var hstack = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (ringCards.Count > 0)
        {
            var stackHost = new Grid { Width = m.Frame, Height = m.Frame };
            for (int i = 0; i < ordered.Count; i++)
            {
                var c = ordered[i];
                var (c1, c2) = QuotaColorsOf(c, p.IsLight);
                stackHost.Children.Add(BuildQuotaRingFrame(c, m.Center - i * m.Step, m.Line, p, c1, c2, showUsed));
            }
            var main = ordered[0];
            stackHost.Children.Add(BuildRingCenterText(main, p, font, ink3, showUsed, m.Inner));
            hstack.Children.Add(stackHost);
            if (isHero)
            {
                var (mc1, mc2) = QuotaColorsOf(main, p.IsLight);
                hstack.Children.Add(BuildHeroLegend(main, mc1, mc2, p, font, ink, ink2, ink3, now));
                return hstack;
            }
        }

        var legend = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(ringCards.Count > 0 ? 28 : 0, 0, 0, 0),
        };
        double spacing = cards.Count > 2 ? 10 : 30;
        bool first = true;
        foreach (var c in cards)
        {
            var (c1, c2) = QuotaColorsOf(c, p.IsLight);
            var row = BuildQuotaLegendRow(c, p, font, ink, ink2, ink3, now, showUsed, !c.IsRing);
            if (!first) row.Margin = new Thickness(0, spacing, 0, 0);
            first = false;
            legend.Children.Add(row);
        }
        // 原版 ProviderTile：圆环 + 28 + 图例，整组在卡片内水平居中；图例里的标题有
        // minimumScaleFactor(0.86) 会在空间不足时压缩。WPF 的 StackPanel 不会自动压，
        // 这里按卡片内宽把超出的标题先缩字（最低 0.80）再截断，避免整行溢出被卡片裁切。
        double legendAvail = width - 56 - (ringCards.Count > 0 ? m.Frame + 28 : 0);
        ConstrainQuotaLegend(legend, legendAvail);
        hstack.Children.Add(legend);
        return hstack;
    }

    private static void ConstrainQuotaLegend(StackPanel legend, double avail)
    {
        if (avail <= 1) return;
        legend.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        foreach (var child in legend.Children)
        {
            if (child is not StackPanel row || row.Children.Count < 2) continue;
            row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = row.DesiredSize.Width;
            if (w <= avail + 0.5) continue;
            if (row.Children[1] is not StackPanel text || text.Children.Count == 0 || text.Children[0] is not TextBlock title) continue;
            double excess = w - avail;
            double cur = title.DesiredSize.Width;
            double target = Math.Max(40, cur - excess - 2);
            double em = 0;
            foreach (var ch in title.Text) em += ch > 0x2E80 ? 1.0 : 0.62;
            double fit = target / Math.Max(0.3, em);
            if (fit < title.FontSize) title.FontSize = Math.Max(title.FontSize * 0.80, fit);
            title.MaxWidth = target;
        }
    }

    private Grid BuildQuotaRingFrame(QuotaCard card, double centerDiameter, double line, Palette p, Color c1, Color c2, bool showUsed)
    {
        double frame = centerDiameter + line;
        var frameGrid = new Grid { Width = frame, Height = frame, IsHitTestVisible = false };
        var canvas = new Canvas { Width = frame, Height = frame, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        double center = frame / 2;
        if (card.Kind == QuotaValueKind.Missing)
        {
            // WPF Ellipse 描边画在布局框内；加 3 才让线中心落在 SwiftUI Circle 的 centerDiameter 圆上
            double size = centerDiameter + 3;
            var dashed = new Ellipse
            {
                Width = size, Height = size,
                Stroke = new SolidColorBrush(Color.FromArgb(89, c1.R, c1.G, c1.B)),
                StrokeThickness = 3,
                StrokeDashArray = new DoubleCollection { 4.0 / 3.0, 10.0 / 3.0 },
                StrokeDashCap = PenLineCap.Round,
            };
            Canvas.SetLeft(dashed, center - size / 2);
            Canvas.SetTop(dashed, center - size / 2);
            canvas.Children.Add(dashed);
        }
        else
        {
            double frac = Math.Clamp((showUsed ? card.Used : card.Remaining) / 100.0, 0.001, 1.0);
            double radius = centerDiameter / 2;
            // WPF Ellipse 描边内缩在布局框里；原版 SwiftUI Circle().stroke 以 centerDiameter 圆为中心线画。
            // 布局框取 centerDiameter+line，描边才与弧/圆点同一条轨道（之前用 centerDiameter 导致底环比弧小半条线宽）。
            var track = new Ellipse
            {
                Width = frame, Height = frame,
                Stroke = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * (p.IsLight ? 0.26 : 0.16)), c1.R, c1.G, c1.B)),
                StrokeThickness = line, IsHitTestVisible = false,
            };
            Canvas.SetLeft(track, 0);
            Canvas.SetTop(track, 0);
            canvas.Children.Add(track);

            var arcGeo = new PathGeometry(new[] { ArcFigure(new Point(center, center), radius, -90, 359.9 * frac) });
            arcGeo.Freeze();
            var arc = new ArcVisual
            {
                Geometry = arcGeo, Stroke = QuotaSweep.Brush(c1,c2,frac,frame),
                StrokeThickness = line, Width = frame, Height = frame,
                Effect = new DropShadowEffect { Color = c1, Opacity = 0.45, BlurRadius = Math.Min(30,line),
                    ShadowDepth = 0, RenderingBias = RenderingBias.Quality },
            };
            canvas.Children.Add(arc);

            double a = (-90 + 360 * frac) * Math.PI / 180.0;
            var dot = new Ellipse
            {
                Width = line, Height = line, Fill = new SolidColorBrush(c2), IsHitTestVisible = false,
                Effect = new DropShadowEffect { Color = Colors.Black, Opacity = 0.55 * (p.IsLight ? .3 : 1),
                    BlurRadius = Math.Min(15, line * .5), ShadowDepth = 3, Direction = 360 * (1-frac) },
            };
            Canvas.SetLeft(dot, center + radius * Math.Cos(a) - line / 2);
            Canvas.SetTop(dot, center + radius * Math.Sin(a) - line / 2);
            canvas.Children.Add(dot);
            DrawArc(arc,new Point(center,center),radius,-90,359.9*frac,"quota/"+card.Id,dot);
        }
        frameGrid.Children.Add(canvas);
        return frameGrid;
    }

    private UIElement BuildRingCenterText(QuotaCard card, Palette p, FontFamily font, Brush ink3, bool showUsed, double inner)
    {
        var (c1, c2) = QuotaColorsOf(card, p.IsLight);
        if (card.Kind != QuotaValueKind.Percent)
        {
            return new TextBlock
            {
                Text = Sk.Tr("暂无","N/A"), FontFamily = font, FontSize = 24, FontWeight = FontWeights.Normal,
                Foreground = ink3, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        var number = RingNumber(QuotaNumbers.Percent(showUsed ? card.Used : card.Remaining),
            NumberBrush(c1, c2, p.IsLight), font, inner);
        RollQuota(number,card,showUsed);
        return number;
    }

    private static TextBlock RingNumber(string value, Brush brush, FontFamily font, double inner)
    {
        const double widen = 1.08;
        var text = new TextBlock
        {
            Text = value,
            FontFamily = font, FontSize = 76, FontWeight = FontWeights.Bold,
            Foreground = brush,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(widen, 1),
        };
        // Keep the reference type size unless the actual font (including the
        // 8% widening) crowds the innermost stroke, e.g. a three-digit 100.
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double available = Math.Max(1, inner - 16) / widen;
        if (text.DesiredSize.Width > available)
            text.FontSize *= available / text.DesiredSize.Width;
        return text;
    }

    private UIElement BuildFastBadge(FontFamily font, Thickness margin)
    {
        return new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 1, 12, 1),
            Margin = margin, VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xC0, 0x4D)),
            Child = new TextBlock
            {
                Text = Sk.Tr("偏快","Fast"), FontFamily = font, FontSize = 24, FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x12, 0x06)),
            },
        };
    }

    private UIElement BuildHeroLegend(QuotaCard card, Color c1, Color c2, Palette p, FontFamily font,
        Brush ink, Brush ink2, Brush ink3, DateTime now)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(28, 0, 0, 0),
        };
        row.Children.Add(new Border
        {
            Width = 6, Height = 64, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center,
            Background = card.Kind == QuotaValueKind.Missing
                ? new SolidColorBrush(Color.FromArgb(89, c1.R, c1.G, c1.B))
                : Gradient(c1, c2, new Point(0, 0), new Point(0, 1)),
        });
        var text = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = card.Title, FontFamily = font, FontSize = 28, FontWeight = FontWeights.SemiBold,
            Foreground = card.Kind == QuotaValueKind.Missing ? ink2 : ink,
        });
        var second = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        second.Children.Add(new TextBlock
        {
            Text = card.Kind == QuotaValueKind.Missing ? Sk.Tr("暂无数据","No data") : QuotaTime.Reset(card.ResetsAt, now, false),
            FontFamily = font, FontSize = 24, FontWeight = FontWeights.Normal, Foreground = ink2,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (card.Fast(now) == true) second.Children.Add(BuildFastBadge(font, new Thickness(10, 0, 0, 0)));
        text.Children.Add(second);
        row.Children.Add(text);
        return row;
    }

    private StackPanel BuildQuotaLegendRow(QuotaCard card, Palette p, FontFamily font,
        Brush ink, Brush ink2, Brush ink3, DateTime now, bool showUsed, bool showNumber)
    {
        var (c1, c2) = QuotaColorsOf(card, p.IsLight);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Border
        {
            Width = 6, Height = 64, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center,
            Background = card.Kind == QuotaValueKind.Missing
                ? new SolidColorBrush(Color.FromArgb(89, c1.R, c1.G, c1.B))
                : Gradient(c1, c2, new Point(0, 0), new Point(0, 1)),
        });
        var text = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = card.Title, FontFamily = font, FontSize = 28, FontWeight = FontWeights.SemiBold,
            Foreground = card.Kind == QuotaValueKind.Missing ? ink2 : ink,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var second = new StackPanel { Orientation = Orientation.Horizontal };
        if (card.Kind == QuotaValueKind.Missing)
            second.Children.Add(new TextBlock { Text = Sk.Tr("暂无数据","No data"), FontFamily = font, FontSize = 24, FontWeight = FontWeights.Normal, Foreground = ink3 });
        else if (card.Kind == QuotaValueKind.Balance)
            second.Children.Add(new TextBlock { Text = card.Unit, FontFamily = font, FontSize = 24, FontWeight = FontWeights.Normal, Foreground = ink2 });
        else
        {
            second.Children.Add(new TextBlock
            {
                Text = QuotaTime.Reset(card.ResetsAt, now, false), FontFamily = font, FontSize = 24,
                FontWeight = FontWeights.Normal, Foreground = ink2,
            });
            if (card.Fast(now) == true) second.Children.Add(BuildFastBadge(font, new Thickness(10, 0, 0, 0)));
        }
        text.Children.Add(second);
        row.Children.Add(text);

        if (showNumber)
        {
            if (card.Kind == QuotaValueKind.Balance)
            {
                row.Children.Add(new TextBlock
                {
                    Text = QuotaNumbers.Balance(card.Amount), FontFamily = font, FontSize = 44,
                    FontWeight = FontWeights.Bold, Foreground = NumberBrush(c1, c2, p.IsLight),
                    Margin = new Thickness(40, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                });
            }
            else if (card.Kind == QuotaValueKind.Percent)
            {
                var pct = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Margin = new Thickness(40, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                pct.Children.Add(new TextBlock
                {
                    Text = QuotaNumbers.Percent(showUsed ? card.Used : card.Remaining), FontFamily = font,
                    FontSize = 64, FontWeight = FontWeights.Bold, Foreground = NumberBrush(c1, c2, p.IsLight),
                });
                pct.Children.Add(new TextBlock
                {
                    Text = "%", FontFamily = font, FontSize = 28, FontWeight = FontWeights.Bold,
                    Foreground = UnitBrush(c1, c2, p.IsLight),
                    VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(2, 0, 0, 8),
                });
                row.Children.Add(pct);
            }
        }
        return row;
    }

    private Grid? BudgetFooter(string key, FontFamily font, Brush ink, Brush warn)
    {
        if (key != "dsh" || _original) return null;
        var account=_lastUsage.Dsh.AccountLedger(DateTime.Today);
        if (!account.Available) return null;
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        void Meter(string label, decimal spent, decimal limit)
        {
            if (limit <= 0) return;
            int column = grid.ColumnDefinitions.Count;
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var block = new StackPanel { Margin = new Thickness(column == 0 ? 0 : 8, 0, column == 0 ? 8 : 0, 0) };
            double ratio = Math.Clamp((double)spent / (double)limit, 0, 1);
            var brush = ratio >= 0.8 ? warn : new SolidColorBrush(Color.FromRgb(64, 133, 230));
            var text = new TextBlock { FontFamily = font, FontSize = 22, FontWeight = FontWeights.SemiBold,
                Foreground = ratio >= 0.8 ? warn : ink,
                Text = $"{label}  ¥{spent:0.##} / {limit:0.##}" + (spent > limit ? Sk.Tr("  超额", "  Over") : "") };
            block.Children.Add(new Viewbox { Child = text, StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left, Height = 30 });
            var bar = new Grid { Height = 9, Margin = new Thickness(0,5,0,2) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1-ratio, GridUnitType.Star) });
            var track = new Border { CornerRadius = new CornerRadius(5), Background = ink, Opacity = 0.14 };
            Grid.SetColumnSpan(track,2);
            bar.Children.Add(track);
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(5), Background = brush });
            block.Children.Add(bar);
            Grid.SetColumn(block,column);
            grid.Children.Add(block);
        }
        Meter(Sk.Tr("今日", "Today"), account.TodayCost, AppSettings.DshDailyBudget);
        Meter(Sk.Tr("本月", "Month"), MonthTotal(account), AppSettings.DshMonthlyBudget);
        return grid.Children.Count == 0 ? null : grid;
    }

    private StackPanel? BuildCycleBar(List<QuotaCard> cards, double width, Palette p, FontFamily font,
        Brush ink, Brush ink2, Brush ink3, Brush warn, DateTime now)
    {
        QuotaCard? longest = null;
        foreach (var c in cards)
        {
            if (c.Kind != QuotaValueKind.Percent || c.ResetsAt is not { } r || r <= now) continue;
            if (c.WindowMinutes is not { } w || w < 1 || w > 525600) continue;
            if (longest is null || w > longest.WindowMinutes) longest = c;
        }
        if (longest is null) return null;
        var (c1, c2) = QuotaColorsOf(longest, p.IsLight);
        double window = longest.WindowMinutes!.Value;
        double elapsed = Math.Clamp(1 - (longest.ResetsAt!.Value - now).TotalSeconds / (window * 60), 0, 1);
        bool soon = elapsed >= 0.85;
        string label = window is >= 9000 and <= 12000 ? Sk.Tr("本周已过","Week elapsed")
            : window is >= 240 and <= 360 ? Sk.Tr("这 5 小时已过","5h elapsed") : Sk.Tr("本周期已过","Cycle elapsed");

        var stack = new StackPanel();
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(new TextBlock { Text = label, FontFamily = font, FontSize = 24, FontWeight = FontWeights.Medium, Foreground = ink });
        left.Children.Add(new TextBlock
        {
            Text = QuotaNumbers.Percent(elapsed * 100) + "%", FontFamily = font, FontSize = 24,
            FontWeight = FontWeights.Bold, Foreground = NumberBrush(c1, c2, p.IsLight), Margin = new Thickness(10, 0, 0, 0),
        });
        line.Children.Add(left);
        var right = new TextBlock
        {
            Text = (soon ? Sk.Tr("快重置了 · ","Reset soon · ") : "") + Sk.Tr("还剩 ","") +
                QuotaTime.Left(longest.ResetsAt!.Value, now) + Sk.Tr(""," left"),
            FontFamily = font, FontSize = 24, FontWeight = FontWeights.Normal, Foreground = soon ? warn : ink2,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        Grid.SetColumn(right, 1);
        line.Children.Add(right);
        stack.Children.Add(line);

        double barWidth = width - 56;
        var barHost = new Grid { Height = 12, Margin = new Thickness(0, 8, 0, 0) };
        barHost.Children.Add(new Border { CornerRadius = new CornerRadius(6), Background = (Brush)FindResource("InkTrack") });
        barHost.Children.Add(new Border
        {
            Height = 12, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left,
            Width = Math.Max(12, barWidth * elapsed),
            Background = Gradient(c1, c2, new Point(0, 0.5), new Point(1, 0.5)),
            Effect = new DropShadowEffect { Color = c1, Opacity = 0.45, BlurRadius = 24, ShadowDepth = 0 },
        });
        stack.Children.Add(barHost);
        return stack;
    }
    private static double WeekElapsed()
    {
        int dow = DateTime.Now.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)DateTime.Now.DayOfWeek;
        return Math.Min(1.0, dow / 7.0);
    }

    private UIElement LegendRow(
        string title, string meta, Color c1, Color c2, string? number, bool missing,
        FontFamily font, Brush ink, Brush ink2, Brush ink3, bool isLight)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var bar = new Border
        {
            Width = 6, Height = 64, CornerRadius = new CornerRadius(3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        bar.Background = missing
            ? new SolidColorBrush(Color.FromArgb(89, c1.R, c1.G, c1.B))
            : Gradient(c1, c2, new Point(0, 0), new Point(0, 1));
        grid.Children.Add(bar);

        var text = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title, FontFamily = font, FontSize = 28, FontWeight = FontWeights.SemiBold,
            Foreground = missing ? ink2 : ink, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock
        {
            Text = meta, FontFamily = font, FontSize = 24, FontWeight = FontWeights.Normal,
            Foreground = missing ? ink3 : ink2, Margin = new Thickness(0, 4, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        if (number != null)
        {
            var num = new TextBlock
            {
                Text = number, FontFamily = font, FontSize = 44, FontWeight = FontWeights.Bold,
                Foreground = NumberBrush(c1, c2, isLight),
                Margin = new Thickness(16, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(num, 2);
            grid.Children.Add(num);
        }
        return grid;
    }

    private UIElement LegendRow(string name, string value, Color color, double alpha)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var bar = new Border
        {
            Width = 6, Height = 34, CornerRadius = new CornerRadius(3),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(
                (byte)Math.Round(255 * Math.Clamp(alpha, 0.15, 1)), color.R, color.G, color.B)),
        };
        grid.Children.Add(bar);
        var nameText = new TextBlock
        {
            Text = name, FontSize = 26, FontWeight = FontWeights.Medium,
            Foreground = (Brush)FindResource("Ink"), Margin = new Thickness(14, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(nameText, 1);
        grid.Children.Add(nameText);
        var valueText = new TextBlock
        {
            Text = value, FontSize = 26, FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("Ink"), VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(valueText, 2);
        grid.Children.Add(valueText);
        return grid;
    }

    // ------------------------------------------------------------ rings

    private static Point PointOnCircle(Point center, double radius, double degrees)
    {
        var rad = degrees * Math.PI / 180.0;
        return new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
    }

    private static PathFigure ArcFigure(Point center, double radius, double startDeg, double sweepDeg)
    {
        if (Math.Abs(sweepDeg) >= 359.9) sweepDeg = 359.9;
        var figure = new PathFigure
        {
            StartPoint = PointOnCircle(center, radius, startDeg),
            IsClosed = false
        };
        figure.Segments.Add(new ArcSegment(
            PointOnCircle(center, radius, startDeg + sweepDeg),
            new Size(radius, radius), 0,
            Math.Abs(sweepDeg) > 180,
            sweepDeg > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise,
            true));
        return figure;
    }

    private static WpfPath RingPath(double diameter, double lineWidth, Brush stroke, double startDeg, double sweepDeg)
    {
        var radius = (diameter - lineWidth) / 2.0;
        var center = new Point(diameter / 2, diameter / 2);
        return new WpfPath
        {
            Data = new PathGeometry(new[] { ArcFigure(center, radius, startDeg, sweepDeg) }),
            Stroke = stroke,
            StrokeThickness = lineWidth,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
    }

    /// <summary>
    /// Draws an arc with its geometry in absolute canvas coordinates. A WPF Shape normalises its
    /// geometry bounds to the element origin, which pushes an arc offset from the ring centre.
    /// </summary>
    private sealed class ArcVisual : FrameworkElement
    {
        public Geometry? Geometry;
        public Brush? Stroke;
        public double StrokeThickness;

        protected override void OnRender(DrawingContext dc)
        {
            if (Geometry is null || Stroke is null) return;
            var pen = new Pen(Stroke, StrokeThickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            pen.Freeze();
            dc.DrawGeometry(null, pen, Geometry);
        }
    }

    private static WpfPath RingArc(double size, double radius, Brush stroke, double lineWidth, double startDeg, double sweepDeg)
        => new()
        {
            Data = new PathGeometry(new[] { ArcFigure(new Point(size / 2, size / 2), radius, startDeg, sweepDeg) }),
            Stroke = stroke,
            StrokeThickness = lineWidth,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
        };

    private void DrawRing(Canvas host, double diameter, double lineWidth, double pct, Color color, Brush gradient)
    {
        var p = Palette.For(_theme);
        byte trackA = (byte)Math.Round(255 * (p.Dark ? 0.16 : 0.26));
        host.Children.Clear();
        host.Width = diameter;
        host.Height = diameter;
        host.Children.Add(RingPath(diameter, lineWidth, new SolidColorBrush(Color.FromArgb(trackA, color.R, color.G, color.B)), -90, 359.9));
        host.Children.Add(RingPath(diameter, lineWidth, gradient, -90, Math.Max(0.01, 359.9 * Math.Clamp(pct, 0, 1))));
    }

    private void DrawQuotaRing(Canvas host, double frac, Color c1, Color c2, Palette p)
    {
        const double size = 240, line = 40;
        double radius = (size - line) / 2; // 中心线直径 200，线宽 40 → 视觉外径 240，对齐原版截图
        host.Children.Clear();
        host.Width = size;
        host.Height = size;

        // WPF 形状把描边画在布局框内，所以轨道框就是视觉外径（240），圆心线与弧同半径。
        var track = new Ellipse
        {
            Width = size, Height = size,
            Stroke = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * (p.IsLight ? 0.26 : 0.16)), c1.R, c1.G, c1.B)),
            StrokeThickness = line,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(track, 0);
        Canvas.SetTop(track, 0);
        host.Children.Add(track);

        frac = Math.Clamp(frac, 0.001, 1.0);
        var arcBrush = QuotaSweep.Brush(c1, c2, frac, size);
        var arcGeo = new PathGeometry(new[] { ArcFigure(new Point(size / 2, size / 2), radius, -90, 359.9 * frac) });
        arcGeo.Freeze();
        var arc = new ArcVisual
        {
            Geometry = arcGeo, Stroke = arcBrush, StrokeThickness = line,
            Width = size, Height = size, IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = c1, Opacity = 0.45, BlurRadius = 30, ShadowDepth = 0 },
        };
        host.Children.Add(arc);

        double a = (-90 + 360 * frac) * Math.PI / 180.0;
        double orbit = radius;
        var dot = new Ellipse
        {
            Width = line, Height = line,
            Fill = new SolidColorBrush(c2),
            IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = Colors.Black, Opacity = 0.55 * (p.IsLight ? .3 : 1),
                BlurRadius = 15, ShadowDepth = 3, Direction = 360 * (1-frac) },
        };
        Canvas.SetLeft(dot, size / 2 + orbit * Math.Cos(a) - line / 2);
        Canvas.SetTop(dot, size / 2 + orbit * Math.Sin(a) - line / 2);
        host.Children.Add(dot);
    }

    private void DrawDashedRing(Canvas host, Color c1)
    {
        const double size = 240, ring = 200;
        host.Children.Clear();
        host.Width = size;
        host.Height = size;
        var dashed = new Ellipse
        {
            Width = ring + 3, Height = ring + 3,
            Stroke = new SolidColorBrush(Color.FromArgb(89, c1.R, c1.G, c1.B)),
            StrokeThickness = 3,
            StrokeDashArray = new DoubleCollection { 4.0 / 3.0, 10.0 / 3.0 },
            StrokeDashCap = PenLineCap.Round,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(dashed, (size - ring - 3) / 2);
        Canvas.SetTop(dashed, (size - ring - 3) / 2);
        host.Children.Add(dashed);
    }

    // ------------------------------------------------------------ spend

    private bool _dshMonth, _originalMonth;
    private bool _spendMonth
    {
        get => _original ? _originalMonth : _dshMonth;
        set { if (_original) _originalMonth = value; else _dshMonth = value; }
    }

    private void Spend7_Click(object sender, RoutedEventArgs e) { _spendMonth = false; ApplySpend(); }
    private void SpendMonth_Click(object sender, RoutedEventArgs e) { _spendMonth = true; ApplySpend(); }

    private decimal MonthTotal(UsageBucket bucket)
    {
        var start = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var map = bucket.Currency == "USD" ? bucket.GeminiDayCosts : bucket.DayCosts;
        decimal sum = 0;
        for (var day = start; day <= DateTime.Today; day = day.AddDays(1))
            if (map.TryGetValue(day, out var value)) sum += value;
        return sum;
    }


    private static string SpendHero(SpendSummary summary, decimal value) => summary.CountsTokens
        ? MacUI.CompactTokens(value) : summary.Symbol + value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string SpendDigits(decimal value, string symbol) =>
        symbol.Length == 0 ? MacUI.CompactTokens(value) : value <= 0 ? "0" : MoneyBare(value);

    private static string TokenHint(decimal value) =>
        value.ToString("N0", CultureInfo.InvariantCulture) + Sk.Tr(" Token · 含缓存读写", " tokens · including cache reads and writes");

    private static string MoneyBare(decimal value)
    {
        if (value >= 10000) return Math.Round(value).ToString("0", CultureInfo.InvariantCulture);
        return value.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private static string MoneyRun(string currency, decimal value)
        => currency == UsageBucket.TokenUnit ? MacUI.CompactTokens(value) : MoneySymbol(currency) + MoneyBare(value);

    private static readonly (Color C1, Color C2)[][] SpendModelPalettes =
    {
        new[]
        {
            (Color.FromRgb(0x6E, 0x6E, 0x7A), Color.FromRgb(0xA8, 0xA8, 0xB8)),
            (Color.FromRgb(0x5F, 0x5F, 0x6B), Color.FromRgb(0x93, 0x93, 0xA2)),
            (Color.FromRgb(0x50, 0x50, 0x5C), Color.FromRgb(0x7E, 0x7E, 0x8E)),
            (Color.FromRgb(0x42, 0x42, 0x4C), Color.FromRgb(0x6A, 0x6A, 0x7A)),
        },
        new[]
        {
            (Color.FromRgb(0x2F, 0x7B, 0xFF), Color.FromRgb(0x64, 0xD2, 0xFF)),
            (Color.FromRgb(0x5E, 0x5C, 0xE6), Color.FromRgb(0xA5, 0xA3, 0xFF)),
            (Color.FromRgb(0x1F, 0xCF, 0x94), Color.FromRgb(0x7C, 0xF2, 0xC8)),
            (Color.FromRgb(0x14, 0xB8, 0xC8), Color.FromRgb(0x7E, 0xE8, 0xF0)),
        },
    };

    private static string LedgerName(string name, UsageBucket b) => b.Stale && b.ReadAt is DateTime t
        ? name + " · " + t.ToString("HH:mm") + " ⚠" : name;
    private string LedgerNote(UsageBucket b, bool month)
    {
        if (b.CountsTokens) return "";
        if (!b.Available) return "";
        if (b.AccountDebits is { } history)
        {
            var today = DateTime.Today;
            var first = month ? new DateTime(today.Year,today.Month,1) : today.AddDays(-6);
            var total = history.Where(x => x.Key >= first && x.Key <= today).Sum(x => x.Value);
            return Sk.Tr($"账户扣减 ¥{total:0.00} · 仅供核对", $"Account debits ¥{total:0.00} · reference");
        }
        if (b == _lastUsage.Coo || b.Label == _lastUsage.Coo.Label)
        {
            var usd = b.OtherUsd is { } extra ? month ? MonthTotal(extra) : extra.WeekCost : 0;
            int missing = month ? b.UnpricedMonth : b.UnpricedWeek;
            var rows = new List<string>();
            if (usd > 0) rows.Add(Sk.Tr($"另有 ${usd:0.00}", $"Also ${usd:0.00}"));
            if (b.ConversionRate != null) rows.Add(Sk.Tr("含美元折算", "Incl. USD estimate"));
            if (missing > 0) rows.Add(Sk.Tr($"{missing} 条未标价", $"{missing} unpriced"));
            return string.Join(" · ",rows);
        }
        return b.IsEstimate ? Sk.Tr("用量估算 · 非实际扣费", "Usage estimate · not a bill") : "";
    }

    private string LedgerHint(UsageBucket bucket)
    {
        if (bucket.CountsTokens) return bucket.Available ? Sk.Tr("本机记录", "Local records") : Sk.Tr("暂无本机记录","No local records");
        if (!bucket.Available) return Sk.Tr("暂无账本数据", "No ledger data");
        string source = bucket == _lastUsage.Dsh ? bucket.AccountDebits == null ? "DeepSeek · 本地记录" : "DeepSeek · 调用明细，账户扣减不叠加" :
            bucket.Label=="DeepSeek" ? "DeepSeek · 账户扣减" :
            bucket.Label == _lastUsage.Coo.Label ? "Coopanion · 未标价记录不计金额" :
            bucket.Label + " · 按会话用量估算";
        return source + (bucket.ConversionRate is decimal r ? $" · 1 USD ≈ ¥{r:0.####}" : "") + " · " + bucket.Currency + (bucket.Stale ? " · 读取失败，沿用 " : " · ") +
            (bucket.ReadAt ?? _lastUsage.At).ToString("HH:mm");
    }

    // Legacy user-edited quota/cost pages keep their three explicitly selected providers.
    private bool CooScope => _boardPage?.Source=="coo";
    private bool MeterScope => _boardPage is { Source:"dsh", Id: not ("quota" or "cost") };

    private (string Key, UsageBucket Bucket)[] PageSources()
    {
        var u = _lastUsage;
        if (CooScope) return [("coo", Show(u.Coo))];
        if (MeterScope) return [("dsh", u.Dsh.AccountLedger(DateTime.Today))];
        UsageBucket Show(UsageBucket b) => b.Display(AppSettings.YuanPerDollar);
        if (_original) return [("claude",u.ClaudeTokens), ("codex",u.GptTokens), ("antigravity",u.GeminiTokens)];
        var third = AppSettings.DshThird switch
        {
            "claude" => ("claude", u.Claude),
            "antigravity" => ("antigravity", u.Antigravity),
            _ => ("codex", u.Codex),
        };
        return [("dsh",u.Dsh), ("coo",Show(u.Coo)), (third.Item1,Show(third.Item2))];
    }

    private List<UsageGroup> CurrentGroups() => PageSources()
        .SelectMany(source => _allGroups.Where(g => g.Key == source.Key)).ToList();

    private record SpendProvider(string Key, string Name, UsageBucket Bucket, Color C1, Color C2,
        (Color C1, Color C2)[] Palette)
    {
        public string Currency => Bucket.Currency;
    }

    private SpendProvider[] SpendProviders()
    {
        var light = Palette.For(_theme).IsLight;
        return PageSources().Select(source =>
        {
            var (key,b) = source;
            var (c1,c2) = ProviderColors(key, light);
            var palette = key switch
            {
                "dsh" => SpendModelPalettes[0],
                "claude" or "antigravity" or "codex" => new[] { (c1,c2), (c1,c2), (c1,c2), (c1,c2) },
                "coo" => new[] { (c1,c2), SpendModelPalettes[1][1], SpendModelPalettes[1][2], SpendModelPalettes[1][3] },
                _ => SpendModelPalettes[1]
            };
            return new SpendProvider(key, AppSettings.NameOf(key,b.Label), b, c1, c2, palette);
        }).ToArray();
    }
    private UsageBucket[] SpendBuckets() => PageSources().Select(s => s.Bucket).ToArray();
    private SpendSummary TodaySpend() => SpendSummary.Sum(SpendBuckets(), b => b.TodayCost);
    private string TodayText(SpendSummary s)
    {
        if (s.CountsTokens) return MacUI.CompactTokens(s.Primary) + " Token";
        var prefix = SpendBuckets().Any(b => b.IsEstimate && b.TodayCost > 0) ? "≈" : "";
        return s.Mixed ? Money(s.Yuan,"CNY") + " · " + prefix + Money(s.Dollars,"USD")
            : prefix + Money(s.Primary, s.Currency);
    }

    private void ApplySpend()
    {
        var p = Palette.For(_theme);
        var providers = SpendProviders();
        if (providers.Length != 3) return; // the classic (hidden) three-column view
        var buckets = providers.Select(d => d.Bucket).ToArray();
        var cols = new[] { SpendCol1, SpendCol2, SpendCol3 };
        var font = (FontFamily)FindResource("UsageFont");
        var ink = new SolidColorBrush(p.Text);
        var ink2 = new SolidColorBrush(p.Text2);
        var ink3 = new SolidColorBrush(p.Text3);
        var inkPill = (Brush)FindResource("InkPill");
        var provNames = providers.Select(d => d.Name).ToArray();
        var c1 = providers.Select(d => d.C1).ToArray();
        var c2 = providers.Select(d => d.C2).ToArray();
        var modelPalettes = providers.Select(d => d.Palette).ToArray();
        var shades = MacUI.Shades;

        void StylePeriod(Button button, bool active)
        {
            button.FontFamily = font;
            button.FontSize = 24;
            button.Padding = new Thickness(18, 2, 18, 2);
            button.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            button.Foreground = active ? ink : ink2;
            button.Background = active ? inkPill : Brushes.Transparent;
        }
        Spend7.Content = Sk.Tr("7 天","7 days");
        SpendMonth.Content = Sk.Tr("本月","Month");
        SpendCompareLabel.Text = Sk.Tr("本周比上周", "vs. last week");
        StylePeriod(Spend7, !_spendMonth);
        StylePeriod(SpendMonth, _spendMonth);

        var totals = buckets.Select(b => _spendMonth ? MonthTotal(b) : b.WeekCost).ToArray();
        var summary = SpendSummary.Sum(buckets, b => _spendMonth ? MonthTotal(b) : b.WeekCost);
        bool hasData = buckets.Any(b => b.Available);
        decimal grand = summary.Primary;
        var today = TodaySpend();

        var style = AppSettings.CostStyle;
        bool isRank = !summary.Mixed && style == "rank";
        bool isTrend = !summary.Mixed && style == "trend";
        bool isRing = !isRank && !isTrend;
        SpendRingHero.Visibility = SpendRingCards.Visibility = isRing ? Visibility.Visible : Visibility.Collapsed;
        SpendRankHero.Visibility = SpendRankLanes.Visibility = isRank ? Visibility.Visible : Visibility.Collapsed;
        SpendTrendHero.Visibility = SpendTrendChart.Visibility = isTrend ? Visibility.Visible : Visibility.Collapsed;

        // rail: today (costMoney 44: smaller currency sign + heavy number)
        SpendToday.Text = "";
        SpendToday.FontFamily = font;
        SpendToday.Inlines.Clear();
        if (!hasData) SpendToday.Inlines.Add(new Run("—") { FontSize = 44 });
        else if (today.Mixed)
            SpendToday.Inlines.Add(new Run(TodayText(today)) { FontSize = 24, FontWeight = FontWeights.Bold });
        else
        {
            SpendToday.Inlines.Add(new Run(today.Symbol) { FontSize = 26, FontWeight = FontWeights.SemiBold });
            SpendToday.Inlines.Add(new Run(SpendDigits(today.Primary, today.Symbol)) { FontSize = MacUI.RailValue, FontWeight = FontWeights.Bold });
        }
        SpendToday.Foreground = ink;
        SpendToday.ToolTip = today.CountsTokens && hasData ? TokenHint(today.Primary) : null;
        SpendTodayLabel.Text = buckets.Any(b=>b.IsEstimate && b.Available) ? Sk.Tr("今天 · 估算","Today · est.") : Sk.Tr("今天","Today");
        SpendTodayLabel.Foreground = ink2;

        if (SpendSummary.WeekChange(buckets) is double change)
        {
            var pct = (int)Math.Round(change * 100, MidpointRounding.AwayFromZero);
            SpendCompareBlock.Visibility = Visibility.Visible;
            SpendCompare.Text = (pct > 0 ? "+" : "") + pct.ToString(CultureInfo.InvariantCulture) + "%";
            var good = p.IsLight ? Color.FromRgb(0x12, 0xA8, 0x77) : Color.FromRgb(0x1F, 0xCF, 0x94);
            SpendCompare.Foreground = new SolidColorBrush(pct > 0 ? p.Warn : good);
        }
        else
        {
            SpendCompareBlock.Visibility = Visibility.Collapsed;
        }

        if (isRing)
        {
        // hero
        SpendTotal.Text = !hasData ? "—" : summary.Mixed ? Money(summary.Primary, summary.Currency) : SpendHero(summary,grand);
        SpendTotal.ToolTip = summary.CountsTokens && hasData ? TokenHint(grand) : null;
        SpendTotal.FontSize = summary.Mixed || (!summary.CountsTokens && grand >= 1000) ? 64 : MacUI.CostTotal;
        BdShrinkToFit(SpendTotal, 250, 30);
        SpendTotal.FontWeight = FontWeights.Bold;
        var totalLabel = SpendTotal.Text;
        MarkChart(SpendTotal,"spend/"+summary.Currency,(double)grand,
            value=>SpendTotal.Text=hasData && !summary.Mixed && value!=(double)grand
                ? SpendHero(summary,(decimal)value) : totalLabel);
        SpendTotalLabel.Text = (_spendMonth ? Sk.Tr("本月","This month") : Sk.Tr("近 7 天","Last 7 days"))
            + (summary.CountsTokens ? " · Token" : "")
            + (buckets.Any(b=>b.IsEstimate) && !summary.Mixed ? Sk.Tr(" · 估算"," · est.") : "")
            + (summary.Mixed ? (buckets.Any(b=>b.IsEstimate) ? Sk.Tr("\n折算约 ","\nApprox. ") : Sk.Tr("\n另计 ","\nPlus ")) + Money(summary.Dollars, "USD") : "");
        SpendTotalLabel.FontSize = 26;
        BdShrinkToFit(SpendTotalLabel, 244, 19);
        SpendTotalLabel.Margin = new Thickness(0, 2, 0, 0);
        SpendTotalLabel.Foreground = ink2;
        int lead = 0;
        for (int i = 1; i < 3; i++) if (buckets[i].Currency == summary.Currency && totals[i] > totals[lead]) lead = i;
        SpendTotal.Foreground = NumberBrush(c1[lead], c2[lead], p.IsLight);

        SpendRing.Children.Clear();
        var track = new Ellipse
        {
            Width = 364, Height = 364, StrokeThickness = 44,
            Stroke = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * 0.06 * p.InkScale), p.Ink.R, p.Ink.G, p.Ink.B)),
            IsHitTestVisible = false,
        };
        SpendRing.Children.Add(track);

        var active = Enumerable.Range(0, 3).Where(i => totals[i] > 0 && buckets[i].Currency == summary.Currency).ToList();
        if (active.Count == 1)
        {
            var i = active[0];
            AddSpendArc(SpendRing, new Point(182, 182), 160, -90, 359.9, 44,
                Gradient(c2[i], c1[i], new Point(0, 0), new Point(0, 1)), c1[i]);
        }
        else if (active.Count > 1)
        {
            const double radius = MacUI.SpendRadius, line = MacUI.SpendLine;
            var center = new Point(182, 182);
            var total = (double)active.Sum(i => totals[i]);
            var gapF = (line + 10.0) / (2 * Math.PI * radius);
            var usable = 1 - gapF * active.Count;
            var raw = active.Select(i => Math.Max(0.001, usable * (double)totals[i] / total)).ToArray();
            var k = usable / Math.Max(raw.Sum(), 0.0001);
            var lens = raw.Select(v => v * k).ToArray();
            double prefix = 0;
            for (int j = 0; j < active.Count; j++)
            {
                int i = active[j];
                var start = gapF / 2 + prefix + gapF * j;
                AddSpendArc(SpendRing, center, radius, -90 + start * 360, lens[j] * 360, line,
                    SpendSegmentBrush(c2[i], c1[i], 364), c1[i]);
                prefix += lens[j];
            }
        }

        // columns
        for (int i = 0; i < 3; i++)
        {
            var col = cols[i];
            col.Children.Clear();
            var b = buckets[i];
            bool zero = totals[i] <= 0;

            var head = new Grid { Height = 68 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock
            {
                Text = LedgerName(provNames[i], b), FontFamily = font, FontSize = 32, FontWeight = FontWeights.Bold,
                Foreground = zero ? ink2 : ink, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0,0,0,4),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var money = new TextBlock
            {
                FontFamily = font, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0,0,0,-4),
                Foreground = zero ? ink3 : NumberBrush(c1[i], c2[i], p.IsLight),
            };
            money.Inlines.Add(new Run(MoneySymbol(b.Currency)) { FontSize = 38, FontWeight = FontWeights.SemiBold });
            money.Inlines.Add(new Run(SpendDigits(totals[i],MoneySymbol(b.Currency))) { FontSize = MacUI.BigNumber, FontWeight = FontWeights.Bold });
            if (!b.Available) money.Text = "—";
            head.ToolTip = b.CountsTokens && b.Available ? TokenHint(totals[i]) : (LedgerHint(b) + "\n" + LedgerNote(b, _spendMonth)).Trim();
            Grid.SetColumn(money, 1);
            head.Children.Add(name);
            head.Children.Add(money);
            FitSpendHeader(name, money, 1528.0 / 3 - 76 - 12, 24);
            Grid.SetRow(head, 0);
            col.Children.Add(head);

            var modelsPanel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            if (zero)
            {
                modelsPanel.Children.Add(new TextBlock
                {
                    Text = b.Available ? Sk.Tr("这段时间没用", "No use in this period") : LedgerHint(b), FontFamily = font, FontSize = MacUI.CostRow, FontWeight = FontWeights.Normal,
                    Foreground = ink3, MinHeight = 40, VerticalAlignment = VerticalAlignment.Center,
                });
            }
            else
            {
                var all = b.ModelBreakdown(_spendMonth, totals[i]).ToList();
                var top = all.Count > 4 ? all.Take(3).ToList() : all;
                for (int r = 0; r < top.Count; r++)
                    modelsPanel.Children.Add(BuildSpendModelRow(top[r].Key, MoneyRun(b.Currency, top[r].Value),
                        modelPalettes[i][r], shades[Math.Min(r, 3)], font, ink, ink2));
                if (all.Count > 4)
                {
                    var rest = all.Skip(3).ToList();
                    modelsPanel.Children.Add(BuildSpendModelRow(Sk.Tr($"其他 {rest.Count} 个",$"{rest.Count} others"), MoneyRun(b.Currency, rest.Sum(x => x.Value)),
                        modelPalettes[i][3], shades[3], font, ink, ink2));
                }
            }
            var note = LedgerNote(b, _spendMonth);
            if (note.Length > 0 && modelsPanel.Children.Count < 4)
                modelsPanel.Children.Add(new TextBlock { Text=note, Foreground=ink2, FontFamily=font, FontSize=22,
                    TextTrimming=TextTrimming.CharacterEllipsis, Margin=new Thickness(0,6,0,0) });
            Grid.SetRow(modelsPanel, 1);
            col.Children.Add(modelsPanel);

            var series = BdSeries(b, _spendMonth);
            var labels = series.Select(x=>x.Label).ToList();
            bool many = labels.Count > 10;
            double barW = many ? 9 : 30;
            double barR = many ? 4.5 : 10;
            var mx = Math.Max(series.Count > 0 ? series.Max(s => s.Value) : 0, 0.0001);
            var bars = new Grid { Height = 120, VerticalAlignment = VerticalAlignment.Bottom };
            for (int d = 0; d < series.Count; d++)
            {
                bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                bool isToday = d == series.Count - 1;
                FrameworkElement barEl;
                if (zero)
                {
                    barEl = new Border
                    {
                        Width = barW, Height = 10, CornerRadius = new CornerRadius(many ? 4.5 : 5),
                        Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * 0.12 * p.InkScale), p.Ink.R, p.Ink.G, p.Ink.B)),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                    };
                }
                else
                {
                    double h = Math.Max(many ? 9 : 10, 120.0 * (series[d].Value / mx));
                    var bar = new Border
                    {
                        Width = barW, Height = h, CornerRadius = new CornerRadius(barR),
                        Background = Gradient(c2[i], c1[i], new Point(0, 0), new Point(0, 1)),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                        Opacity = isToday ? 1 : 0.5,
                    };
                    if (isToday)
                        bar.Effect = new DropShadowEffect { Color = c1[i], Opacity = 0.5, BlurRadius = 27, ShadowDepth = 0 };
                    barEl = bar;
                }
                if (!zero) GrowBar(barEl,d);
                if (b.CountsTokens && b.Available) barEl.ToolTip = TokenHint((decimal)series[d].Value);
                Grid.SetColumn(barEl, d);
                bars.Children.Add(barEl);

            }
            Grid.SetRow(bars, 2);
            col.Children.Add(bars);
            var axis = SpendAxis(labels, 1528.0 / 3 - 76, 0, 8, font, ink, ink3);
            Grid.SetRow(axis, 3);
            col.Children.Add(axis);
        }
        }
        else
        {
            RenderSpendNonRing(isRank, p, font, ink, ink2, ink3, buckets, provNames, c1, c2, shades, totals, grand);
        }
        PublishRemote();
    }

    private sealed class CostCtx
    {
        public Palette P = null!;
        public FontFamily Font = null!;
        public Brush Ink = null!, Ink2 = null!, Ink3 = null!;
        public UsageBucket[] Buckets = null!;
        public string[] ProvNames = null!;
        public Color[] C1 = null!, C2 = null!;
        public double[] Shades = null!;
        public decimal[] Totals = null!;
        public decimal Grand;
        public string Symbol = "¥";
        public List<(string Label, double Value, bool Today)>[] Series = null!;
        public double[] DayTotals = null!;
        public List<string> DayLabels = null!;
        public Brush LeadBrush = null!;
        public string PeriodName = "";
        public double Glow;
        public bool Many;
        public List<(string Name, decimal Value)>[] Models = null!;

        public Brush InkBrush(double a)
        {
            var alpha = (byte)Math.Round(255 * a * P.InkScale);
            return new SolidColorBrush(Color.FromArgb(alpha, P.Ink.R, P.Ink.G, P.Ink.B));
        }
    }

    private static TextBlock CostAmount(CostCtx c, string symbol, decimal v, double size, double dollar = 0.6,
        Brush? dollarColor = null, Brush? numberStyle = null, bool alignRight = false)
    {
        var tb = new TextBlock
        {
            FontFamily = c.Font, TextWrapping = TextWrapping.NoWrap,
            TextAlignment = alignRight ? TextAlignment.Right : TextAlignment.Left,
        };
        tb.Inlines.Add(new Run(symbol) { FontSize = Math.Round(size * dollar), FontWeight = FontWeights.SemiBold, Foreground = dollarColor ?? c.Ink2 });
        tb.Inlines.Add(new Run(SpendDigits(v,symbol)) { FontSize = size, FontWeight = FontWeights.Bold, Foreground = numberStyle ?? c.Ink });
        return tb;
    }

    private static Brush RoundedMask(double w, double h, double r)
    {
        var b = new DrawingBrush
        {
            Stretch = Stretch.Fill,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, w, h),
            Drawing = new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, w, h), r, r)),
        };
        b.Freeze();
        return b;
    }

    private void RenderSpendNonRing(bool isRank, Palette p, FontFamily font, Brush ink, Brush ink2, Brush ink3,
        UsageBucket[] buckets, string[] provNames, Color[] c1, Color[] c2, double[] shades, decimal[] totals, decimal grand)
    {
        var ctx = CreateCostContext(p, font, ink, ink2, ink3, buckets, provNames, c1, c2, shades, totals, grand, _spendMonth);
        if (isRank)
        {
            RenderRankHero(ctx, SpendRankHeroHost);
            RenderRankLanes(ctx, SpendRankLanesHost);
        }
        else
        {
            RenderTrendHero(ctx, SpendTrendHeroHost);
            RenderTrendChart(ctx, SpendTrendChartHost);
        }
    }

    private CostCtx CreateCostContext(Palette p, FontFamily font, Brush ink, Brush ink2, Brush ink3,
        UsageBucket[] buckets, string[] provNames, Color[] c1, Color[] c2, double[] shades, decimal[] totals, decimal grand, bool month)
    {
        var series = new List<(string Label, double Value, bool Today)>[3];
        for (int i = 0; i < 3; i++) series[i] = BdSeries(buckets[i], month);
        int n = series[0].Count;
        var dayTotals = new double[n];
        for (int d = 0; d < n; d++)
        {
            double s = 0;
            for (int i = 0; i < 3; i++) s += d < series[i].Count ? series[i][d].Value : 0;
            dayTotals[d] = s;
        }
        var dayLabels = series[0].Select(x => x.Label).ToList();
        int lead = -1;
        for (int i = 0; i < 3; i++)
            if (totals[i] > 0 && (lead < 0 || totals[i] > totals[lead])) lead = i;

        var models = new List<(string Name, decimal Value)>[3];
        for (int i = 0; i < 3; i++)
        {
            var all = buckets[i].ModelBreakdown(month, totals[i]).ToList();
            var res = new List<(string, decimal)>();
            if (all.Count > 4)
            {
                for (int k = 0; k < 3; k++) res.Add((all[k].Key, all[k].Value));
                var rest = all.Skip(3).ToList();
                res.Add((Sk.Tr($"其他 {rest.Count} 个",$"{rest.Count} others"), rest.Sum(x => x.Value)));
            }
            else
            {
                foreach (var kv in all) res.Add((kv.Key, kv.Value));
            }
            models[i] = res;
        }

        return new CostCtx
        {
            P = p, Font = font, Ink = ink, Ink2 = ink2, Ink3 = ink3,
            Buckets = buckets, ProvNames = provNames, C1 = c1, C2 = c2, Shades = shades,
            Totals = totals, Grand = grand, Symbol = MoneySymbol(buckets[Math.Max(0,lead)].Currency), Series = series, DayTotals = dayTotals, DayLabels = dayLabels,
            LeadBrush = lead >= 0 ? NumberBrush(c1[lead], c2[lead], p.IsLight) : ink,
            PeriodName = (month ? Sk.Tr("本月","This month") : Sk.Tr("近 7 天","Last 7 days")) + (buckets[0].CountsTokens ? " · Token" : ""),
            Glow = p.IsLight ? 0.5 : 1.0,
            Many = month,
            Models = models,
        };
    }

    private static void AddHeroHeader(CostCtx c, Grid host, bool withPeriod)
    {
        host.Children.Clear();
        host.RowDefinitions.Clear();
        for (int r = 0; r < (withPeriod ? 5 : 4); r++)
            host.RowDefinitions.Add(new RowDefinition { Height = r == (withPeriod ? 3 : 2) ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        var period = new TextBlock
        {
            Text = c.PeriodName, FontFamily = c.Font, FontSize = 26, FontWeight = FontWeights.Normal,
            Foreground = c.Ink2, Height = 32, VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(period, 0);
        host.Children.Add(period);
        var total = CostAmount(c, c.Symbol, c.Grand, 124, 0.5, c.Ink2, c.LeadBrush);
        total.Height = 124;
        total.Margin = new Thickness(0, 6, 0, 0);
        Grid.SetRow(total, 1);
        host.Children.Add(total);
    }

    private static void RenderRankHero(CostCtx c, Grid host)
    {
        AddHeroHeader(c, host, withPeriod: true);
        // share bar
        const double barW = 384; // 464 - 40 - 40
        var act = Enumerable.Range(0, 3).Where(i => c.Totals[i] > 0).ToList();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Height = 44, Margin = new Thickness(0, 44, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        if (act.Count > 0)
        {
            double totalSum = act.Sum(i => (double)c.Totals[i]);
            double room = barW - 6 * Math.Max(act.Count - 1, 0);
            var raw = act.Select(i => totalSum > 0 ? room * (double)c.Totals[i] / totalSum : 0).ToArray();
            double lift = raw.Sum(x => Math.Max(0, 44 - x));
            double wide = raw.Where(x => x > 44).Sum();
            for (int k = 0; k < act.Count; k++)
            {
                int i = act[k];
                double w = raw[k] <= 44 ? 44 : raw[k] - lift * raw[k] / Math.Max(wide, 1);
                var seg = new Border
                {
                    Width = Math.Max(44, w), Height = 44, CornerRadius = new CornerRadius(22),
                    Background = Gradient(c.C1[i], c.C2[i], new Point(0, 0), new Point(1, 0)),
                    Margin = new Thickness(0, 0, k < act.Count - 1 ? 6 : 0, 0),
                };
                bar.Children.Add(seg);
            }
        }
        Grid.SetRow(bar, 2);
        host.Children.Add(bar);

        // stats
        double peak = c.DayTotals.Length > 0 ? c.DayTotals.Max() : 0;
        int peakIdx = 0;
        for (int d = 0; d < c.DayTotals.Length; d++)
            if (c.DayTotals[d] == peak) { peakIdx = d; break; }
        bool peakToday = peakIdx == c.DayTotals.Length - 1;
        string peakName = peakToday ? Sk.Tr("今天","Today") : c.Many ? Sk.Tr($"{peakIdx + 1} 日",$"Day {peakIdx + 1}")
            : Sk.Tr("周","") + c.DayLabels[peakIdx];
        decimal avg = c.Grand / Math.Max(c.DayTotals.Length, 1);
        var stats = new Grid();
        stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int k = 0; k < 2; k++)
        {
            var sp = new StackPanel { Margin = k == 0 ? new Thickness(0) : new Thickness(12, 0, 0, 0) };
            sp.Children.Add(new TextBlock
            {
                Text = k == 0 ? Sk.Tr("日均","Daily avg.") : Sk.Tr($"{peakName}最高",$"Peak · {peakName}"), FontFamily = c.Font, FontSize = 26,
                FontWeight = FontWeights.Normal, Foreground = c.Ink2, TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var amt = CostAmount(c, c.Symbol, k == 0 ? avg : (decimal)peak, 44);
            amt.Margin = new Thickness(0, 2, 0, 0);
            sp.Children.Add(amt);
            Grid.SetColumn(sp, k);
            stats.Children.Add(sp);
        }
        Grid.SetRow(stats, 4);
        host.Children.Add(stats);
    }

    private static void RenderRankLanes(CostCtx c, Grid host, double width = 1528)
    {
        host.Children.Clear();
        host.RowDefinitions.Clear();
        var order = Enumerable.Range(0, 3).Select(i => (i, t: c.Totals[i])).OrderByDescending(x => x.t).Select(x => x.i).ToList();
        double leadTotal = (double)c.Totals[order[0]];
        double sum = (double)c.Totals.Sum();
        double trackW = Math.Min(860, width - 372 - 296);
        const double trackH = 60;
        for (int r = 0; r < 3; r++)
        {
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(160) });
            int i = order[r];
            double total = (double)c.Totals[i];
            bool zero = c.Totals[i] <= 0;
            double ofLead = leadTotal > 0 ? total / leadTotal : 0;
            double ofTotal = sum > 0 ? total / sum : 0;
            var lane = new Canvas { Width = width, Height = 160, ClipToBounds = false };
            if (r > 0)
            {
                var sep = new Rectangle { Width = width - 80, Height = 1, Fill = c.InkBrush(0.07) };
                Canvas.SetLeft(sep, 40); Canvas.SetTop(sep, 0); lane.Children.Add(sep);
            }
            var rankNo = new TextBlock { Text = (r + 1).ToString(CultureInfo.InvariantCulture), FontFamily = c.Font, FontSize = 64, FontWeight = FontWeights.Bold, Foreground = c.Ink3 };
            Canvas.SetLeft(rankNo, 40); Canvas.SetTop(rankNo, 24); lane.Children.Add(rankNo);

            var name = new TextBlock
            {
                Text = c.ProvNames[i], FontFamily = c.Font, FontSize = 36, FontWeight = FontWeights.Bold,
                Foreground = zero ? c.Ink2 : c.Ink, Width = 250, TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
            };
            BdShrinkToFit(name, 248, 20);
            Canvas.SetLeft(name, 108); Canvas.SetTop(name, 24); lane.Children.Add(name);

            string pct = zero ? "0%" : (ofTotal * 100 < 1 ? "<1%" : Math.Round(ofTotal * 100, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%");
            var pctTb = new TextBlock { Text = pct, FontFamily = c.Font, FontSize = 26, FontWeight = FontWeights.Normal, Foreground = c.Ink2 };
            Canvas.SetLeft(pctTb, 108); Canvas.SetTop(pctTb, 70); lane.Children.Add(pctTb);

            var trackHost = new Grid { Width = trackW, Height = trackH };
            trackHost.Children.Add(new Border { Width = trackW, Height = trackH, CornerRadius = new CornerRadius(30), Background = c.InkBrush(0.06) });
            if (!zero)
            {
                double w = Math.Max(trackH, trackW * ofLead);
                var parts = new List<(double Value, double Shade)>();
                if (w >= 140 && total > 0)
                {
                    double tail = 0; double? tailShade = null;
                    var ms = c.Models[i];
                    int count = Math.Min(4, ms.Count);
                    for (int m = 0; m < count; m++)
                    {
                        double shade = c.Shades[Math.Min(m, 3)];
                        double mv = (double)ms[m].Value;
                        if (mv / total * w >= 28 && tail == 0) parts.Add((mv, shade));
                        else { tail += mv; tailShade ??= shade; }
                    }
                    if (tail / total * w >= 8) parts.Add((tail, tailShade ?? 1));
                    else if (parts.Count > 0) parts[parts.Count - 1] = (parts[parts.Count - 1].Value + tail, parts[parts.Count - 1].Shade);
                    double s = parts.Sum(x => x.Value);
                    parts = s > 0 ? parts.Select(x => (x.Value / s, x.Shade)).ToList() : new List<(double, double)> { (1, 1) };
                }
                else parts = new List<(double, double)> { (1, 1) };
                double room = w - 4 * Math.Max(parts.Count - 1, 0);
                var segPanel = new StackPanel { Orientation = Orientation.Horizontal, Width = w, Height = trackH, HorizontalAlignment = HorizontalAlignment.Left };
                for (int sidx = 0; sidx < parts.Count; sidx++)
                {
                    var rect = new Rectangle
                    {
                        Width = Math.Max(0, room * parts[sidx].Value), Height = trackH,
                        Fill = Gradient(c.C1[i], c.C2[i], new Point(0, 0), new Point(1, 0)),
                        Opacity = parts[sidx].Shade,
                        Margin = new Thickness(sidx > 0 ? 4 : 0, 0, 0, 0),
                    };
                    segPanel.Children.Add(rect);
                }
                var clip = new Border
                {
                    Width = w, Height = trackH, HorizontalAlignment = HorizontalAlignment.Left, Child = segPanel,
                    OpacityMask = RoundedMask(w, trackH, 30),
                    Effect = new DropShadowEffect { Color = c.C1[i], Opacity = 0.42 * c.Glow, BlurRadius = 22, ShadowDepth = 0 },
                };
                trackHost.Children.Add(clip);
            }
            Canvas.SetLeft(trackHost, 372); Canvas.SetTop(trackHost, 30); lane.Children.Add(trackHost);

            if (zero)
            {
                var empty = new TextBlock { Text = "这段时间没用", FontFamily = c.Font, FontSize = 24, FontWeight = FontWeights.Normal, Foreground = c.Ink3 };
                Canvas.SetLeft(empty, 372); Canvas.SetTop(empty, 106); lane.Children.Add(empty);
            }
            else
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 30 };
                var ms = c.Models[i];
                int count = Math.Min(4, ms.Count);
                for (int m = 0; m < count; m++)
                {
                    var item = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, m < count - 1 ? 34 : 0, 0) };
                    item.Children.Add(new Border
                    {
                        Width = 14, Height = 14, CornerRadius = new CornerRadius(7),
                        Background = new SolidColorBrush(c.C1[i]), Opacity = c.Shades[Math.Min(m, 3)],
                        Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                    });
                    item.Children.Add(new TextBlock
                    {
                        Text = ms[m].Name, FontFamily = c.Font, FontSize = 24, FontWeight = FontWeights.Normal,
                        Foreground = c.Ink2, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap,
                    });
                    var amt = new TextBlock { FontFamily = c.Font, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                    amt.Inlines.Add(new Run(MoneyRun(c.Buckets[i].Currency, ms[m].Value)) { FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = c.Ink });
                    item.Children.Add(amt);
                    row.Children.Add(item);
                }
                var fitted = new Viewbox { Child = row, MaxWidth = width - 412, Height = 30, StretchDirection = StretchDirection.DownOnly };
                Canvas.SetLeft(fitted, 372); Canvas.SetTop(fitted, 106); lane.Children.Add(fitted);
            }

            var amount = CostAmount(c, MoneySymbol(c.Buckets[i].Currency), c.Totals[i], 72, 0.6, c.Ink2, zero ? c.Ink3 : c.Ink, alignRight: true);
            amount.Width = 240;
            amount.TextAlignment = TextAlignment.Right;
            Canvas.SetLeft(amount, width - 280); Canvas.SetTop(amount, 18); lane.Children.Add(amount);

            Grid.SetRow(lane, r);
            host.Children.Add(lane);
        }
    }

    private static void RenderTrendHero(CostCtx c, Grid host)
    {
        AddHeroHeader(c, host, withPeriod: true);
        var rows = new StackPanel();
        Grid.SetRow(rows, 3);
        host.Children.Add(rows);
        for (int i = 0; i < 3; i++)
        {
            bool zero = c.Totals[i] <= 0;
            var row = new Grid { Height = 68 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dot = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                Background = zero ? c.InkBrush(0.16) : Gradient(c.C2[i], c.C1[i], new Point(0, 0), new Point(0, 1)),
                Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            row.Children.Add(dot);
            var name = new TextBlock
            {
                Text = c.ProvNames[i], FontFamily = c.Font, FontSize = 30, FontWeight = FontWeights.Bold,
                Foreground = zero ? c.Ink2 : c.Ink, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0),
            };
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            var amount = CostAmount(c, MoneySymbol(c.Buckets[i].Currency), c.Totals[i], 44, 0.6, zero ? c.Ink3 : c.Ink2, zero ? c.Ink3 : c.Ink);
            amount.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(amount, 2);
            FitSpendHeader(name, amount, 336, 22);
            row.Children.Add(amount);
            if (i > 0)
            {
                var sep = new Rectangle { Height = 1, Fill = c.InkBrush(0.07), VerticalAlignment = VerticalAlignment.Top };
                Grid.SetColumnSpan(sep, 3);
                row.Children.Add(sep);
            }
            rows.Children.Add(row);
        }
    }

    private static void RenderTrendChart(CostCtx c, Grid host)
    {
        host.Children.Clear();
        bool many = c.Many;
        int n = c.DayTotals.Length;
        double peak = many
            ? (n > 0 ? c.DayTotals.Max() : 0)
            : c.Series.SelectMany(s => s.Select(x => x.Value)).DefaultIfEmpty(0).Max();
        if (peak <= 0) peak = 1;
        var outer = new Grid { Margin = new Thickness(many ? 28 : 32, 20, many ? 28 : 32, 18) };
        host.Children.Add(outer);
        for (int d = 0; d < n; d++)
        {
            outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bool today = d == n - 1;
            var col = new Border
            {
                CornerRadius = new CornerRadius(many ? 22 : 32),
                Background = today ? c.InkBrush(0.055) : Brushes.Transparent,
                Padding = new Thickness(0, 10, 0, 8),
            };
            var inner = new Grid();
            col.Child = inner;
            if (!many)
            {
                inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var topAmt = CostAmount(c, c.Symbol, (decimal)c.DayTotals[d], today ? 36 : 28, 0.7, c.Ink2, today ? c.Ink : c.Ink2);
                topAmt.Height = 40;
                topAmt.TextAlignment = TextAlignment.Center;
                topAmt.HorizontalAlignment = HorizontalAlignment.Center;
                Grid.SetRow(topAmt, 0); inner.Children.Add(topAmt);
                var bars = new StackPanel
                {
                    Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0),
                };
                for (int i = 0; i < 3; i++)
                {
                    double v = d < c.Series[i].Count ? c.Series[i][d].Value : 0;
                    FrameworkElement bar;
                    if (v <= 0)
                    {
                        bar = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Background = c.InkBrush(0.10) };
                    }
                    else
                    {
                        var b = new Border
                        {
                            Width = 52, Height = Math.Max(52, 318 * (v / peak)), CornerRadius = new CornerRadius(26),
                            Background = Gradient(c.C2[i], c.C1[i], new Point(0, 0), new Point(0, 1)),
                            Opacity = today ? 1 : 0.6,
                        };
                        if (today) b.Effect = new DropShadowEffect { Color = c.C1[i], Opacity = 0.55 * c.Glow, BlurRadius = 16, ShadowDepth = 0 };
                        bar = b;
                    }
                    bar.VerticalAlignment = VerticalAlignment.Bottom;
                    bar.Margin = new Thickness(i == 0 ? 0 : 10, 0, 0, 0);
                    bars.Children.Add(bar);
                }
                Grid.SetRow(bars, 1); inner.Children.Add(bars);
                var lbl = new TextBlock
                {
                    Text = c.DayLabels[d], FontFamily = c.Font, FontSize = 26, FontWeight = today ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = today ? c.Ink : c.Ink3, Height = 32, Margin = new Thickness(0, 10, 0, 0),
                    TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.NoWrap,
                };
                Grid.SetRow(lbl, 2); inner.Children.Add(lbl);
            }
            else
            {
                inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var parts = new List<(double Value, int Index)>();
                for (int i = 0; i < 3; i++)
                {
                    double v = d < c.Series[i].Count ? c.Series[i][d].Value : 0;
                    if (v > 0) parts.Add((v, i));
                }
                if (parts.Count > 0)
                {
                    double sum = parts.Sum(x => x.Value);
                    double h = Math.Max(34, 366 * (sum / peak)) - 3 * Math.Max(parts.Count - 1, 0);
                    var segHeights = parts.Select(x => Math.Max(6, h * (x.Value / sum))).ToArray();
                    double totalH = segHeights.Sum() + 3 * (parts.Count - 1);
                    var stack = new StackPanel
                    {
                        Width = 34, Height = totalH, HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 4, 0, 0), Opacity = today ? 1 : 0.6,
                    };
                    for (int k = parts.Count - 1; k >= 0; k--)
                    {
                        var rect = new Border
                        {
                            Width = 34, Height = segHeights[k],
                            Background = Gradient(c.C2[parts[k].Index], c.C1[parts[k].Index], new Point(0, 0), new Point(0, 1)),
                            Margin = new Thickness(0, k == parts.Count - 1 ? 0 : 3, 0, 0),
                        };
                        stack.Children.Add(rect);
                    }
                    stack.OpacityMask = RoundedMask(34, totalH, 17);
                    Grid.SetRow(stack, 0); inner.Children.Add(stack);
                }
                var lbl = new TextBlock
                {
                    Text = c.DayLabels[d], FontFamily = c.Font, FontSize = 24, FontWeight = today ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = today ? c.Ink : c.Ink3, Height = 32, Margin = new Thickness(0, 10, 0, 0),
                    TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.NoWrap,
                };
                Grid.SetRow(lbl, 1); inner.Children.Add(lbl);
            }
            Grid.SetColumn(col, d);
            outer.Children.Add(col);
        }
    }

    private static string MoneySymbol(string currency) => currency == UsageBucket.TokenUnit ? "" : currency == "USD" ? "$" : "¥";

    // SwiftUI rotates the trimmed circle and its fill together by -90 degrees.
    // Use full-ring coordinates so the ramp doesn't restart on each short arc.
    private static Brush SpendSegmentBrush(Color left, Color right, double frame)
    {
        var brush = ProviderArt.Brush(left, right, new Point(0,0), new Point(frame,0));
        brush.MappingMode = BrushMappingMode.Absolute;
        return brush;
    }

    private void AddSpendArc(Canvas host, Point center, double radius, double startDeg, double sweepDeg, double line, Brush fill, Color glow)
    {
        var geo = new PathGeometry(new[] { ArcFigure(center, radius, startDeg, sweepDeg) });
        geo.Freeze();
        var visual = new ArcVisual
        {
            Geometry = geo, Stroke = fill, StrokeThickness = line,
            Width = 364, Height = 364, IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = glow, Opacity = 0.4, BlurRadius = 27, ShadowDepth = 0 },
        };
        host.Children.Add(visual);
        DrawArc(visual,center,radius,startDeg,sweepDeg,"spend-arc/"+host.Children.Count);
    }

    private UIElement BuildSpendModelRow(string name, string amountText, (Color C1, Color C2) colors, double shade,
        FontFamily font, Brush ink, Brush ink2, double width = 1528.0 / 3 - 76)
    {
        var row = new Grid { Height = 40, ToolTip = name + "   " + amountText };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var cap = new Border
        {
            Width = 8, Height = 26, CornerRadius = new CornerRadius(4),
            Background = Gradient(colors.C2, colors.C1, new Point(0, 0), new Point(0, 1)),
            Opacity = shade, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
        };
        row.Children.Add(cap);
        var label = new TextBlock
        {
            Text = name, FontFamily = font, FontSize = MacUI.CostRow, FontWeight = FontWeights.Normal,
            Foreground = ink2, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0),
        };
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        var amount = new TextBlock
        {
            Text = amountText, FontFamily = font, FontSize = MacUI.CostRow, FontWeight = FontWeights.SemiBold,
            Foreground = ink, VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(amount, 2);
        var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
        amount.Measure(free);
        label.Measure(free);
        label.FontSize *= Math.Clamp((width - amount.DesiredSize.Width - 36) / Math.Max(1, label.DesiredSize.Width - 12), .70, 1);
        row.Children.Add(amount);
        return row;
    }

    // ------------------------------------------------------------ buttons

    private void Play_Click(object sender, RoutedEventArgs e) { _ = MusicButtonAsync(MusicCommand.Play); }
    private void Next_Click(object sender, RoutedEventArgs e) { _ = MusicButtonAsync(MusicCommand.Next); }
    private void Prev_Click(object sender, RoutedEventArgs e) { _ = MusicButtonAsync(MusicCommand.Previous); }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();


    // ------------------------------------------------------------ keyboard / hotkey


    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.PageUp or Key.PageDown ||
            (e.Key is Key.Up or Key.Down && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)) QuietMotion();
        if (e.IsRepeat && e.Key is Key.Right or Key.Left or Key.Space) { e.Handled = true; return; }
        switch (e.Key)
        {
            case Key.Space: _ = MusicButtonAsync(MusicCommand.Play); break;
            case Key.Right: _ = MusicButtonAsync(MusicCommand.Next); break;
            case Key.Left: _ = MusicButtonAsync(MusicCommand.Previous); break;
            case Key.Escape: Close(); break;
            case Key.PageDown: SwitchPage(_page + 1); break;
            case Key.PageUp: SwitchPage(_page - 1); break;
            case Key.Up when (Keyboard.Modifiers & ModifierKeys.Alt) != 0: SwitchPage(_page - 1); break;
            case Key.Down when (Keyboard.Modifiers & ModifierKeys.Alt) != 0: SwitchPage(_page + 1); break;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_SHOWWINDOW = 0x18, WM_WINDOWPOSCHANGED = 0x47, WM_STYLECHANGED = 0x7D;
        if ((msg == WM_SHOWWINDOW && wParam == IntPtr.Zero) ||
            (msg is WM_WINDOWPOSCHANGED or WM_STYLECHANGED && !IsWindowVisible(hwnd)))
        {
            if (_tracePanel) TracePanel($"message={msg:X} reason={(msg == WM_SHOWWINDOW ? lParam : 0)}");
            QueuePanelReveal(hwnd);
        }
        if (msg == WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            if (id is HotkeyId or HotkeyPrev or HotkeyNext) QuietMotion();
            if (id == HotkeyId) { SwitchPage(_page + 1); handled = true; }
            else if (id == HotkeyPrev) { SwitchPage(_page - 1); handled = true; }
            else if (id == HotkeyNext) { SwitchPage(_page + 1); handled = true; }
        }
        else if (msg == WM_TRAYICON)
        {
            var ev = (int)(lParam.ToInt64() & 0xFFFF);
            if (ev is 0x0201 or 0x0202 or 0x0203)
            {
                Dispatcher.BeginInvoke(OpenSettings);
                handled = true;
            }
            else if (ev is 0x0204 or 0x0205)
            {
                Dispatcher.BeginInvoke(ShowTrayMenu);
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    // ------------------------------------------------------------ cover backdrop (upstream CoverBackdrop / CoverBackground)

    private void UpdateBackdrop(BitmapSource? cover)
    {
        if (cover is null)
        {
            ClearBackdrop();
            return;
        }
        var (band, lum) = BuildBackdrop(cover);
        MusicBg.Source = band;
        _backdropLum = lum;
        _hasBackdrop = true;
        ApplyMusicBackdropShade();
        PublishRemote();
    }

    private void ClearBackdrop()
    {
        _coverSource = null;
        _hasBackdrop = false;
        MusicBg.Source = null;
        ApplyMusicBackdropShade();
        PublishRemote();
    }

    /// <summary>Upstream CoverBackdrop: cover scaled to 96px max side, gaussian blur sigma 9 (clamped), saturation 1.55,
    /// average luminance, then the centre 2304:528 band is what scaledToFill shows.</summary>
    private static (BitmapSource band, double lum) BuildBackdrop(BitmapSource cover)
    {
        var src = new FormatConvertedBitmap(cover, PixelFormats.Bgra32, null, 0);
        int iw = src.PixelWidth, ih = src.PixelHeight;
        var sp = new byte[iw * ih * 4];
        src.CopyPixels(sp, iw * 4, 0);

        double sc = 96.0 / Math.Max(iw, ih);
        int sw = Math.Max(1, (int)Math.Round(iw * sc));
        int sh = Math.Max(1, (int)Math.Round(ih * sc));
        var px = new float[sw * sh * 3]; // r,g,b
        for (int y = 0; y < sh; y++)
        {
            double sy = (y + 0.5) * ih / sh - 0.5;
            int y0 = Math.Clamp((int)Math.Floor(sy), 0, ih - 1);
            int y1 = Math.Min(ih - 1, y0 + 1);
            double fy = Math.Clamp(sy - y0, 0, 1);
            for (int x = 0; x < sw; x++)
            {
                double sx = (x + 0.5) * iw / sw - 0.5;
                int x0 = Math.Clamp((int)Math.Floor(sx), 0, iw - 1);
                int x1 = Math.Min(iw - 1, x0 + 1);
                double fx = Math.Clamp(sx - x0, 0, 1);
                int i00 = (y0 * iw + x0) * 4, i10 = (y0 * iw + x1) * 4;
                int i01 = (y1 * iw + x0) * 4, i11 = (y1 * iw + x1) * 4;
                double r = (sp[i00 + 2] * (1 - fx) + sp[i10 + 2] * fx) * (1 - fy) + (sp[i01 + 2] * (1 - fx) + sp[i11 + 2] * fx) * fy;
                double g = (sp[i00 + 1] * (1 - fx) + sp[i10 + 1] * fx) * (1 - fy) + (sp[i01 + 1] * (1 - fx) + sp[i11 + 1] * fx) * fy;
                double b = (sp[i00 + 0] * (1 - fx) + sp[i10 + 0] * fx) * (1 - fy) + (sp[i01 + 0] * (1 - fx) + sp[i11 + 0] * fx) * fy;
                int o = (y * sw + x) * 3;
                px[o] = (float)r;
                px[o + 1] = (float)g;
                px[o + 2] = (float)b;
            }
        }

        // separable gaussian, clamped edges
        const double sigma = 9.0;
        int rad = (int)Math.Ceiling(sigma * 3);
        var k = new float[2 * rad + 1];
        double sum = 0;
        for (int i = -rad; i <= rad; i++) { double v = Math.Exp(-(i * i) / (2 * sigma * sigma)); k[i + rad] = (float)v; sum += v; }
        for (int i = 0; i < k.Length; i++) k[i] /= (float)sum;
        var tmp = new float[sw * sh * 3];
        for (int y = 0; y < sh; y++)
            for (int x = 0; x < sw; x++)
                for (int c = 0; c < 3; c++)
                {
                    float acc = 0;
                    for (int t = -rad; t <= rad; t++)
                    {
                        int xx = Math.Clamp(x + t, 0, sw - 1);
                        acc += px[(y * sw + xx) * 3 + c] * k[t + rad];
                    }
                    tmp[(y * sw + x) * 3 + c] = acc;
                }
        for (int y = 0; y < sh; y++)
            for (int x = 0; x < sw; x++)
                for (int c = 0; c < 3; c++)
                {
                    float acc = 0;
                    for (int t = -rad; t <= rad; t++)
                    {
                        int yy = Math.Clamp(y + t, 0, sh - 1);
                        acc += tmp[(yy * sw + x) * 3 + c] * k[t + rad];
                    }
                    px[(y * sw + x) * 3 + c] = acc;
                }

        double sat = CurrentTint.Saturation;
        double lumSum = 0;
        for (int i = 0; i < sw * sh; i++)
        {
            double r = px[i * 3], g = px[i * 3 + 1], b = px[i * 3 + 2];
            double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            px[i * 3] = (float)Math.Clamp(l + sat * (r - l), 0, 255);
            px[i * 3 + 1] = (float)Math.Clamp(l + sat * (g - l), 0, 255);
            px[i * 3 + 2] = (float)Math.Clamp(l + sat * (b - l), 0, 255);
            lumSum += 0.2126 * px[i * 3] + 0.7152 * px[i * 3 + 1] + 0.0722 * px[i * 3 + 2];
        }
        double lum = lumSum / (sw * sh * 255.0);

        // centre band with the 2304:528 aspect (what scaledToFill + .clipped() shows)
        int bh = Math.Max(1, Math.Min(sh, (int)Math.Round(sw * 528.0 / 2304.0)));
        int y0b = Math.Clamp((sh - bh) / 2, 0, sh - bh);
        var data = new byte[sw * bh * 4];
        for (int y = 0; y < bh; y++)
            for (int x = 0; x < sw; x++)
            {
                int si = ((y0b + y) * sw + x) * 3;
                int di = (y * sw + x) * 4;
                data[di + 0] = (byte)Math.Round(px[si + 2]);
                data[di + 1] = (byte)Math.Round(px[si + 1]);
                data[di + 2] = (byte)Math.Round(px[si + 0]);
                data[di + 3] = 255;
            }
        var bmp = BitmapSource.Create(sw, bh, 96, 96, PixelFormats.Bgra32, null, data, sw * 4);
        bmp.Freeze();
        return (bmp, lum);
    }

    private static Color MixColor(Color a, Color b, double k)
    {
        k = Math.Clamp(k, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * k),
            (byte)Math.Round(a.G + (b.G - a.G) * k),
            (byte)Math.Round(a.B + (b.B - a.B) * k));
    }

    // Album colour and wallpaper coverage are separate. With a cover present
    // the remaining wallpaper weight is (1 - CoverOpacity) * (1 - shade).
    private readonly record struct MusicTint(double Saturation, double DayMix, double NightMix, double Glow,
        double CoverOpacity, double DayShade, double NightShade)
    {
        public bool Enabled => DayMix > 0;
    }

    private static MusicTint CurrentTint => AppSettings.CoverTint switch
    {
        //              sat   day  night  glow  art  day  night
        "none"   => new(1,     0,    0,    0,    0,  .56, .56),
        "light"  => new(1.15, .13,  .14,  .50, .20, .71, .64),
        "strong" => new(2.10, .64,  .41, 1.65, .80, .86, .82),
        _        => new(1.55, .37,  .27, 1.00, .50, .78, .73)
    };

    // Keep very dark blues legible behind dark text, and bright yellows behind
    // white text. Use the same album hue on the classic page and the grid.
    private Color AlbumShade(bool light)
    {
        var neutral = light ? Colors.White : Colors.Black;
        var tint = CurrentTint;
        if (!tint.Enabled) return neutral;
        var hue = _hasBackdrop ? _album?.Glow ?? _accent : SettingsTheme.For(_theme).Accent;
        double luma = (.2126 * hue.R + .7152 * hue.G + .0722 * hue.B) / 255;
        double amount = light ? Math.Min(tint.DayMix, .41 / Math.Max(.01, 1 - luma))
                              : Math.Min(tint.NightMix, .33 / Math.Max(.01, luma));
        return MixColor(neutral, hue, amount);
    }

    private SolidColorBrush CoverShade(bool light) => Sk.Alpha(AlbumShade(light),
        CoverOverlayOpacity(Math.Clamp(_backdropLum, .01, 1), light));

    /// <summary>Upstream CoverBackdrop.overlay: tint opacity from backdrop luminance and tint level.</summary>
    private static double CoverOverlayOpacity(double lum, bool lightTheme)
    {
        switch (AppSettings.CoverTint)
        {
            case "light":
                return lightTheme ? Math.Min(0.82, Math.Max(0.58, 0.9 - lum * 0.4))
                                  : Math.Min(0.62, Math.Max(0.22, 0.12 + lum * 0.7));
            case "strong":
                return lightTheme ? Math.Min(0.85, Math.Max(0.32, (0.76 - lum) / Math.Max(0.01, 1 - lum)))
                                  : Math.Min(0.7, Math.Max(0.08, 1 - 0.38 / Math.Max(0.01, lum)));
            default:
                return lightTheme ? Math.Min(0.85, Math.Max(0.42, (0.84 - lum) / Math.Max(0.01, 1 - lum)))
                                  : Math.Min(0.7, Math.Max(0.15, 1 - 0.30 / Math.Max(0.01, lum)));
        }
    }

    private void ApplyMusicBackdropShade()
    {
        if (_boardPage is { HasMusic:true } page && BehindPage(page)) RefreshAmbientShade(page);
        bool tint = CurrentTint.Enabled;
        MusicBackdrop.Visibility = tint && _hasBackdrop ? Visibility.Visible : Visibility.Collapsed;
        AlbumGlowLayer.Visibility = tint && !_hasBackdrop ? Visibility.Visible : Visibility.Collapsed;
        CoverGlow.Opacity = tint ? 1 : 0;
        if (!tint || !_hasBackdrop)
        {
            MusicShade.Fill = Brushes.Transparent;
            MusicBottomShade.Visibility = Visibility.Collapsed;
            return;
        }
        bool light = Palette.For(_theme).IsLight;
        MusicShade.Fill = CoverShade(light);
        MusicBottomShade.Visibility = light ? Visibility.Collapsed : Visibility.Visible;
        if (!light)
        {
            if (MusicBottomShade.Fill is null)
            {
                MusicBottomShade.Fill = new LinearGradientBrush
                {
                    StartPoint = new Point(0.5, 0.5),
                    EndPoint = new Point(0.5, 1),
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(0, 0, 0, 0), 0),
                        new GradientStop(Color.FromArgb(77, 0, 0, 0), 1),
                    },
                };
            }
        }
    }

    private static double AlbumGlowStrength(Palette palette) => palette.AlbumGlow * CurrentTint.Glow;

    private void ApplyAlbumGlow()
    {
        var p = Palette.For(_theme).ForMusic;
        var accent = _accent;
        double strength = AlbumGlowStrength(p);
        static byte A(double op) => (byte)Math.Round(255 * Math.Clamp(op, 0, 1));
        Color G(double op) => Color.FromArgb(A(op), accent.R, accent.G, accent.B);

        GlowR1.Fill = new RadialGradientBrush
        {
            Center = new Point(0.25, 0.56),
            GradientOrigin = new Point(0.25, 0.56),
            RadiusX = 560.0 / 2304.0,
            RadiusY = 560.0 / 528.0,
            GradientStops = new GradientStopCollection
            {
                new GradientStop(G(0.30 * strength), 0),
                new GradientStop(G(0.08 * strength), 0.5),
                new GradientStop(G(0), 1),
            },
        };
        GlowR2.Fill = new RadialGradientBrush
        {
            Center = new Point(0.13, 0.14),
            GradientOrigin = new Point(0.13, 0.14),
            RadiusX = 520.0 / 2304.0,
            RadiusY = 520.0 / 528.0,
            GradientStops = new GradientStopCollection
            {
                new GradientStop(G(0.35 * strength), 0),
                new GradientStop(G(0), 1),
            },
        };
        GlowBottom.Fill = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0.5),
            EndPoint = new Point(0.5, 1),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 0),
                new GradientStop(p.BottomShade, 1),
            },
        };
    }

    // ------------------------------------------------------------ screenshot mode

    private static BitmapSource ToThumb(BitmapSource source, int maxSide)
    {
        var scale = maxSide / (double)Math.Max(source.PixelWidth, source.PixelHeight);
        if (scale >= 1) return source;
        var thumb = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        thumb.Freeze();
        return thumb;
    }

    private (string Line, string Translation) CurrentLyric(TimeSpan position)
    {
        if (_lyrics is null || _lyrics.Count == 0) return ("", "");
        var idx = LineAt(_lyrics, position.TotalSeconds);
        if (idx < 0) return ("", "");
        var line = _lyrics[idx];
        return (line.Text, line.Tr);
    }

    private void OnPreviewWheel(object sender, MouseWheelEventArgs e)
    {
        LogWheel("wpf delta=" + e.Delta);
        ConsumeWheel(e.Delta);
        e.Handled = true;
    }

    private void ConsumeWheel(int delta)
    {
        if(_released || _panelHiddenForDisplay || !IsVisible)return;
        var now = DateTime.UtcNow;
        if ((now - _wheelConsumedAt).TotalMilliseconds < 160) return;
        var steps = delta / 120;
        if (steps == 0) steps = delta > 0 ? 1 : -1;
        _wheelConsumedAt = now;
        var count = BoardPageCount();
        var next = ((_page - Math.Sign(steps)) % count + count) % count;
        SwitchPage(next);
    }

    private void ApplyLayout()
    {
        var cover = AppSettings.LayoutCover;
        var lyric = AppSettings.LayoutLyric;
        CoverFrame.Width = cover;
        CoverFrame.Height = cover;
        CoverGlow.Width = cover;
        CoverGlow.Height = cover;
        InfoColumn.Margin = new Thickness(cover + 56, 44, 0, 0);
        LyricColumn.Width = lyric;
        LyricColumn.Margin = new Thickness(2304 - lyric - 38, 0, 0, 0);
        LyricViewport.Width = lyric;
    }

    private void WriteShot(string path)
    {
        try
        {
            var root = (FrameworkElement)Content;
            var scale = VisualTreeHelper.GetDpi(root);
            var bitmap = new RenderTargetBitmap(
                (int)(root.ActualWidth * scale.DpiScaleX),
                (int)(root.ActualHeight * scale.DpiScaleY),
                96 * scale.DpiScaleX,
                96 * scale.DpiScaleY,
                PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(path);
            encoder.Save(file);

            var log = System.IO.Path.ChangeExtension(path, ".log");
            File.WriteAllText(log, string.Join(Environment.NewLine, _changeLog));
        }
        catch
        {
            // diagnostics only
        }
    }

    private static void ReadArgs(ref int page, out string? shotPath, out (int W, int H)? size)
    {
        page = 0;
        shotPath = null;
        size = null;
        var args = Environment.GetCommandLineArgs();
        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--shot" when i + 1 < args.Length: shotPath = args[++i]; break;
                case "--page" when i + 1 < args.Length: int.TryParse(args[++i], out page); break;
                case "--size" when i + 1 < args.Length:
                    var parts = args[++i].Split('x', 'X');
                    if (parts.Length == 2 && int.TryParse(parts[0], out int sw) && int.TryParse(parts[1], out int sh) && sw > 0 && sh > 0)
                        size = (sw, sh);
                    break;
            }
        }
    }

    private static readonly string[] _dayNames = { "日", "一", "二", "三", "四", "五", "六" };

    // ---- raw input mouse wheel: page flip while the pointer is over the secondary panel ----
    private static MainWindow? _instance;
    private DateTime _wheelConsumedAt = DateTime.MinValue;
    private static DateTime _lastWheel = DateTime.MinValue;
    private static int _wheelAccum;
    private static HwndSource? _rawSource;

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER { public uint dwType; public uint dwSize; public IntPtr hDevice; public IntPtr wParam; }

    [StructLayout(LayoutKind.Explicit)]
    private struct RAWMOUSE
    {
        [FieldOffset(0)] public ushort usFlags;
        [FieldOffset(4)] public uint ulButtons;
        [FieldOffset(4)] public ushort usButtonFlags;
        [FieldOffset(6)] public short usButtonData;
        [FieldOffset(8)] public uint ulRawButtons;
        [FieldOffset(12)] public int lLastX;
        [FieldOffset(16)] public int lLastY;
        [FieldOffset(20)] public uint ulExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE { public ushort usUsagePage; public ushort usUsage; public uint dwFlags; public IntPtr hwndTarget; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint command, IntPtr data, ref uint size, uint headerSize);

    private void InstallWheelHook()
    {
        _instance = this;
        var host = new WindowInteropHelper(this).Handle;
        if (host == IntPtr.Zero) return;
        _rawSource = HwndSource.FromHwnd(host);
        _rawSource?.AddHook(RawWndProc);
        var devices = new[]
        {
            new RAWINPUTDEVICE
            {
                usUsagePage = 1,
                usUsage = 2,
                dwFlags = 0x00000100,
                hwndTarget = host
            }
        };
        RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
    }

    private void UninstallWheelHook()
    {
        _rawSource?.RemoveHook(RawWndProc);
        _rawSource = null;
    }

    private static IntPtr RawWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x00FF)
        {
            if (_instance is { } win) HandleRawWheel(lParam, win);
        }
        return IntPtr.Zero;
    }

    private static void HandleRawWheel(IntPtr hRawInput, MainWindow win)
    {
        if(win.WindowMode || win._released || win._panelHiddenForDisplay || !win.IsVisible)return;
        try
        {
            LogWheel("raw");
            uint size = 0;
            var headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
            if (GetRawInputData(hRawInput, 0x10000003, IntPtr.Zero, ref size, headerSize) != 0) return;
            if (size == 0 || size > 256) return;
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetRawInputData(hRawInput, 0x10000003, buffer, ref size, headerSize) != (int)size) return;
                var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
                if (header.dwType != 0) return;
                var mouse = Marshal.PtrToStructure<RAWMOUSE>(IntPtr.Add(buffer, (int)headerSize));
                if ((mouse.usButtonFlags & 0x0400) == 0) return;
                var delta = mouse.usButtonData;
                if (delta == 0) return;

                if (!GetWindowRect(new WindowInteropHelper(win).Handle,out var r) || !GetCursorPos(out var pt) ||
                    pt.X<r.Left || pt.Y<r.Top || pt.X>=r.Right || pt.Y>=r.Bottom) return;

                // accumulate: one notch is 120; high-resolution wheels/touchpads send smaller deltas
                _wheelAccum += delta;
                var steps = _wheelAccum / 120;
                if (steps == 0) return;
                _wheelAccum -= steps * 120;

                win.Dispatcher.BeginInvoke(new Action(() => win.ConsumeWheel(120 * steps)));
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch { }
    }

    private static void LogWheel(string line)
    {
        try
        {
            System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "reverie-wheel.log"),
                DateTime.Now.ToString("HH:mm:ss.fff ") + line + Environment.NewLine);
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORPOINT { public int X; public int Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CURSORPOINT pt);

}
