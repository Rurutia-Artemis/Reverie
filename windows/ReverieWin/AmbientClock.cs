using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using ReverieWin.Services;

namespace ReverieWin;

/// <summary>One logical clock for the editor, trial and live clock page. Only the editor takes input.</summary>
internal sealed class AmbientClock : Grid
{
    private readonly AmbientPlan _plan;
    private readonly Rect _travel;
    private readonly TranslateTransform _offset=new();
    private readonly Border _handle;
    private readonly TextBlock _date;
    private readonly LinearGradientBrush? _edge;
    private readonly RadialGradientBrush? _halo;
    private readonly DropShadowEffect? _textShadow;
    private readonly Action? _changed;
    internal TextBlock Time {get;}
    internal void RefreshTime(DateTime now)
    {
        Time.Text=now.ToString("HH:mm");
        _date.Text=AmbientLook.Date(now);
    }
    internal Rect Bounds=>new(_offset.X,_offset.Y,_handle.Width,_handle.Height);

    internal AmbientClock(AmbientPlan plan,BoardCanvas canvas,Color ink,Action? changed=null)
    {
        _plan=plan;
        _changed=changed;
        IsHitTestVisible=changed!=null;
        var w=canvas.Width;
        var h=canvas.Height;
        var bw=Math.Min(w*.39,h*1.05);
        var bh=h*.65;
        // The right-hand wallpaper tile begins at 55% of the canvas.
        _travel=new Rect(w*.055,h*.04,w*(plan.Style=="tile"?.44:.89)-bw,h*.92-bh);
        if(plan.ClockOverWallpaper)
        {
            var shade=Sk.Hex("120F32");
            _edge=new LinearGradientBrush(Sk.AlphaColor(shade,.72),Colors.Transparent,new Point(0,0),new Point(.6,0));
            Background=_edge;
            // A soft ellipse moves with the digits in both axes. Keep the transparent
            // stops the same hue so bright wallpapers don't acquire a pale rim.
            // Bias the shade slightly toward the smaller date line.
            var centre=new Point(bw*.5,bh*.55);
            _halo=new RadialGradientBrush
            {
                MappingMode=BrushMappingMode.Absolute,Transform=_offset,
                Center=centre,GradientOrigin=centre,RadiusX=bw*.94,RadiusY=Math.Min(bh*.71,bw*.55)
            };
            foreach(var (at,opacity) in new[]{(0d,.36),(.24,.34),(.48,.245),(.70,.10),(.87,.02),(1d,0d)})
                _halo.GradientStops.Add(new GradientStop(Sk.AlphaColor(shade,opacity),at));
            Children.Add(new Border{Background=_halo,IsHitTestVisible=false});
            _textShadow=new DropShadowEffect{BlurRadius=11,ShadowDepth=2,Color=Sk.Hex("09081F")};
        }
        var fill=Sk.Brush(_edge!=null?Colors.White:ink);
        var now=DateTime.Now;
        var numbers=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};
        Time=Sk.Tb(now.ToString("HH:mm"),142,700,fill);
        Time.FontFamily=Sk.InterfaceFont;
        numbers.Children.Add(Time);
        _date=Sk.Tb(AmbientLook.Date(now),37,550,fill);
        _date.Opacity=.86;
        numbers.Children.Add(_date);
        _handle=new Border{Width=bw,Height=bh,Background=Brushes.Transparent,RenderTransform=_offset,
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
            Child=new Viewbox{Child=numbers,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left}};
        Children.Add(_handle);
        Place();
        if(changed!=null)EnableDrag();
    }

    // Translating the handle preserves the video player, input capture and surrounding layout.
    internal void Place()=>Place(_plan.ClockX);

    // Shift only if another position actually clears the pet. Leave space on the
    // way back to keep the clock from jittering as a pet walks along its edge.
    internal void Avoid(Rect[] pets)
    {
        if(_changed!=null)return;
        bool Blocked(double x,double pad)
        {
            var box=new Rect(_travel.X+_travel.Width*x,_travel.Y+_travel.Height*_plan.ClockY,_handle.Width,_handle.Height);
            box.Inflate(pad,pad);
            return pets.Any(p=>p.IntersectsWith(box));
        }
        double home=_plan.ClockX;
        if(!Blocked(home,24)){if(_avoiding.HasValue){_avoiding=null;Place();}return;}
        if(!Blocked(_avoiding??home,0))return;
        foreach(double x in new[]{0d,1d,.5d}.OrderBy(x=>Math.Abs(home-x)))
        {
            if(Blocked(x,10))continue;
            _avoiding=x;Place(x);return;
        }
    }
    private double? _avoiding;
    private void Place(double x)
    {
        _offset.X=_travel.X+_travel.Width*x;
        _offset.Y=_travel.Y+_travel.Height*_plan.ClockY;
        if(_edge==null || _halo==null || _textShadow==null)return;
        // The full-height fade stays anchored to the nearest edge. Fade it out
        // completely before crossing the centre, where only local shading is needed.
        double t=Math.Min(1,Math.Min(x,1-x)/.28);
        double local=t*t*(3-2*t);
        _edge.StartPoint=new Point(x < .5 ? 0 : 1,0);
        _edge.EndPoint=new Point(x < .5 ? .6 : .4,0);
        _edge.Opacity=1-local;
        _halo.Opacity=local;
        _date.Opacity=.86+.11*local;
        _textShadow.Opacity=.68*local;
        _handle.Effect=local>0?_textShadow:null;
    }

    internal void MoveTo(Point origin)
    {
        _plan.ClockX=Math.Clamp((origin.X-_travel.X)/_travel.Width,0,1);
        _plan.ClockY=Math.Clamp((origin.Y-_travel.Y)/_travel.Height,0,1);
        Place();
        _changed?.Invoke();
    }

    private void EnableDrag()
    {
        _handle.Focusable=true;
        _handle.Cursor=Cursors.SizeAll;
        _handle.ToolTip=Sk.Tr("拖动或用方向键移动时钟","Drag or use arrow keys to move the clock");
        AutomationProperties.SetName(_handle,_handle.ToolTip.ToString());
        Vector grab=default;
        TouchDevice? finger=null;
        // Express both points in the stable logical canvas, including when a Viewbox scales the preview.
        _handle.MouseLeftButtonDown+=(_,e)=>{
            e.Handled=true;
            if(finger!=null || !_handle.CaptureMouse())return;
            _handle.Focus();
            grab=e.GetPosition(this)-Bounds.TopLeft;
        };
        _handle.MouseMove+=(_,e)=>{
            if(_handle.IsMouseCaptured && e.LeftButton==MouseButtonState.Pressed)
                MoveTo(e.GetPosition(this)-grab);
        };
        _handle.MouseLeftButtonUp+=(_,e)=>{
            e.Handled=true;
            if(!_handle.IsMouseCaptured)return;
            MoveTo(e.GetPosition(this)-grab);
            _handle.ReleaseMouseCapture();
        };
        _handle.TouchDown+=(_,e)=>{
            e.Handled=true;
            if(finger!=null || _handle.IsMouseCaptured || !_handle.CaptureTouch(e.TouchDevice))return;
            finger=e.TouchDevice;
            grab=e.GetTouchPoint(this).Position-Bounds.TopLeft;
        };
        _handle.TouchMove+=(_,e)=>{
            e.Handled=true;
            if(e.TouchDevice==finger)MoveTo(e.GetTouchPoint(this).Position-grab);
        };
        _handle.TouchUp+=(_,e)=>{
            e.Handled=true;
            if(e.TouchDevice!=finger)return;
            MoveTo(e.GetTouchPoint(this).Position-grab);
            _handle.ReleaseTouchCapture(e.TouchDevice);
        };
        _handle.LostTouchCapture+=(_,e)=>{if(e.TouchDevice==finger)finger=null;};
        _handle.KeyDown+=(_,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.None)return;
            var step=e.Key switch
            {
                Key.Left=>new Vector(-1,0),Key.Right=>new Vector(1,0),
                Key.Up=>new Vector(0,-1),Key.Down=>new Vector(0,1),_=>default
            };
            if(step.LengthSquared==0)return;
            e.Handled=true;
            MoveTo(Bounds.TopLeft+step*5);
        };
    }
}
