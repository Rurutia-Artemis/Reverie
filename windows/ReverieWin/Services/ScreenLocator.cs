using System.Runtime.InteropServices;

namespace ReverieWin.Services;

public readonly record struct PanelMonitor(
    string Device, string Uuid, string Name, int Left, int Top, int Width, int Height, uint DpiX, uint DpiY, bool Primary)
{
    public int Area => Width * Height;
    public bool MatchesBounds(int left, int top, int right, int bottom) =>
        Left == left && Top == top && Width == right - left && Height == bottom - top;
}

/// <summary>Port of Screen/ScreenModel.swift TargetResolver (pure logic).</summary>
public static class ScreenTarget
{
    /// <summary>Resolution order: remembered uuid → name → (only when nothing is remembered) smallest non-primary → none.
    /// Never falls back to the primary display. Once a display is remembered, a missing one hides the panel.</summary>
    public static PanelMonitor? Resolve(IReadOnlyList<PanelMonitor> displays, string? preferredUuid, string preferredName)
    {
        if (!string.IsNullOrEmpty(preferredUuid))
        {
            foreach (var d in displays)
                if (string.Equals(d.Uuid, preferredUuid, StringComparison.OrdinalIgnoreCase) && !d.Primary && d.Width>0 && d.Height>0) return d;
        }
        if (!string.IsNullOrEmpty(preferredName))
        {
            PanelMonitor? best = null;
            foreach (var d in displays)
            {
                if (d.Primary || d.Name != preferredName || d.Width<=0 || d.Height<=0) continue;
                if (best is null || string.CompareOrdinal(d.Uuid, best.Value.Uuid) < 0) best = d;
            }
            if (best is not null) return best;
        }
        if (!string.IsNullOrEmpty(preferredUuid) || !string.IsNullOrEmpty(preferredName)) return null;
        // Windows guard (accepted behaviour, not in macOS original): auto selection only takes a small
        // auxiliary panel — never a regular portrait/landscape monitor when the bar screen is missing.
        const int PanelMaxArea = 1_500_000;
        PanelMonitor? smallest = null;
        foreach (var d in displays)
        {
            if (d.Primary || d.Width<=0 || d.Height<=0 || d.Area >= PanelMaxArea) continue;
            if (smallest is null || d.Area < smallest.Value.Area
                || (d.Area == smallest.Value.Area && string.CompareOrdinal(d.Uuid, smallest.Value.Uuid) < 0))
                smallest = d;
        }
        return smallest;
    }
}

/// <summary>Port of Screen/ScreenModel.swift UltrawideMigration (one-shot switch to a 2304×528 bar display).</summary>
public static class UltrawideMigration
{
    public const int Width = 2304, Height = 528;
    public const string Name = "USB 横向副屏";
    public static PanelMonitor? Target(IReadOnlyList<PanelMonitor> displays, string? rememberedUuid)
    {
        if (string.IsNullOrEmpty(rememberedUuid)) return null;
        foreach (var d in displays) if (d.Uuid == rememberedUuid) return null;
        PanelMonitor? found = null; int n = 0;
        foreach (var d in displays)
        {
            if (d.Primary || d.Width != Width || d.Height != Height) continue;
            if (d.Name != Name && !d.Name.StartsWith("副屏 ", StringComparison.Ordinal)) continue;
            found = d; n++;
        }
        return n == 1 ? found : null;
    }
}

