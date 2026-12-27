#if CALIBRATION
using System.IO;

namespace ReverieWin.Services;

internal static class WallpaperLibraryChecks
{
    internal static void Run(string tempRoot,Action<bool,string> check)
    {
        var scope=Path.GetFullPath(Path.Combine(tempRoot,"catalog-"+Guid.NewGuid().ToString("N")));
        string Root(string library)=>Path.Combine(scope,library,"workshop","content","431960");
        var first=Root("a");
        var second=Root("b");
        string Entry(string root,string id,string json,string file)
        {
            var folder=Directory.CreateDirectory(Path.Combine(root,id)).FullName;
            var project=Path.Combine(folder,"project.json");
            File.WriteAllText(project,json);
            if(file!="")File.WriteAllText(Path.Combine(folder,file),"test");
            return project;
        }
        var vdf=WallpaperLibrary.ParseLibraries([
            "\"path\"\t\"E:\\\\SteamLibrary\"","\"1\" \"D:\\\\Other Library\"",
            "\"431960\" \"12345\"","\"path\" \"\\\\\\\\server\\\\folder\""]);
        check(vdf.SequenceEqual([@"E:\SteamLibrary",@"D:\Other Library"]),"Steam library formats and local drive restriction");

        var old=Entry(first,"42","""{"type":"video","file":"old.mp4"}""","old.mp4");
        File.SetLastWriteTimeUtc(old,new DateTime(2010,1,1,0,0,0,DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(Path.Combine(first,"42","old.mp4"),File.GetLastWriteTimeUtc(old));
        var video=Entry(second,"42","""{"type":"Video","file":"clip.mp4","title":"夏日","preview":"cover.jpg"}""","clip.mp4");
        var cover=Path.Combine(second,"42","cover.jpg");
        File.WriteAllText(cover,"test");
        File.WriteAllText(Path.Combine(first,"outside.jpg"),"test");
        var scene=Entry(first,"123","""{"type":"scene","file":"scene.json","preview":"../outside.jpg"}""","scene.pkg");
        Entry(first,"bad","""{"type":"video","file":"demo.mp4"}""","demo.mp4");
        Entry(first,"456","""{"type":"web","file":"page.html"}""","page.html");
        Entry(first,"789","""{"type":"video","file":"pending.mp4"}""","");
        Entry(first,"900","{","");
        Entry(first,"901","""{"type":"video","file":"../42/old.mp4"}""","");
        var newest=new DateTime(2040,1,1,0,0,0,DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(first,"123","scene.pkg"),newest);
        List<WallpaperItem> Scan(CancellationToken token=default)=>
            WallpaperLibrary.ScanRoots([Root("missing"),second,first],token);
        var entries=Scan();
        check(entries.Count==2 && entries[0].Project==scene && entries[0].Stamp==newest.Ticks &&
            entries[0].Preview=="" && entries[0].Type=="scene","Packed scene and preview boundaries");
        check(entries[1].Project==video && entries[1].Preview==cover && entries[1].Title=="夏日" &&
            entries[1].Type=="video" && !entries[1].Favorite,"Newest installed duplicate and no inferred favorites");
        File.SetLastWriteTimeUtc(cover,newest.AddDays(1));
        var replacement = Scan().Single(x=>x.Id=="42");
        check(replacement != entries[1] && replacement.PreviewStamp != entries[1].PreviewStamp &&
            replacement.Stamp == entries[1].Stamp, "Steam cover-only updates invalidate thumbnails independently");
        check(WallpaperLibrary.ProjectFor(Path.Combine(second,"42","media","clip.mp4").Replace('\\','/'))==video &&
            WallpaperLibrary.ProjectFor(scene)==scene,"Workshop video and descriptor lookup without I/O");
        check(WallpaperLibrary.ProjectFor(Path.Combine(scope,"42","clip.mp4"))==null &&
            WallpaperLibrary.ProjectFor(Path.Combine(first,"42","..","clip.mp4"))==null &&
            WallpaperLibrary.ProjectFor(Path.Combine(first,"bad","clip.mp4"))==null,"Reject unrelated project paths");
        File.WriteAllText(Path.Combine(first,"789","pending.mp4"),"now present");
        check(Scan().Any(x=>x.Id=="789"),"Steam download becomes available without a restart");
        var cancelled=false;
        try{Scan(new CancellationToken(true));}
        catch(OperationCanceledException){cancelled=true;}
        check(cancelled,"Stop a stale library scan");
    }
}
#endif
