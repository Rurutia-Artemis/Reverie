using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ReverieWin.Services;

// Percentages, bytes per second and GPU degrees Celsius. Null means no reliable
// measurement (including startup). No display refresh rate masquerading as FPS.
internal sealed record MachineReading(double? Cpu = null, double? Gpu = null, double? Memory = null,
    double? Battery = null, double? Download = null, double? Upload = null, double? Temperature = null,
    double? Fps = null, double? Bluetooth = null, double? RamGb = null,
    double? Disk = null, double? FreeGb = null);

internal static class MachinePulse
{
    private static readonly object Gate = new();
    private static readonly MachineReading Empty = new();
    private static MachineReading _last = Empty;
    private static long _started, _completed;
    private static bool _busy;
    private static DateTimeOffset _fpsUntil;

    // Called from the panel tick, including multiple tiles. No timer, driver,
    // counter or network interface stays open when a page is no longer visible.
    internal static MachineReading Current
    {
        get
        {
            lock (Gate)
            {
                var now = Stopwatch.GetTimestamp();
                if (!_busy && (_started == 0 || Stopwatch.GetElapsedTime(_started, now).TotalMilliseconds >= 900))
                {
                    _started = now;
                    _busy = true;
                    _ = Task.Run(Refresh);
                }
                if (_completed == 0 || Stopwatch.GetElapsedTime(_completed, now).TotalSeconds > 5) return Empty;
                if (_last.Fps != null && DateTimeOffset.UtcNow > _fpsUntil) _last = _last with { Fps = null };
                return _last;
            }
        }
    }

    internal static string Percent(double? value) => value is >= 0 and <= 100
        ? value.Value.ToString("0", CultureInfo.InvariantCulture) + "%" : "—";

    internal static string Rate(double? bytesPerSecond)
    {
        if (bytesPerSecond is not double n || !double.IsFinite(n) || n < 0) return "—";
        ReadOnlySpan<string> units = ["B/s", "KB/s", "MB/s", "GB/s", "TB/s"];
        int i = 0;
        while (n >= 1024 && i + 1 < units.Length) { n /= 1024; i++; }
        return n.ToString(i == 0 || n >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture) + " " + units[i];
    }