/// <summary>
/// Finds the display that hosts the panel. Ported from Screen/ScreenModel.swift + SubscreenPanel.swift Displays:
/// stable display id (monitor device interface path), friendly name, remembered target (TargetDisplay) that
/// hides the panel when absent instead of jumping to another screen. REVERIE_MONITOR forces a device for dev.
/// </summary>
public static class ScreenLocator
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX info);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    // A timer, power callback and a WPF window message need not inherit the same
    // DPI context when hosted by dotnet.exe. Never mix virtual and physical units.
    internal readonly ref struct PhysicalPixels
    {
        private readonly nint _previous;
        public PhysicalPixels() => _previous = SetThreadDpiAwarenessContext(-4);
        public void Dispose()
        {
            if (_previous != 0) SetThreadDpiAwarenessContext(_previous);
        }
    }

    // No nearest-monitor fallback: a missing display must not rehome the panel.
    internal static bool OnSelectedDisplay(IntPtr hwnd, PanelMonitor screen)
    {
        if (hwnd == IntPtr.Zero || screen.Primary) return false;
        var monitor = MonitorFromWindow(hwnd, 0); // MONITOR_DEFAULTTONULL
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info) &&
            (info.dwFlags & 1) == 0 &&
            string.Equals(screen.Device,info.szDevice,StringComparison.OrdinalIgnoreCase) &&
            string.Equals(screen.Uuid,Identify(info.szDevice,false).Uuid,StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplayDevicesW")]
    private static extern bool EnumDisplayDevices(string? device, uint devNum, ref DISPLAY_DEVICE info, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    private const uint EDD_GET_DEVICE_INTERFACE_NAME = 0x1;

    /// <summary>Stable id (monitor device interface path, e.g. \\?\DISPLAY#MAC0501#...) and friendly name.</summary>
    private static (string Uuid, string Name) Identify(string device, bool primary)
    {
        try
        {
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (EnumDisplayDevices(device, 0, ref dd, EDD_GET_DEVICE_INTERFACE_NAME) && !string.IsNullOrWhiteSpace(dd.DeviceID))
            {
                var friendly = (dd.DeviceString ?? "").Trim();
                var generic = friendly.Length == 0 || friendly.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase);
                var tag = primary ? "主屏" : "副屏";
                var devShort = device.StartsWith(@"\\.\", StringComparison.Ordinal) ? device[4..] : device;
                var name = generic ? tag + " " + devShort : friendly;
                return (dd.DeviceID, name);
            }
        }
        catch { }
        var shortName = device.StartsWith(@"\\.\", StringComparison.Ordinal) ? device[4..] : device;
        return (device, (primary ? "主屏" : "副屏") + " " + shortName);
    }

    public static IReadOnlyList<PanelMonitor> All()
    {
        using var pixels = new PhysicalPixels();
        var found = new List<PanelMonitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr hdc, ref RECT r, IntPtr d) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(h, ref mi))
            {
                uint dx = 96, dy = 96;
                try { GetDpiForMonitor(h, 0, out dx, out dy); } catch { }
                bool primary = (mi.dwFlags & 1) != 0; // MONITORINFOF_PRIMARY
                var (uuid, name) = Identify(mi.szDevice, primary);
                found.Add(new PanelMonitor(
                    mi.szDevice, uuid, name,
                    mi.rcMonitor.Left,
                    mi.rcMonitor.Top,
                    mi.rcMonitor.Right - mi.rcMonitor.Left,
                    mi.rcMonitor.Bottom - mi.rcMonitor.Top,
                    dx, dy,
                    primary));
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    // Merely drawing the settings / studio preview must not claim a newly
    // plugged display or modify the saved monitor while importing a draft.
    public static PanelMonitor? Peek() => ResolvePanel(false);
    public static PanelMonitor? Pick() => ResolvePanel(!AppSettings.Simulation);

    private static PanelMonitor? ResolvePanel(bool remember)
    {
        var all = All();
        if (all.Count == 0) return null;

        var forced = Environment.GetEnvironmentVariable("REVERIE_MONITOR");
        if (!string.IsNullOrWhiteSpace(forced))
        {
            foreach (var m in all)
                if (!m.Primary && (m.Device.Equals(forced, StringComparison.OrdinalIgnoreCase) || m.Uuid.Equals(forced, StringComparison.OrdinalIgnoreCase)))
                    return m;
            return null;
        }

        // Legacy settings used the adapter name. Migrate once to the stable id.
        var remembered = AppSettings.TargetDisplay;
        if (!string.IsNullOrEmpty(remembered) && (remembered.StartsWith(@"\\.\", StringComparison.Ordinal) || remembered.StartsWith(@"\\?\", StringComparison.Ordinal)))
        {
            foreach (var m in all)
            {
                if (!m.Device.Equals(remembered, StringComparison.OrdinalIgnoreCase)) continue;
                if (!m.Primary && !string.IsNullOrEmpty(m.Uuid) && remembered != m.Uuid)
                {
                    remembered = m.Uuid;
                    if (remember)
                    {
                        AppSettings.TargetDisplay = remembered;
                        AppSettings.Save();
                    }
                }
                break;
            }
        }

        if (!string.IsNullOrEmpty(remembered) && !AppSettings.UltrawideMigrationDone)
        {
            bool stillThere = all.Any(m => m.Uuid == remembered);
            if (stillThere)
            {
                if (remember) { AppSettings.UltrawideMigrationDone = true; AppSettings.Save(); }
            }
            else if (UltrawideMigration.Target(all, remembered) is { } bar)
            {
                remembered = bar.Uuid;
                if (remember)
                {
                    AppSettings.TargetDisplay = remembered;
                    AppSettings.UltrawideMigrationDone = true;
                    AppSettings.Save();
                }
            }
        }

        var preferredName = Environment.GetEnvironmentVariable("REVERIE_TARGET_NAME") ?? "";
        var target = ScreenTarget.Resolve(all, remembered, preferredName);

        // First run: remember the resolved display (original refreshTarget does the same).
        if (remember && string.IsNullOrEmpty(remembered) && target is { } t && !string.IsNullOrEmpty(t.Uuid))
        {
            AppSettings.TargetDisplay = t.Uuid;
            AppSettings.Save();
        }
        return target;
    }
}
