using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ReverieWin;

/// <summary>Layered vector landscape in the 1920 by 462 panel's coordinates.</summary>
internal sealed class MoonLake
{
    // Share immutable geometry and brushes across the panel and the setup previews.
    private static readonly DrawingGroup Sky = Paint(DrawSky);
    private static readonly DrawingGroup Stars = Paint(DrawStars);
    private static readonly DrawingGroup Haze = Paint(DrawMist);
    private static readonly DrawingGroup Valley = Paint(DrawValley);
    private static readonly DrawingGroup Reflection = Paint(DrawReflection);
    private static readonly DrawingGroup Shore = Paint(DrawShore);
    private readonly DrawingGroup _stars = new() { Children = { Stars } };
    private readonly TranslateTransform _mist = new(), _ripples = new();
    private bool _animated;

    internal void Animate(bool enabled)
    {
        if (enabled == _animated) return;
        _animated = enabled;
        DoubleAnimation? Drift(double from,double to,double seconds)
        {
            if (!enabled) return null;
            var a = new DoubleAnimation(from,to,TimeSpan.FromSeconds(seconds))
            {
                AutoReverse=true, RepeatBehavior=RepeatBehavior.Forever,
                EasingFunction=new SineEase { EasingMode=EasingMode.EaseInOut }
            };
            Timeline.SetDesiredFrameRate(a,12);
            return a;
        }
        _stars.BeginAnimation(DrawingGroup.OpacityProperty,Drift(1,.37,3.7));
        _mist.BeginAnimation(TranslateTransform.XProperty,Drift(0,52,19));
        _ripples.BeginAnimation(TranslateTransform.XProperty,Drift(-8,11,6.8));
    }

    internal void Draw(DrawingContext dc,Rect bounds)
    {
        dc.PushTransform(new MatrixTransform(bounds.Width/1920,0,0,bounds.Height/462,bounds.X,bounds.Y));
        dc.DrawDrawing(Sky);
        dc.DrawDrawing(_stars);
        dc.PushTransform(_mist);
        dc.DrawDrawing(Haze);
        dc.Pop();
        dc.DrawDrawing(Valley);
        dc.PushTransform(_ripples);
        dc.DrawDrawing(Reflection);
        dc.Pop();
        dc.DrawDrawing(Shore);
        dc.Pop();
    }

    private static DrawingGroup Paint(Action<DrawingContext> paint)
    {
        var layer = new DrawingGroup();
        using (var dc = layer.Open()) paint(dc);
        layer.Freeze();
        return layer;
    }

