using System.Windows;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

// Material is painted below every widget. The window and the panel sample the
// same artwork. Only the original option retains each Swift page's own lights.
internal static class BackdropFinish
{
    private static readonly Dictionary<(string Theme, string Finish), BitmapSource> Art = new();

    internal static Brush Panel(Palette palette)
    {
        var amount = Math.Clamp(AppSettings.GlowStrength, 0, 1);
        if (AppSettings.GlowFinish == "classic")
            return amount == 1 ? Brushes.Transparent : Sk.Alpha(palette.Bg, 1 - amount);
        if (amount == 0) return Sk.Brush(palette.Bg);
        return Surface(SettingsTheme.For(palette.Id), AppSettings.GlowFinish, amount, palette.Bg);
    }

    internal static Brush Album(Palette palette)
    {
        if (AppSettings.GlowFinish == "classic" || AppSettings.GlowStrength <= 0) return Brushes.Transparent;
        // Leave the album's own hues visible and keep cover and labels outside this layer.
        var layer = Surface(SettingsTheme.For(palette.Id), AppSettings.GlowFinish, 1).Clone();
        layer.Opacity = .44 * AppSettings.GlowStrength;
        layer.Freeze();
        return layer;
    }

    internal static Brush Surface(SettingsTheme theme, string finish, double amount, Color? ground = null)
    {
        if (!Art.TryGetValue((theme.Id,finish), out var art))
            Art[(theme.Id,finish)] = art = Paint(theme.Id,finish);

        var area = new Rect(0,0,1,1);
        var image = new DrawingGroup();
        using (var dc = image.Open())
        {
            dc.DrawRectangle(Sk.Brush(ground ?? theme.Bg), null, area);
            dc.PushOpacity(amount);
            dc.DrawImage(art, area);
            dc.Pop();
        }
        var result = new DrawingBrush(image) { Stretch=Stretch.Fill };
        result.Freeze();
        return result;
    }

    // Coordinates are normalized across the window, material swatches and wide panel.
    // Bake texture into the image once so grain doesn't tile or shimmer on DPI changes.
    private static float Sq(float x)=>x*x;
    private static float Bell(float x)=>1/Sq(1+x*x);
    private static float Haze(float x,float y)=>1/Sq(1+x*x+y*y);
    private static Vector3 Mix(Vector3 a,Vector3 b,float t)=>a+(b-a)*Math.Clamp(t,0,1);

    // Some labels sit directly on the material. Lift the deepest folds on light
    // themes and taper only the last few highlights on dark ones.
    private static Vector3 ForText(Vector3 c, bool dark)
    {
        var luma = Vector3.Dot(c, new Vector3(.21f, .72f, .07f));
        if (dark && luma > 87)
        {
            var excess = luma - 87;
            return c * ((87 + excess / (1 + excess / 13)) / luma);
        }
        if (!dark && luma < 198)
        {
            var deficit = 198 - luma;
            var target = 198 - deficit / (1 + deficit / 48);
            return Mix(c, new Vector3(255), (target - luma) / (255 - luma));
        }
        return c;
    }
    private static float Noise(int x,int y)
    {
        uint n=unchecked((uint)x*0x1f123bb5u+(uint)y*0x5f356495u);
        n=unchecked((n^(n>>15))*0x2c1b3c6du);
        return ((n^(n>>12))&1023)/1023f-.5f;
    }

    private readonly record struct Dyes(Vector3 Paper, Vector3 Warm, Vector3 Iris, Vector3 Pearl,
        Vector3 Depth, Vector3 Aqua, bool Dark)
    {
        internal static Dyes For(string theme)
        {
            static Vector3 Rgb(uint n)=>new(n>>16,(n>>8)&255,n&255);
            return theme switch
            {
                "pink"=>new(Rgb(0xFBE5F0),Rgb(0xFF77A5),Rgb(0x9678F6),Rgb(0xFFFDFC),Rgb(0x943565),Rgb(0x45EBDC),false),
                "butter"=>new(Rgb(0xFFF0CB),Rgb(0xFF9141),Rgb(0xC17DD9),Rgb(0xFFFFF2),Rgb(0x943D27),Rgb(0x39E5C6),false),
                "light"=>new(Rgb(0xFCF5EA),Rgb(0xFF987C),Rgb(0x6387F2),Rgb(0xFFFFFF),Rgb(0x485285),Rgb(0x38D6E4),false),
                _=>new(Rgb(0x181427),Rgb(0xEB675F),Rgb(0x7341E3),Rgb(0xF6E0FF),Rgb(0x080818),Rgb(0x15DFC2),true)
            };
        }
    }

