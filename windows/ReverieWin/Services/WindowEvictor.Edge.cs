using System.Runtime.InteropServices;

namespace ReverieWin.Services;

public sealed partial class WindowEvictor
{
    private const int WM_MOVING = 0x0216, WM_SIZING = 0x0214, WM_WINDOWPOSCHANGING = 0x0046;
    private const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2;
    private const uint MoveStart = 0x000A, MoveEnd = 0x000B, LocationChange = 0x800B;
    private const uint SkipOwnProcess = 2; // WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Hwnd, After;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    private WindowRect? _boundary;
    private IntPtr _moveHook, _locationHook, _dragWindow;
    private WinEvent? _callback;
    private WindowRect _lastSafe;
    private int _dragPid;
    private int _blockedRepeats;
    private WindowRect _lastRejected;

    private void SetBoundary(WindowRect? next)
    {
        if (Nullable.Equals(_boundary, next)) return;
        EndDrag();
        _boundary = next;
        if (next == null)
        {
            if (_moveHook != IntPtr.Zero) UnhookWinEvent(_moveHook);
            _moveHook = IntPtr.Zero;
            return;
        }
        _callback ??= OnWindowEvent;
        if (_moveHook == IntPtr.Zero)
            _moveHook = SetWinEventHook(MoveStart, MoveEnd, IntPtr.Zero, _callback, 0, 0, SkipOwnProcess);
    }

    // Stop at the first edge crossed, preserving motion parallel to it. A
    // resize keeps its opposite edge fixed. Coordinates are physical pixels.
    internal static WindowRect AtEdge(WindowRect last, WindowRect proposed, WindowRect panel, bool resize)
    {
        if (!Overlap(proposed, panel, 0)) return proposed;
        double x = proposed.Left, y = proposed.Top, w = proposed.Width, h = proposed.Height;
        if (last.Bottom <= panel.Top)
        {
            if (resize && proposed.Top == last.Top) h = panel.Top - y;
            else y = panel.Top - h;
        }
        else if (last.Top >= panel.Bottom)
        {
            if (resize && proposed.Bottom == last.Bottom) h = proposed.Bottom - panel.Bottom;
            y = panel.Bottom;
        }
        else if (last.Right <= panel.Left)
        {
            if (resize && proposed.Left == last.Left) w = panel.Left - x;
            else x = panel.Left - w;
        }
        else if (last.Left >= panel.Right)
        {
            if (resize && proposed.Right == last.Right) w = proposed.Right - panel.Right;
            x = panel.Right;
        }
        else return proposed; // already stranded at drag start: keep the escape route open
        return new WindowRect(x, y, w, h);
    }

    // Our settings HWND can change the proposed rectangle before Windows paints it.
    internal IntPtr GuardSettings(IntPtr hwnd, int msg, IntPtr param, ref bool handled)
    {
        if (msg is not (WM_MOVING or WM_SIZING or WM_WINDOWPOSCHANGING) ||
            param == IntPtr.Zero || !AppSettings.EvictorEnabled || _boundary is not {} target ||
            hwnd != _settingsWindow?.Invoke() || IsIconic(hwnd) || IsZoomed(hwnd) ||
            WindowRectOf(hwnd) is not {} current) return IntPtr.Zero;

        if (msg == WM_WINDOWPOSCHANGING)
        {
            var p = Marshal.PtrToStructure<WindowPos>(param);
            if ((p.Flags & (SWP_NOSIZE | SWP_NOMOVE)) == (SWP_NOSIZE | SWP_NOMOVE)) return IntPtr.Zero;
            var requested = new WindowRect((p.Flags & SWP_NOMOVE) != 0 ? current.Left : p.X,
                (p.Flags & SWP_NOMOVE) != 0 ? current.Top : p.Y,
                (p.Flags & SWP_NOSIZE) != 0 ? current.Width : p.Width,
                (p.Flags & SWP_NOSIZE) != 0 ? current.Height : p.Height);
            var safe = AtEdge(current, requested, target, (p.Flags & SWP_NOSIZE) == 0);
            if (!safe.Equals(requested))
            {
                p.X = (int)safe.Left; p.Y = (int)safe.Top;
                p.Width = (int)safe.Width; p.Height = (int)safe.Height;
                Marshal.StructureToPtr(p, param, false);
            }
            return IntPtr.Zero; // let WPF process the adjusted position normally
        }

        var r = Marshal.PtrToStructure<RECT>(param);
        var proposed = new WindowRect(r.Left, r.Top, r.Right-r.Left, r.Bottom-r.Top);
        var result = AtEdge(current, proposed, target, msg == WM_SIZING);
        if (result.Equals(proposed)) return IntPtr.Zero;
        r.Left = (int)result.Left; r.Right = (int)result.Right;
        r.Top = (int)result.Top; r.Bottom = (int)result.Bottom;
        Marshal.StructureToPtr(r, param, false);
        handled = true;
        return new IntPtr(1);
    }