    private static Color Tint(uint rgb,double alpha=1) =>
        Color.FromArgb((byte)(255*Math.Clamp(alpha,0,1)),(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);

    private static SolidColorBrush Ink(uint rgb,double opacity=1) => new(Tint(rgb,opacity));

    private static LinearGradientBrush Fade(params (double Offset,uint Rgb,double Alpha)[] stops)
    {
        var brush = new LinearGradientBrush { EndPoint = new Point(0,1) };
        foreach (var (offset,rgb,opacity) in stops)
            brush.GradientStops.Add(new GradientStop(Tint(rgb,opacity),offset));
        return brush;
    }

    private static void Glow(DrawingContext dc,uint color,double opacity,double x,double y,double w,double h)
    {
        var brush = new RadialGradientBrush(Tint(color,opacity),Tint(color,0));
        dc.DrawEllipse(brush,null,new Point(x,y),w,h);
    }

    private static void DrawSky(DrawingContext dc)
    {
        dc.DrawRectangle(Fade((0,0x1e1748,1),(.39,0x594c98,1),(.61,0xb779aa,1),
            (.73,0xf9acaa,1),(1,0x7767bd,1)),null,new Rect(0,0,1920,462));
        Glow(dc,0xffbbbd,.68,977,244,478,314);
        Glow(dc,0xffdfa4,.66,978,204,226,197);
        Glow(dc,0xffebb6,.45,978,202,104,104);
        dc.DrawEllipse(Fade((0,0xfffbe9,1),(.62,0xfff0ce,1),(1,0xffc397,1)),null,new Point(978,202),77,77);
    }

    private static void DrawStars(DrawingContext dc)
    {
        var rand = new Random(17);
        var bright = Ink(0xfff8e3,.75);
        for (int i=0;i<247;i++)
        {
            double x=rand.NextDouble()*1920,y=rand.NextDouble()*225;
            if (Math.Pow(x-978,2)+Math.Pow(y-202,2)<87*87) continue;
            double r=.38+Math.Pow(rand.NextDouble(),2)*1.55;
            dc.DrawEllipse(Ink(0xfcf5ff,.21+rand.NextDouble()*.75),null,new Point(x,y),r,r);
            if (i%19!=0 || y>145) continue;
            Glow(dc,0xfad7fe,.44,x,y,13,13);
            dc.DrawEllipse(bright,null,new Point(x,y),.65,5.6);
            dc.DrawEllipse(bright,null,new Point(x,y),4,.7);
        }
    }

    private static void DrawMist(DrawingContext dc)
    {
        var fog = Fade((0,0xffffff,0),(.5,0xf9bcda,.28),(1,0xf7aac5,0));
        foreach (string data in new[]{
            "M140,232 Q670,166 1180,224 L1360,246 H140 Z",
            "M760,168 Q1230,111 1770,112 L1244,154 Z",
            "M255,82 Q474,81 665,108 L465,98 Z",
            "M1020,215 Q1318,180 1611,210 L1240,210 Z" })
            dc.DrawGeometry(fog,null,Geometry.Parse(data));
    }

    private static void DrawValley(DrawingContext dc)
    {
        var rand = new Random(140);
        uint[] crest = {0xae779c,0x78538f,0x453676};
        uint[] baseColor = {0xe796ac,0xba78a4,0x84669e};
        for(int i=0;i<3;i++)
        {
            var mountain = new StreamGeometry();
            using(var line=mountain.Open())
            {
                line.BeginFigure(new Point(0,333),true,true);
                for(int x=0;x<=1920;x+=6)
                {
                    double s=Math.Abs(x-960)/960d;
                    double y=245+i*36-s*(135+22*i)+Math.Sin(x*.019+i)*17+Math.Sin(x*.049)*6
                        +Math.Sin(x*.064+i)*3+rand.NextDouble()*10;
                    line.LineTo(new Point(x,y),false,false);
                }
                line.LineTo(new Point(1920,333),false,false);
            }
            dc.DrawGeometry(Fade((0,crest[i],1),(.68,crest[i],1),(1,baseColor[i],1)),null,mountain);
        }
        Glow(dc,0xffc5bc,.58,970,317,461,42);
        dc.DrawRectangle(Fade((0,0xf5b4c1,1),(.22,0x9d73ad,1),(.56,0x66529a,1),(1,0x302762,1)),
            null,new Rect(0,322,1920,140));
        Glow(dc,0xffcec1,.47,978,332,132,86);
        Glow(dc,0xffefaa,.34,978,372,75,130);
        for(int i=0;i<240;i++)
        {
            double v = rand.NextDouble();
            dc.DrawEllipse(Ink(i%3==0 ? 0x341f58u : 0xffc5c3u,.04+rand.NextDouble()*.19),null,
                new Point(385+rand.NextDouble()*1150,323+v*140),2+rand.NextDouble()*42,.3+v*.85);
        }
    }

    private static void DrawReflection(DrawingContext dc)
    {
        var rand = new Random(33);
        for(int i=0;i<130;i++)
        {
            double v=rand.NextDouble(),spread=(rand.NextDouble()-.5)*(130+v*270);
            var color=Ink(0xffedbc,(.87-v*.52)*(1-Math.Min(.86,Math.Abs(spread)/170)));
            double w=4+rand.NextDouble()*(49+v*39),h=.55+rand.NextDouble()*1.85;
            dc.DrawRoundedRectangle(color,null,new Rect(978+spread-w*.5,323+v*138,w,h),h/2,h/2);
        }
    }

    private static void DrawShore(DrawingContext dc)
    {
        var slope = Geometry.Parse("M0,229 L370,316 818,350 402,385 112,380 0,421 Z "+
            "M1920,189 L1613,299 1180,347 1460,365 1350,383 1920,428 Z");
        dc.DrawGeometry(Fade((0,0x29204c,1),(.75,0x382858,1),(1,0x2b2052,.9)),null,slope);
        var front = Ink(0x171431);
        dc.DrawGeometry(front,null,Geometry.Parse("M0,281 L155,332 585,411 729,462 H0 Z "+
            "M1920,279 L1738,334 1609,407 1398,462 H1920 Z"));
        var pine = Geometry.Parse("M0,-71 L-9,-47 -5,-49 -14,-28 -8,-30 -18,-7 -2,-9 -2,10 2,10 2,-9 18,-7 8,-30 14,-28 5,-49 9,-47 Z");
        var rand = new Random(710);
        for(int i=0;i<360;i++)
        {
            bool left=i%2==0, distant=i<140;
            double a=rand.NextDouble()*(distant?724:left?567:452);
            double y = distant
                ? left ? 229+87*Math.Min(1,a/370)+34*Math.Max(0,(a-370)/448)
                       : 189+110*Math.Min(1,a/307)+48*Math.Max(0,(a-307)/433)
                : left ? 281+51*Math.Min(1,a/155)+79*Math.Max(0,(a-155)/430)
                       : 279+55*Math.Min(1,a/182)+73*Math.Clamp((a-182)/129,0,1)+55*Math.Max(0,(a-311)/211);
            double scale=distant ? (.08+rand.NextDouble()*.35)*(1-a/850)
                : (1.71-a/510)*(.26+rand.NextDouble());
            dc.PushTransform(new MatrixTransform(scale,0,0,scale,left?a:1920-a,y));
            dc.DrawGeometry(distant ? Ink(0x312550) : front,null,pine);
            dc.Pop();
        }
    }
}