    private static Vector3 Frost(in Dyes p,float x,float y,float noise)
    {
        // Layers of etched glass with a softly refracted edge and a narrow glint.
        var c=Mix(p.Paper,p.Warm,.74f*Haze((x-.08f)*2.6f,(y-.20f)*1.9f));
        c=Mix(c,p.Iris,.78f*Haze((x-.78f)*2.4f,(y-.44f)*1.75f));
        c=Mix(c,p.Aqua,.56f*Haze((x-.94f)*2.6f,(y-.89f)*2.3f));
        c=Mix(c,p.Warm,.36f*Haze((x-.46f)*3.3f,(y-.92f)*2.4f));
        c=Mix(c,p.Pearl,(p.Dark?.16f:.80f)*Haze((x-.38f)*3.1f,(y-.25f)*2.5f));
        float a=y-.76f+1.34f*Sq(x+.04f), b=y-.20f-.92f*Sq(1-x);
        float d=y-.90f+.24f*MathF.Cos(x*5.3f+1.65f);
        foreach(float edge in (ReadOnlySpan<float>)[a,b,d])
        {
            c=Mix(c, p.Depth,.20f*Bell((edge+.05f)*12));
            if(edge>0)c=Mix(c, p.Dark?p.Iris:p.Pearl,.10f+.23f*Bell(edge*7));
            c=Mix(c,p.Pearl,(p.Dark?.34f:.77f)*Bell(edge*270));
        }
        return c+new Vector3(noise*(p.Dark?17:25));
    }

    private static Vector3 Velvet(in Dyes p,float x,float y,float noise)
    {
        // The reflected strip narrows where the fabric turns away from the light.
        var u=y+.34f*x+.195f*MathF.Sin(5.4f*x+1.7f*y-2.8f)+.10f*MathF.Sin(3.9f*x-3.4f*y+.6f);
        var phase=u*13.8f+.72f*MathF.Sin(6.2f*u+2.8f*x)+.23f*MathF.Sin(9*x-2*y);
        float facing=.5f+.5f*MathF.Sin(phase),nap=.5f+.5f*MathF.Cos(phase+.75f);
        float hue=.5f+.5f*MathF.Sin(4.6f*x-3*y);
        float fine=MathF.Sin(phase*69+1.8f*MathF.Cos(x*12+y*30));
        var c=Mix(p.Paper,p.Warm,.24f+.30f*hue);
        c=Mix(c,p.Iris,.36f*(1-hue)+.12f*x);
        c=Mix(c,p.Depth,.74f*Sq(1-facing)+.22f*nap);
        c=Mix(c,p.Pearl,(p.Dark?.16f:.59f)*Sq(facing));
        float sheen=Sq(Sq(Sq(.5f+.5f*MathF.Sin(phase-.42f))));
        c=Mix(c,p.Pearl,(p.Dark?.18f:.66f)*sheen*(.6f+.4f*hue));
        return c+new Vector3((fine*1.8f+noise*10)*(.6f+.75f*nap));
    }

