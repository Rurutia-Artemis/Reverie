using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using PixelFormats=System.Windows.Media.PixelFormats;

namespace ReverieWin.Services;

internal sealed partial class WallpaperEngine
{
    private const int PreviewWidth=1920, PreviewHeight=1080;
    private static readonly SemaphoreSlim CaptureSlot=new(1,1);
    private static readonly SemaphoreSlim NativeReadSlot=new(1,1);
    private static readonly LinkedList<(string Project,long Stamp,BitmapSource Frame)> Frames=new();

    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd,nint dc,uint flags);

    // Only a selected scene is rendered. Never capture a screen rectangle or
    // somebody else's window, even when the wallpaper process is unavailable.
    internal static async Task<BitmapSource?> SceneFrameAsync(WallpaperItem project,CancellationToken cancel)
    {
        if(project.Type!="scene")return null;
        await Task.Delay(330,cancel);
        if(!await CaptureSlot.WaitAsync(1800,cancel))return null;
        try
        {
            var current=await Task.Run(()=>WallpaperLibrary.Read(project.Project),cancel);
            if(current?.Type!="scene" || current.Stamp!=project.Stamp)return null;
            for(var node=Frames.First;node!=null;node=node.Next)
            {
                var cached=node.Value;
                if(cached.Project!=project.Project || cached.Stamp!=project.Stamp)continue;
                Frames.Remove(node);
                Frames.AddFirst(node);
                return cached.Frame;
            }
            // Cancelling a previous request frees the editor, but PrintWindow
            // can still be executing on its worker. Do not open another pop-out
            // if it would have to compete for that same native capture.
            if (NativeReadSlot.CurrentCount == 0) return null;
            using var renderer=new WallpaperEngine();
            using var registration=cancel.Register(renderer.Dispose);
            var frame=await renderer.RenderPreviewAsync(project.Project,cancel);
            if(frame==null || cancel.IsCancellationRequested)return null;
            Frames.AddFirst((project.Project,project.Stamp,frame));
            if(Frames.Count>4)Frames.RemoveLast();
            return frame;
        }
        finally {CaptureSlot.Release();}
    }

    private async Task<BitmapSource?> RenderPreviewAsync(string project,CancellationToken cancel)
    {
        var engine=await Task.Run(Locate,cancel);
        if(engine==null || _disposed || cancel.IsCancellationRequested)return null;
        var screens=ScreenLocator.All();
        if(screens.Count==0)return null;
        int x=screens.Max(m=>m.Left+m.Width)+256;
        var item=new Popout(engine,Path.GetFullPath(project),"ReveriePanel-"+Guid.NewGuid().ToString("N"));
        _active=item;
        Windows[item.Title]=engine.Pid;
        using var open=Send(engine,false,"openWallpaper","-file",item.File,"-playInWindow",item.Title,
            "-x",x.ToString(CultureInfo.InvariantCulture),"-y","0","-width","1920","-height","1080","-borderless");
        if(open==null)return null;
        nint source=0;
        for(int n=0;n<65 && source==0;n++)
        {
            await Task.Delay(50,cancel);
            source=Find(item);
        }
        if(source==0 || !Mute(item))return null;
        if(!SetWindowPos(source,1,x,0,PreviewWidth,PreviewHeight,0x4010))return null;
        _=ConfirmMuteAsync(item,_generation);
        foreach(var delay in new[]{750,600,1000})
        {
            await Task.Delay(delay,cancel);
            if(_disposed || !GetWindowRect(source,out var bounds) ||
               ScreenLocator.All().Any(m=>m.Left+m.Width>bounds.Left))return null;
            var frame=await ReadFrameAsync(()=>ReadSceneWindow(item,source),cancel);
            if(frame!=null)return frame;
        }
        return null;
    }

    // WaitAsync only cancels the caller's wait. Keep this lease on the worker
    // itself so repeated timeouts cannot accumulate blocked threads and DCs.
    internal static async Task<BitmapSource?> ReadFrameAsync(Func<BitmapSource?> capture,CancellationToken cancel)
    {
        if (!await NativeReadSlot.WaitAsync(0,cancel).ConfigureAwait(false)) return null;
        var read=Task.Run(()=>
        {
            try { return cancel.IsCancellationRequested ? null : capture(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); return null; }
            finally { NativeReadSlot.Release(); }
        });
        return await read.WaitAsync(TimeSpan.FromMilliseconds(1800),cancel).ConfigureAwait(false);
    }

    private static BitmapSource? ReadSceneWindow(Popout item,nint source)
    {
        // Keep native resources on the worker until PrintWindow returns, even
        // when the editor has already cancelled or timed out the operation.
        using var pixels=new Bitmap(PreviewWidth,PreviewHeight,PixelFormat.Format32bppRgb);
        using(var g=Graphics.FromImage(pixels))
        {
            var dc=g.GetHdc();
            try
            {
                if(!item.Engine.Alive() || Find(item)!=source || !PrintWindow(source,dc,2) || Find(item)!=source)
                    return null;
            }
            finally {g.ReleaseHdc(dc);}
        }
        int lo=765,hi=0;
        for(int y=27;y<PreviewHeight;y+=47)
        for(int x=27;x<PreviewWidth;x+=57)
        {
            var pixel=pixels.GetPixel(x,y);
            int level=pixel.R+pixel.G+pixel.B;
            lo=Math.Min(lo,level);hi=Math.Max(hi,level);
        }
        if(hi-lo<15)return null;
        var data=pixels.LockBits(new Rectangle(0,0,PreviewWidth,PreviewHeight),ImageLockMode.ReadOnly,
            PixelFormat.Format32bppRgb);
        try
        {
            var frame=BitmapSource.Create(PreviewWidth,PreviewHeight,96,96,PixelFormats.Bgr32,null,
                data.Scan0,data.Stride*PreviewHeight,data.Stride);
            frame.Freeze();
            return frame;
        }
        finally {pixels.UnlockBits(data);}
    }
}
