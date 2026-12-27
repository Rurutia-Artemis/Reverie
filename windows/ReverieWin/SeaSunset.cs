using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReverieWin;

// The centre of the original 1024px Reverie icon (design/icon/icons.swift, IconB).
// Keep the disc and its five reflections at one scale. Extend only the empty
// water and sky on either side so even the widest panel keeps the sun round.
internal static class SeaSunset
{
    private static readonly BitmapSource Centre,Left,Right;
    internal static readonly BitmapImage Icon;

    static SeaSunset()
    {
        Icon=new BitmapImage(new Uri("pack://application:,,,/Resources/icon.png"));
        Icon.Freeze();
        BitmapSource Slice(int x,int width)
        {
            var slice=new CroppedBitmap(Icon,new Int32Rect(x,154,width,730));
            slice.Freeze();
            return slice;
        }
        Left=Slice(184,16);
        Centre=Slice(200,624);
        Right=Slice(824,16);
    }

    internal static void Draw(DrawingContext dc,Size size)
    {
        double width=size.Height*Centre.PixelWidth/Centre.PixelHeight;
        double edge=(size.Width-width)/2;
        if(edge>0)
        {
            // Allow filtered edges to overlap even in a small, scaled Viewbox.
            double overlap=width*.04;
            dc.DrawImage(Left,new Rect(0,0,edge+overlap,size.Height));
            dc.DrawImage(Right,new Rect(size.Width-edge-overlap,0,edge+overlap,size.Height));
        }
        dc.DrawImage(Centre,new Rect(edge,0,width,size.Height));
    }
}
