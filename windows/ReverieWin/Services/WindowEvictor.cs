using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace ReverieWin.Services;

/// <summary>
/// Windows port of Reverie's Screen/WindowEvictor.swift + EvictGeometry.swift.
///  - 0.5 s scan, minOverlap 8, original relocation for windows stranded on the panel
///  - EvictionTracker: 10 s window, 3 moves then giveUp 60 s
///  - drag events handle the edge, polling recovers stranded windows outside a drag
///  - protect the panel, previews and pets while allowing ordinary settings windows
/// </summary>
public sealed partial class WindowEvictor : IDisposable
{
    private const double MinOverlap = 8;
    private const double MoveWindowSeconds = 10;
    private const int MaxMoves = 3;
    private const double GiveUpSeconds = 60;

    private const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    private const long WS_CAPTION = 0x00C00000L;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private const long WS_EX_LAYERED = 0x00080000L, WS_EX_TRANSPARENT = 0x00000020L;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_ASYNCWINDOWPOS = 0x4000;
    private const int SW_RESTORE = 9;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int DWMWA_CLOAKED = 14;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly int _ownPid = Environment.ProcessId;
    private readonly Func<IntPtr>? _settingsWindow;
    private readonly Dictionary<long, WindowState> _histories = new();
    private readonly Dictionary<long, string> _lastLogged = new();
    private readonly Dictionary<long, Candidate> _pendingMove = new();
    private bool _started;

    public WindowEvictor(Func<IntPtr>? settingsWindow = null) => _settingsWindow = settingsWindow;

    private sealed class WindowState
    {
        public List<double> Moves = new();
        public double? GiveUpUntil;
        public bool RestoreCredit; // zoomed → SW_RESTORE consumed a budget; next move skips decide
    }

    private readonly struct Candidate
    {
        public IntPtr Hwnd { get; init; }
        public int Pid { get; init; }
        public string App { get; init; }
        public long Key => Hwnd.ToInt64();
    }

    // ------------------------------------------------------------ lifecycle

    public void Start()
    {
        if (_started) return;
        _started = true;
        _timer.Tick += OnTick;
        _timer.Start();
        Tick();
    }

    public void ScanNow() => Tick();

    public void Stop()
    {
        _started = false;
        SetBoundary(null);
        _timer.Stop();
        _pendingMove.Clear();
    }

    public void Dispose()
    {
        Stop();
        _timer.Tick -= OnTick;
    }

    private void OnTick(object? sender, EventArgs e) => Tick();

    // ------------------------------------------------------------ scan

    private void Tick()
    {
        try { Scan(); }
        catch (Exception ex) { WriteLog($"error {ex.GetType().Name}: {ex.Message}"); }
    }

