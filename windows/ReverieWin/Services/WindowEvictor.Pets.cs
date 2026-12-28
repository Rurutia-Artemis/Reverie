using System.Buffers;
using System.Runtime.InteropServices;
using System.Windows;

namespace ReverieWin.Services;

public sealed partial class WindowEvictor
{
    // A stage can follow the monitor work area instead of its full bounds.
    internal static bool IsPetStage(WindowRect r, WindowRect target) =>
        r.Width >= target.Width*.90 && r.Height >= target.Height*.78 &&
        r.Left >= target.Left-8 && r.Top >= target.Top-8 &&
        r.Right <= target.Right+8 && r.Bottom <= target.Bottom+8;

    private static bool SameStage(nint hwnd,int pid,WindowRect bounds)
    {
        const long required=WS_EX_LAYERED|WS_EX_TOOLWINDOW;
        return GetWindowThreadProcessId(hwnd,out int current)!=0 && current==pid &&
            IsWindowVisible(hwnd) && !IsIconic(hwnd) && !IsCloaked(hwnd) &&
            (GetWindowLongPtr(hwnd,GWL_STYLE).ToInt64() & WS_CAPTION)==0 &&
            (GetWindowLongPtr(hwnd,GWL_EXSTYLE).ToInt64() & required)==required &&
            ClassNameOf(hwnd)=="Chrome_WidgetWin_1" && WindowRectOf(hwnd) is {} r && r.Equals(bounds) &&
            string.Equals(ProcessName(current,new()),"Coopanion",StringComparison.OrdinalIgnoreCase);
    }

    // Worker thread only. Request this one window's own rendering, never a screen DC.
    // All pixels stay in a temporary DIB. Only component rectangles leave this method.
    private static Rect[] ReadPetLayer(nint hwnd,int pid,WindowRect bounds)
    {
        int w=(int)bounds.Width,h=(int)bounds.Height;
        if(w<64 || h<64 || (long)w*h>9_000_000 || !SameStage(hwnd,pid,bounds))return [];
        var dc=CreateCompatibleDC(0);
        if(dc==0)return [];
        nint image=0,previous=0;
        try
        {
            // Top-down, 32-bit BI_RGB. Planes and bit depth share one DWORD.
            image=CreateDIBSection(dc,[40,w,-h,(32<<16)|1,0,0,0,0,0,0,0],0,out var bits,0,0);
            if(image==0 || bits==0)return [];
            previous=SelectObject(dc,image);
            const uint fullContent=2;
            if(previous==0 || previous==-1 || !SameStage(hwnd,pid,bounds) ||
                !PrintWindow(hwnd,dc,fullContent) || !GdiFlush() || !SameStage(hwnd,pid,bounds))return [];
            return PetRegions(bits,w,h);
        }
        finally
        {
            if(previous!=0 && previous!=-1)SelectObject(dc,previous);
            if(image!=0)DeleteObject(image);
            DeleteDC(dc);
        }
    }

    internal static Rect[] PetRegions(nint bits,int w,int h)
    {
        // Electron may flatten the entire background to opaque black, including its
        // alpha channel. Require a dominant flat background instead of assuming alpha.
        int step=Math.Max(4,Math.Max(w,h)/480);
        int cols=(w+step-1)/step,rows=(h+step-1)/step;
        int Sample(int x,int y)=>Marshal.ReadInt32(bits,4*step*(y*w+x)) & unchecked((int)0xf8f8f8f8);
        int matte=0,votes=0;
        for(int y=0;y<rows;y+=2)
        for(int x=0;x<cols;x+=2)
        {
            int value=Sample(x,y);
            if(votes==0)matte=value;
            votes+=value==matte?1:-1;
        }
        int n=cols*rows,ink=0;
        var mask=ArrayPool<byte>.Shared.Rent(n);
        var queue=ArrayPool<int>.Shared.Rent(n);
        try
        {
            for(int y=0,i=0;y<rows;y++)
            for(int x=0;x<cols;x++,i++)
            {
                bool occupied=Sample(x,y)!=matte;
                mask[i]=occupied?(byte)1:(byte)0;
                if(occupied)ink++;
            }
            if(ink==0 || ink>n/2)return [];
            // Separate pets must leave the gap between them usable by the clock.
            var found=new List<Rect>();
            int minSide=Math.Max(24,Math.Min(w,h)/9);
            for(int start=0;start<n;start++)
            {
                if(mask[start]==0)continue;
                int left=cols,top=rows,right=0,bottom=0,end=1;
                queue[0]=start;
                mask[start]=0;
                for(int head=0;head<end;head++)
                {
                    int p=queue[head],x=p%cols,y=p/cols;
                    left=Math.Min(x,left);right=Math.Max(x,right);
                    top=Math.Min(y,top);bottom=Math.Max(y,bottom);
                    for(int yy=Math.Max(0,y-1);yy<=Math.Min(rows-1,y+1);yy++)
                    for(int xx=Math.Max(0,x-1);xx<=Math.Min(cols-1,x+1);xx++)
                    {
                        int next=yy*cols+xx;
                        if(mask[next]==0)continue;
                        mask[next]=0;
                        queue[end++]=next;
                    }
                }
                int width=(right-left+1)*step,height=(bottom-top+1)*step;
                // Ignore stray edges, tiny props and full-window outlines.
                if(Math.Min(width,height)<minSide || width>=w*.92 ||
                    end*step*step<minSide*minSide/2)continue;
                found.Add(new Rect(left*step,top*step,Math.Min(width,w-left*step),Math.Min(height,h-top*step)));
                if(found.Count>=12)break;
            }
            return found.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(mask,true);
            ArrayPool<int>.Shared.Return(queue,true);
        }
    }

    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd,nint dc,uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc,int[] info,uint usage,out nint bits,nint section,uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