    // Vary the density of the light curtains along their length, keeping the
    // broad fields and the narrow opalescent rim on the same curve.
    private static Vector3 Aurora(in Dyes p,float x,float y,float noise)
    {
        float t=x+.045f*y+.013f*MathF.Sin(9*x+4*y);
        float a=y-.36f-.245f*MathF.Sin(6.6f*x-.4f)-.066f*MathF.Sin(14*x+1.9f);
        float b=y-.62f-.20f*MathF.Cos(5.9f*x+.1f)+.095f*MathF.Sin(10.3f*x-.4f);
        float density=.52f+.18f*MathF.Sin(t*74)+.15f*MathF.Sin(t*163+.3f)+
            .1f*MathF.Cos(t*317)+.05f*MathF.Sin(t*699);
        var c=Mix(p.Paper,p.Iris,(p.Dark?.47f:.78f)*Haze((x-.57f)*1.9f,y*1.55f));
        c=Mix(c,p.Warm,(p.Dark?.38f:.77f)*Haze((x-.04f)*2.0f,(y-.45f)*1.7f));
        c=Mix(c,p.Iris,.52f*Haze((x-.19f)*2.5f,(y-1)*2.7f));
        c=Mix(c,p.Aqua,.42f*Haze((x-.92f)*2.5f,(y-.68f)*1.9f));
        var reflected=Mix(p.Iris,p.Warm,.5f+.5f*MathF.Sin(7*x+2));
        c=Mix(c,reflected,(.45f+.4f*density)*Bell(b*(b<0?7:3.7f)));
        c=Mix(c,p.Pearl,(p.Dark?.22f:.65f)*Bell((b+.023f)*24));
        c=Mix(c,p.Pearl,(p.Dark?.32f:.86f)*Bell(b*175));
        var light=Mix(p.Warm,p.Aqua,.5f+.5f*MathF.Sin(5.4f*x-2));
        c=Mix(c,light,(.38f+.65f*density)*Bell(a*(a<0?3.8f:13)));
        c=Mix(c,p.Pearl,(p.Dark?.25f:.56f)*Bell(a*13));
        c=Mix(c,p.Pearl,(p.Dark?.51f:.91f)*Bell(a*95));
        c=Mix(c,p.Pearl,(p.Dark?.32f:.62f)*Bell((a-.032f-.019f*MathF.Cos(x*17))*170));
        return c+new Vector3(noise*2.4f);
    }

    private static BitmapSource Paint(string theme, string finish)
    {
        const int width=1152,height=608;
        var dyes=Dyes.For(theme);
        // Preserve the relative brightness of the curtain, its filaments and its
        // rim. Compressing just the highlights would turn it into a flat band.
        var nightGain = finish=="aurora" ? new Vector3(.61f,.46f,.86f) : new Vector3(.75f,.66f,.91f);
        var pixels=new byte[width*height*4];
        static byte Channel(float v)=>(byte)Math.Clamp(v+.5f,0,255);
        Parallel.For(0,height,new ParallelOptions{MaxDegreeOfParallelism=4},j=>
        {
            float y=j/(height-1f);
            for(int i=0;i<width;i++)
            {
                float x=i/(width-1f), noise=Noise(i,j);
                Vector3 c=finish switch
                {
                    "frost"=>Frost(dyes,x,y,noise),
                    "velvet"=>Velvet(dyes,x,y,noise),
                    _=>Aurora(dyes,x,y,noise)
                };
                c=ForText(dyes.Dark ? c*nightGain : c,dyes.Dark);
                int offset=(j*width+i)*4;
                pixels[offset]=Channel(c.Z);pixels[offset+1]=Channel(c.Y);
                pixels[offset+2]=Channel(c.X);pixels[offset+3]=255;
            }
        });
        if(finish=="aurora")Starlight(pixels,width,height,dyes.Dark);
        var bitmap=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
        bitmap.Freeze();
        return bitmap;
    }

    private static void Starlight(byte[] pixels,int w,int h,bool dark)
    {
        var rng=new Random(6471);
        for(int i=0;i<210;i++)
        {
            int cx=rng.Next(14,w-14),cy=rng.Next(14,h-14);
            int radius=i<13?13:3;
            float strength=(dark?.78f:1f)*(.35f+.65f*rng.NextSingle());
            for(int y=-radius;y<=radius;y++)
            for(int x=-radius;x<=radius;x++)
            {
                float r2=x*x+y*y;
                float glow=1/Sq(1+1.4f*r2);
                if(radius==13)glow+=.36f*Bell(.3f*x)*Bell(.3f*y)+
                    .75f*(Bell(x)*Bell(y*.17f)+Bell(y)*Bell(x*.26f));
                int offset=((cy+y)*w+cx+x)*4;
                for(int k=0;k<3;k++)
                    pixels[offset+k]=(byte)Math.Min(255,pixels[offset+k]+strength*glow*130);
            }
        }
    }
}
