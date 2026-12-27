using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace ReverieWin.Services;

/// <summary>
/// Runtime font instances for the Typeface settings (weight adjust / roundness bevel).
/// WPF cannot select OpenType variable-font axes, so we generate three static faces
/// (Regular / Semi Bold / Bold) from the shipped variable font with fontTools and
/// register them privately in this process.
/// </summary>
public static class LiveFonts
{
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int AddFontResourceEx(string faceName, uint fl, IntPtr res);

    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReverieWin", "livefonts");

    private static readonly Dictionary<string, FontFamily> Ready = new();
    private static readonly Dictionary<string, List<Action<string>>> Waiters = new();
    private static readonly Queue<string> Pending = new();
    private static readonly HashSet<string> Queued = new();
    private static readonly object Gate = new();
    private static bool _workerRunning;

    public static string ScriptPath => Path.Combine(AppContext.BaseDirectory, "Resources", "LiveFonts", "live-fonts.py");

    public static string FamilyName(int adjust, int bevel) =>
        $"ReverieLive{(adjust < 0 ? "M" : "P")}{Math.Abs(adjust)}B{Math.Clamp(bevel, 1, 100)}";

    public static string DirOf(string family) => Path.Combine(Root, family);

    public static bool IsBuilt(string family)
    {
        var dir = DirOf(family);
        return File.Exists(Path.Combine(dir, family + "-Regular.ttf"))
            && File.Exists(Path.Combine(dir, family + "-SemiBold.ttf"))
            && File.Exists(Path.Combine(dir, family + "-Bold.ttf"));
    }

    /// <summary>Returns the registered FontFamily when the files already exist; otherwise null.</summary>
    public static FontFamily? TryGet(int adjust, int bevel)
    {
        var family = FamilyName(adjust, bevel);
        lock (Gate)
        {
            if (Ready.TryGetValue(family, out var cached)) return cached;
        }
        if (!IsBuilt(family)) return null;
        try
        {
            var dir = DirOf(family);
            foreach (var f in new[] { "-Regular.ttf", "-SemiBold.ttf", "-Bold.ttf" })
            {
                try { AddFontResourceEx(Path.Combine(dir, family + f), 0x10, IntPtr.Zero); } catch { }
            }
            var ff = MakeFamily(family);
            lock (Gate) Ready[family] = ff;
            return ff;
        }
        catch (Exception ex)
        {
            Log("load " + family + " failed: " + ex.Message);
            return null;
        }
    }

    /// <summary>Kick off a background build of the (adjust, bevel) instance; done is invoked from a worker thread.</summary>
    public static void RequestBuild(int adjust, int bevel, Action<string>? done)
    {
        if (!File.Exists(ScriptPath) || AppSettings.Simulation) return;
        var family = FamilyName(adjust, bevel);
        bool start = false;
        lock (Gate)
        {
            if (done is not null)
            {
                if (!Waiters.TryGetValue(family, out var list)) Waiters[family] = list = new();
                list.Add(done);
            }
            if (!Queued.Contains(family))
            {
                Queued.Add(family);
                Pending.Enqueue(family);
            }
            if (!_workerRunning)
            {
                _workerRunning = true;
                start = true;
            }
        }
        if (start) _ = Task.Run(WorkerLoop);
    }

    private static void WorkerLoop()
    {
        while (true)
        {
            string family;
            lock (Gate)
            {
                if (Pending.Count == 0) { _workerRunning = false; return; }
                family = Pending.Dequeue();
                Queued.Remove(family);
            }
            var ok = BuildOrLoad(family);
            List<Action<string>>? callbacks;
            lock (Gate)
            {
                Waiters.TryGetValue(family, out callbacks);
                Waiters.Remove(family);
            }
            if (ok)
            {
                try { EnsureRegistered(family); } catch { }
                if (callbacks is not null)
                {
                    foreach (var cb in callbacks)
                    {
                        try { cb(family); } catch { }
                    }
                }
            }
            else Log("build failed: " + family);
        }
    }

    private static void EnsureRegistered(string family)
    {
        var dir = DirOf(family);
        foreach (var f in new[] { "-Regular.ttf", "-SemiBold.ttf", "-Bold.ttf" })
        {
            try { AddFontResourceEx(Path.Combine(dir, family + f), 0x10, IntPtr.Zero); } catch { }
        }
        try { lock (Gate) Ready[family] = MakeFamily(family); } catch { }
    }

