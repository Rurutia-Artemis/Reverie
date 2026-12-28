using System.IO;

namespace ReverieWin.Services;

internal enum WallpaperPages { None, Wall, Clock, Both }

// The schedule is local to the device. It never enters a shared layout code.
internal sealed class AmbientPlan
{
    internal const string Wall="@wall", Clock="@clock", Music="@music";
    public bool Enabled { get; set; }
    // A previously saved custom schedule survives switching back to classic.
    public bool Configured { get; set; }
    public bool IncludeUsage { get; set; }
    public bool Auto {get;set;}=true;
    public bool MusicFirst {get;set;}=true;
    public bool IdleWallpaper {get;set;}=true;
    public bool Windowed {get;set;}
    public string Source {get;set;}="lake";
    public string FileName {get;set;}="";
    public double Focus {get;set;}=.5;
    // Fractions of the available movement, independent of monitor resolution and DPI.
    public double ClockX {get;set;}
    public double ClockY {get;set;}=.5;
    public string Style {get;set;}="behind";
    public List<string> Order {get;set;}=[Wall,Music,Clock];
    public Dictionary<string,int> Seconds {get;set;}=new();
    // One source of truth for the preview buttons, the rotation list and the panel.
    internal WallpaperPages WallpaperSelection => (Order.Contains(Wall),Order.Contains(Clock)) switch
    {
        (true,true)=>WallpaperPages.Both,
        (true,false)=>WallpaperPages.Wall,
        (false,true)=>WallpaperPages.Clock,
        _=>WallpaperPages.None
    };

    internal void SelectWallpaper(WallpaperPages pages)
    {
        if(pages==WallpaperSelection || pages==WallpaperPages.None)return;
        int index=Order.FindIndex(key=>key is Wall or Clock);
        if(index<0)index=0;
        Order.RemoveAll(key=>key is Wall or Clock);
        if(pages is WallpaperPages.Clock or WallpaperPages.Both)Order.Insert(index,Clock);
        if(pages is WallpaperPages.Wall or WallpaperPages.Both)Order.Insert(index,Wall);
    }

    // Source records where the user picked it, not which player renders it.
    internal bool EngineVideo => Source=="engine" && WallpaperEngine.Video(FileName);
    internal bool EngineScene => Source=="engine" && !EngineVideo;
    internal bool HasWallpaperAudio => FileName.Length>0 && (EngineScene || LocalFile is {} file && WallpaperEngine.Video(file));
    internal bool ClockOverWallpaper => Style=="behind" || EngineScene;
    internal string? LocalFile => Source=="local" || EngineVideo ? FileName : null;

    internal void ResolveSavedProject()
    {
        // Older releases could store the video project descriptor instead of its media.
        if(EngineScene && Path.GetFileName(FileName).Equals("project.json",StringComparison.OrdinalIgnoreCase)
            && WallpaperEngine.TryResolve(FileName,out var media) && WallpaperEngine.Video(media))
            FileName=media;
        if(UpdatedProject(false) is {} current)FileName=current.File;
    }

    // Steam may replace the payload, rename the movie or move a library.
    // Never switch media type automatically or promote a plain local file.
    internal (string File,long Stamp)? UpdatedProject(bool relocate)
    {
        if(Source!="engine" || WallpaperLibrary.ProjectFor(FileName) is not {} project)return null;
        var item=WallpaperLibrary.Read(project);
        if(item==null && relocate && WallpaperLibrary.FindProject(Path.GetFileName(Path.GetDirectoryName(project))!) is {} moved)
            item=WallpaperLibrary.Read(moved);
        if(item==null || EngineVideo!=(item.Type=="video") ||
            !WallpaperEngine.TryResolve(item.Project,out var file))return null;
        return (file,item.Stamp);
    }
    internal int Stay(string key) => Math.Clamp(Seconds.GetValueOrDefault(key,
        key switch {Wall=>30,Music=>20,Clock=>15,_=>26}),5,300);

