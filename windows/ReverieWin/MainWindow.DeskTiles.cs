using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ReverieWin.Services;
using Hue = (System.Windows.Media.Color A, System.Windows.Media.Color B);
using Tier = ReverieWin.Services.MacUI.TierKind;
namespace ReverieWin;

public partial class MainWindow
{
    private record Deadline(string Name, string Key, string Period, DateTime At, double? Minutes);

    // BoardDeskWidgets.ResetRow.rows deduplicates before its stable date sort.
    private static IEnumerable<Deadline> Upcoming(IEnumerable<UsageGroup> groups, DateTime now)
    {
        var rows = new List<Deadline>();
        foreach(var g in groups)
        foreach(var c in g.Cards)
        {
            if(c.ResetsAt is not DateTime at || at<=now ||
                rows.Any(d=>d.Key==g.Key && Math.Abs((d.At-at).TotalSeconds)<120))continue;
            rows.Add(new(g.Title,g.Key,c.Title,at,c.Kind==QuotaValueKind.Percent?c.WindowMinutes:null));
        }
        return rows.OrderBy(d=>d.At);
    }

    private FrameworkElement NewDeskWidget(BoardWidget widget,double w,double h,Palette palette)
    {
        bool demo=_studioFixture;
        var kind=widget.Kind;
        bool interactive=!demo || _simulator;
        var tile=new DeskTile(widget,palette,(FontFamily)FindResource("UsageFont")) {Width=w,Height=h};
        FocusSession? session=null;
        if(interactive && kind==WidgetKind.focusTimer && !_deskTimers.TryGetValue(widget.Id,out session))
            _deskTimers[widget.Id]=session=new FocusSession();
        long last=-1;
        void Tick()
        {
            var now=DateTime.Now;
            long stamp=now.Ticks/(kind==WidgetKind.monthCalendar ? TimeSpan.TicksPerDay :
                kind==WidgetKind.resetCountdown ? TimeSpan.TicksPerMinute : TimeSpan.TicksPerSecond);
            if(last==stamp)return;
            last=stamp;
            tile.Now=now;
            switch(kind)
            {
                case WidgetKind.systemStatus:
                    tile.Machine=demo ? DeskTile.SampleMachine : MachinePulse.Current;
                    break;
                case WidgetKind.performance:
                    tile.Machine=demo ? DeskTile.SamplePerformance : MachinePulse.Current;
                    break;
                case WidgetKind.weather:
                    if(demo)tile.Weather=DeskTile.Example(now);
                    else
                    {
                        var city=AppSettings.Daily.City;
                        (tile.Weather,bool busy)=DayWeather.Read(city);
                        tile.Message=city.Length==0?Sk.Tr("在日常设置选择城市","Set a city in Daily"):
                            busy?Sk.Tr("正在查询","Loading"):Sk.Tr("天气暂不可用","Weather unavailable");
                    }
                    break;
                case WidgetKind.resetCountdown:
                    tile.Rows=demo ? DeskTile.Examples(now) : !AppSettings.UsageEnabled ? [] :
                        Upcoming(_allGroups,now).Take(8).ToArray();
                    break;
                case WidgetKind.focusTimer:
                    tile.Minutes=interactive?_deskMinutes.GetValueOrDefault(widget.Id,AppSettings.Daily.FocusMinutes):25;
                    tile.Remaining=session?.Remaining(tile.Minutes,Environment.TickCount64)??TimeSpan.FromMinutes(tile.Minutes);
                    tile.Running=session?.Running==true;
                    tile.CanPick=session?.Started!=true || tile.Remaining==TimeSpan.Zero;
                    break;
            }
            tile.InvalidateVisual();
        }
        Tick();
        if(interactive)_boardTickers.Add(Tick);
        if(interactive && kind==WidgetKind.focusTimer)
        {
            tile.Cursor=Cursors.Hand;
            tile.ToolTip=Sk.Tr("点按开始或暂停，右键重置","Click to play or pause, right-click to reset");
            void Change(bool reset)
            {
                if(reset)session!.Reset();
                else session!.Toggle(tile.Minutes,Environment.TickCount64);
                last=-1;
                Tick();
            }
            tile.MouseLeftButtonDown+=(_,e)=>{
                e.Handled=true;
                var pos=e.GetPosition(tile);
                if(tile.Choices.Contains(pos))
                {
                    if(!tile.CanPick)return;
                    int i=(int)((pos.X-tile.Choices.X)/tile.Choices.Width*DeskTile.Durations.Length);
                    _deskMinutes[widget.Id]=DeskTile.Durations[Math.Clamp(i,0,DeskTile.Durations.Length-1)];
                    Change(true);
                }
                else if(tile.ResetArea.Contains(pos))Change(true);
                else if(tile.PlayArea.Contains(pos))Change(false);
            };
            tile.MouseRightButtonDown+=(_,e)=>{e.Handled=true;Change(true);};
            tile.Focusable=true;
            tile.KeyDown+=(_,e)=>{
                if(e.Key is Key.Space or Key.Enter or Key.R){e.Handled=true;if(!e.IsRepeat)Change(e.Key==Key.R);}
            };
        }
        return tile;
    }