    /// <summary>
    /// WPF does not see fonts registered only with AddFontResourceEx when looked up by name;
    /// a FontFamily built from the containing folder URI resolves the files directly.
    /// </summary>
    public static FontFamily MakeFamily(string family)
    {
        var dir = DirOf(family);
        var baseUri = new Uri(Path.GetFullPath(dir) + Path.DirectorySeparatorChar);
        return new FontFamily(baseUri, "./#" + family);
    }

    /// <summary>Returns the FontFamily for a freshly built family (registers it if needed).</summary>
    public static FontFamily? Get(string family)
    {
        lock (Gate)
        {
            if (Ready.TryGetValue(family, out var cached)) return cached;
        }
        if (!IsBuilt(family)) return null;
        EnsureRegistered(family);
        lock (Gate) return Ready.TryGetValue(family, out var ff) ? ff : null;
    }

    private static bool BuildOrLoad(string family)
    {
        if (IsBuilt(family)) return true;
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory,"Resources","Fonts","AlimamaFangYuanTiVF-Thin.ttf"))) return false;
        try
        {
            int adjust = 0, bevel = 60;
            var bar = family.IndexOf('B');
            if (bar > 0 && family.StartsWith("ReverieLive", StringComparison.Ordinal))
            {
                var m = family.Substring(11, bar - 11);
                bevel = int.Parse(family.Substring(bar + 1));
                adjust = int.Parse(m.Substring(1)) * (m[0] == 'M' ? -1 : 1);
            }
            var dir = DirOf(family);
            Directory.CreateDirectory(dir);
            var script = ScriptPath;
            if (!File.Exists(script)) { Log("script missing: " + script); return false; }
            var args = $"\"{script}\" --adjust {adjust} --bevel {bevel} --family {family} --out \"{dir}\"";
            if (!RunPython(args, out var err)) { Log("python failed: " + err); return false; }
            return IsBuilt(family);
        }
        catch (Exception ex)
        {
            Log("build exception: " + ex.Message);
            return false;
        }
    }

    private static bool RunPython(string args, out string error)
    {
        error = "";
        var candidates = new List<(string Exe, string Pre)>();
        var env = Environment.GetEnvironmentVariable("REVERIE_PYTHON");
        if (!string.IsNullOrWhiteSpace(env)) candidates.Add((env, ""));
        candidates.Add(("py", "-3"));
        candidates.Add(("python", ""));
        candidates.Add(("python3", ""));
        foreach (var (exe, pre) in candidates)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = (pre.Length > 0 ? pre + " " : "") + args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(ScriptPath) ?? AppContext.BaseDirectory,
                };
                using var p = Process.Start(psi);
                if (p is null) continue;
                var stderr = p.StandardError.ReadToEnd();
                var stdout = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(60000)) { try { p.Kill(true); } catch { } error += exe + ":timeout; "; continue; }
                if (p.ExitCode == 0) return true;
                error += exe + ":" + p.ExitCode + ":" + stderr + "; ";
                if (stdout.Length > 0) error += "(out) " + stdout + "; ";
            }
            catch (Exception ex) { error += exe + ":" + ex.Message + "; "; }
        }
        return false;
    }

    private static readonly object LogGate = new();
    private static void Log(string msg)
    {
        try
        {
            lock (LogGate)
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReverieWin");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "livefonts.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + msg + "\n");
            }
        }
        catch { }
    }

    /// <summary>Windows family name(s) used for Japanese kana when the user picked a kana font in settings.</summary>
    public static string KanaName(string? japaneseSetting) => japaneseSetting switch
    {
        "Rounded Mplus 1c" => "Rounded Mplus 1c",
        "Hiragino Sans" => "Yu Gothic",
        "Hiragino Mincho ProN" => "Yu Mincho, SimSun",
        "YuGothic" => "Yu Gothic",
        "Klee" => "KaiTi",
        _ => "",
    };

    /// <summary>
    /// Composes the live font family (located through its folder URI) with the chosen kana font
    /// as a per-glyph fallback for characters the live instance does not contain (kana).
    /// </summary>
    public static FontFamily Compose(string family, string? japaneseSetting)
    {
        var dir = DirOf(family);
        var baseUri = new Uri(Path.GetFullPath(dir) + Path.DirectorySeparatorChar);
        var kana = KanaName(japaneseSetting);
        var src = "./#" + family + (string.IsNullOrEmpty(kana) ? "" : ", " + kana);
        return new FontFamily(baseUri, src);
    }
}
