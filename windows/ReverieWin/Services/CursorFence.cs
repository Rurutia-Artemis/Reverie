using System.IO;
using System.Runtime.InteropServices;

namespace ReverieWin.Services;

/// <summary>
/// 移植原版 Screen/CursorFence.swift + Screen/DockEdgeGuard.swift 的 Windows 实现：
/// 1) 光标锁：目标副屏在时，鼠标一进副屏就被挡回（原版靠会话级事件监听改写鼠标坐标，
///    这里用 WH_MOUSE_LL 低级鼠标钩子改写鼠标消息坐标并定住系统光标）。
/// 2) 任务栏边缘防护：原版防 macOS 程序坞搬家；Windows 对应「任务栏自动隐藏 / 副屏不显示任务栏」时，
///    鼠标碰到副屏那条边就被推回 16px，免得把任务栏从边上带出来或点到右下角「显示桌面」。
/// </summary>
public sealed class CursorFence : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_MOUSEMOVE = 0x0200;
    private const uint ABS_AUTOHIDE = 0x01;
    private const uint ABM_GETSTATE = 0x0004;
    private const uint ABM_GETTASKBARPOS = 0x0005;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public int lParam;
    }

    private delegate IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, HookCallback lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    private HookCallback? _proc;
    private IntPtr _hook;
    private bool _disposed;

    // 以下状态都在安装钩子的线程（WPF UI 线程）读写。
    private FenceGeometry.R? _fence;         // 光标锁用的副屏矩形（开关开且副屏在）
    private List<FenceGeometry.R> _others = new(); // 除副屏以外的显示器
    private FenceGeometry.P _last;           // 上一次放行的光标位置
    private FenceGeometry.R? _dockTarget;    // 任务栏边缘防护作用的副屏
    private FenceGeometry.Edge? _dockEdge;   // 受保护的那条边（空着才有）
    private bool _fenceEnabled;
    private bool _started;

    public bool HookInstalled => _hook != IntPtr.Zero;

    public void Start()
    {
        if (_disposed || _started) return;
        _started = true;
        _proc = HookProc;
        _hook = SetWindowsHookExW(WH_MOUSE_LL, _proc, GetModuleHandleW(null), 0);
        if (_hook == IntPtr.Zero)
            Log($"SetWindowsHookEx 失败 err={Marshal.GetLastWin32Error()}");
        Refresh();
    }

    public void Stop()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
        _proc = null;
        _fence = null;
        _dockTarget = null;
        _dockEdge = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    /// <summary>重新读取设置、显示器、任务栏状态。显示变化或设置里切开关后调用。</summary>
    public void Refresh()
    {
        if (_disposed) return;
        _fenceEnabled = AppSettings.CursorFenceEnabled;
        var all = ScreenLocator.All();
        var pick = ScreenLocator.Pick();
        _fence = null;
        _dockTarget = null;
        _dockEdge = null;
        _others = new List<FenceGeometry.R>();
        if (pick is { } m)
        {
            var fence = FenceGeometry.R.From(m);
            var screens = all.Select(FenceGeometry.R.From).ToList();
            _others = screens.Where(r => r != fence).ToList();
            if (_fenceEnabled)
            {
                _fence = fence;
                // 锁上时光标已经在副屏里：挪回主屏中央（原版 moveOut）
                if (GetCursorPos(out var cur) && fence.Contains(new FenceGeometry.P(cur.X, cur.Y)))
                {
                    int cx = Math.Max(0, GetSystemMetrics(0) / 2), cy = Math.Max(0, GetSystemMetrics(1) / 2);
                    SetCursorPos(cx, cy);
                    _last = new FenceGeometry.P(cx, cy);
                }
            }
            // 任务栏边缘防护：只在「任务栏自动隐藏」或「副屏不显示任务栏」时启用，免得挡住常显任务栏的点击。
            if (TaskbarEdge() is { } edge && (TaskbarAutoHide() || !SecondaryTaskbarShown()))
            {
                if (FenceGeometry.FreeDockEdge(fence, edge, screens) is { } free)
                {
                    _dockTarget = fence;
                    _dockEdge = free;
                }
            }
        }
        LogState();
    }

    private void LogState()
    {
        try
        {
            if (_fence is { } ff) Log($"光标锁 开: 副屏 ({ff.Left},{ff.Top}) {ff.Width}x{ff.Height}，其它屏 {_others.Count} 块，钩子={(HookInstalled ? "已装" : "失败")}");
            else if (_fenceEnabled) Log($"光标锁 开: 副屏未连接（不锁），钩子={(HookInstalled ? "已装" : "失败")}");
            else Log($"光标锁 关，钩子={(HookInstalled ? "已装" : "失败")}");
            if (_dockTarget is { } dt && _dockEdge is { } de)
                Log($"任务栏边缘防护: {de} 边 @ ({dt.Left},{dt.Top}) {dt.Width}x{dt.Height}");
            else Log("任务栏边缘防护: 无");
        }
        catch { }
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (int)wParam == WM_MOUSEMOVE)
        {
            try
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var p = new FenceGeometry.P(info.pt.X, info.pt.Y);
                if (Handle(p) is { } q && (Math.Abs(q.X - p.X) > 0.01 || Math.Abs(q.Y - p.Y) > 0.01))
                {
                    int x = (int)Math.Round(q.X), y = (int)Math.Round(q.Y);
                    var pt = new POINT { X = x, Y = y };
                    Marshal.StructureToPtr(pt, lParam, false); // 改写这条钩子消息的坐标
                    SetCursorPos(x, y);                        // 并让系统光标也停在 q
                    return (IntPtr)1;                          // 吞掉这次会让光标跑进副屏的移动
                }
            }
            catch { }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private FenceGeometry.P? Handle(FenceGeometry.P p)
    {
        if (_fence is { } f)
        {
            var q = FenceGeometry.Redirect(p, f, _last, OnOtherScreen);
            if (q is { } r)
            {
                _last = r;
                return r;
            }
        }
        if (_dockTarget is { } dt && _dockEdge is { } edge)
        {
            if (FenceGeometry.DockPush(p, dt, edge) is { } pushed)
                return pushed;
        }
        _last = p;
        return null;
    }

    private bool OnOtherScreen(FenceGeometry.P p)
    {
        foreach (var r in _others)
            if (r.Contains(p)) return true;
        return false;
    }

    private static FenceGeometry.Edge? TaskbarEdge()
    {
        try
        {
            var d = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>() };
            if (SHAppBarMessage(ABM_GETTASKBARPOS, ref d) == IntPtr.Zero) return null;
            return d.uEdge switch
            {
                0 => FenceGeometry.Edge.Left,
                1 => FenceGeometry.Edge.Top,
                2 => FenceGeometry.Edge.Right,
                3 => FenceGeometry.Edge.Bottom,
                _ => null,
            };
        }
        catch { return null; }
    }

    private static bool TaskbarAutoHide()
    {
        try
        {
            var d = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>() };
            return ((uint)SHAppBarMessage(ABM_GETSTATE, ref d) & ABS_AUTOHIDE) != 0;
        }
        catch { return false; }
    }

    private static bool SecondaryTaskbarShown()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return k?.GetValue("MMTaskbarEnabled") is not int v || v != 0;
        }
        catch { return true; }
    }

    private static void Log(string msg)
    {
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "ReverieWin");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "fence.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}\n");
        }
        catch { }
    }
}
