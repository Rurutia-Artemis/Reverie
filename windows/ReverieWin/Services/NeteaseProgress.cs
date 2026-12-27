using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ReverieWin.Services;

// Prefer the Windows timeline when offered. The fallback for CloudMusic's
// standard player must positively identify the current rail on each request.
internal static class NeteaseProgress
{
    private static readonly SemaphoreSlim Sync = new(1,1);
    private const uint Move = 0x0200, Down = 0x0201, Up = 0x0202, Leave = 0x02A3;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent,nint after,string cls,string? title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h,out uint pid);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint h,out Rect rect);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool PostMessage(nint h,uint message,nint w,nint l);
    [DllImport("user32.dll")] private static extern nint GetLastActivePopup(nint h);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint h,nint dc,uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h,out Rect rect);

    private static nint Child(nint parent,string name) =>
        parent == 0 ? 0 : FindWindowEx(parent,0,name,null);

    private static bool Owned(nint h,uint expected) =>
        h!=0 && GetWindowThreadProcessId(h,out var pid)!=0 && pid==expected;

    private static bool Player(uint pid)
    {
        using var process=Process.GetProcessById((int)pid);
        return process.ProcessName.Equals("cloudmusic",StringComparison.OrdinalIgnoreCase);
    }

    internal static bool SameSurface(int w,int h,int rw,int rh,uint dpi) =>
        dpi is >= 96 and <= 384 && w is >= 800 and <= 8192 && h is >= 500 and <= 4320 &&
        Math.Abs((long)rw-w)<=2 && Math.Abs((long)rh-h)<=2;

    // Accessibility reports the logical page. Chromium handles pointer
    // messages in the renderer's pixel space, even when nested under a
    // smaller widget on the minimized desktop.
    internal static int RenderPoint(int x,int y,int width,int height,int rw,int rh)
    {
        int px=Math.Abs(rw-width)<=2 ? x : (int)Math.Round((double)x*rw/width);
        int py=Math.Abs(rh-height)<=2 ? y : (int)Math.Round((double)y*rh/height);
        return (py<<16)|px;
    }

    private static int Distance(Color a,Color b) =>
        Math.Max(Math.Abs(a.R-b.R),Math.Max(Math.Abs(a.G-b.G),Math.Abs(a.B-b.B)));

    // Search the footer, not an offset tied to a particular version. A rail must
    // be thin, almost continuous and split into played/unplayed regions exactly
    // where the independent playback clock puts the thumb. Reject ambiguity.
    internal static int? FindRail(Bitmap frame,uint dpi,double elapsed)
    {
        int w=frame.Width,h=frame.Height;
        if (!double.IsFinite(elapsed) || elapsed<=0 || elapsed>=1 || w<800 || dpi is <96 or >384) return null;
        int split=(int)Math.Round(elapsed*w);
        int gap=Math.Min(w/40,Math.Min(split,w-split)/2);
        if (gap<4) return null;
        int pad=(int)Math.Ceiling(8*dpi/96.0);
        int start=Math.Max(pad,h-(int)(125*dpi/96));
        int end=h-(int)(48*dpi/96);
        int top=-1,bottom=-1;
        for (int y=start;y<=end;y++)
        {
            var left=frame.GetPixel(split-gap,y);
            var right=frame.GetPixel(split+gap,y);
            if (Distance(left,right)<36) continue;
            int consistent=0,contrast=0;
            for(int i=0;i<64;i++)
            {
                int x=i<32 ? 2+(split-gap-2)*i/31 : split+gap+(w-3-split-gap)*(i-32)/31;
                var pixel=frame.GetPixel(x,y);
                if (Distance(pixel,i<32 ? left : right)<=30) consistent++;
                if (Distance(pixel,frame.GetPixel(x,y-pad))>=5 && Distance(pixel,frame.GetPixel(x,y+pad))>=5)
                    contrast++;
            }
            if (consistent<59 || contrast<49) continue;
            if (top<0) top=y;
            else if (y>bottom+1) return null;
            bottom=y;
        }
        if (bottom<=top || bottom-top+1>pad) return null;
        return (top+bottom)/2;
    }

    private static int? ReadRail(nint root,int w,int h,uint dpi,double elapsed,int x,SeekDispatch dispatch)
    {
        using var frame=new Bitmap(w,h);
        using (var g=Graphics.FromImage(frame))
        {
            nint dc=g.GetHdc();
            try { if (!PrintWindow(root,dc,2)) { dispatch.Unreadable=true; return null; } }
            finally { g.ReleaseHdc(dc); }
        }
        if (FindRail(frame,dpi,elapsed) is not int y) return null;
        // Reject an occluded target even when the rest of the rail is visible.
        var color=frame.GetPixel(x,y);
        if (Distance(color,frame.GetPixel(w/100,y))>32 && Distance(color,frame.GetPixel(w-1-w/100,y))>32)
            return null;
        return y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int Length,Flags,Show,MinX,MinY,MaxX,MaxY;
        public Rect Normal;
    }
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint h,ref Placement placement);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
    private const uint ResizeFlags=0x4016; // async, no move, no activation or z-order change

    // Explicit opt-in local check for both Windows and CLI builds.
    // Double guard: refuse the final authorization and never press in dry mode.
    internal static int Diagnose()
    {
        try
        {
            var log=NeteaseElog.Instance;
            log.Poll();
            var sample=log.Playhead();
            if (!sample.ok || sample.duration<=TimeSpan.Zero) return 2;
            var gate=new SeekGate();
            var check=new SeekDispatch();
            int hits=0;
            var sent=Task.Run(()=>SendAsync(.5,sample.position/sample.duration,gate,gate.Next(),
                NeteaseElog.GetTickCount64(),()=>Task.FromResult(++hits==1),check,measureOnly:true)).GetAwaiter().GetResult();
            Console.WriteLine($"Verified {hits}/2 hits. Sent={sent}. Denied={check.AccessDenied}.");
            return hits==2 && !sent ? 0 : 1;
        }
        catch { return 2; }
    }

    internal static async Task<bool> SendAsync(double ratio,double elapsed,SeekGate gate,int ticket,long started,
        Func<Task<bool>> sameSong,SeekDispatch dispatch,bool measureOnly=false)
    {
        bool current() => gate.CanSend(ticket,started,NeteaseElog.GetTickCount64());
        if (!double.IsFinite(ratio) || ratio is <0 or >=1 || !await Sync.WaitAsync(900).ConfigureAwait(false)) return false;
        try
        {
            if (!current()) return false;
            var root=FindWindowEx(0,0,"OrpheusBrowserHost",null);
            if (root==0 || !IsWindowEnabled(root) || FindWindowEx(0,root,"OrpheusBrowserHost",null)!=0 ||
                GetWindowThreadProcessId(root,out var pid)==0 || !Player(pid)) return false;
            var cef=Child(root,"CefBrowserWindow");
            var widget=Child(cef,"Chrome_WidgetWin_0");
            var dpi=GetDpiForWindow(root);
            bool minimized=IsIconic(root), visible=IsWindowVisible(root);
            if (!Owned(cef,pid) || !Owned(widget,pid) || !GetClientRect(cef,out var old)) return false;
            int width=old.Right,height=old.Bottom;
            bool parked=minimized && width==0 && height==0;
            if (parked)
            {
                var place=new Placement {Length=Marshal.SizeOf<Placement>()};
                if (!GetWindowPlacement(root,ref place)) return false;
                width=place.Normal.Right-place.Normal.Left;
                height=place.Normal.Bottom-place.Normal.Top;
            }
            if (!SameSurface(width,height,width,height,dpi) || !current()) return false;
            bool sameWindow() => Owned(root,pid) && IsIconic(root)==minimized &&
                IsWindowVisible(root)==visible && Child(root,"CefBrowserWindow")==cef && Owned(cef,pid);
            try
            {
                // Only the parked browser child needs layout. The top-level
                // player remains minimized and its placement never changes.
                if (parked)
                {
                    if (!sameWindow()) return false;
                    if (!SetWindowPos(cef,0,0,0,width,height,ResizeFlags))
                    {
                        dispatch.AccessDenied=Marshal.GetLastWin32Error()==5;
                        return false;
                    }
                    await Task.Delay(200).ConfigureAwait(false);
                }
                var render=Child(widget,"Chrome_RenderWidgetHostHWND");
                if (!Owned(render,pid) || !GetClientRect(render,out var view) || !GetWindowRect(widget,out var origin))
                    return false;
                if (!SameSurface(width,height,view.Right,view.Bottom,dpi) &&
                    !(minimized && Math.Abs(width*dpi/96.0-view.Right)<=2 && Math.Abs(height*dpi/96.0-view.Bottom)<=2))
                    return false;
                bool Fits(nint window,int w,int h) => Owned(window,pid) &&
                    GetWindowRect(window,out var pos) && pos.Left==origin.Left && pos.Top==origin.Top &&
                    GetClientRect(window,out var rect) && rect.Right==w && rect.Bottom==h;
                bool Ready() => current() && sameWindow() && IsWindowEnabled(root) && GetLastActivePopup(root)==root &&
                    GetDpiForWindow(root)==dpi &&
                    Child(cef,"Chrome_WidgetWin_0")==widget && Child(widget,"Chrome_RenderWidgetHostHWND")==render &&
                    Fits(cef,width,height) && Fits(widget,width,height) && Fits(render,view.Right,view.Bottom) &&
                    (minimized || Fits(root,width,height));
                int x=Math.Clamp((int)Math.Round(width*ratio),2,width-3);
                int? Locate() => NeteaseRail.Locate(render,width,height,x,elapsed,Math.Max(6,width/40),view.Right,view.Bottom);
                bool Send(uint message,nint keys,nint point)
                {
                    if (PostMessage(widget,message,keys,point)) return true;
                    dispatch.AccessDenied=Marshal.GetLastWin32Error()==5;
                    return false;
                }
                // The immersive player removes its transport bar when idle.
                // Hover can reveal it, but only observed controls can be pressed.
                int Hover(int n) => ((height-Math.Max(10,(int)(28*dpi/96)))<<16) | (width*3/8+n%2);
                if (!Ready() || !Send(Move,0,Hover(0))) return false;
                try
                {
                    int? line=null;
                    bool pixels=false;
                    for(int attempt=0;attempt<13 && Ready();attempt++)
                    {
                        await Task.Delay(100).ConfigureAwait(false);
                        if (!Ready()) return false;
                        line=Locate();
                        if (line.HasValue) break;
                        if (attempt==4 && !minimized && visible)
                        {
                            line=ReadRail(root,width,height,dpi,elapsed,x,dispatch);
                            if (line.HasValue) { pixels=true; break; }
                        }
                        if (!Ready() || !Send(Move,0,Hover(attempt+1))) return false;
                    }
                    if (line is not int y || !Ready() || !await sameSong().ConfigureAwait(false)) return false;
                    nint pt=RenderPoint(x,y,width,height,view.Right,view.Bottom);
                    if (!Ready() || !Send(Move,0,pt)) return false;
                    await Task.Delay(65).ConfigureAwait(false);
                    if (!Ready()) return false;
                    var check=pixels ? ReadRail(root,width,height,dpi,elapsed,x,dispatch) : Locate();
                    if (check is not int verified || Math.Abs(verified-y)>1 || !Ready() ||
                        !await sameSong().ConfigureAwait(false) || measureOnly || !gate.BeginPress(ticket)) return false;
                    try
                    {
                        if (!Ready()) return false;
                        dispatch.MarkSent(NeteaseElog.GetTickCount64());
                        if (!Send(Down,1,pt)) return false;
                        bool released=false;
                        try
                        {
                            // The immersive transport can ignore a click without a
                            // drag. Keep movement within the verified hit region.
                            Thread.Sleep(25);
                            if (Ready())
                            {
                                int dx=x<width/2 ? 2 : -2;
                                Send(Move,1,pt+dx);
                                Thread.Sleep(20);
                                if (Ready()) Send(Move,1,pt);
                                Thread.Sleep(20);
                            }
                        }
                        finally { released=Owned(widget,pid) && PostMessage(widget,Up,0,pt); }
                        if (released && parked) Thread.Sleep(250);
                        return released;
                    }
                    finally { gate.EndPress(); }
                }
                finally { if (Owned(widget,pid)) PostMessage(widget,Leave,0,0); }
            }
            finally
            {
                if (parked && sameWindow() && GetClientRect(cef,out var box) &&
                    box.Right==width && box.Bottom==height)
                    SetWindowPos(cef,0,0,0,0,0,ResizeFlags);
            }
        }
        finally { Sync.Release(); }
    }
}