    // Other apps own their own message loops. Observe only the drag of a
    // qualifying window, without locking the pointer or loading code into it.
    private void OnWindowEvent(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        try
        {
            if (evt == MoveEnd && hook == _moveHook && hwnd == _dragWindow)
            {
                try { CheckDrag(); } finally { EndDrag(); }
                return;
            }
            if (!_started || !AppSettings.EvictorEnabled || _boundary == null || hwnd == IntPtr.Zero) return;
            if (evt == MoveStart && hook == _moveHook)
            {
                EndDrag();
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || WindowRectOf(hwnd) is not {} rect ||
                    CandidateFor(hwnd, new()) is not {} c || c.Pid == _ownPid) return;
                _locationHook = SetWinEventHook(LocationChange, LocationChange, IntPtr.Zero, _callback!,
                    (uint)c.Pid, thread, SkipOwnProcess);
                if (_locationHook == IntPtr.Zero) return;
                _dragWindow = hwnd;
                _dragPid = c.Pid;
                _lastSafe = rect;
            }
            else if (evt == LocationChange && hook == _locationHook && hwnd == _dragWindow && obj == 0 && child == 0)
                CheckDrag();
        }
        catch (Exception e)
        {
            EndDrag();
            WriteLog($"window boundary: {e.GetType().Name}");
        }
    }

    private void CheckDrag()
    {
        if (!AppSettings.EvictorEnabled || _boundary is not {} target || _dragWindow == IntPtr.Zero) return;
        GetWindowThreadProcessId(_dragWindow, out int pid);
        if (pid != _dragPid || !IsWindowVisible(_dragWindow) || IsIconic(_dragWindow) || IsZoomed(_dragWindow) ||
            WindowRectOf(_dragWindow) is not {} rect) return;
        if (!Overlap(rect, target, 0))
        {
            _lastSafe = rect;
            _blockedRepeats = 0;
            return;
        }

        var safe = AtEdge(_lastSafe, rect, target, rect.Height != _lastSafe.Height || rect.Width != _lastSafe.Width);
        if (safe.Equals(rect)) return;
        // A foreign app may impose minimum sizes. Do not spin against it.
        _blockedRepeats = rect.Equals(_lastRejected) ? _blockedRepeats + 1 : 0;
        _lastRejected = rect;
        if (_blockedRepeats > 1) return;
        uint flags = SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS;
        if (safe.Height == rect.Height && safe.Width == rect.Width) flags |= SWP_NOSIZE;
        SetWindowPos(_dragWindow, IntPtr.Zero, (int)safe.Left, (int)safe.Top,
            (int)safe.Width, (int)safe.Height, flags);
    }

    private void EndDrag()
    {
        _dragWindow = IntPtr.Zero;
        _blockedRepeats = 0;
        if (_locationHook != IntPtr.Zero) UnhookWinEvent(_locationHook);
        _locationHook = IntPtr.Zero;
    }

    private delegate void WinEvent(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module,
        WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
}
