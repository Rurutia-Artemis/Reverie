using Microsoft.Win32;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ReverieWin.Services;

internal sealed record WallpaperItem(string Id,string Title,string Project,string Preview,string Type,bool Favorite,long Stamp)
{
    // Steam can replace just the cover. Rebuild library cards without restarting
    // the unchanged video/scene or changing the project's playback timestamp.
    internal long PreviewStamp { get; init; }
}

// Read-only discovery. Steam can replace an entire directory while a download is in progress.
// Keep the Workshop ID stable across such moves and resolve the descriptor again when chosen.
internal static class WallpaperLibrary
{
    private static bool Unavailable(Exception ex)=>ex is IOException or UnauthorizedAccessException or
        System.Security.SecurityException or JsonException or ArgumentException or NotSupportedException;

    private static bool IsId(string id)=>id.Length is >0 and <=20 && id[0]!='0' && id.All(char.IsAsciiDigit) &&
        ulong.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out _);

    private static bool Local(string path,bool directory=false)
    {
        try{return path.Length<=2048 && WallpaperEngine.LocalFile(path,directory);}
        catch(Exception ex) when(Unavailable(ex)){return false;}
    }

    private static string? SteamPath(string key,string value)
    {
        try{return Registry.GetValue(key,value,null) as string;}
        catch(Exception ex) when(Unavailable(ex)){return null;}
    }

    // Modern VDF files use a path field. Older ones store the path directly under a numeric key.
    private static readonly Regex LibraryPath=new(
        "^\\s*\"(?:path|[0-9]+)\"\\s+\"([a-z]:[\\\\/][^\"]*)\"",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    internal static IEnumerable<string> ParseLibraries(IEnumerable<string> lines)
    {
        foreach(var line in lines)
            if(LibraryPath.Match(line) is {Success:true} match)
                yield return match.Groups[1].Value.Replace(@"\\",@"\");
    }

    private static HashSet<string> WorkshopRoots()
    {
        var roots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string apps)
        {
            string root=Path.Combine(apps,"workshop","content","431960");
            if(Local(root,true))roots.Add(Path.GetFullPath(root));
        }
        if(WallpaperEngine.EngineFolder is {} engine && Directory.GetParent(engine)?.Parent is {} apps &&
            apps.Name.Equals("steamapps",StringComparison.OrdinalIgnoreCase))Add(apps.FullName);

        var steamPaths=new[]{
            SteamPath(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath"),
            SteamPath(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath"),
            SteamPath(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam","InstallPath"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam")
        };
        foreach(var steam in steamPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if(string.IsNullOrWhiteSpace(steam))continue;
            var folder=Path.Combine(steam,"steamapps");
            Add(folder);
            var vdf=Path.Combine(folder,"libraryfolders.vdf");
            try
            {
                if(!Local(vdf)||new FileInfo(vdf).Length>2*1024*1024)continue;
                foreach(var library in ParseLibraries(File.ReadLines(vdf)))Add(Path.Combine(library,"steamapps"));
            }
            catch(Exception ex) when(Unavailable(ex)){ /* Steam may be writing the library list. */ }
        }
        return roots;
    }

    internal static List<WallpaperItem> Scan(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return ScanRoots(WorkshopRoots(),token);
    }

    internal static List<WallpaperItem> ScanRoots(IEnumerable<string> roots,CancellationToken token)
    {
        var items=new Dictionary<string,WallpaperItem>(StringComparer.Ordinal);
        foreach(var root in roots)
        {
            token.ThrowIfCancellationRequested();
            if(!Local(root,true))continue;
            try
            {
                foreach(var directory in Directory.EnumerateDirectories(root))
                {
                    token.ThrowIfCancellationRequested();
                    if(Read(Path.Combine(directory,"project.json")) is not {} item)continue;
                    if(!items.TryGetValue(item.Id,out var previous)||item.Stamp>previous.Stamp)items[item.Id]=item;
                }
            }
            catch(Exception ex) when(Unavailable(ex)){ /* A disconnected library should not hide other drives. */ }
        }
        token.ThrowIfCancellationRequested();
        return items.Values.OrderByDescending(x=>x.Stamp).ThenBy(x=>x.Id,StringComparer.Ordinal).ToList();
    }

    internal static string? FindProject(string id)
    {
        if(!IsId(id))return null;
        WallpaperItem? newest=null;
        foreach(var root in WorkshopRoots())
            if(Read(Path.Combine(root,id,"project.json")) is {} item && (newest==null||item.Stamp>newest.Stamp))
                newest=item;
        return newest?.Project;
    }

    // Pure path lookup works even in the gap between Steam removing and replacing a video.
    internal static string? ProjectFor(string file)
    {
        if(string.IsNullOrWhiteSpace(file)||file.Length>2048||!Path.IsPathFullyQualified(file)||
            !char.IsAsciiLetter(file[0])||file[1]!=':'||file.IndexOf(':',2)>=0||
            file.Contains('"')||file.Any(char.IsControl)||Path.EndsInDirectorySeparator(file))return null;
        try
        {
            var folder=Path.GetDirectoryName(Path.GetFullPath(file));
            while(!string.IsNullOrEmpty(folder))
            {
                var parent=Path.GetDirectoryName(folder);
                if(IsId(Path.GetFileName(folder)) &&
                    parent?.EndsWith(@"\workshop\content\431960",StringComparison.OrdinalIgnoreCase)==true)
                    return Path.Combine(folder,"project.json");
                folder=parent;
            }
        }
        catch(Exception ex) when(Unavailable(ex)){}
        return null;
    }

    private static string? Child(string folder,string name)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Length>1024||Path.IsPathRooted(name)||name.Contains(':'))return null;
        try
        {
            var path=Path.GetFullPath(name,folder);
            return path.StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) && Local(path)
                ? path : null;
        }
        catch(Exception ex) when(Unavailable(ex)){return null;}
    }

    internal static WallpaperItem? Read(string project)
    {
        try
        {
            if(project.Length>2048||!Path.GetFileName(project).Equals("project.json",StringComparison.OrdinalIgnoreCase))
                return null;
            var folder=Path.GetDirectoryName(Path.GetFullPath(project))!;
            var id=Path.GetFileName(folder);
            if(!IsId(id)||!WallpaperEngine.TryResolve(project,out string media))return null;
            using var file=new FileStream(project,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(file.Length>4*1024*1024)return null;
            using var doc=JsonDocument.Parse(file);
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)return null;
            string Field(string key)=>doc.RootElement.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.String
                ? v.GetString()??"" : "";
            var type=Field("type").ToLowerInvariant();
            if(type!=(WallpaperEngine.Video(media)?"video":"scene"))return null;
            var payload=type=="video"?media:Child(folder,Field("file"))??Child(folder,WallpaperEngine.PackedScene(Field("file")));
            if(payload==null)return null;
            var content=new FileInfo(payload);
            if(content.Length==0)return null;
            var stamp=Math.Max(File.GetLastWriteTimeUtc(project).Ticks,content.LastWriteTimeUtc.Ticks);
            var preview=Field("preview");
            preview=Path.GetExtension(preview).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp"
                ? Child(folder,preview)??"" : "";
            var title=Field("title").Trim();
            title=new string(title.Take(180).Select(c=>char.IsControl(c)?' ':c).ToArray()).Trim();
            // browser.explore.favorites contains followed discovery queries, not Steam's my_favorites.
            long previewStamp = 0;
            if (preview.Length > 0)
            {
                try { previewStamp = File.GetLastWriteTimeUtc(preview).Ticks; }
                catch (Exception ex) when (Unavailable(ex)) { preview = ""; }
            }
            return new(id,title.Length>0?title:id,project,preview,type,false,stamp) { PreviewStamp = previewStamp };
        }
        catch(Exception ex) when(Unavailable(ex)){return null;}
    }
}
