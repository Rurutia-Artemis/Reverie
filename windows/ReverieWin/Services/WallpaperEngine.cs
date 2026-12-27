using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace ReverieWin.Services;

/// <summary>
/// An opt-in, named Wallpaper Engine pop-out behind the soundbar. DWM mirrors its
/// client area onto the panel, which retains input. Call instance methods on the
/// WPF dispatcher. Never send a global mute or change a desktop wallpaper.
/// https://help.wallpaperengine.io/en/functionality/cli.html
/// </summary>
internal sealed partial class WallpaperEngine : IDisposable
{
    private sealed record Engine(int Pid,string Exe,long Started)
    {
        internal bool Alive()
        {
            try
            {
                using var p=Process.GetProcessById(Pid);
                return !p.HasExited && p.StartTime.Ticks==Started &&
                    string.Equals(p.MainModule?.FileName,Exe,StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }

    private sealed record Popout(Engine Engine,string File,string Title);
    private static readonly ConcurrentDictionary<string,int> Windows=new();
    private Popout? _active;
    private nint _target,_thumbnail;
    private bool _disposed;
    private int _generation;
    private bool _muted=true;
#if CALIBRATION
    internal (int X,int Y,int Width,int Height)? LastCrop { get; private set; }
#endif

    private static Engine? Locate()
    {
        using var self=Process.GetCurrentProcess();
        foreach (string name in new[]{"wallpaper64","wallpaper32"})
        {
            var processes=Process.GetProcessesByName(name);
            try
            {
                foreach (var p in processes)
                {
                    try
                    {
                        if (p.SessionId!=self.SessionId || p.HasExited || p.MainModule?.FileName is not {} exe) continue;
                        if (!Path.GetFileName(exe).Equals(name+".exe",StringComparison.OrdinalIgnoreCase) ||
                            !string.Equals(Path.GetFileName(Path.GetDirectoryName(exe)),"wallpaper_engine",StringComparison.OrdinalIgnoreCase) ||
                            !LocalFile(exe)) continue;
                        return new(p.Id,exe,p.StartTime.Ticks);
                    }
                    catch { /* inaccessible process */ }
                }
            }
            finally { foreach(var p in processes) p.Dispose(); }
        }
        return null;
    }

    internal static bool Running { get { try { return Locate()!=null; } catch { return false; } } }

    internal static string? EngineFolder
    {
        get { try { return Path.GetDirectoryName(Locate()?.Exe); } catch { return null; } }
    }

    internal static bool LocalFile(string path,bool directory=false)
    {
        if (!Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0]) || path[1]!=':' ||
            path.IndexOf(':',2)>=0 || path.Contains('"') || path.Any(char.IsControl)) return false;
        var full=Path.GetFullPath(path);
        if (new DriveInfo(full[..3]).DriveType!=DriveType.Fixed) return false;
        static bool Safe(DirectoryInfo? dir)=>dir==null ||
            (Safe(dir.Parent) && (File.GetAttributes(dir.FullName)&FileAttributes.ReparsePoint)==0);
        if(directory)return Safe(new DirectoryInfo(full)) && Directory.Exists(full);
        return Safe(new FileInfo(full).Directory) &&
            (File.GetAttributes(full)&(FileAttributes.Directory|FileAttributes.ReparsePoint))==0;
    }

    internal static bool Video(string path)=>Path.GetExtension(path).ToLowerInvariant() is
        ".mp4" or ".m4v" or ".wmv" or ".webm" or ".avi" or ".mov" or ".mkv";

    internal static bool Supports(string path)=>TryResolve(path,out _);