    private void Scan()
    {
        if (!_started || !AppSettings.EvictorEnabled) { SetBoundary(null); return; }

        // Target display must be the secondary one (never evict off the primary display).
        var pick = ScreenLocator.Pick();
        if (pick is null || pick.Value.Primary) { SetBoundary(null); return; }
        var target = ToRect(pick.Value.Left, pick.Value.Top, pick.Value.Width, pick.Value.Height);

        // macOS: visibleFrame of the primary screen. Windows: primary monitor work area.
        var visible = PrimaryWorkArea();
        if (visible is null || Overlap(visible.Value, target, 0)) { SetBoundary(null); return; }
        SetBoundary(target);
        if (MousePressed()) return;

        var candidates = FindCandidates(target);

        // Verify pending async moves from the previous tick.
        if (_pendingMove.Count > 0)
        {
            var now = Now();
            foreach (var key in _pendingMove.Keys.ToList())
            {
                if (!_pendingMove.TryGetValue(key, out var c))
                {
                    _pendingMove.Remove(key);
                    continue;
                }
                if (!IsWindow(c.Hwnd) || !IsWindowVisible(c.Hwnd))
                {
                    _pendingMove.Remove(key);
                    continue;
                }
                var b = VisualBounds(c.Hwnd);
                if (b is null || !OnTarget(b.Value, target))
                {
                    Log(c, "moved");
                    _pendingMove.Remove(key);
                }
                else if (now - LastAttempt(key) > 3)
                {
                    _pendingMove.Remove(key);
                }
            }
        }

        if (candidates.Count == 0) return;

        // While dragging (any mouse button down) only refresh failures; never consume the retry budget.
        if (MousePressed()) return;

        var visibleArea = visible.Value;
        foreach (var c in candidates)
        {
            if (MousePressed()) break;
            if (!IsWindow(c.Hwnd) || !IsWindowVisible(c.Hwnd) || IsIconic(c.Hwnd)) continue;
            GetWindowThreadProcessId(c.Hwnd, out int currentPid);
            if (currentPid != c.Pid || currentPid == _ownPid && c.Hwnd != _settingsWindow?.Invoke()) continue;
            var current = VisualBounds(c.Hwnd);
            if (current is null) continue;
            if (!OnTarget(current.Value, target)) continue;

            var now = Now();

            if (IsZoomed(c.Hwnd))
            {
                // Original: exit fullscreen/max state first (budget checked before mutating).
                if (!Decide(c.Key, now))
                {
                    Log(c, "fighting");
                    continue;
                }
                MarkRestoreCredit(c.Key);
                ShowWindowAsync(c.Hwnd, SW_RESTORE);
                Log(c, "restore");
                continue;
            }

            bool credit = ConsumeRestoreCredit(c.Key);
            if (!credit && !Decide(c.Key, now))
            {
                Log(c, "fighting");
                continue;
            }

            var destination = Relocate(current.Value, target, visibleArea);
            var wr = WindowRectOf(c.Hwnd);
            if (wr is null) continue;

            // Convert desired visual frame back to the window rect that SetWindowPos takes
            // (DWM extended frame excludes the invisible resize border/shadow).
            int leftOff = (int)Math.Round(current.Value.Left - wr.Value.Left);
            int topOff = (int)Math.Round(current.Value.Top - wr.Value.Top);
            int borderW = Math.Max(0, (int)Math.Round(wr.Value.Width - current.Value.Width));
            int borderH = Math.Max(0, (int)Math.Round(wr.Value.Height - current.Value.Height));

            int x = (int)Math.Round(destination.Left) - leftOff;
            int y = (int)Math.Round(destination.Top) - topOff;
            int w = (int)Math.Round(destination.Width) + borderW;
            int h = (int)Math.Round(destination.Height) + borderH;

            SetWindowPos(c.Hwnd, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
            LastAttemptSet(c.Key, now);
            _pendingMove[c.Key] = c;
            Log(c, $"move -> {x},{y} {w}x{h}");
        }
    }

    // ------------------------------------------------------------ candidates

    private readonly HashSet<string> _shellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "ApplicationManager_DesktopShellWindow",
        "ForegroundStaging", "MultitaskingViewFrame", "TaskListThumbnailWnd",
        "Xaml_WindowedPopupClass", "EdgeUiInputTopWndClass",
        "Windows.Internal.Shell.TabProxyWindow", "DummyDWMListenerWindow",
        "Windows.UI.Composition.DesktopWindowContentBridge",
        "MSCTFIME UI", "IME", "tooltips_class32", "SysShadow",
    };

    // Small windows need only geometry. A separate opt-in allows inspecting the
    // transparent stage on this display, never the desktop or other applications.
    internal static System.Windows.Rect[] PetBounds(PanelMonitor screen, BoardCanvas canvas, bool inspectLayer=false)
    {
        if(screen.Width<=0 || screen.Height<=0)return [];
        using var pixels=new ScreenLocator.PhysicalPixels();
        var target=ToRect(screen.Left,screen.Top,screen.Width,screen.Height);
        var pets=new List<System.Windows.Rect>();
        var stages=new List<(nint Window,int Pid,WindowRect Bounds)>();
        var names=new Dictionary<int,string?>();
        double sx=canvas.Width/screen.Width,sy=canvas.Height/screen.Height;
        EnumWindows((hwnd,_)=>{
            if(!IsWindowVisible(hwnd) || IsIconic(hwnd) || WindowRectOf(hwnd) is not {} r ||
               !OnTarget(r,target) || r.Width<24 || r.Height<24 ||
               (GetWindowLongPtr(hwnd,GWL_STYLE).ToInt64() & WS_CAPTION)==WS_CAPTION ||
               (GetWindowLongPtr(hwnd,GWL_EXSTYLE).ToInt64() & (WS_EX_LAYERED|WS_EX_TRANSPARENT))==0)return true;
            GetWindowThreadProcessId(hwnd,out int pid);
            if(ProcessName(pid,names)?.Equals("Coopanion",StringComparison.OrdinalIgnoreCase)!=true || IsCloaked(hwnd))return true;
            if(IsPetStage(r,target))
            {
                if(inspectLayer && !screen.Primary && stages.Count<3)stages.Add((hwnd,pid,r));
            }
            else pets.Add(new((r.Left-target.Left)*sx,(r.Top-target.Top)*sy,r.Width*sx,r.Height*sy));
            return pets.Count<12;
        },IntPtr.Zero);
        foreach(var stage in stages)
            foreach(var part in ReadPetLayer(stage.Window,stage.Pid,stage.Bounds))
                pets.Add(new((stage.Bounds.Left-target.Left+part.X)*sx,(stage.Bounds.Top-target.Top+part.Y)*sy,
                    part.Width*sx,part.Height*sy));
        return pets.ToArray();
    }

