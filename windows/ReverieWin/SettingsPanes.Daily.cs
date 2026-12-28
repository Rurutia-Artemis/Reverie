using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ReverieWin.Services;
namespace ReverieWin;

public partial class SettingsWindow
{
    internal DayPlan? DayDraft;
    internal string? DateDraft;
    internal bool DayTasksEdited;
    internal string? DayResult;
}

public sealed partial class SettingsPanes
{
    private FrameworkElement BuildDaily()
    {
        var root=new StackPanel();
        var d=_w.DayDraft??=AppSettings.Daily.Clean();
        _w.DateDraft??=d.Date?.ToString("yyyy-MM-dd")??"";
        StackPanel Group(string heading,string? note=null,FrameworkElement? tools=null)
        {
            var list=new StackPanel();
            var section=_b.Section(heading,note,tools,_b.Group(list));
            if(root.Children.Count>0)section.Margin=new Thickness(0,22,0,0);
            root.Children.Add(section);
            return list;
        }
        void Row(StackPanel group,string name,string hint,FrameworkElement control)
        {
            if(group.Children.Count>0)group.Children.Add(_b.Hairline());
            group.Children.Add(_b.Item(name,hint,trailing:control));
        }
        void Commit()
        {
            var previous=AppSettings.Daily;
            var result=d.Clean();
            if(!_w.DayTasksEdited)result.Tasks=previous.Tasks;
            if(string.IsNullOrWhiteSpace(_w.DateDraft)) result.Date=null;
            else if(DateTime.TryParseExact(_w.DateDraft.Trim(),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))result.Date=date;
            else {MessageBox.Show(_w,L("日期请填成 2027-01-01，或留空。","Use YYYY-MM-DD or leave the date blank."),"Reverie");return;}
            AppSettings.Daily=result;
            if (!AppSettings.TrySave())
            {
                AppSettings.Daily=previous;
                MessageBox.Show(_w,L("未能保存，请检查文件夹写入权限。","Could not save. Check file permissions."),"Reverie");return;
            }
            if(previous.City!=result.City)DayWeather.Clear();
            _w.Host?.DailyChanged(previous.FocusMinutes!=result.FocusMinutes);
            _w.DayDraft=null;_w.DateDraft=null;_w.DayTasksEdited=false;
            _w.DayResult=L("已保存","Saved");
            _w.RebuildAll();
        }
        var actions=_b.HStack(10,_b.Button(L("选择轮播页","Choose pages"),_w.ShowRotation),_b.Button(L("保存日常设置","Save changes"),Commit,SkTone.Primary));
        var daily=Group(L("日常积木","Everyday widgets"),_w.DayResult,actions);
        Row(daily,L("日常页","Today page"),L("在「轮播」勾选日常并应用，或在工作台单独添加积木。","Enable Today in Rotation or add individual widgets in Studio."),
            _b.Text(L("无需账号","No account needed"),13,560,Sk.Brush(T.Text2)));
        Row(daily,L("专注时间","Focus timer"),L("点按计时器开始或暂停，右键重置。","Tap to start or pause. Right-click to reset."),
            _b.Segments([("15 min","15"),("25 min","25"),("45 min","45"),("60 min","60")],d.FocusMinutes.ToString(),s=>{d.FocusMinutes=int.Parse(s);_w.RebuildAll();}));
        Row(daily,L("纪念日","Countdown"),L("日期留空可清除倒计时。","Clear the date to remove the event."),
            _b.HStack(8,_b.Field(L("事件","Event"),d.Event,s=>d.Event=s,width:142),_b.Field("YYYY-MM-DD",_w.DateDraft,s=>_w.DateDraft=s,width:134)));
        Row(daily,L("待办","Tasks"),L("用 / 分隔，最多六项。点按积木完成首项。","Separate up to six tasks with /. Tap to complete the first."),
            _b.Field(L("阅读 / 浇花","Read / Water plants"),string.Join(" / ",d.Tasks),s=>{d.Tasks=s.Split('/');_w.DayTasksEdited=true;},width:304));
        Row(daily,L("天气","Weather"),L("仅填写后向 Open-Meteo 查询城市与天气，每 30 分钟刷新。留空关闭。","Only a city you enter is sent to Open-Meteo. Refreshes every 30 min. Leave blank to disable."),
            _b.Field(L("城市名（可选）","Optional city"),d.City,s=>d.City=s,width:192));
        Row(daily,L("本地相册","Photo album"),L("最多 120 张，每 30 秒切换，文件留在本机。","Up to 120 local images, 30 seconds each."),
            _b.HStack(8,_b.Text(L($"{d.Photos.Length} 张",$"{d.Photos.Length} files"),13),
            _b.Button(L("选择图片","Choose photos"),()=>{
                var pick=new Microsoft.Win32.OpenFileDialog{Multiselect=true,Filter="Images|*.jpg;*.jpeg;*.png;*.bmp"};
                if(pick.ShowDialog(_w)!=true)return;
                d.Photos=pick.FileNames.Take(120).ToArray();_w.RebuildAll();
            }),_b.Button(L("清空","Clear"),()=>{d.Photos=[];_w.RebuildAll();})));
        var scenes=Group(L("智能场景","Smart scenes"),L("固定当前页时暂停自动切换","Pin a page to suspend automatic switching"));
        Row(scenes,L("夜间调暗","Night dimming"),L("23:00 到 07:00 降低面板亮度。原生壁纸窗口保持原样。","Dim the panel from 23:00 to 07:00. External wallpaper windows stay unchanged."),
            _b.Switch(d.Night,v=>d.Night=v));
        Row(scenes,L("空闲时看壁纸","Idle wallpaper"),L("仅切换到已启用的壁纸或时钟页。","Only switches to an enabled wallpaper or clock page."),
            _b.Segments([(L("关","Off"),"0"),("5 min","5"),("15 min","15"),("30 min","30")],d.IdleMinutes.ToString(),s=>{d.IdleMinutes=int.Parse(s);_w.RebuildAll();},true));
        Row(scenes,L("前台应用","Foreground app"),L("选游戏或视频播放器，只匹配程序名，不读取窗口内容。","Pick a game or video player. Only its process name is matched."),
            _b.HStack(8,_b.Button(d.App.Length>0?d.App:L("选择应用","Choose app"),()=>{
                var pick=new Microsoft.Win32.OpenFileDialog{Filter="Application|*.exe"};
                if(pick.ShowDialog(_w)==true){d.App=Path.GetFileNameWithoutExtension(pick.FileName);_w.RebuildAll();}
            }),_b.Button(L("清除","Clear"),()=>{d.App="";_w.RebuildAll();})));
        if(d.App.Length>0)
        {
            var pages=new List<(string,string)>{(L("低干扰 · 调暗并停留","Quiet · dim and hold"),"@quiet")};
            var board=BoardDocument.Restore()??new BoardSettings();
            var visible=board.DisplayLayout(_w.Host?.CurrentProfile??BoardProfile.ultrawide).Pages;
            for(int i=0;i<visible.Count;i++) pages.Add((visible[i].TabTitle(i),AmbientPlan.Key(visible[i])));
            Row(scenes,L("打开时","When active"),L("只跳到当前屏幕已有的页面。","Only an enabled page on this display can be shown."),
                _b.Choice(L("动作","Action"),pages,d.Quiet?"@quiet":d.Target,v=>{d.Quiet=v=="@quiet";if(!d.Quiet)d.Target=v;_w.RebuildAll();},
                    !d.Quiet && !pages.Any(p=>p.Item2==d.Target)?L("请选择页面","Choose page"):null));
        }
        Row(scenes,L("观影应用","Video player"),L("应用在前台时保持当前页并调暗，暂停播放时也生效。","Dim and hold while this app is in front, even when paused."),
            _b.HStack(8,_b.Button(d.QuietApp.Length>0?d.QuietApp:L("选择应用","Choose app"),()=>{
                var pick=new Microsoft.Win32.OpenFileDialog{Filter="Application|*.exe"};
                if(pick.ShowDialog(_w)==true){d.QuietApp=Path.GetFileNameWithoutExtension(pick.FileName);_w.RebuildAll();}
            }),_b.Button(L("清除","Clear"),()=>{d.QuietApp="";_w.RebuildAll();})));
        Row(scenes,L("时钟避让桌宠","Clock avoidance"),L("桌宠挡住壁纸上的大时钟时，时钟暂时让位，离开后复位。","The wallpaper clock moves aside for Coopanion and returns when clear."),
            _b.Switch(d.AvoidPet,v=>{d.AvoidPet=v;_w.RebuildAll();}));
        if(d.AvoidPet)
        {
            Row(scenes,L("识别整屏桌宠","Full-screen pets"),L("仅在时钟页分析 Coopanion 透明层，识别桌宠位置。画面不保存、不上传。","On the clock page, check the Coopanion overlay locally. No images are saved or uploaded."),
                _b.Switch(d.InspectPetLayer,v=>d.InspectPetLayer=v));
            var note=_b.Text("",13,560,Sk.Brush(T.Text2));
            Row(scenes,L("在副屏试看","Try on display"),L("让桌宠走到大时钟前。手动翻页可提前结束。","Let a pet cross the clock. Turn the page to finish early."),
                _b.HStack(8,note,_b.Button(L("试看 2 分钟","Try for 2 min"),()=>{
                    note.Text=!AppSettings.Daily.AvoidPet || AppSettings.Daily.InspectPetLayer!=d.InspectPetLayer
                        ? L("请先保存日常设置","Save changes first")
                        : _w.Host?.WatchPetClock()==true ? L("已切到时钟页","Showing clock")
                        : L("请先在副屏启用时钟页","Enable the clock on the display");
                })));
        }
        if(AppSettings.UsageEnabled)
            Row(scenes,L("桌宠状态联动","Pet presence"),L("需本机状态文件。睡眠时调暗，思考时显示模型色光点。","Requires the local status file. Dim during sleep and show a dot when thinking."),
                _b.Switch(d.Pets,v=>d.Pets=v));
        var save=_b.Button(L("保存日常设置","Save changes"),Commit,SkTone.Primary);
        save.HorizontalAlignment=HorizontalAlignment.Right;
        save.Margin=new Thickness(0,18,0,0);root.Children.Add(save);
        return root;
    }
}