    internal AmbientPlan Normalized()
    {
        var copy=(AmbientPlan)MemberwiseClone();
        copy.Order=(Order??[]).Where(k=>!string.IsNullOrWhiteSpace(k) && k.Length<=160).Distinct().Take(32).ToList();
        if(copy.Order.Count==0)copy.Order=[Clock];
        copy.Seconds=(Seconds??new()).Take(64).ToDictionary(p=>p.Key,p=>Math.Clamp(p.Value,5,300));
        copy.Focus=double.IsFinite(Focus)?Math.Clamp(Focus,0,1):.5;
        copy.ClockX=double.IsFinite(ClockX)?Math.Clamp(ClockX,0,1):0;
        copy.ClockY=double.IsFinite(ClockY)?Math.Clamp(ClockY,0,1):.5;
        copy.Style=Style is "tile" or "classic" ? Style : "behind";
        copy.Source=Source is "local" or "engine"?Source:"lake";
        if(copy.Source=="lake" || !LocalPath(FileName)){copy.FileName="";copy.Source="lake";}
        if(copy.EngineScene)copy.Style="classic";
        return copy;
    }

    internal static bool LocalPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.Length>=3 && char.IsAsciiLetter(path[0]) &&
        path[1]==':' && path[2] is '\\' or '/' && Path.IsPathFullyQualified(path);
    internal static bool IsSpecial(BoardPage? page)=>page?.Source=="ambient";
    internal static string Key(BoardPage pg) => pg.Role==BoardPageRole.music ? Music : pg.Id;
    internal static bool IsUsage(BoardPage pg) => pg.Role is BoardPageRole.cost or BoardPageRole.quota ||
        pg.Widgets.Any(w=>w.Kind.IsCoo() || w.Kind.IsDsh() ||
           w.Kind is WidgetKind.quotaProvider or WidgetKind.costOverview or WidgetKind.costDetail or WidgetKind.statusOverview or WidgetKind.resetCountdown);

    internal static BoardPage Extra(string key) => new(){Id=key,Source="ambient",Role=BoardPageRole.mixed};
    internal string IdleTarget => ClockOverWallpaper && WallpaperSelection==WallpaperPages.Clock ? Clock : Wall;
    internal bool CanRestOnWallpaper => Order.Contains(Music) && (Style=="behind" || Order.Contains(IdleTarget));
    // The idle switch owns the resting page. Do not pause a clock-only
    // rotation, a mixed dashboard or a schedule whose target is unavailable.
    internal int RestIndex(List<BoardPage> pages)
    {
        if (!Enabled || !IdleWallpaper || !CanRestOnWallpaper ||
            !pages.Any(p=>p.Role==BoardPageRole.music && p.OnlyMusic)) return -1;
        return pages.FindIndex(p=>p.Id==IdleTarget);
    }

    // Keep the player and its tab at all times. A background-only schedule
    // also needs a destination for stop; never duplicate an existing wallpaper.
    internal bool EnsureIdleWallpaper(List<BoardPage> pages)
    {
        if (!Enabled || !IdleWallpaper || !CanRestOnWallpaper || IdleTarget==Clock || pages.Any(p=>p.Id==Wall)) return false;
        var index = pages.FindIndex(p => p.Role==BoardPageRole.music && p.OnlyMusic);
        if (index < 0) return false;
        pages.Insert(index+1, Extra(Wall));
        return true;
    }
    internal static BoardPage MusicPage(BoardLayout layout,BoardProfile profile,bool usage)
    {
        var native=layout.Pages.FirstOrDefault(p=>p.Role==BoardPageRole.music && (usage || !IsUsage(p)));
        return native ?? BoardLayout.Official(BoardPreset.auto,profile).Pages.First(p=>p.Role==BoardPageRole.music);
    }
    internal List<BoardPage> Resolve(BoardLayout layout,BoardProfile profile)
    {
        var result=new List<BoardPage>();
        foreach(var key in Order)
        {
            var page=key switch {
                DayPlan.Key=>DayPlan.Page(profile), Wall or Clock=>Extra(key), Music=>MusicPage(layout,profile,IncludeUsage),
                _=>layout.Pages.FirstOrDefault(p=>p.Id==key && p.Role!=BoardPageRole.music)
            };
            if(page!=null && (IncludeUsage || !IsUsage(page))) result.Add(page);
        }
        if(result.Count==0)result.Add(Extra(Clock));
        return result;
    }
    internal static int Advance(IReadOnlyList<BoardPage> pages,int current,bool playing)
    {
        for(int n=1;n<=pages.Count;n++)
        {
            int i=(current+n)%pages.Count;
            if(playing || pages[i].Role!=BoardPageRole.music) return i;
        }
        return current;
    }
}
