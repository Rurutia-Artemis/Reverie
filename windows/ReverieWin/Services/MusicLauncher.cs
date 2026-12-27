using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Management.Deployment;
using static System.Environment;

namespace ReverieWin.Services;

/// <summary>Open an installed player without sending any playback or media-key command.</summary>
internal static class MusicLauncher
{
    private sealed record Player(string Id, string ProcessName, string Folder, string Family, string? StoreProcess = null);

    // Only these settings IDs can select an executable or a registered Store package.
    // Keep iTunes as a fallback for the same Apple source used by SmtcService.
    private static readonly Player[] Players =
    [
        new("com.netease.163music", "cloudmusic", @"NetEase\CloudMusic", "1F8B0F94.122165AE053F_j2p0p5q0044a6"),
        new("com.tencent.QQMusicMac", "QQMusic", @"Tencent\QQMusic", "903DB504.QQWP_a99ra4d2cbcxa", "QQMusicUWP"),
        new("com.spotify.client", "Spotify", "Spotify", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0"),
        new("com.apple.Music", "AppleMusic", "Apple Music", "AppleInc.AppleMusicWin_nzyj5cx40ttqa"),
        new("com.apple.Music", "iTunes", "iTunes", "AppleInc.iTunes_nzyj5cx40ttqa")
    ];

    internal static string? Choose(string? last, IReadOnlyCollection<string> allowed) =>
        SelectPlayer(last, allowed, Running, Installed);

    internal static string? SelectPlayer(string? last, IReadOnlyCollection<string> allowed,
        Func<string,bool> running, Func<string,bool> installed)
    {
        var choices = Players.Select(p => p.Id).Distinct().Where(id => allowed.Count == 0 || allowed.Contains(id)).ToArray();
        if (last != null && choices.Contains(last) && (running(last) || installed(last))) return last;
        return choices.FirstOrDefault(running) ?? choices.FirstOrDefault(installed);
    }

    internal static string? StoreId(string appId) =>
        Players.FirstOrDefault(p => appId.StartsWith(p.Family + "!", StringComparison.OrdinalIgnoreCase))?.Id;

    internal static bool Running(string id) => Players.Any(p => p.Id == id &&
        (IsRunning(p.ProcessName) || p.StoreProcess is { } name && IsRunning(name)));

    private static bool IsRunning(string name)
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            var instances = Process.GetProcessesByName(name);
            try { return instances.Any(p => p.SessionId == current.SessionId); }
            finally { foreach (var process in instances) process.Dispose(); }
        }
        catch { return false; }
    }

    internal static bool Installed(string id) => Players.Any(p => p.Id == id &&
        (DesktopPath(p) != null || StoreInstalled(p.Family)));

    private static string? DesktopPath(Player player)
    {
        string exe = player.ProcessName + ".exe";
        // App Paths covers custom installation drives. Read only the default executable
        // value from these machine registrations, never shell commands or uninstall strings.
        foreach (string root in new[] { @"SOFTWARE", @"SOFTWARE\WOW6432Node" })
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey($@"{root}\Microsoft\Windows\CurrentVersion\App Paths\{exe}");
                if (key?.GetValue(null) is string registered && LocalFile(registered.Trim().Trim('"'), exe) is { } path)
                    return path;
            }
            catch { }
        }
        foreach (var folder in new[] { SpecialFolder.ProgramFiles, SpecialFolder.ProgramFilesX86,
                     SpecialFolder.LocalApplicationData, SpecialFolder.ApplicationData })
        {
            var root = GetFolderPath(folder, SpecialFolderOption.DoNotVerify);
            if (root.Length == 0) continue;
            if (LocalFile(Path.Combine(root, player.Folder, exe), exe) is { } path) return path;
        }
        return null;
    }

    private static string? LocalFile(string path, string exe)
    {
        try
        {
            if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
                path.AsSpan(2).Contains(':') || path.Contains('"') || path.Any(char.IsControl) ||
                !string.Equals(Path.GetFileName(path), exe, StringComparison.OrdinalIgnoreCase)) return null;
            if (new DriveInfo(path[..3]).DriveType != DriveType.Fixed) return null;
            string full = Path.GetFullPath(path);
            return File.Exists(full) ? full : null;
        }
        catch { return null; }
    }

    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr names,
        ref uint length, IntPtr buffer);

    private static bool StoreInstalled(string family)
    {
        // The current user's package index answers without walking WindowsApps,
        // enumerating the Start menu or starting a shell on the settings thread.
        uint count = 0, length = 0;
        const int insufficientBuffer = 122;
        try { return GetPackagesByPackageFamily(family, ref count, IntPtr.Zero, ref length, IntPtr.Zero)
            == insufficientBuffer && count > 0; }
        catch { return false; }
    }

    // Called by the launch button on a worker thread. Do not start a second app
    // after an activation attempt, even if Windows is slow to acknowledge it.
    internal static bool Start(string id)
    {
        if (Running(id)) return true;
        foreach (var player in Players.Where(p => p.Id == id))
        {
            try
            {
                if (DesktopPath(player) is { } path)
                {
                    using var app = Process.Start(new ProcessStartInfo(path) {
                        UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)!
                    });
                    return app != null;
                }
                if (!StoreInstalled(player.Family)) continue;
                var packages = new PackageManager().FindPackagesForUser("", player.Family);
                foreach (var package in packages)
                {
                    if (package.IsFramework || package.IsResourcePackage) continue;
                    var entries = package.GetAppListEntries();
                    var entry = entries.FirstOrDefault(e => e.AppUserModelId.Equals(
                        player.Family + "!" + (player.StoreProcess ?? player.ProcessName), StringComparison.OrdinalIgnoreCase));
                    if (entry == null && entries.Count == 1) entry = entries[0];
                    if (entry != null)
                        return entry.LaunchAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                }
            }
            catch { return false; }
        }
        return false;
    }
}