    // The same WPF drawing is used in a live panel, layout studio, and offline previews.
    private sealed class DeskTile(BoardWidget widget,Palette p,FontFamily font): FrameworkElement
    {
        internal static readonly MachineReading SampleMachine=new(23,28,61,null,1258291,88064,47,60,null,48,58,418);
        internal static readonly MachineReading SamplePerformance=new(Cpu:24,Gpu:36,Memory:52,Temperature:47,Fps:60,RamGb:32);
        internal static DayWeather.Forecast Example(DateTime date) =>
            new(Sk.Tr("海边","Coast"),24,[27,28,24,25,26],date,26,64,10,[20,20,19,18,18],3,date);
        internal static Deadline[] Examples(DateTime now)=>[
            new("Gemini","antigravity","",now.AddMinutes(130),300),
            new("Claude","claude",Sk.Tr("每周","Weekly"),now.AddHours(51),10080),
            new("Gemini","antigravity",Sk.Tr("每周","Weekly"),now.AddHours(67),10080),
            new("GPT","codex",Sk.Tr("每周","Weekly"),now.AddHours(87),10080)];
        internal DateTime Now=DateTime.Now;
        internal MachineReading Machine=SampleMachine;
        internal Deadline[] Rows=[];
        internal DayWeather.Forecast? Weather;
        internal string Message="";
        internal int Minutes=25;
        internal TimeSpan Remaining=TimeSpan.FromMinutes(25);
        internal bool Running;
        internal bool CanPick=true;
        internal static readonly int[] Durations=MacUI.Durations;
        internal Rect ResetArea=Rect.Empty,PlayArea=Rect.Empty,Choices=Rect.Empty;
        private double w,h,ratio;
        private MacUI.DeskFit fit;
#if CALIBRATION
        internal HashSet<string>? LabelsForCheck;
#endif
        private Hue Purple=>p.IsLight?MacUI.PurpleLight:MacUI.PurpleDark;
        private static SolidColorBrush Ink(Color c,double alpha=1)=>new(c){Opacity=alpha};
        private static Brush Fill(Hue hue,double opacity=1)=>new LinearGradientBrush(hue.B,hue.A,90){Opacity=opacity};
        private DrawingContext dc=null!;
        private FormattedText Run(string s,double size,Brush brush,bool bold)=>
            new(s,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                new Typeface(font,FontStyles.Normal,bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal),
                size,brush,ratio);
        private double WidthOf(string s,double size)=>Run(s,size,Brushes.Black,true).Width;
        private double Text(string s,double x,double y,double size,double room,Color? fg=null,double align=0,bool bold=true,Hue? number=null)
        {
            if(room<=0 || size<1 || string.IsNullOrEmpty(s))return 0;
            var t=Run(s,size,number is {} hue?NumberBrush(hue.A,hue.B,p.IsLight):Ink(fg??p.Text),bold);
            if(t.Width>room)
            {
                t.SetFontSize(Math.Max(1,size*Math.Max(.60,.99*room/t.Width)));
                t.MaxTextWidth=Math.Max(1,room);
                t.MaxLineCount=1;
                t.Trimming=TextTrimming.CharacterEllipsis;
            }
            dc.DrawText(t,new(x-t.Width*align,y-t.Height*.5));
#if CALIBRATION
            LabelsForCheck?.Add(s);
#endif
            return Math.Min(room,t.Width);
        }
        // Components.ColorBadge and GlowBar. Layering the falloff avoids a bitmap
        // effect surface for every short progress bar in a live panel.
        private void Glow(Rect rect,double radius,Color c,double alpha)
        {
            for(int i=12;i>=1;i--)
            {
                double spread=i*1.45;
                dc.DrawRoundedRectangle(Ink(c,alpha*Math.Exp(-spread*spread/128)*.092),null,Rect.Inflate(rect,spread,spread),radius+spread,radius+spread);
            }
        }
        private void Header(string title,string badge,Hue hue,double reserve=0)
        {
            if(!Show)return;
            double room=w-reserve, pill=WidthOf(badge,MacUI.PlanBadge)+24;
            double size=MacUI.Provider;
            bool fits=badge.Length>0 && WidthOf(title,size)+12+pill<=room;
            if(!fits && badge.Length>0 && WidthOf(title,MacUI.Name)+12+pill<=room){size=MacUI.Name;fits=true;}
            double x=Text(title,0,Head/2,size,room)+12;
            if(!fits)return;
            var b=new Rect(x,Head/2-15,pill,30);
            Glow(b,15,hue.A,.35);
            dc.DrawRoundedRectangle(new LinearGradientBrush(hue.B,hue.A,45),null,b,15,15);
            Text(badge,x+pill/2,Head/2,MacUI.PlanBadge,pill-20,Color.FromRgb(17,17,20),.5);
        }
        private void Meter(double bottom,double? fraction,Hue hue)
        {
            double height=fit.Bar,r=height/2;
            dc.DrawRoundedRectangle(Ink(p.Ink,.10*p.InkScale),null,new(0,bottom-height,w,height),r,r);
            if(fraction is not double value)return;
            var rect=new Rect(0,bottom-height,Math.Max(height,Math.Clamp(value,0,1)*w),height);
            Glow(rect,r,hue.A,.45);
            dc.DrawRoundedRectangle(new LinearGradientBrush(hue.A,hue.B,0),null,rect,r,r);
        }
        private void Foot(string label,string shortLabel,string val,string right,string brief,double fraction,Hue hue)
        {
            double fs=MacUI.Meta, y=h-fit.Foot+15;
            double used=WidthOf(val,fs)+8;
            if(WidthOf(label,fs)+used+8+WidthOf(right,fs)>w)label=shortLabel;
            if(WidthOf(label,fs)+used+8+WidthOf(right,fs)>w)right=brief;
            double x=Text(label,0,y,fs,w-used)+8;
            x+=Text(val,x,y,fs,w-x,number:hue);
            if(x+8+WidthOf(right,fs)<=w)Text(right,w,y,fs,w-x-8,p.Text2,1,false);
            Meter(h,fraction,hue);
        }
        private void Ring(double x,double y,double side,double line,double? progress,Hue hue)
        {
            if(side<=line||line<=0)return;
            double radius=(side-line)*.5;
            dc.DrawEllipse(null,new Pen(Ink(hue.A,p.IsLight?MacUI.TrackLight:MacUI.TrackDark),line),new(x,y),radius,radius);
            if(progress is not double value)return;
            double fraction=Math.Clamp(value,.001,1);
            dc.PushTransform(new TranslateTransform(x-side/2,y-side/2));
            var arc=new PathGeometry([ArcFigure(new Point(side/2,side/2),radius,-90,359.9*fraction)]);
            void Stroke(Brush brush,double width)=>dc.DrawGeometry(null,new Pen(brush,width)
                {StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},arc);
            for(int i=12;i>=1;i--)Stroke(Ink(hue.A,.035*Math.Exp(-i*i/54)),line+3.5*i);
            Stroke(QuotaSweep.Brush(hue.A,hue.B,fraction,side),line);
            dc.Pop();
            double a=fraction*Math.Tau;
            var dot=new Point(x+radius*Math.Sin(a),y-radius*Math.Cos(a));
            for(int i=3;i>=1;i--)dc.DrawEllipse(Ink(Colors.Black,p.IsLight?.035:.09),null,dot,line*.5+i*2,line*.5+i*2);
            dc.DrawEllipse(Ink(hue.B),null,dot,line*.5,line*.5);
        }
        private string Heading(string fallback)=>string.IsNullOrWhiteSpace(widget.Config.CustomTitle)?fallback:widget.Config.CustomTitle;
        private bool Show=>widget.Config.ShowTitle && fit.Tier!=Tier.narrow &&
            !(fit.Thin && (fit.Tier==Tier.small || widget.Kind is WidgetKind.resetCountdown or WidgetKind.focusTimer));
        private double Head=>Show?MacUI.Head:0;

        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);
            dc=drawingContext;
            ratio=VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var box=new Rect(RenderSize);
            dc.DrawRectangle(Brushes.Transparent,null,box);
            fit=new(ActualWidth,ActualHeight);
            double pad=fit.Pad;
            w=ActualWidth-pad*2;h=ActualHeight-pad*2;
            if(w<12||h<12){dc=null!;return;}
            dc.PushClip(new RectangleGeometry(box));
            dc.PushTransform(new TranslateTransform(pad,pad));
            switch(widget.Kind)
            {
                case WidgetKind.systemStatus: SystemCard();break;
                case WidgetKind.performance: PerformanceCard();break;
                case WidgetKind.monthCalendar: Calendar();break;
                case WidgetKind.weather: Forecast();break;
                case WidgetKind.focusTimer: FocusCard(pad);break;
                case WidgetKind.resetCountdown: Resets();break;
            }
            dc.Pop();dc.Pop();
            dc=null!;
        }

        private void Calendar()
        {
            int count=DateTime.DaysInMonth(Now.Year,Now.Month),first=(int)new DateTime(Now.Year,Now.Month,1).DayOfWeek;
            double d=(Now.Day-1+Now.TimeOfDay.TotalDays)/count;
            var culture=CultureInfo.GetCultureInfo(Sk.Tr("zh-CN","en-US"));
            string month=Now.ToString(Sk.Tr("M月","MMM"),culture),weekday=Now.ToString("ddd",culture);
            var hue=MacUI.Orange;
            Header(Heading(month),weekday,hue);
            int left=count-Now.Day;
            bool foot=fit.Tier!=Tier.narrow && (fit.Full || !fit.Thin && fit.Height<290);
            if(foot)Foot(Sk.Tr("本月已过","Month elapsed"),Sk.Tr("已过","Past"),$"{d*100:0}%",
                left==0?Sk.Tr("最后一天","Last day"):Sk.Tr($"还剩 {left} 天",$"{left}d left"),
                Sk.Tr($"剩 {left} 天",$"{left}d"),d,hue);
            double end=h-(foot?fit.Foot:0);
            if(fit.Tier==Tier.narrow || fit.Tier==Tier.small || fit.Tier==Tier.tall && fit.Width<290)
            {
                if(!Show)Text(month+" "+weekday,0,15,MacUI.Meta,w);
                Text(Now.Day.ToString(),0,(Math.Max(Head,30)+end)/2,Math.Min(fit.Hero,end-30),w,number:hue);
                return;
            }
            bool strip=fit.Tier==Tier.medium;
            double start=Head+(fit.Full?12:strip?0:8);
            if(fit.Full)end-=12;
            double inset=fit.Tier==Tier.large?244:0;
            if(inset>0)
            {
                Text(Now.Day.ToString(),100,(start+end)/2-18,150,200,align:.5,number:hue);
                Text(weekday,100,(start+end)/2+76,MacUI.RailLabel,200,p.Text2,.5,false);
            }
            double cw=(w-inset)/7;
            int rows=strip?1:(first+count+6)/7;
            double pitch=(end-start-30)/rows,box=Math.Min(50,Math.Min(cw,pitch));
            if(box<4)return;
            double fs=Math.Min(28,Math.Max(MacUI.Min,box*.58));
            int todayIndex=first+Now.Day-1;
            var days=Sk.Tr("日一二三四五六","SMTWTFS");
            for(int i=0;i<7;i++)Text(days[i].ToString(),inset+cw*(i+.5),start+15,MacUI.Meta,cw,i==todayIndex%7?p.Text:p.Text3,.5,i==todayIndex%7);
            for(int i=0;i<count;i++)
            {
                int index=i+first;
                if(strip && index/7!=todayIndex/7)continue;
                double x=inset+cw*(index%7+.5),y=start+30+pitch*(.5+(strip?0:index/7));
                bool today=index==todayIndex;
                if(today){
                    Glow(new Rect(x-box/2,y-box/2,box,box),box/2,hue.A,.45);
                    dc.DrawEllipse(new LinearGradientBrush(hue.B,hue.A,45),null,new(x,y),box/2,box/2);
                }
                Text((i+1).ToString(),x,y,fs,cw,today?Colors.Black:i+1<Now.Day?p.Text3:p.Text,.5,today);
            }
        }
        private void Resets()
        {
            Header(Heading(WidgetKinds.Title(widget.Kind)),"",Purple);
            if(Rows.Length==0){
                Text(Sk.Tr("没有等着重置的额度","No resets coming up"),0,(Head+h)/2,MacUI.Meta,w,p.Text2);return;
            }
            bool narrow=fit.Tier==Tier.narrow;
            int step=fit.Full&&!narrow?80:narrow?92:fit.Thin?50:56;
            int n=fit.Tier==Tier.small?1:Math.Min(Rows.Length,Math.Max(1,(int)((h-Head)/step)));
            double dy=(h-Head)/n,fs=fit.Full?MacUI.Name:MacUI.Meta;
            for(int i=0;i<n;i++)
            {
                var item=Rows[i];var t=item.At-Now;
                var c=item.Key switch {"codex"=>MacUI.Blue,"claude"=>MacUI.Orange,"antigravity"=>Purple,_=>MacUI.Blue};
                double bottom=Head+(i+1)*dy;
                string left=t.TotalDays>=1?Sk.Tr($"{(int)t.TotalDays} 天",$"{(int)t.TotalDays}d"):
                    t.TotalHours>=1?Sk.Tr($"{(int)t.TotalHours} 小时",$"{(int)t.TotalHours}h"):
                    Sk.Tr($"{(int)Math.Ceiling(t.TotalMinutes)} 分",$"{(int)Math.Ceiling(t.TotalMinutes)}m");
                double y=bottom-fit.Bar-(fit.Full?10:5)-(fit.Tier==Tier.large?19:15);
                double right=Text(left,narrow?0:w,y,fit.Tier==Tier.large?MacUI.RailValue2:fs,narrow?w:w*.43,align:narrow?0:1,number:c);
                double room=narrow?w:w-right-8;
                double pos=Text(item.Name,0,narrow?y-30:y,fs,room,narrow?p.Text2:p.Text);
                if(!narrow && pos+10+WidthOf(item.Period,MacUI.Meta)<=room)
                    Text(item.Period,pos+10,y,MacUI.Meta,room-pos-10,p.Text2,0,false);
                Meter(bottom,item.Minutes is >0?1-t.TotalMinutes/item.Minutes.Value:0,c);
            }
        }
        // Windows performance tile uses the original DeskFit, badges and arcs.
        // Keep it distinct from systemStatus, which has network and disk readings.
        private void PerformanceCard()
        {
            var m=Machine;
            string ram=Sk.Tr("内存","RAM");
            string temp=m.Temperature is >0 and <150 ? $"{m.Temperature:0} °C" : "";
            string fps=m.Fps is >=0 and <=5000 ? $"{m.Fps:0} FPS" : "";
            Header(Heading(WidgetKinds.Title(widget.Kind)),fps,MacUI.Blue);
            double top=Head,body=h-top-fit.Foot;
            static double? Filled(double? n)=>n is >0 and <=100 ? n/100 : null;
            if(w<154 || body<95)
            {
                // A one-column cell is better served by aligned readings than tiny arcs.
                double step=(h-top)/3;
                void Row(int i,string name,double? level,Hue hue)
                {
                    double bottom=top+(i+1)*step;
                    bool bar=step>=48;
                    double y=bottom-(step+(bar?fit.Bar+6:0))/2;
                    double size=Math.Min(MacUI.Name,Math.Min(step*.67,w*.21));
                    Text(name,0,y,size,w*.48);
                    Text(MachinePulse.Percent(level),w,y,size,w*.51,align:1,number:hue);
                    if(bar)Meter(bottom,Filled(level),hue);
                }
                Row(0,"CPU",m.Cpu,MacUI.Blue);
                Row(1,"GPU",m.Gpu,Purple);
                Row(2,ram,m.Memory,MacUI.Teal);
                return;
            }
            double label=fit.Full?MacUI.Name:MacUI.Meta;
            void Dial(double x,double y,double d,double? level,Hue hue)
            {
                Ring(x,y,d,d*.12,Filled(level),hue);
                Text(MachinePulse.Percent(level),x,y,d*.255,d*.72,align:.5,number:hue);
            }
            bool stacked=w<285 && body>=226;
            if(stacked || (w>=330 && body<160))
            {
                double cell=stacked?w:w/2, pitch=stacked?body/2:body;
                double d=Math.Min(pitch-16,Math.Min(cell*.58,MacUI.Gauge));
                for(int i=0;i<2;i++)
                {
                    double left=stacked?0:i*cell, mid=top+pitch*(stacked?i+.5:.5);
                    Dial(left+d/2,mid,d,i==0?m.Cpu:m.Gpu,i==0?MacUI.Blue:Purple);
                    double x=left+d+12,room=cell-d-14;
                    bool degrees=i==1 && temp.Length!=0;
                    Text(i==0?"CPU":"GPU",x,mid-(degrees?14:0),label,room);
                    if(degrees)Text(temp,x,mid+15,MacUI.Meta,room,p.Text2,0,false);
                }
            }
            else
            {
                double d=Math.Min(MacUI.Gauge,Math.Min((w-20)/2,body-label-18));
                double cy=top+(body-label-10)/2, titleY=cy+d/2+label*.5+7;
                Dial(w*.245,cy,d,m.Cpu,MacUI.Blue);
                Dial(w*.755,cy,d,m.Gpu,Purple);
                Text("CPU",w*.245,titleY,label,w*.49,align:.5);
                string gpu=temp.Length>0 && WidthOf("GPU  "+temp,label)<w*.49 ? "GPU  "+temp : "GPU";
                Text(gpu,w*.755,titleY,label,w*.49,align:.5);
            }
            double y=h-fit.Foot+15;
            double used=Text(ram,0,y,MacUI.Meta,w*.48)+8;
            used+=Text(MachinePulse.Percent(m.Memory),used,y,MacUI.Meta,w-used,number:MacUI.Teal);
            string capacity=m.Memory is >=0 and <=100 && m.RamGb is double gb && double.IsFinite(gb) && gb>0
                ? $"{gb*m.Memory/100:0.#} / {gb:0} GB" : "";
            if(capacity.Length>0 && WidthOf(capacity,MacUI.Meta)+used+8<w)
                Text(capacity,w,y,MacUI.Meta,w-used-8,p.Text2,1,false);
            Meter(h,Filled(m.Memory),MacUI.Teal);
        }

        private void SystemCard()
        {
            var m=Machine;
            Header(Heading("Windows"),"x64",MacUI.Blue);
            bool compact=fit.Tier==Tier.small, narrow=fit.Tier==Tier.narrow;
            bool foot=!compact && !(fit.Thin && fit.Tier==Tier.medium);
            if(foot && !narrow)Foot(Sk.Tr("磁盘已用","Disk used"),Sk.Tr("已用","Used"),MachinePulse.Percent(m.Disk),
                m.FreeGb is {} free?Sk.Tr($"还剩 {free:0} GB",$"{free:0} GB free"):"—",m.FreeGb is {} gb?$"{gb:0} GB":"—",(m.Disk??0)/100,MacUI.Blue);
            if(narrow && h<160)
            {
                Text("CPU",w/2,h*.25,MacUI.Meta,w,p.Text2,.5,false);
                Text(MachinePulse.Percent(m.Cpu),w/2,h*.68,MacUI.Name,w,align:.5,number:MacUI.Blue);
                return;
            }
            if(compact||narrow)
            {
                double d=narrow?Math.Min(86,Math.Min(w,(h-80)/2)):Math.Min(96,Math.Min((w-16)/2,h-(fit.Thin?0:Head+12)-38));
                for(int i=0;i<2;i++){
                    var hue=i==0?MacUI.Blue:Purple;
                    var level=i==0?m.Cpu:m.Memory;
                    double x=narrow?w/2:w*(.25+.5*i);
                    double y=narrow?h*(.25+.5*i)-15:(Head+h)/2-19+(fit.Thin?0:6);
                    Ring(x,y,d,Math.Round(d*.13),level/100,hue);
                    Text(level?.ToString("0")??"—",x,y,d>90?34:MacUI.Name,d*.69,align:.5,number:hue);
                    Text(i==0?"CPU":Sk.Tr("内存","RAM"),x,y+d/2+19,MacUI.Meta,narrow?w:w/2,p.Text2,.5,false);
                    if(narrow && d<15)break;
                }
                return;
            }
            bool large=fit.Tier==Tier.large, stack=fit.Tier==Tier.tall&&(fit.Full||fit.Width<330);
            double body=h-Head-(foot?fit.Foot:0);
            string Speed(double? rate)=>MachinePulse.Rate(rate).Replace("/s","");
            int threads=ReferenceEquals(m,SampleMachine)?14:Environment.ProcessorCount;
            var items=new List<(string Label,string Sub,Hue Hue,double? Level)>{
                (Sk.Tr("处理器","CPU"),Sk.Tr($"{threads} 线程",$"{threads} threads"),MacUI.Blue,m.Cpu),
                (Sk.Tr("内存 ","RAM ")+MachinePulse.Percent(m.Memory),m.RamGb is {} ram && m.Memory is {} memory?$"{ram*memory/100:0} / {ram:0} GB":"—",Purple,m.Memory),
                (Sk.Tr("网络","Network"),"↓ "+Speed(m.Download)+"  ↑ "+Speed(m.Upload),MacUI.Green,null)};
            if(m.Battery!=null)items.Add((Sk.Tr("电量 ","Battery ")+MachinePulse.Percent(m.Battery),"",MacUI.Amber,m.Battery));
            double dia=large?MacUI.Gauge:stack?Math.Max(64,Math.Min(232,Math.Min(w,body-items.Count*40-34))):fit.Tier==Tier.tall?150:fit.Thin?68:92;
            dia=Math.Min(dia,Math.Min(w,body));
            int count=items.Count==4?3:2;
            var rings=QuotaLayout.Rings(count);
            double k=dia/(rings.Outer+rings.Line);
            double gap=large?28:24;
            double available=Math.Max(1,w-dia-gap);
            double content=large?Math.Min(available,22+items.Max(item=>Math.Max(WidthOf(item.Label,MacUI.Name),WidthOf(item.Sub,MacUI.Meta)))):available;
            double cx=stack?w/2:(w-content-gap)/2;
            double cy=Head+(stack?dia/2:body/2);
            for(int i=0;i<count;i++){
                int index=i==2?3:i;
                Ring(cx,cy,dia-i*rings.Step*k,rings.Line*k,items[index].Level/100,items[index].Hue);
            }
            Text(m.Cpu?.ToString("0")??"—",cx,cy,Math.Max(MacUI.Min,MacUI.QuotaHero*k*(count>2?.8:1)),dia*.52,align:.5,number:MacUI.Blue);
            double x0=stack?0:cx+dia/2+gap,room=stack?w:content;
            int n=large||stack?items.Count:Math.Min(items.Count,fit.Thin?2:3);
            double pitch=large?(n>3?76:86):stack?(body-dia-18)/n:Math.Min(body/n,fit.Tier==Tier.tall?42:34);
            double top=Head+(stack?dia+18:(body-pitch*n)/2);
            for(int i=0;i<n;i++)
            {
                var item=items[i];var y=top+pitch*(i+.5);
                if(large)
                {
                    dc.DrawRoundedRectangle(new LinearGradientBrush(item.Hue.A,item.Hue.B,90),null,new(x0,y-32,6,64),3,3);
                    Text(item.Label,x0+22,y-15,MacUI.Name,room-22);
                    Text(item.Sub,x0+22,y+15,MacUI.Meta,room-22,p.Text2,0,false);
                }
                else
                {
                    Text(i==0?"CPU":i==1?Sk.Tr("内存","RAM"):i==2?Sk.Tr("网络","Net"):Sk.Tr("电量","Power"),x0,y,MacUI.Meta,room*.43,p.Text2,0,false);
                    Text(i==2?"↓ "+Speed(m.Download):MachinePulse.Percent(item.Level),x0+room,y,MacUI.Meta,room*.56,align:1,number:item.Hue);
                }
            }
        }
        private void FocusCard(double pad)
        {
            int seconds=Math.Max(0,(int)Math.Ceiling(Remaining.TotalSeconds));
            string time=$"{seconds/60:00}:{seconds%60:00}";
            var hue=MacUI.Pink;
            string minutes=Sk.Tr($"{Minutes} 分钟",$"{Minutes} min");
            Header(Heading(Sk.Tr("专注","Focus")),minutes,hue);
            double frac=seconds/(60d*Math.Max(1,Minutes)),dy=h-Head;
            double cx,cy,r,rx=0,ry=0;
            ResetArea=Choices=Rect.Empty;
            void Dial(double x,double y,double side,double line,double size){
                Ring(x,y,side,line,frac,hue);
                Text(time,x,y,size,side-line*2-14,align:.5,number:hue);
            }
            if(fit.Tier==Tier.large)
            {
                double center=Head+(dy-fit.Foot)/2, start=(w-MacUI.Gauge-48-186)/2;
                Dial(start+MacUI.Gauge/2,center,MacUI.Gauge,MacUI.TimerLine,MacUI.BigNumber);
                double right=start+MacUI.Gauge+48;
                Text(seconds==0?Sk.Tr("已完成","Done"):Running?Sk.Tr("专注中","Focusing"):CanPick?Sk.Tr("准备开始","Ready"):Sk.Tr("已暂停","Paused"),
                    right,center-78,MacUI.Name,w-right);
                Text(CanPick||Running?Sk.Tr($"{Now.AddSeconds(seconds):HH:mm} 结束",$"Ends {Now.AddSeconds(seconds):HH:mm}"):minutes,
                     right,center-46,MacUI.Meta,w-right,p.Text2,0,false);
                cx=right+48;cy=center+47;r=48;rx=right+148;ry=cy;
                Choices=new Rect(pad,pad+h-fit.Foot,w,fit.Foot);
                dc.PushOpacity(CanPick?1:.45);
                dc.DrawRoundedRectangle(new LinearGradientBrush(p.CapsuleTop,p.CapsuleBottom,90),null,new(0,h-fit.Foot,w,fit.Foot),fit.Foot/2,fit.Foot/2);
                double width=w/Durations.Length;
                for(int i=0;i<Durations.Length;i++){
                    bool on=Minutes==Durations[i];
                    if(on)dc.DrawRoundedRectangle(Ink(p.Ink,.14*p.InkScale),null,new(i*width+4,h-fit.Foot+4,width-8,fit.Foot-8),22,22);
                    Text(Sk.Tr($"{Durations[i]} 分钟",$"{Durations[i]} min"),width*(i+.5),h-fit.Foot/2,MacUI.Meta,width-12,on?p.Text:p.Text2,.5,on);
                }
                dc.Pop();
            }
            else if(fit.Tier==Tier.tall && (fit.Full||fit.Width<330))
            {
                double side=Math.Min(w,dy-MacUI.TimerGap-MacUI.TimerPlay-MacUI.TimerExtra);
                double top=Head+(dy-side-MacUI.TimerGap-MacUI.TimerPlay+12)/2;
                Dial(w/2,top+side/2,side,MacUI.TimerLine,Math.Min(MacUI.TimerFont,w*MacUI.TimerScale));
                cx=w/2;cy=top+side+MacUI.TimerGap+MacUI.TimerPlay/2;r=MacUI.TimerPlay/2;rx=cx+MacUI.TimerPlay;ry=cy;
            }
            else if(fit.Tier==Tier.tall)
            {
                double side=Math.Min(h-56,fit.Width*.5);
                double start=(w-side-28-MacUI.TimerPlay)/2;
                Dial(start+side/2,Head+dy/2+4,side,26,48);
                cx=w-start-MacUI.TimerPlay/2;cy=Head+dy/2-36;r=MacUI.TimerPlay/2;rx=cx;ry=cy+86;
            }
            else if(fit.Tier==Tier.narrow && h<170){
                r=Math.Min(30,Math.Min(w/2,h*.26));
                cx=w/2;cy=h-r;
                Text(time,w/2,(h-2*r)/2,Math.Min(30,(h-2*r)*.8),w,align:.5,number:hue);
            }
            else if(fit.Tier==Tier.narrow){
                double side=Math.Min(86,w);
                Dial(w/2,h/2-42,side,11,MacUI.Min);
                cx=w/2;cy=h/2+side/2+8;r=MacUI.Hit/2;
            }
            else{
                r=Math.Min(w*.18,(fit.Width<200?60:MacUI.Hit)/2);cx=w-r;cy=Head+dy/2;
                if(fit.Tier==Tier.medium){rx=cx-2*r-8;ry=cy;}
                Text(time,0,cy,fit.Width<200?34:fit.Tier==Tier.small?56:MacUI.QuotaHero,(rx>0?rx:cx)-r-8,number:hue);
            }
            PlayArea=new(pad+cx-r,pad+cy-r,2*r,2*r);
            dc.DrawEllipse(Ink(p.PlayFill),null,new(cx,cy),r,r);
            var icon=Ink(p.IsLight?p.PlayIcon:Color.FromRgb(137,15,50));
            if(Running)
                foreach(var offset in new[]{-.18,.18})dc.DrawRoundedRectangle(icon,null,new(cx+r*(offset-.08),cy-r*.34,r*.16,r*.68),2,2);
            else{
                var play=new StreamGeometry();
                using(var pen=play.Open()){
                    pen.BeginFigure(new(cx-r*.20,cy-r*.32),true,true);
                    pen.LineTo(new(cx+r*.35,cy),true,false);pen.LineTo(new(cx-r*.20,cy+r*.32),true,false);
                }
                dc.DrawGeometry(icon,new Pen(icon,2){LineJoin=PenLineJoin.Round},play);
            }
            if(rx>0){
                Text("↺",rx,ry,36,MacUI.Hit,p.Text3,.5,false);
                ResetArea=new Rect(pad+rx-MacUI.Hit/2,pad+ry-MacUI.Hit/2,MacUI.Hit,MacUI.Hit);
            }
        }
        private void Forecast()
        {
            var f=Weather;
            var hue=MacUI.Teal;
            if(f==null){
                Header(Heading(WidgetKinds.Title(widget.Kind)),"",hue);
                Text(Message,0,(Head+h)/2,MacUI.Meta,w,p.Text2);return;
            }
            string state=f.Code switch {null=>"",0=>Sk.Tr("晴","Clear"),<=3=>Sk.Tr("多云","Cloudy"),<=48=>Sk.Tr("雾","Fog"),
                >=71 and <=77 or 85 or 86=>Sk.Tr("雪","Snow"),>=95=>Sk.Tr("雷雨","Storm"),_=>Sk.Tr("雨","Rain")};
            string temp=$"{f.Celsius:0}°";
            bool large=fit.Tier==Tier.large, small=fit.Tier is Tier.small or Tier.narrow || fit.Thin;
            double number=fit.Full?MacUI.BigNumber:MacUI.RailClock;
            Header(Heading(f.Place),state,hue,large||small?0:WidthOf(temp,number)+8);
            if(small||!Show){
                if(!Show)Text(f.Place,0,14,MacUI.Meta,w,p.Text2);
                Text(temp,0,(Math.Max(Head,24)+h)/2,fit.Hero,w,number:hue);return;
            }
            double rw=large?(fit.Width<640?232:262):w;
            double inset=large?rw+(fit.Width<640?24:36):0;
            double top=Head+(fit.Full?18:8);
            var readings=new List<(string Label,double? N,string Unit)>{
                (Sk.Tr("体感","Feels like"),f.Feels,"°"),(Sk.Tr("湿度","Humidity"),f.Humidity,"%"),
                (Sk.Tr("降水概率","Rain chance"),(f.FirstDay??Now).Date==Now.Date?f.Rain:null,"%")};
            readings.RemoveAll(row=>row.N==null);
            if(large)Text(temp,0,(top+h-readings.Count*40)/2,108,rw,number:hue);
            else Text(temp,w,Head/2,number,w*.45,align:1,number:hue);
            if(fit.Full)
            {
                for(int i=0;i<readings.Count;i++){
                    double y=(large?h-readings.Count*40:top)+40*i+20;var (label,n,unit)=readings[i];
                    dc.DrawRoundedRectangle(Fill(hue,MacUI.Shades[i]),null,new(0,y-13,8,26),4,4);
                    Text(label,22,y,MacUI.CostRow,rw*.64-22,p.Text2,0,false);
                    Text($"{n:0}"+unit,rw,y,MacUI.CostRow,rw*.36,null,1,false);
                }
                if(!large)top+=readings.Count*40+18;
            }
            var highs=f.Highs;var lows=f.Lows;
            int skip=Math.Max(0,(Now.Date-(f.FirstDay??Now).Date).Days);
            if(highs.Length<=skip)return;
            int count=Math.Min(5,highs.Length-skip);
            double min=highs.Skip(skip).Min()-1;
            if(lows!=null)min=lows.Skip(skip).Where(double.IsFinite).DefaultIfEmpty(min).Min();
            double max=highs.Skip(skip).Max(),span=Math.Max(1,max-min);
            bool showLow=fit.Height>=290;
            double col=(w-inset)/count,room=Math.Max(10,h-top-38-(showLow?64:32));
            for(int i=0;i<count;i++)
            {
                int j=i+skip;
                var date=(f.FirstDay??Now).AddDays(j);
                bool today=date.Date==Now.Date;
                double lo=lows!=null&&j<lows.Length&&double.IsFinite(lows[j])?Math.Min(highs[j],lows[j]):min;
                double height=Math.Min(room,Math.Max(18,room*(highs[j]-lo)/span));
                double x=inset+(i+.5)*col,start=top+Math.Min(room-height,room*(max-highs[j])/span)+32;
                var rect=new Rect(x-15,start,30,height);
                if(today)Glow(rect,10,hue.A,.5);
                dc.DrawRoundedRectangle(Fill(hue,today?1:.5),null,rect,10,10);
                Text($"{highs[j]:0}°",x,start-17,MacUI.Meta,col,today?p.Text:p.Text2,.5,today);
                if(showLow&&lows!=null&&j<lows.Length&&double.IsFinite(lows[j]))Text($"{lo:0}°",x,start+height+17,MacUI.Meta,col,p.Text3,.5,false);
                string day=today?Sk.Tr("今天","Today"):date.ToString("ddd",CultureInfo.GetCultureInfo(Sk.Tr("zh-CN","en-US")));
                Text(day,x,h-15,MacUI.Meta,col,today?p.Text:p.Text3,.5,today);
            }
        }
    }
}
