using System;
using System.IO;
using System.Linq;

// Compiled into the rehearsal only. No shell, installer UI, user folder, registry
// changes, real shortcuts, or app processes. The test fixtures live near this exe.
internal static class Rehearse
{
    static int checks;
    static void Assert(bool condition, string test)
    {
        if (!condition) throw new InvalidOperationException(test);
        Console.WriteLine("OK " + test);
        checks++;
    }

    static void Verify()
    {
        string basePath = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        Assert(basePath.IndexOf(@"\_shots\release-test\", StringComparison.OrdinalIgnoreCase) >= 0, "isolated test directory");
        string root = Path.Combine(basePath, "app");
        var package = new Package(root);
        string settings = Path.Combine(basePath, "preferences.fixture");
        File.WriteAllText(settings, "untouched");
        package.Install();
        Assert(package.InstalledVersion(package.Current, true) == package.Version, "first install and all file signatures");
        Assert(!Directory.Exists(package.Previous), "fresh profile has no previous build");
        Assert(!Directory.Exists(Path.Combine(package.Current, "Resources", "Fonts")) &&
            !File.Exists(Path.Combine(package.Current, "ReverieWin.pdb")), "no loose fonts or debug symbols");
        string marker = Path.Combine(package.Current, "Reverie.package");
        string[] first = File.ReadAllLines(marker);
        first[1] = "previous-fixture";
        File.WriteAllLines(marker, first);
        package.Install();
        Assert(package.InstalledVersion(package.Current, true) == package.Version &&
            package.InstalledVersion(package.Previous, true) == first[1], "update retains old package");
        package.Install();
        Assert(package.InstalledVersion(package.Previous, true) == first[1], "same version reinstall preserves rollback");
        package.Rollback();
        Assert(package.InstalledVersion(package.Current, true) == first[1] &&
            package.InstalledVersion(package.Previous, true) == package.Version, "reversible rollback");
        string pending = Path.Combine(root, "Pending");
        Directory.Move(package.Current, pending);
        package.Recover();
        Assert(package.InstalledVersion(package.Current, true) == first[1], "interrupted promotion restored");
        Directory.Move(package.Current, pending);
        Directory.Move(package.Previous, package.Current);
        package.Recover();
        Assert(package.InstalledVersion(package.Previous, true) == first[1] &&
            package.InstalledVersion(package.Current, true) == package.Version, "interrupted rotation completed");
        var previousFile = Path.Combine(package.Previous, "Welcome.txt");
        byte[] original = File.ReadAllBytes(previousFile);
        File.AppendAllText(previousFile, "changed");
        bool rejected = false;
        try { package.Rollback(); }
        catch (InvalidDataException) { rejected = true; }
        Assert(rejected && package.InstalledVersion(package.Current, true) == package.Version, "tampered rollback rejected");
        File.WriteAllBytes(previousFile, original);
        var originalManifest = File.ReadAllLines(marker);
        var invalid = originalManifest.ToArray();
        invalid[2] = invalid[2].Substring(0, 65) + "../preferences.fixture";
        File.WriteAllLines(marker, invalid);
        rejected = false;
        try { package.Uninstall(); }
        catch (InvalidDataException) { rejected = true; }
        Assert(rejected && File.Exists(package.Exe), "untrusted file list rejected");
        File.WriteAllLines(marker, originalManifest);
        File.WriteAllText(Path.Combine(package.Current, "outside-package.txt"), "keep");
        package.Uninstall();
        Assert(!Directory.Exists(package.Current) && !Directory.Exists(package.Previous), "uninstall removes both builds");
        Assert(File.ReadAllText(settings) == "untouched" &&
            File.ReadAllText(Directory.GetFiles(root, "outside-package.txt", SearchOption.AllDirectories).Single()) == "keep",
            "unlisted files survive uninstall");
        Console.WriteLine("Rehearsal passed: " + checks + " checks");
    }

    static int Main()
    {
        try { Verify(); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
