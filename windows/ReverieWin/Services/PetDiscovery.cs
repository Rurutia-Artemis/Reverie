using System.IO;

namespace ReverieWin.Services;

/// <summary>Only probe named Coopanion profiles. Never infer pet identity from a model or currency.</summary>
internal static class PetDiscovery
{
    internal static string? Find(bool gemini)
    {
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrEmpty(local) ? null : Find(gemini,Path.Combine(local,"Programs"));
    }

    internal static string? Find(bool gemini,string programs)
    {
        if (!Path.IsPathFullyQualified(programs) || programs.StartsWith(@"\\") || programs.StartsWith("//")) return null;
        // Custom profiles can be linked explicitly from Settings.
        string[] names=gemini ? ["Gemini"] : ["Dragon"];
        string? match=null;
        try
        {
            // Check parents first so a junction is never traversed to inspect a child.
            bool SafeDirectory(DirectoryInfo dir) =>
                (dir.Parent is null || SafeDirectory(dir.Parent)) &&
                (File.GetAttributes(dir.FullName) & (FileAttributes.Directory|FileAttributes.ReparsePoint))==FileAttributes.Directory;
            if (!SafeDirectory(new DirectoryInfo(programs))) return null;
            foreach (var name in names)
            {
                string[] profiles=[
                    Path.Combine("Coopanion","data","home",name),
                    Path.Combine("Coopanion","data","home","companion-"+name),
                    Path.Combine("Coopanion-"+name,"data","home","companion")
                ];
                foreach (var profile in profiles)
                {
                    var current=programs;
                    try
                    {
                        bool safe=true;
                        foreach (var part in profile.Split(Path.DirectorySeparatorChar).Append("data"))
                        {
                            current=Path.Combine(current,part);
                            if ((File.GetAttributes(current) & (FileAttributes.Directory|FileAttributes.ReparsePoint))!=FileAttributes.Directory)
                            {
                                safe=false;
                                break;
                            }
                        }
                        if (!safe) continue;
                        var candidate=Path.Combine(current,"usage.jsonl");
                        if ((File.GetAttributes(candidate) & (FileAttributes.Directory|FileAttributes.ReparsePoint))!=0) continue;
                        if (match!=null) return null;
                        match=candidate;
                    }
                    catch (FileNotFoundException) { }
                    catch (DirectoryNotFoundException) { }
                }
            }
            return match;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