    private static void Refresh()
    {
        MachineReading result = Empty;
        DateTimeOffset fpsUntil = default;
        try
        {
            var cpu = Cpu();
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            double? ram = GlobalMemoryStatusEx(ref memory) ? PhysicalUsage(memory.Total,memory.Available) : null;
            double? battery = GetSystemPowerStatus(out var power) ? Battery(power.Flag, power.Percent) : null;
            var (down, up) = Network();
            var (gpu, temperature) = Graphics();
            var bluetooth = BluetoothBattery();
            var fps = Frames(out fpsUntil);
            double? used = null, free = null;
            try
            {
                var disk = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
                long size = disk.TotalSize, available = disk.TotalFreeSpace;
                if (size > 0 && available >= 0 && available <= size)
                {
                    used = 100d * (size-available) / size;
                    free = available / 1073741824d;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            result = new(cpu, gpu, ram, battery, down, up, temperature, fps, bluetooth,
                ram.HasValue ? memory.Total / 1073741824d : null, used, free);
        }
        catch (Exception) { /* A missing sensor or driver must never break rendering. */ }
        finally
        {
            lock (Gate)
            {
                _last = result;
                _fpsUntil = fpsUntil;
                _completed = Stopwatch.GetTimestamp();
                _busy = false;
            }
        }
    }

    // MEMORYSTATUSEX.Load is already rounded to whole percent. Keep byte-level
    // precision until the two hardware cards format their percentage and GiB.
    private static double? PhysicalUsage(ulong total,ulong available) =>
        total>0 && available<=total ? 100d*(total-available)/total : null;

    private static double? Battery(byte flag, byte percent) =>
        (flag & 128) == 0 && percent <= 100 ? percent : null;

    // Optional local hand-off from an FPS monitor explicitly configured by
    // the user. Reject old, partial, redirected or implausible samples.
    private static double? Frames(out DateTimeOffset until)
    {
        until = default;
        try
        {
            var folder = Path.Combine(AppSettings.FolderPath, "telemetry");
            if (!Directory.Exists(folder) ||
                (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return null;
            var file = new FileInfo(Path.Combine(folder,"fps.json"));
            if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 ||
                file.Length is < 2 or > 1024) return null;
            using var stream = file.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[(int)file.Length];
            stream.ReadExactly(buffer);
            if (stream.ReadByte() != -1) return null;
            return FrameRate(buffer, file.LastWriteTimeUtc, DateTimeOffset.UtcNow, out until);
        }
        catch (Exception) { return null; }
    }

    private static double? FrameRate(ReadOnlyMemory<byte> bytes, DateTimeOffset written, DateTimeOffset now,
        out DateTimeOffset until)
    {
        until = default;
        if ((now - written).TotalSeconds is < 0 or > 3) return null;
        if (bytes.Span.StartsWith("\uFEFF"u8)) bytes = bytes[3..];
        try
        {
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 2 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("fps", out var fps) || fps.ValueKind != JsonValueKind.Number ||
                !fps.TryGetDouble(out var value) || !(value >= 0 && value <= 5000) ||
                !root.TryGetProperty("sampledAtUtc", out var date) || date.ValueKind != JsonValueKind.String ||
                !date.TryGetDateTimeOffset(out var when) || when.Offset != TimeSpan.Zero ||
                (now - when).TotalSeconds is < 0 or > 3) return null;
            until = (written < when ? written : when).AddSeconds(3);
            return value;
        }
        catch (JsonException) { return null; }
    }

    // Installed Bluetooth PnP service nodes only. No radio scan, GATT session,
    // device name, address, or pairing API. Cache just the lowest reported level.
    private static long _bluetoothAt;
    private static double? _lowest;
    private static double? BluetoothBattery()
    {
        var now = Stopwatch.GetTimestamp();
        if (_bluetoothAt != 0 && Stopwatch.GetElapsedTime(_bluetoothAt, now).TotalSeconds < 30) return _lowest;
        _bluetoothAt = now;
        _lowest = null;
        try
        {
            const uint presentAllClasses = 0x02 | 0x04;
            var battery = new PropertyKey { Category = new("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Id = 2 };
            var connected = new PropertyKey { Category = new("83DA6326-97A6-4088-9453-A1923F573B29"), Id = 15 };
            foreach (var bus in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE", "BTHHFENUM" })
            {
                var set = SetupDiGetClassDevsW(0, bus, 0, presentAllClasses);
                if (set == -1 || set == 0) continue;
                try
                {
                    var device = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() };
                    for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref device); i++)
                    {
                        if (!SetupDiGetDevicePropertyW(set, ref device, in battery, out var type,
                            out var percent, 1, out var size, 0) || size != 1 || type != 3) continue;
                        if (SetupDiGetDevicePropertyW(set, ref device, in connected, out type,
                            out var present, 1, out size, 0) && type == 17 && size == 1 && present == 0) continue;
                        _lowest = LowerBattery(_lowest, percent);
                    }
                }
                finally { SetupDiDestroyDeviceInfoList(set); }
            }
        }
        catch (Exception) { _lowest = null; }
        return _lowest;
    }

    private static double? LowerBattery(double? previous, byte level) =>
        level > 100 ? previous : Math.Min(previous ?? 100, level);

    // GetSystemTimes includes idle in kernel time. Use deltas, never lifetime
    // totals, and throw away the baseline after sleep or a page change.
    private readonly record struct Times(long Idle, long Kernel, long User);
    private static Times _cpu;
    private static long _cpuAt;
    private static double? Cpu()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user)) return null;
        var now = Stopwatch.GetTimestamp();
        var next = new Times(idle, kernel, user);
        var value = _cpuAt != 0 && Stopwatch.GetElapsedTime(_cpuAt, now).TotalSeconds <= 5
            ? Busy(_cpu, next) : null;
        (_cpuAt, _cpu) = (now, next);
        return value;
    }

    private static double? Busy(Times previous, Times next)
    {
        var elapsed = next.Kernel - previous.Kernel + next.User - previous.User;
        var idle = next.Idle - previous.Idle;
        if (next.Kernel < previous.Kernel || next.User < previous.User ||
            elapsed <= 0 || idle < 0 || idle > elapsed) return null;
        return (elapsed - idle) * 100d / elapsed;
    }

    private readonly record struct Traffic(long Received, long Sent);
    private static long _networkAt;
    private static Dictionary<string,Traffic> _prior = new();
    private static (double? Down, double? Up) Network()
    {
        var current = new Dictionary<string,Traffic>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                try
                {
                    var bytes = nic.GetIPStatistics();
                    current[nic.Id] = new(bytes.BytesReceived, bytes.BytesSent);
                }
                catch (NetworkInformationException) { /* Adapter disconnected during the read. */ }
            }
        }
        catch (Exception) { return (null, null); }
        var now = Stopwatch.GetTimestamp();
        var result = Speeds(_prior, current, Stopwatch.GetElapsedTime(_networkAt, now).TotalSeconds);
        (_networkAt, _prior) = (now, current);
        return result;
    }

    private static (double? Down, double? Up) Speeds(Dictionary<string,Traffic> before,
        Dictionary<string,Traffic> after, double seconds)
    {
        if (!(seconds > 0 && seconds <= 5)) return (null, null);
        double down = 0, up = 0;
        bool valid = false;
        foreach (var (id, t) in after)
        {
            if (!before.TryGetValue(id, out var prev) || t.Received < prev.Received || t.Sent < prev.Sent) continue;
            down += t.Received - prev.Received;
            up += t.Sent - prev.Sent;
            valid = true;
        }
        return valid ? (down / seconds, up / seconds) : (null, null);
    }

    // Optional, read-only driver telemetry. Never search an application or
    // working directory for vendor DLLs. Report temperature for the same GPU.
    private static readonly bool Nvidia = File.Exists(Path.Combine(Environment.SystemDirectory, "nvml.dll"));
    private static (double? Busy, double? Temperature) Graphics()
    {
        if (Nvidia)
        {
            try
            {
                if (nvmlInit_v2() == 0)
                {
                    try
                    {
                        double? busiest = null, temperature = null;
                        if (nvmlDeviceGetCount_v2(out var count) == 0)
                        {
                            for (uint i = 0; i < count; i++)
                            {
                                if (nvmlDeviceGetHandleByIndex_v2(i, out var device) != 0 ||
                                    nvmlDeviceGetUtilizationRates(device, out var usage) != 0 ||
                                    usage.Gpu > 100 || usage.Gpu <= busiest) continue;
                                busiest = usage.Gpu;
                                temperature = nvmlDeviceGetTemperature(device, 0, out var degrees) == 0 &&
                                    degrees is > 0 and < 150 ? degrees : null;
                            }
                        }
                        if (busiest.HasValue) return (busiest, temperature);
                    }
                    finally { nvmlShutdown(); }
                }
            }
            catch (Exception) { /* Old or unavailable driver. Try Windows counters below. */ }
        }
        return (GpuEngines(), null);
    }

    private static Dictionary<string, CounterSample> _engines = new();
    private static long _gpuAt, _gpuRetry;
    private static double? GpuEngines()
    {
        var now = Stopwatch.GetTimestamp();
        if (_gpuRetry != 0 && Stopwatch.GetElapsedTime(_gpuRetry, now).TotalSeconds < 60) return null;
        try
        {
            var category = new PerformanceCounterCategory("GPU Engine");
            var samples = category.ReadCategory()["Utilization Percentage"];
            if (samples == null) return null;
            var next = new Dictionary<string, CounterSample>();
            var totals = new Dictionary<string, double>();
            bool ready = _gpuAt != 0 && Stopwatch.GetElapsedTime(_gpuAt, now).TotalSeconds <= 5;
            foreach (InstanceData data in samples.Values)
            {
                var key = data.InstanceName;
                var start = key.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase);
                if (start < 0) continue;
                next[key] = data.Sample;
                if (!ready || !_engines.TryGetValue(key, out var old)) continue;
                var percent = CounterSample.Calculate(old, data.Sample);
                if (!double.IsFinite(percent) || percent < 0) continue;
                // Combine clients on one engine, then use the busiest engine.
                // Adding independent hardware engines would exceed 100%.
                var engine = key[start..];
                totals[engine] = totals.GetValueOrDefault(engine) + percent;
            }
            (_engines, _gpuAt) = (next, now);
            return totals.Count > 0 ? Math.Min(100, totals.Values.Max()) : null;
        }
        catch (Exception)
        {
            _gpuRetry = now;
            _engines.Clear();
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        internal uint Length, Load;
        internal ulong Total, Available, TotalPage, AvailablePage, Virtual, AvailableVirtual, Extended;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        internal byte AC, Flag, Percent, Status;
        internal uint Remaining, Full;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Utilization { internal uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo { internal uint Size; internal Guid Class; internal uint Node; internal nint Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { internal Guid Category; internal uint Id; }

    [DllImport("setupapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint SetupDiGetClassDevsW(nint deviceClass, string bus, nint parent, uint flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInfo(nint set, uint index, ref DeviceInfo info);
    [DllImport("setupapi.dll", ExactSpelling = true)]
    private static extern bool SetupDiGetDevicePropertyW(nint set, ref DeviceInfo info, in PropertyKey key,
        out uint type, out byte value, uint length, out uint size, uint flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(nint set);

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlShutdown();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetCount_v2(out uint count);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetUtilizationRates(nint device, out Utilization usage);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetTemperature(nint device, uint sensor, out uint degrees);

#if CALIBRATION
    internal static int Check()
    {
        int count = 0;
        void Verify(bool match)
        {
            if (!match) throw new InvalidOperationException("Machine reading check " + (count+1));
            count++;
        }
        Verify(Percent(null) == "—" && Percent(0) == "0%" && Percent(100) == "100%");
        Verify(Percent(double.NaN) == "—" && Percent(101) == "—");
        Verify(PhysicalUsage(0,0)==null && PhysicalUsage(512,513)==null);
        Verify(PhysicalUsage(512,512)==0 && PhysicalUsage(512,0)==100);
        Verify(PhysicalUsage(64UL<<30,95UL<<29)==25.78125); // 16.5 GiB used, not 26% of 64
        Verify(Rate(null) == "—" && Rate(double.PositiveInfinity) == "—" && Rate(-1) == "—");
        Verify(Rate(0) == "0 B/s" && Rate(1536) == "1.5 KB/s" && Rate(2097152) == "2 MB/s");
        Verify(Battery(128, 100) == null && Battery(0, 255) == null && Battery(8, 47) == 47);
        var a = new Times(20, 45, 30);
        Verify(Busy(a, new(60, 115, 60)) == 60);
        Verify(Busy(a,a) == null && Busy(a, new(1, 2, 3)) == null);
        var initial = new Dictionary<string,Traffic> { ["old"]=new(50,100), ["A"]=new(50,100) };
        var later = new Dictionary<string,Traffic> { ["new"]=new(99999,99999), ["A"]=new(450,110) };
        Verify(Speeds(initial,later,2) == (200,5));
        Verify(Speeds(initial,later,0).Up == null && Speeds(initial,later,30).Down == null);
        Verify(Speeds(later,initial,1).Down == null && Speeds(initial,initial,1) == (0,0));
        Verify(Empty.Fps == null && Empty.Gpu == null && Empty.Temperature == null);
        Verify(LowerBattery(null,255) == null && LowerBattery(95,30) == 30 && LowerBattery(41,98) == 41);
        Verify(LowerBattery(0,101) == 0 && LowerBattery(null,0) == 0);
        var time = new DateTimeOffset(2026,1,2,3,4,5,TimeSpan.Zero);
        var sample = """{"fps":144.5,"sampledAtUtc":"2026-01-02T03:04:05Z"}"""u8.ToArray();
        Verify(FrameRate(sample,time,time.AddSeconds(1),out var until) == 144.5 && until == time.AddSeconds(3));
        Verify(FrameRate(sample,time.AddSeconds(-4),time,out _) == null &&
            FrameRate(sample,time.AddSeconds(4),time.AddSeconds(4),out _) == null);
        Verify(FrameRate(sample,time.AddSeconds(-1),time.AddSeconds(-1),out _) == null &&
            FrameRate("{"u8.ToArray(),time,time,out _) == null);
        Verify(FrameRate("""{"fps":-1,"sampledAtUtc":"2026-01-02T03:04:05Z"}"""u8.ToArray(),time,time,out _) == null);
        return count;
    }
#endif
}