    private List<Candidate> FindCandidates(WindowRect target)
    {
        var result = new List<Candidate>();
        var procNames = new Dictionary<int, string?>();

        EnumWindows((hwnd, _) =>
        {
            if (hwnd == _dragWindow || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            var bounds = VisualBounds(hwnd);
            if (bounds is null) return true;
            if (!OnTarget(bounds.Value, target)) return true;
            if (CandidateFor(hwnd, procNames) is { } candidate) result.Add(candidate);
            return true;
        }, IntPtr.Zero);

        return result;
    }

    private Candidate? CandidateFor(IntPtr hwnd, Dictionary<int, string?> procNames)
    {
        if (hwnd == GetShellWindow() || WallpaperEngine.IsPanelWindow(hwnd) ||
            _shellClasses.Contains(ClassNameOf(hwnd)) || IsCloaked(hwnd)) return null;
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        if ((ex & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0) return null;
        GetWindowThreadProcessId(hwnd, out int pid);
        var pname = pid == _ownPid ? "ReverieWin" : ProcessName(pid, procNames);
        if (pname is null || !ShouldMove(pname, TitleOf(hwnd), GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64(),
                ex, pid == _ownPid, hwnd == _settingsWindow?.Invoke())) return null;
        return new Candidate { Hwnd = hwnd, Pid = pid, App = pname };
    }

    internal static bool ShouldMove(string app, string title, long style, long ex, bool own, bool settings)
    {
        if ((ex & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0 || string.IsNullOrWhiteSpace(title)) return false;
        if (own) return settings;
        if (app.Equals("ReverieWin", StringComparison.OrdinalIgnoreCase)) return false;
        if (title.StartsWith("Cortico", StringComparison.OrdinalIgnoreCase)) return false;
        // The desktop pet is a borderless transparent surface. The ordinary
        // Coopanion control window has a caption and a normal input surface.
        if (app.Contains("Coopanion", StringComparison.OrdinalIgnoreCase))
            return (style & WS_CAPTION) == WS_CAPTION && (ex & (WS_EX_LAYERED | WS_EX_TRANSPARENT)) == 0;
        return true;
    }

    // ------------------------------------------------------------ geometry (EvictGeometry.swift)

    /// <summary>isOnTarget(window, target, minOverlap: 8)</summary>
    internal static bool OnTarget(WindowRect window, WindowRect target) => Overlap(window, target, MinOverlap);

    private static bool Overlap(WindowRect a, WindowRect b, double minOverlap)
    {
        double left = Math.Max(a.Left, b.Left);
        double top = Math.Max(a.Top, b.Top);
        double right = Math.Min(a.Right, b.Right);
        double bottom = Math.Min(a.Bottom, b.Bottom);
        double w = right - left, h = bottom - top;
        return w > minOverlap && h > minOverlap;
    }

    internal static WindowRect Relocate(WindowRect window, WindowRect target, WindowRect visible)
    {
        double sizeW = Math.Min(window.Width, visible.Width);
        double sizeH = Math.Min(window.Height, visible.Height);
        // If the window is already on the main display, just nudge the
        // overlapping edge inside its work area. Preserve the other axis.
        if (Overlap(window, visible, MinOverlap))
            return new WindowRect(Math.Clamp(window.Left, visible.Left, visible.Right - sizeW),
                Math.Clamp(window.Top, visible.Top, visible.Bottom - sizeH), sizeW, sizeH);
        static double Fraction(double origin, double @base, double travel) =>
            travel > 0 ? Math.Min(1, Math.Max(0, (origin - @base) / travel)) : 0;
        double x = visible.Left + Fraction(window.Left, target.Left, target.Width - window.Width) * (visible.Width - sizeW);
        double y = visible.Top + Fraction(window.Top, target.Top, target.Height - window.Height) * (visible.Height - sizeH);
        return new WindowRect(
            Math.Min(x, visible.Right - sizeW),
            Math.Min(y, visible.Bottom - sizeH),
            sizeW, sizeH);
    }

    // ------------------------------------------------------------ EvictionTracker

    private bool Decide(long key, double now)
    {
        // Expire absent windows as well, without forgetting a window between bounces.
        var dead = new List<long>();
        foreach (var (k, h) in _histories)
        {
            bool keep = (h.GiveUpUntil.HasValue && now < h.GiveUpUntil.Value)
                        || h.Moves.Any(t => now - t < MoveWindowSeconds)
                        || h.RestoreCredit;
            if (!keep) dead.Add(k);
        }
        foreach (var k in dead) _histories.Remove(k);

        if (!_histories.TryGetValue(key, out var st))
        {
            st = new WindowState();
            _histories[key] = st;
        }
        if (st.GiveUpUntil.HasValue)
        {
            if (now < st.GiveUpUntil.Value) return false;
            st = new WindowState();
            _histories[key] = st;
        }
        st.Moves.RemoveAll(t => now - t >= MoveWindowSeconds);
        if (st.Moves.Count >= MaxMoves)
        {
            st.GiveUpUntil = now + GiveUpSeconds;
            return false;
        }
        st.Moves.Add(now);
        return true;
    }

    private void MarkRestoreCredit(long key)
    {
        if (!_histories.TryGetValue(key, out var st)) { st = new WindowState(); _histories[key] = st; }
        st.RestoreCredit = true;
    }

    private bool ConsumeRestoreCredit(long key)
    {
        if (_histories.TryGetValue(key, out var st) && st.RestoreCredit)
        {
            st.RestoreCredit = false;
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------ mouse gate

    private static bool MousePressed()
    {
        return KeyDown(0x01) || KeyDown(0x02) || KeyDown(0x04) || KeyDown(0x05) || KeyDown(0x06);
        static bool KeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    }

    // ------------------------------------------------------------ logging

    private void Log(Candidate c, string result)
    {
        if (_lastLogged.TryGetValue(c.Key, out var prev) && prev == result) return;
        _lastLogged[c.Key] = result;
        if (_lastLogged.Count > 200) _lastLogged.Clear();
        WriteLog($"{DateTime.Now:yyyy-MM-ddTHH:mm:ss} {c.App} {c.Key} {result}");
    }

    private static void WriteLog(string line)
    {
        try
        {
            string dir;
            try { dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReverieWin"); }
            catch { dir = Path.Combine(Path.GetTempPath(), "ReverieWin"); }
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "evictor.log");
            try
            {
                if (new FileInfo(file).Length > 300_000)
                    File.Move(file, file + ".old", overwrite: true);
            }
            catch { }
            File.AppendAllText(file, line + Environment.NewLine, Encoding.UTF8);
        }
        catch { }
    }

    private static double Now() => Environment.TickCount64 / 1000.0;

    private readonly Dictionary<long, double> _attempts = new();
    private void LastAttemptSet(long key, double when) => _attempts[key] = when;
    private double LastAttempt(long key) => _attempts.TryGetValue(key, out var t) ? t : 0;

    // ------------------------------------------------------------ Win32

    internal readonly struct WindowRect
    {
        public double Left { get; }
        public double Top { get; }
        public double Width { get; }
        public double Height { get; }
        public double Right => Left + Width;
        public double Bottom => Top + Height;
        public WindowRect(double l, double t, double w, double h) { Left = l; Top = t; Width = w; Height = h; }
    }

    private static WindowRect ToRect(int left, int top, int width, int height) =>
        new(left, top, width, height);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attr, out RECT value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attr, out int value, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int flags, StringBuilder sb, ref int size);

    private static string TitleOf(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string ClassNameOf(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        GetClassNameW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static bool IsCloaked(IntPtr hwnd)
    {
        try
        {
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
        }
        catch { }
        return false;
    }

    private static WindowRect? WindowRectOf(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var r)) return null;
        return new WindowRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>DWM extended frame bounds (visible frame) with GetWindowRect fallback.</summary>
    private static WindowRect? VisualBounds(IntPtr hwnd)
    {
        try
        {
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, Marshal.SizeOf<RECT>()) == 0
                && r.Right > r.Left && r.Bottom > r.Top)
            {
                return new WindowRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            }
        }
        catch { }
        return WindowRectOf(hwnd);
    }

    /// <summary>Primary monitor work area (macOS visibleFrame equivalent).</summary>
    private static WindowRect? PrimaryWorkArea()
    {
        WindowRect? found = null;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr hdc, ref RECT r, IntPtr d) =>
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(h, ref mi) && (mi.dwFlags & 1) != 0)
            {
                found = new WindowRect(mi.rcWork.Left, mi.rcWork.Top,
                    mi.rcWork.Right - mi.rcWork.Left, mi.rcWork.Bottom - mi.rcWork.Top);
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static string? ProcessName(int pid, Dictionary<int, string?> cache)
    {
        if (cache.TryGetValue(pid, out var cached)) return cached;
        string? name = null;
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageNameW(h, 0, sb, ref size))
                    name = Path.GetFileNameWithoutExtension(sb.ToString());
            }
            finally { CloseHandle(h); }
        }
        cache[pid] = name;
        return name;
    }
}
