#if CALIBRATION
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;
namespace ReverieWin;

public partial class SettingsWindow
{
    internal FrameworkElement DayScreen()
    {
        _pane=SettingsPane.Daily;
        RebuildAll();
        if(_order.Count!=6 || _order.Contains(SettingsPane.Account) || _order.Contains(SettingsPane.Quota))
            throw new InvalidOperationException("Account panes in everyday mode");
        return Card;
    }
}
public partial class MainWindow
{
    internal void CheckDaily(string folder)
    {
        Directory.CreateDirectory(folder);
        ApplyTheme();
        StudioPlacementChecks.Run();
        _checks+=MachinePulse.Check()+PetPresence.Check();
        var plan=new AmbientPlan{ClockX=0};
        var clock=new AmbientClock(plan,BoardCanvas.FromScreen(1920,462),Colors.White);
        var home=clock.Bounds;
        clock.Avoid([home]);
        Check(!clock.Bounds.IntersectsWith(home) && plan.ClockX==0,"avoid without saving");
        clock.Avoid([]);
        Check(clock.Bounds==home,"return home");
        clock.Avoid([new Rect(0,0,4000,2000)]);
        Check(clock.Bounds==home,"no clear spot");
        Check(!new DayPlan().InspectPetLayer && new DayPlan{InspectPetLayer=true}.Clean().InspectPetLayer,"stage analysis is opt-in");
        var display=new WindowEvictor.WindowRect(343,1440,1920,462);
        Check(WindowEvictor.IsPetStage(display,display) &&
            !WindowEvictor.IsPetStage(new(390,1470,340,410),display),"full stage vs small window");
        // Exercise the same DIB reader for both a flat Electron matte and true alpha.
        var pixels=new int[1920*462];
        {
            var handle=System.Runtime.InteropServices.GCHandle.Alloc(pixels,System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                Rect[] Read()=>WindowEvictor.PetRegions(handle.AddrOfPinnedObject(),1920,462);
                void Fill(int x,int y,int w,int h,int ink=-1)
                {
                    for(int j=y;j<y+h;j++)Array.Fill(pixels,ink,j*1920+x,w);
                }
                Array.Fill(pixels,unchecked((int)0xff000000));
                Check(Read().Length==0,"empty opaque canvas");
                Fill(132,60,328,402);Fill(1480,100,306,362);Fill(950,414,38,38);
                var regions=Read();
                Check(regions.Length==2 && regions[0].Right<regions[1].Left,"two bodies leave centre clear and tiny props ignored");
                var screenClock=new AmbientClock(plan,BoardCanvas.Thumbnail(1920,462),Colors.White);
                var saved=screenClock.Bounds;
                screenClock.Avoid(regions);
                Check(Math.Abs(screenClock.Bounds.X-717.45)<1 && plan.ClockX==0,"clock clears both pets");
                Array.Clear(pixels);
                Fill(600,100,360,296,unchecked((int)0xcc998877));
                screenClock.Avoid(Read());
                Check(screenClock.Bounds!=saved,"return margin prevents edge jitter");
                Array.Clear(pixels);
                Fill(1348,80,357,382,unchecked((int)0xcc998877));
                screenClock.Avoid(Read());
                Check(screenClock.Bounds==saved && plan.ClockX==0,"return after passage on alpha stage");
            }
            finally{handle.Free();}
        }
        var timer=new FocusSession();
        Check(timer.Remaining(1,0).TotalSeconds==60 && !timer.Started,"timer initial");
        timer.Toggle(1,100);timer.Toggle(1,5100);
        Check(timer.Remaining(1,50000).TotalSeconds==55 && !timer.Running,"pause");
        timer.Toggle(1,60000);
        Check(timer.Remaining(1,120000)==TimeSpan.Zero && !timer.Running,"timer expired off-page");
        timer.Toggle(1,120001);Check(timer.Running,"restart");
        timer.Reset();Check(!timer.Started && !timer.Running,"reset");
        var day=new DayPlan{Night=true,Tasks=["", " first ", "second"],IdleMinutes=200,FocusMinutes=0,Photos=[@"\\share\test.png",@"C:\test.mp3"]}.Clean();
        Check(day.Photos.Length==0 && day.Tasks.SequenceEqual(["first","second"]) && day.FocusMinutes==1 && day.IdleMinutes==120,"sanitize");
        var noon=new DateTime(2026,5,1,12,0,0);
        Check(DayPlan.Holiday(noon)!="" && DayPlan.Holiday(noon.AddDays(1))=="","fixed dates");
        Check(ChooseScene(day,noon,false,true,false,false)==(AmbientPlan.Clock,0d,false),"away");
        Check(ChooseScene(day,noon.Date,true,false,false,false)==(DayPlan.Key,.28,false),"night");
        Check(ChooseScene(day,noon,true,false,true,true)==(null,.23,false),"playback");
        day.Quiet=true;
        Check(ChooseScene(day,noon,true,true,true,false)==(null,.48,true),"foreground quiet");
        var weather=DayWeather.Parse("City","""{"current":{"temperature_2m":1.5},"daily":{"temperature_2m_max":[2,3,4]}}""");
        Check(weather.Celsius==1.5 && weather.Highs.SequenceEqual([2d,3d,4d]),"forecast");
        bool invalid=false;
        try{DayWeather.Parse("City","""{"current":{"temperature_2m":123},"daily":{"temperature_2m_max":[2]}}""");}
        catch(InvalidDataException){invalid=true;}
        Check(invalid,"incomplete forecast");
        AppSettings.Ambient=new AmbientPlan{Enabled=true,IncludeUsage=false,Windowed=true,Order=[DayPlan.Key,AmbientPlan.Clock,AmbientPlan.Music]};
        Check(!AppSettings.UsageEnabled,"no accounts");
        foreach(var profile in Enum.GetValues<BoardProfile>())
        {
            var grid=new BoardLayout{Grid=MagneticGrid.Standard(profile),Pages=[DayPlan.Page(profile)]};
            Check(grid.Valid(profile),"Today fits "+profile);
            var pages=new BoardSettings().DisplayLayout(profile).Pages;
            Check(pages.Count==3 && pages[0].Id==DayPlan.Key && !pages.Any(AmbientPlan.IsUsage),"everyday pages "+profile);
        }
        AppSettings.Daily=new DayPlan{Tasks=["PRIVATE"],Photos=[@"C:\PRIVATE.png"],App="PRIVATE",Event="PRIVATE",City="PRIVATE"};
        var board=new BoardSettings();
        var layout=board.LayoutFor(BoardProfile.ultrawide);
        var widget=layout.Pages[0].Widgets[0];
        widget.Config.CustomTitle=widget.Config.PlanBadge="PRIVATE";
        widget.Config.CardTransparency=31;
        board.Save(layout,BoardProfile.ultrawide);
        AppSettings.BoardLayout=board.Code();
        var share=ThemePackage.Capture(true,true);
        var bytes=share.Encode();
        Check(!Encoding.UTF8.GetString(bytes).Contains("PRIVATE"),"shared theme privacy");
        Check(ThemePackage.Decode(bytes)!=null && share.Layout!=null,"portable theme");
        Check(BoardDocument.ParseShareCode(share.Layout!)!.LayoutFor(BoardProfile.ultrawide).Pages[0].Widgets[0].Config.CardTransparency==31,"keep design");
        Check(ThemePackage.Decode(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\"version\": 1","\"version\": 4")))==null,"unknown version");
        Check(ThemePackage.Decode(Encoding.UTF8.GetBytes("{\"url\":\"test\","+Encoding.UTF8.GetString(bytes)[1..]))==null,"extraneous field");
        Check(ThemePackage.Decode(new byte[ThemePackage.Limit+1])==null,"size limit");
        AppSettings.TileTextPercent=110;AppSettings.CardRadius=48;AppSettings.CardShadowPercent=50;
        var undo=ThemePackage.Capture(true);
        Check(share.Commit() && AppSettings.CardRadius==32 && AppSettings.Daily.Event=="PRIVATE","apply");
        Check(undo.Commit(),"undo");
        AppSettings.CardRadius=4;
        AppSettings.Load();
        Check(AppSettings.TileTextPercent==110 && AppSettings.CardRadius==48 && AppSettings.CardShadowPercent==50 && AppSettings.Daily.Event=="PRIVATE" &&
              AppSettings.BoardLayout==undo.Layout && !AppSettings.UsageEnabled,"reload");
        var manual=new BoardSettings();
        var expanded=WindowsPages.DefaultLayout(BoardPreset.auto,BoardProfile.ultrawide);
        var custom=new BoardPage{Source="shared"};
        var card=BoardLayout.Widget(WidgetKind.tasks,0,0,3,2);
        card.Id+="-ffa2c1";
        custom.Widgets.Add(card);
        expanded.Pages.Add(custom);
        manual.Save(expanded,BoardProfile.ultrawide);
        AppSettings.BoardLayout=manual.Code();
        var full=ThemePackage.Capture(true,true);
        Check(ThemePackage.Decode(full.Encode())!=null && full.Layout!.Contains(card.Id),"custom page and manually added tile");
        card.Config.Provider="PRIVATE";
        AppSettings.BoardLayout=manual.Code();
        Check(ThemePackage.Decode(ThemePackage.Capture(true,true).Encode())==null,"unknown provider");
        AppSettings.BoardLayout=new BoardSettings{Preset="allInOne"}.Code();
        Check(ThemePackage.Decode(ThemePackage.Capture(true,true).Encode())!=null,"mixed preset");
        AppSettings.Daily=new DayPlan();
        AppSettings.Theme="pink"; AppSettings.GlowFinish="aurora";AppSettings.BoardLayout=null;
        AppSettings.Daily.AvoidPet=true;
        AppSettings.Daily.InspectPetLayer=true;
        _boardSettings=new BoardSettings();
        AppSettings.Ambient=new AmbientPlan{Enabled=true,Order=[AmbientPlan.Clock,AmbientPlan.Music]};
        SwitchPage(0);
        _watchPetUntil=Environment.TickCount64+120_000;
        SwitchPage(0);
        Check(_watchPetUntil>0 && _displayClock!=null,"same page relayout preserves pet clock preview");
        SwitchPage(1);
        Check(_watchPetUntil==0,"manual page change stops pet clock preview");
        foreach(string language in new[]{"zh","en"})
        {
            AppSettings.Language=language;
            var panel=new SettingsWindow(this).DayScreen();
            panel.Measure(new Size(1160,760));panel.Arrange(new Rect(0,0,1160,760));panel.UpdateLayout();
            var img=new RenderTargetBitmap(1160,760,96,96,PixelFormats.Pbgra32);
            img.Render(panel);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
            using var file=File.Create(Path.Combine(folder,"daily-"+language+".png"));enc.Save(file);
            Check(file.Length>30000,"Daily settings "+language);
        }
        Console.WriteLine($"PASS {_checks} daily, scene and sharing checks");
    }
}
#endif
