using System.Runtime.InteropServices;
using Accessibility;

namespace ReverieWin.Services;

// Chromium exposes the progress bar as nested groups, not a range/slider.
// Read rectangles only. Names, document text and content outside the footer
// are unnecessary. No version numbers or stored coordinates are involved.
internal static class NeteaseRail
{
    [ComImport,Guid("6D5140C1-7436-11CE-8034-00AA006009FA"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAccessibleServices
    {
        [PreserveSig] int QueryService(ref Guid service,ref Guid iid,out nint result);
    }

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(nint hwnd,uint objectId,ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible accessible);

    internal readonly record struct Box(int X,int Y,int Width,int Height);
    private static Box Bounds(IAccessible node)
    {
        node.accLocation(out int x,out int y,out int width,out int height,0);
        return new(x,y,width,height);
    }

    internal static bool Matches(Box line,Box hit,int played,int width,int height,double elapsed,int tolerance)
    {
        return double.IsFinite(elapsed) && elapsed is >=0 and <=1 &&
            line.X==0 && line.Width==width && line.Height is >=2 and <=20 &&
            line.Y>=height*2/3 && line.Y+line.Height<height &&
            hit.X==0 && hit.Width==width && hit.Height>line.Height && hit.Height<=100 &&
            hit.Y<=line.Y && hit.Y+hit.Height>=line.Y+line.Height &&
            Math.Abs((2*hit.Y+hit.Height)-(2*line.Y+line.Height))<=4 &&
            played>=0 && played<=width && Math.Abs(played-width*elapsed)<=tolerance;
    }

    internal static int? Locate(nint render,int width,int height,int x,double elapsed,int tolerance,
        int renderWidth,int renderHeight)
    {
        try
        {
            var iid=typeof(IAccessible).GUID;
            if (AccessibleObjectFromWindow(render,0xfffffffc,ref iid,out var doc)!=0 || doc==null) return null;
            // Chromium may initially return an empty, offscreen document.
            // Ask for its role and state before measuring the next layout.
            if (doc.get_accRole(0) is not int role || role!=15) return null;
            _=doc.get_accState(0);
            // Request Chromium's native accessible tree. The initial query may
            // return a document with no descendants until the next layout.
            if (doc is IAccessibleServices services)
            {
                var ia2=new Guid("E89F726E-C4F4-4C19-BB19-B647D7FA8478");
                if (services.QueryService(ref iid,ref ia2,out var p)==0 && p!=0) Marshal.Release(p);
            }
            // Screen-reader coordinates and Win32 virtualize the origin of a
            // minimized window differently. Stay in the document's space.
            var origin=Bounds(doc);
            bool physical=Math.Abs(origin.Width-width)>2 || Math.Abs(origin.Height-height)>2;
            int widgetHeight=height;
            if (physical)
            {
                if (Math.Abs(origin.Width-renderWidth)>2 || Math.Abs(origin.Height-renderHeight)>2) return null;
                x=(int)Math.Round((double)x*renderWidth/width);
                tolerance=(int)Math.Ceiling((double)tolerance*renderWidth/width);
                width=renderWidth;
                height=renderHeight;
            }
            int left=origin.X,top=origin.Y;
            int budget=110;
            Box Relative(IAccessible a)
            {
                var b=Bounds(a);
                int dx=b.X-left;
                // Fractional DPI may round the document to 1324 and its
                // widget to 1323. Only snap edges shared by both surfaces.
                bool full=Math.Abs(dx)<=1 && Math.Abs(b.Width-width)<=2;
                return new Box(full ? 0 : dx,b.Y-top,full ? width : b.Width,b.Height);
            }
            int? Find(IAccessible node,int depth)
            {
                int n=node.accChildCount;
                if (n is <1 or >36 || depth>14) return null;
                for (int i=n;i>=1;i--)
                {
                    if (--budget<0) return null;
                    if (node.get_accChild(i) is not IAccessible item) continue;
                    var b=Relative(item);
                    if (b.Width<width*2/3 || b.Height<=0 ||
                        b.Y+b.Height<height*2/3 || b.Y+b.Height>height+2) continue;
                    if (b.Height>20)
                    {
                        if (Find(item,depth+1) is int found) return found;
                        continue;
                    }
                    int parts=item.accChildCount;
                    if (b.X!=0 || b.Width!=width || b.Height<2 || parts is <2 or >10) continue;
                    Box area=default;
                    bool track=false;
                    int played=-1;
                    for (int j=1;j<=parts;j++)
                    {
                        if (item.get_accChild(j) is not IAccessible part) continue;
                        var child=Relative(part);
                        if (child.X!=0) continue;
                        if (child.Height>b.Height && child.Width==width) area=child;
                        else if (child.Height==b.Height && child.Y==b.Y)
                        {
                            if (child.Width==width && !track) track=true;
                            else played=child.Width;
                        }
                    }
                    // The immersive view omits the separate unplayed group.
                    // Its thin parent is the rail, with the thumb hit area
                    // and played portion as direct children.
                    if (track && played<0 && elapsed>.98) played=width;
                    if (!Matches(b,area,played,width,height,elapsed,tolerance)) continue;
                    int y=b.Y+b.Height/2;
                    // The first hit can still resolve to the old scroll area
                    // while the layout itself already has the right bounds.
                    if (doc.accHitTest(left+x,top+y) is IAccessible hit && Relative(hit)==area)
                        return physical ? (int)Math.Round((double)y*widgetHeight/height) : y;
                    return null;
                }
                return null;
            }
            return Find(doc,0);
        }
        catch (Exception) { return null; } // player quit or rebuilt the document
    }
}
