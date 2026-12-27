using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ReverieWin.Services;
namespace ReverieWin;

public partial class MainWindow
{
    private readonly Dictionary<string,FocusSession> _deskTimers = new();
    private readonly Dictionary<string,int> _deskMinutes = new();

    private FrameworkElement DayWidget(BoardWidget widget,double width,double height,Palette p)
    {
        var k=widget.Kind;
        var day=AppSettings.Daily;
        bool sample=_studioFixture;
        if (k.IsDesk()) return NewDeskWidget(widget,width,height,p);
        if(k==WidgetKind.photos && (sample || day.Photos.Length>0))
        {
            var photos=new AmbientSurface {Width=width,Height=height,Clip=new RectangleGeometry(new Rect(0,0,width,height),30,30)};
            int last=-1;
            void Slide()
            {
                int index=sample?0:(int)(DateTime.UtcNow.Ticks/TimeSpan.TicksPerSecond/30%day.Photos.Length);
                if(index==last)return;
                last=index;
                photos.SetSource(sample?null:day.Photos[index],.5,_theme,false);
            }
            Slide();
            if(!sample && day.Photos.Length>1)_boardTickers.Add(Slide);
            return photos;
        }
        var title=widget.Config.CustomTitle;
        string name=string.IsNullOrWhiteSpace(title)?WidgetKinds.Title(k):title;
        var t=SettingsTheme.For(_theme);
        double pad=Math.Min(30,Math.Min(width,height)*.09);
        double w=Math.Max(1,width-pad*2),h=Math.Max(1,height-pad*2);
        var root=new Grid{Width=width,Height=height,ClipToBounds=true};
        var body=new Grid{Margin=new Thickness(pad)};
        root.Children.Add(body);
        var header=BdText(name,Math.Clamp(Math.Min(h*.16,w*.127),14,32),FontWeights.SemiBold,Sk.Brush(p.Text2),FontFamily);
        header.Visibility=widget.Config.ShowTitle?Visibility.Visible:Visibility.Collapsed;
        header.VerticalAlignment=VerticalAlignment.Top;
        var big=BdText("",Math.Clamp(Math.Min(h*.34,w*.34),16,100),FontWeights.Bold,Sk.Brush(p.Text),FontFamily,false);
        var detail=BdText("",Math.Clamp(Math.Min(h*.15,w*.102),13,32),FontWeights.Medium,Sk.Brush(p.Text2),FontFamily,false);
        var sub=BdText("",Math.Clamp(Math.Min(h*.14,w*.086),12,26),FontWeights.Normal,Sk.Brush(p.Text2),FontFamily,false);
        big.Foreground=Sk.Brush(k is WidgetKind.focusTimer or WidgetKind.countdown ? t.AccentText : p.Text);
        void Row(FrameworkElement text,int index,double fraction)
        {
            body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(fraction,GridUnitType.Star)});
            var box=new Viewbox{Child=text,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,
                Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,MaxWidth=w};
            Grid.SetRow(box,index);body.Children.Add(box);
        }
        Row(header,0,widget.Config.ShowTitle?20:0);
        Row(big,1,42);
        Row(detail,2,21);
        Row(sub,3,17);
        var culture=CultureInfo.GetCultureInfo(Sk.Tr("zh-CN","en-US"));
        long stamp=-1;
        void Refresh()
        {
            var now=DateTime.Now;
            long second=now.Ticks/TimeSpan.TicksPerSecond;
            if(stamp==second)return;
            stamp=second;
            var today=now.Date;
            string op=Sk.Tr("在设置中添加","Add in Settings");
            switch(k)
            {
                case WidgetKind.calendar:
                    header.Text=now.ToString(Sk.Tr("yyyy 年 M 月","MMMM yyyy"),culture);
                    big.Text=now.Day.ToString("00");
                    detail.Text=now.ToString("dddd",culture);
                    sub.Text=DayPlan.Holiday(today) is {Length:>0} holiday?holiday:Sk.Tr($"第 {ISOWeek.GetWeekOfYear(today)} 周",$"Week {ISOWeek.GetWeekOfYear(today)}");
                    break;
                case WidgetKind.countdown:
                    var date=sample?today.AddDays(16):day.Date;
                    int days=(date?.Date-today)?.Days??0;
                    big.Text=date==null?"—":days==0?Sk.Tr("今天","Today"):Sk.Tr($"{Math.Abs(days)} 天",$"{Math.Abs(days)} d");
                    detail.Text=sample?Sk.Tr("周末旅行","Trip"):date==null?op:day.Event;
                    sub.Text=(days<0?Sk.Tr("已过 · ","Since · "):"")+date?.ToString("yyyy.MM.dd");
                    break;
                case WidgetKind.tasks:
                    string[] todos=sample && !_simulator?[Sk.Tr("读完这一章","Finish reading"),Sk.Tr("浇花","Water plants"),Sk.Tr("散步","Take a walk")]:day.Tasks;
                    big.Text=todos.Length==0?op:todos[0];
                    detail.Text=todos.ElementAtOrDefault(1)??"";
                    sub.Text=todos.ElementAtOrDefault(2)??"";
                    if(todos.Length>3)sub.Text+="  +"+(todos.Length-3);
                    header.Text=todos.Length>0?name+"  ·  "+Sk.Tr("点按完成首项","Tap to finish first"):name;
                    if(todos.Length==0 && _simulator)big.Text=Sk.Tr("已完成","All done");
                    break;
                case WidgetKind.performance:
                case WidgetKind.network:
                    var m=sample?null:MachinePulse.Current;
                    if(k==WidgetKind.performance)
                    {
                        header.Text=m?.Fps is double rate ? name+$"   {rate:0} FPS" : name;
                        big.Text="CPU  "+(sample?"24%":MachinePulse.Percent(m?.Cpu));
                        detail.Text="GPU   "+(sample?"36%":MachinePulse.Percent(m?.Gpu))+(m?.Temperature is double temp?$"   {temp:0} °C":"");
                        sub.Text=Sk.Tr("内存","RAM")+"   "+(sample?"52%":MachinePulse.Percent(m?.Memory));
                    }
                    else
                    {
                        big.Text="↓ "+(sample?"5.2 MB/s":MachinePulse.Rate(m?.Download));
                        detail.Text="↑ "+(sample?"68 KB/s":MachinePulse.Rate(m?.Upload));
                        sub.Text=Sk.Tr("电池","Battery")+"   "+(sample?"86%":MachinePulse.Percent(m?.Battery));
                        if(m?.Bluetooth is double bt)sub.Text+="   "+Sk.Tr("蓝牙","BT")+" "+MachinePulse.Percent(bt);
                    }
                    break;
                case WidgetKind.photos: big.Text=op;detail.Text=Sk.Tr("选择本地图片","Select images");break;
            }
        }
        Refresh();
        if(!sample || _simulator)_boardTickers.Add(Refresh);
        if((!sample || _simulator) && k==WidgetKind.tasks)
        {
            root.Background=Brushes.Transparent;
            root.Cursor=Cursors.Hand;
            root.MouseLeftButtonDown+=(_,e)=>{
                e.Handled=true;
                if(day.Tasks.Length>0 && e.ClickCount==1)
                {
                    var old=day.Tasks;
                    day.Tasks=old[1..];
                    if(!AppSettings.TrySave())day.Tasks=old;
                }
                stamp=-1;Refresh();
            };

        }
        return root;
    }
}