    // Video projects and direct workshop videos use the same muted player. Keep
    // the project path for actual scenes, which need Wallpaper Engine to render.
    internal static bool TryResolve(string path,out string media)
    {
        media=path;
        try
        {
            if (!LocalFile(path)) return false;
            if (Video(path) || Path.GetFileName(path).Equals("scene.pkg",StringComparison.OrdinalIgnoreCase)) return true;
            if (!Path.GetFileName(path).Equals("project.json",StringComparison.OrdinalIgnoreCase)) return false;
            using var stream=File.OpenRead(path);
            if (stream.Length>4*1024*1024) return false;
            using var doc=JsonDocument.Parse(stream);
            var root=doc.RootElement;
            string? type=root.GetProperty("type").GetString()?.ToLowerInvariant();
            var relative=root.GetProperty("file").GetString();
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':')) return false;
            var folder=Path.GetDirectoryName(Path.GetFullPath(path))!;
            var file=Path.GetFullPath(relative,folder);
            if (!file.StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) return false;
            if (type=="video")
            {
                if(!Video(file) || !LocalFile(file))return false;
                media=file;
                return true;
            }
            if (type!="scene" || Path.GetExtension(file).ToLowerInvariant() is not (".json" or ".pkg")) return false;
            // Packed workshops often refer to scene.json inside scene.pkg.
            try { return LocalFile(file); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return LocalFile(Path.Combine(folder,PackedScene(relative)));
            }
        }
        catch { return false; }
    }

    internal static string PackedScene(string relative)=>
        relative.Equals("gifscene.json",StringComparison.OrdinalIgnoreCase)?"gifscene.pkg":"scene.pkg";

    private static Process? Send(Engine engine,bool read,params string[] args)
    {
        if (!engine.Alive()) return null;
        var start=new ProcessStartInfo(engine.Exe)
        {
            UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(engine.Exe)!,
            CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardOutput=read
        };
        start.ArgumentList.Add("-control");
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start);
    }

    // Some multi-display installations return success but empty stdout.
    // Only inspect the current selections, on the user's explicit request.
    internal static List<string> ReadSelections(Stream file)
    {
        var paths=new List<string>();
        if(file.Length>16*1024*1024)return paths;
        using var doc=JsonDocument.Parse(file,new JsonDocumentOptions{AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip});
        if(doc.RootElement.ValueKind!=JsonValueKind.Object)return paths;
        foreach(var profile in doc.RootElement.EnumerateObject())
        {
            if(profile.Value.ValueKind!=JsonValueKind.Object ||
                !profile.Value.TryGetProperty("general",out var general) || general.ValueKind!=JsonValueKind.Object)continue;
            foreach(var section in general.EnumerateObject())
            {
                if(section.Value.ValueKind!=JsonValueKind.Object ||
                    !section.Value.TryGetProperty("selectedwallpapers",out var current) || current.ValueKind!=JsonValueKind.Object)continue;
                foreach(var display in current.EnumerateObject())
                {
                    if(display.Value.ValueKind!=JsonValueKind.Object ||
                        !display.Value.TryGetProperty("file",out var value) || value.ValueKind!=JsonValueKind.String ||
                        value.GetString() is not {} path || !Supports(path))continue;
                    var full=Path.GetFullPath(path);
                    if(!paths.Contains(full,StringComparer.OrdinalIgnoreCase))paths.Add(full);
                    if(paths.Count>=16)return paths;
                }
            }
        }
        return paths;
    }

    internal static Task<List<string>> CurrentAsync()=>Task.Run(async ()=>
    {
        var paths=new List<string>();
        try
        {
            if(Locate() is not {} engine)return paths;
            try
            {
                using var p=Send(engine,true,"getWallpaper");
                if(p!=null)
                {
                    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(4));
                    var output=p.StandardOutput.ReadToEndAsync(timeout.Token);
                    await p.WaitForExitAsync(timeout.Token);
                    var path=(await output).Trim().Trim('"');
                    if(p.ExitCode==0 && Supports(path))paths.Add(Path.GetFullPath(path));
                }
            }
            catch(Exception e) when(e is IOException or OperationCanceledException or System.ComponentModel.Win32Exception) { }
            var config=Path.Combine(Path.GetDirectoryName(engine.Exe)!,"config.json");
            if(paths.Count==0 && LocalFile(config))
            {
                using var stream=new FileStream(config,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                return ReadSelections(stream);
            }
        }
        catch { }
        return paths;
    });

    internal void Attach(nint destination)
    {
        if (_target==destination || _disposed) return;
        Hide();
        _target=destination;
    }

    internal static bool IsPanelWindow(nint hwnd)
    {
        if (Windows.IsEmpty) return false;
        GetWindowThreadProcessId(hwnd,out int pid);
        if (!Windows.Values.Contains(pid)) return false;
        var name=new StringBuilder(128);
        return GetWindowTextW(hwnd,name,name.Capacity)>0 && Windows.TryGetValue(name.ToString(),out int owner) && owner==pid;
    }

    private static nint Find(Popout item)
    {
        var hwnd=FindWindowW(null,item.Title);
        if (hwnd==0) return 0;
        GetWindowThreadProcessId(hwnd,out int pid);
        return pid==item.Engine.Pid ? hwnd : 0;
    }

    private bool TargetMatches(int x,int y,int width,int height)
    {
        if (_target==0 || !IsWindowVisible(_target) || !GetWindowRect(_target,out var bounds) ||
            bounds.Left!=x || bounds.Top!=y || bounds.Right-x!=width || bounds.Bottom-y!=height) return false;
        GetWindowThreadProcessId(_target,out int pid);
        return pid==Environment.ProcessId && ScreenLocator.All().Any(m=>!m.Primary &&
            m.MatchesBounds(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom));
    }

    // A bar-shaped source is already cropped by the engine. Render a landscape
    // frame behind the bar, extending only into unused desktop space. If another
    // screen borders both edges, place the source beyond the virtual desktop.
    internal static (int Top,int Height) SceneBounds(int x,int y,int width,int height,IReadOnlyList<PanelMonitor> screens)
    {
        int full = Math.Max(height,(int)Math.Round(width * 9d / 16));
        bool Fits(int top) => !screens.Any(m => !m.MatchesBounds(x,y,x+width,y+height) &&
            m.Left < x+width && m.Left+m.Width > x && m.Top < top+full && m.Top+m.Height > top);
        if (Fits(y)) return (y,full);
        int above = y+height-full;
        return (Fits(above) ? above : screens.Max(m=>m.Top+m.Height),full);
    }

    internal static (int X,int Y,int Width,int Height) SceneCrop(int sourceWidth,int sourceHeight,
        int width,int height,double focus)
    {
        double scale = Math.Min(sourceWidth/(double)width, sourceHeight/(double)height);
        int w = Math.Clamp((int)Math.Round(width*scale),1,sourceWidth);
        int h = Math.Clamp((int)Math.Round(height*scale),1,sourceHeight);
        double position = double.IsFinite(focus) ? Math.Clamp(focus,0,1) : .5;
        return ((sourceWidth-w)/2,(int)Math.Round((sourceHeight-h)*position),w,h);
    }

    // The engine's "mute" command affects every wallpaper. applyProperties
    // accepts the specific pop-out's name. Its RAW payload must reach the
    // engine with literal JSON quotes, without argv escaping.
    internal static string MuteCommand(string title)
    {
        const string prefix="ReveriePanel-";
        if(!title.StartsWith(prefix,StringComparison.Ordinal) ||
           !Guid.TryParseExact(title[prefix.Length..],"N",out _) || title.Length!=prefix.Length+32)
            throw new ArgumentException("Not a panel window",nameof(title));
        return "-control applyProperties -location \"" + title + "\" -properties RAW~({\"volume\":0})~END";
    }

    private bool Mute(Popout item)
    {
        try
        {
            if(_disposed || _active!=item || !Windows.TryGetValue(item.Title,out int owner) ||
                owner!=item.Engine.Pid || !item.Engine.Alive() || Find(item)==0)return false;
            using var command=Process.Start(new ProcessStartInfo(item.Engine.Exe)
            {
                Arguments=MuteCommand(item.Title),UseShellExecute=false,
                WorkingDirectory=Path.GetDirectoryName(item.Engine.Exe)!,
                CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden
            });
            return command!=null;
        }
        catch {return false;}
    }

    internal bool MuteCurrent()
    {
        _muted=true;
        // ShowAsync will apply the current choice as soon as a handle exists.
        return _active is not {} item || _thumbnail==0 || Mute(item);
    }

    private async Task ConfirmMuteAsync(Popout item,int request)
    {
        // Some scenes initialize their audio after the window becomes visible.
        await Task.Delay(650);
        if(!_disposed && request==_generation && _active==item && _muted)Mute(item);
    }

    internal async Task<bool> ShowAsync(string path,int x,int y,int width,int height,double focus,bool muted=true)
    {
        if (_disposed) return false;
        Hide();
        _muted=muted;
        var request=_generation;
        bool shown=false;
        try
        {
            if (!TargetMatches(x,y,width,height)) return false;
            var engine=await Task.Run(()=>Supports(path) ? Locate() : null);
            if (engine==null || request!=_generation || !TargetMatches(x,y,width,height)) return false;
            // Each opening gets its own immutable name. A late response can only close
            // that generation's pop-out, never a newer one or any desktop wallpaper.
            var item=new Popout(engine,Path.GetFullPath(path),"ReveriePanel-"+Guid.NewGuid().ToString("N"));
            _active=item;
            Windows[item.Title]=engine.Pid;
            static string N(int n)=>n.ToString(CultureInfo.InvariantCulture);
            using var command=Send(engine,false,"openWallpaper","-file",item.File,"-playInWindow",item.Title,
                "-x",N(x),"-y",N(y),"-width",N(width),"-height",N(height),"-borderless");
            if (command==null) return false;
            for(int n=0;n<80 && request==_generation;n++)
            {
                await Task.Delay(75);
                if (request!=_generation) return false;
                var source=Find(item);
                if (source==0 || !IsWindowVisible(source)) continue;
                if (!TargetMatches(x,y,width,height) || !engine.Alive()) return false;
                if(_muted && !Mute(item))return false;
                _=ConfirmMuteAsync(item,request);
                // Open within the verified panel first, then enlarge underneath it.
                var render=SceneBounds(x,y,width,height,ScreenLocator.All());
                if (!SetWindowPos(source,_target,x,render.Top,width,render.Height,0x4010)) return false;
                if (DwmRegisterThumbnail(_target,source,out _thumbnail)!=0 || _thumbnail==0) return false;
                // Window positioning and DWM's surface replacement are asynchronous.
                for (int wait=0;wait<24;wait++)
                {
                    if (DwmQueryThumbnailSourceSize(_thumbnail,out var size)==0 &&
                        size.Width==width && size.Height==render.Height) break;
                    await Task.Delay(25);
                    if (request!=_generation) return false;
                }
                if (!TargetMatches(x,y,width,height)) return false;
                shown=SetViewport(0,0,width,height,focus);
                return shown;
            }
            return false;
        }
        catch { return false; }
        finally
        {
            if (!shown && request==_generation) Hide();
        }
    }

    internal bool SetViewport(int left,int top,int width,int height,double focus)
    {
        if (_thumbnail==0 || _active==null) return false;
        var props=new ThumbnailProperties
        {
            Flags=0x01|0x08|0x10,Destination=new Rect {Left=left,Top=top,Right=left+width,Bottom=top+height},
            Visible=width>0 && height>0 ? 1 : 0,ClientOnly=1
        };
        if (props.Visible==0) props.Flags=0x08;
        else if (DwmQueryThumbnailSourceSize(_thumbnail,out var size)==0 && size.Width>0 && size.Height>0)
        {
            var crop=SceneCrop(size.Width,size.Height,width,height,focus);
            props.Flags|=0x02; // DWM_TNP_RECTSOURCE
            props.Source=new Rect {Left=crop.X,Top=crop.Y,Right=crop.X+crop.Width,Bottom=crop.Y+crop.Height};
        }
        if (Find(_active)!=0 && DwmUpdateThumbnailProperties(_thumbnail,ref props)==0)
        {
#if CALIBRATION
            var rect=props.Source;
            LastCrop=(rect.Left,rect.Top,rect.Right-rect.Left,rect.Bottom-rect.Top);
#endif
            return true;
        }
        Hide();
        return false;
    }

    internal void Hide()
    {
        ++_generation;
        if (_thumbnail!=0) DwmUnregisterThumbnail(_thumbnail);
        _thumbnail=0;
        if (_active is not {} item) return;
        _active=null;
        try
        {
            var hwnd=Find(item);
            if (hwnd!=0) SetWindowPos(hwnd,0,0,0,0,0,0x4097); // hide, no activation, no move/resize/z-order
            using var close=Send(item.Engine,false,"closeWallpaper","-location",item.Title);
        }
        catch { /* Engine may already be shutting down. */ }
        _=RetireAsync(item);
    }

    private static async Task RetireAsync(Popout item)
    {
        try
        {
            // An in-flight open can finish just after closeWallpaper. Watch only our exact
            // title and engine PID, and close the late pop-out without a global command.
            for (int n=0;n<16;n++)
            {
                await Task.Delay(400).ConfigureAwait(false);
                var hwnd=Find(item);
                if (hwnd!=0 && item.Engine.Alive())
                {
                    PostMessageW(hwnd,0x0010,0,0);
                    return;
                }
            }
        }
        finally { Windows.TryRemove(item.Title,out _); }
    }

    public void Dispose()
    {
        _disposed=true;
        Hide();
        _target=0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct SourceSize { public int Width,Height; }
    [StructLayout(LayoutKind.Sequential)] private struct ThumbnailProperties
    {
        public uint Flags;
        public Rect Destination,Source;
        public byte Opacity;
        public int Visible,ClientOnly;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern nint FindWindowW(string? cls,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern int GetWindowTextW(nint hwnd,StringBuilder text,int size);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd,out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd,out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll",ExactSpelling=true)] private static extern bool PostMessageW(nint hwnd,uint message,nint w,nint l);
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint destination,nint source,out nint handle);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint handle,out SourceSize size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint handle,ref ThumbnailProperties properties);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint handle);
}
