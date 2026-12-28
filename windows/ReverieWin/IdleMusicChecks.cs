#if CALIBRATION
using System.IO;
using System.Windows.Media;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    internal void CheckMusicRest()
    {
        if (!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("Music idle checks require an unused calibration profile");
        var plan = AppSettings.Ambient = new AmbientPlan
        {
            Enabled = true, Windowed = true, Order = [AmbientPlan.Clock, AmbientPlan.Music],
            Seconds = new() { [AmbientPlan.Music] = 10 }
        };
        int count=0;
        void Verify(bool value, string name)
        {
            if (!value) throw new InvalidOperationException("Music rest failed at " + name);
            count++;
        }
        Width = 1920;
        Height = 462;
        _studioFixture = true;
        ApplyTheme();
        InitBoard();
        SwitchPage(StartPage(1));
        bool Clean() => _boardPage?.Id == plan.IdleTarget && (_ambientTime != null)==(plan.IdleTarget==AmbientPlan.Clock) &&
            _ambientShade?.Background is SolidColorBrush b && b.Color.A == 0 &&
            _ambientAlbum?.Source == null;
        Verify(Clean() && WantsMusic,"cold start without a player");
        Verify(_boardLayout?.Pages.Count == 2 && _boardLayout.Pages[0].Id == AmbientPlan.Clock &&
            _boardLayout.Pages[1].OnlyMusic,"keep clock and player");
        Verify(HoverTabs.Children.Count==2 && _ambientTime!=null,"no extra idle wallpaper tab");
        SwitchPage(1);
        SwitchPage(2);
        Verify(_page==0 && Clean(),"forward swipe after Music returns to clock");
        SwitchPage(-1);
        Verify(_page==1 && _boardPage?.OnlyMusic==true,"backward swipe returns to Music");
        SwitchPage(0);
        _playing = true;
        FollowMusic(true,100);
        Verify(_boardPage?.OnlyMusic==true,"play");
        _playing = false;
        FollowMusic(true,200);
        FollowMusic(true,5199);
        Verify(_boardPage?.OnlyMusic==true,"brief pause");
        _playing = true;
        FollowMusic(true,5200);
        _playing = false;
        FollowMusic(true,5300);
        FollowMusic(true,10300);
        Verify(Clean(),"long pause");
        Verify(plan.Order.SequenceEqual(new[]{AmbientPlan.Clock,AmbientPlan.Music}),"preserve saved order");
        _dwell=0;
        for(int i=0;i<9;i++) AmbientTick();
        Verify(Clean(),"keep configured dwell");
        AmbientTick();
        Verify(_boardPage?.Id==AmbientPlan.Clock,"rotate to clock");
        _pinned=true;
        _playing=true;
        FollowMusic(true,11000);
        Verify(_boardPage?.Id==AmbientPlan.Clock,"respect pin");
        _pinned=false;
        SwitchPage(1);
        _playing=false;
        FollowMusic(false,12000);
        Verify(Clean(),"stopped player");
        _studioFixture=false;
        SwitchPage(1);
        FollowMusic(false,12500);
        Verify(_boardPage?.OnlyMusic==true && _boardVisible && ShowIdlePlayer(_boardPage) &&
            Descendants(_boardLayer!).OfType<System.Windows.Controls.TextBlock>()
                .Any(t=>t.Text==Sk.Tr("未在播放","Nothing playing")), "manual idle player without duplicate clock");
        Verify(Descendants(_boardLayer!).OfType<System.Windows.Controls.Border>()
            .Count(b=>b.Cursor==System.Windows.Input.Cursors.Hand && b.IsEnabled && b.Opacity>.8)>=3,
            "player commands available even when not connected");
        Verify(MusicLauncher.Choose(null,["unknown"])==null &&
            !MusicLauncher.Start(@"C:\not-a-player.exe"), "no launch for unknown or unselected sources");
        const string netease="com.netease.163music", spotify="com.spotify.client", qq="com.tencent.QQMusicMac";
        Verify(MusicLauncher.SelectPlayer(null,[],_=>false,_=>true)==netease,"cold launch prefers NetEase");
        Verify(MusicLauncher.SelectPlayer(spotify,[],k=>k==netease,_=>true)==spotify,"reopen last player");
        Verify(MusicLauncher.SelectPlayer(netease,[qq],k=>k==netease,k=>k==qq)==qq,"respect enabled players");
        Verify(MusicLauncher.SelectPlayer(null,[],k=>k==spotify,_=>true)==spotify,"use running player");
        Verify(MusicLauncher.SelectPlayer(null,[qq],_=>false,k=>k==netease)==null,"no unrelated app fallback");
        Verify(MusicLauncher.StoreId("1F8B0F94.122165AE053F_j2p0p5q0044a6!App")==netease,
            "recognize registered Store player");
        _studioFixture=true;
        plan.Order=[AmbientPlan.Music, AmbientPlan.Clock, AmbientPlan.Wall];
        SwitchPage(StartPage(0));
        Verify(Clean(),"start on wallpaper if music is first");
        _playing=true;
        FollowMusic(true,13000);
        Verify(_boardPage?.OnlyMusic==true && _boardLayout?.Pages.Count==3,"independent wallpaper while playing");
        _playing=false;
        FollowMusic(false,14000);
        Verify(Clean() && _boardLayout?.Pages.Count==3 && _boardLayout.Pages.Count(p=>p.Id==AmbientPlan.Wall)==1 &&
            _boardLayout.Pages[0].OnlyMusic,"one wallpaper and permanent player");
        Verify(AmbientPlan.Advance(_boardLayout!.Pages,2,false)==1,"only auto-rotation skips idle music");
        _playing=true;
        FollowMusic(true,15000);
        SwitchPage(1);
        _playing=false;
        FollowMusic(false,16000);
        Verify(_boardPage?.Id==AmbientPlan.Clock && _page==1,"stay on unrelated page");
        plan.Auto=false;
        _playing=true;
        FollowMusic(true,17000);
        Verify(_page==0 && _boardPage?.OnlyMusic==true,"start follows music with rotation off");
        SwitchPage(1);
        FollowMusic(true,17200);
        Verify(_page==1,"ongoing playback respects manual navigation");
        _playing=false;
        FollowMusic(true,18000);
        _playing=true;
        FollowMusic(true,19000);
        Verify(_page==0,"resume returns from manual page");
        plan.Order.Remove(AmbientPlan.Wall);
        var pages = _boardSettings!.DisplayLayout(_boardCanvas.Profile).Pages;
        plan.IdleWallpaper=false;
        Verify(!plan.EnsureIdleWallpaper(pages) && pages[0].OnlyMusic,"opt out");
        plan.IdleWallpaper=true;
        plan.Enabled=false;
        Verify(!plan.EnsureIdleWallpaper(pages),"classic");
        plan.Enabled=true;
        pages[0].Widgets.Add(new BoardWidget { Kind=WidgetKind.clock });
        Verify(!plan.EnsureIdleWallpaper(pages),"mixed widgets");
        plan.Source="engine";
        plan.FileName=@"C:\AmbientFixture\deepseek.mp4";
        plan.Style="behind";
        plan.Order=[AmbientPlan.Clock,AmbientPlan.Music,"dsh-meter","coo-ledger","original-quota","original-cost"];
        var videoPages=PanelLayout(_boardSettings!).Pages;
        Verify(plan.IdleTarget==AmbientPlan.Clock && videoPages[0].Id==AmbientPlan.Clock &&
            videoPages[1].OnlyMusic && videoPages.All(p=>p.Id!=AmbientPlan.Wall),"no synthetic third page for workshop video");
        plan.Style="classic";
        plan.FileName=@"C:\AmbientFixture\scene.pkg";
        plan.Order=[AmbientPlan.Music,AmbientPlan.Clock];
        pages=_boardSettings!.DisplayLayout(_boardCanvas.Profile).Pages;
        Verify(plan.CanRestOnWallpaper && plan.IdleTarget==AmbientPlan.Clock &&
            !plan.EnsureIdleWallpaper(pages) && pages.Count==2, "one clock over the live scene at rest");
        plan.SelectWallpaper(WallpaperPages.Both);
        Verify(plan.IdleTarget==AmbientPlan.Wall && plan.ClockOverWallpaper, "two scene modes rest on pure wallpaper");
        plan.Source="lake";
        plan.FileName="";
        plan.Style="behind";
        plan.Auto=true;
        plan.IncludeUsage=true;
        plan.Order=[AmbientPlan.Wall,AmbientPlan.Music,AmbientPlan.Clock,"dsh-meter","coo-ledger","original-quota","original-cost"];
        plan.Seconds.Clear();
        _playing=false;
        _musicWasPlaying=false;
        _priorityPlaying=false;
        SwitchPage(StartPage(2));
        _manualUntil=DateTime.MinValue;
        Verify(_boardLayout!.Pages.Count==7 && Clean(),"seven pages start at idle wallpaper");
        _playing=true;
        FollowMusic(true,20000);
        Verify(_page==1,"resume at Music in seven-page layout");
        _playing=false;
        FollowMusic(true,21000);
        FollowMusic(true,26000);
        Verify(Clean(),"pause returns to wallpaper");
        for(int i=0;i<610;i++)AmbientTick();
        Verify(Clean() && _dwell==0,"hold beyond 30-second wallpaper dwell");
        SwitchPage(2);
        _manualUntil=DateTime.MinValue;
        for(int i=1;i<plan.Stay(AmbientPlan.Clock);i++)AmbientTick();
        Verify(_page==2,"manual clock keeps its dwell");
        AmbientTick();
        Verify(Clean(),"manual visit returns directly to wallpaper");
        plan.IdleWallpaper=false;
        for(int i=0;i<30;i++)AmbientTick();
        Verify(_page==2,"opt out resumes rotation and skips paused music");
        plan.IdleWallpaper=true;
        plan.Auto=false;
        for(int i=0;i<90;i++)AmbientTick();
        Verify(_page==2,"manual mode never times out");
        plan.Auto=true;
        plan.Order.Remove(AmbientPlan.Wall);
        SwitchPage(StartPage(2));
        _manualUntil=DateTime.MinValue;
        for(int i=0;i<610;i++)AmbientTick();
        Verify(Clean() && _boardPage?.Id==AmbientPlan.Clock,"wallpaper clock stays without extra page");
        plan.Order=[AmbientPlan.Clock,AmbientPlan.Wall];
        SwitchPage(StartPage(0));
        _manualUntil=DateTime.MinValue;
        for(int i=0;i<15;i++)AmbientTick();
        Verify(_boardPage?.Id==AmbientPlan.Wall,"no music in schedule, ordinary rotation stays enabled");
        Console.WriteLine($"Music idle checks: {count} passed");
    }
}
#endif
