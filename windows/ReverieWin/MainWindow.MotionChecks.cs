#if CALIBRATION
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    // Invoked only on Calibration's offline constructor. No SMTC, app startup,
    // keyboard listeners, audio loopback, real account or user settings.
    internal void CheckMotion()
    {
        static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_,_) => { timer.Stop(); frame.Continue=false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        var lines = LyricDemoLines.ToList();
        Check(LineAt(lines,9.999)==0 && LineAt(lines,10)==1 && LineAt(lines,10.010)==1,"exact LRC boundary");
        Check(LineAt([new(){Time=2},new(){Time=2}],1.9)==-1 &&
              LineAt([new(){Time=2},new(){Time=2}],2)==1,"coincident lines");
        _boardPage = new BoardPage { Role=BoardPageRole.music };
        _boardVisible = true;
        _lyrics = lines;
        _lyricIdx = 1;
        _playing = true;
        _findingLyrics = true;
        AppSettings.Lyrics = true;
        AppSettings.MusicRight = "lyrics";
        _lyrics = null;
        Check(!ShowWaveform,"lookup does not flash a spectrum");
        _findingLyrics = false;
        static List<LrcLine>? Read(string text) => LyricsService.ReadSyncedLines(
            System.Text.Json.JsonSerializer.SerializeToElement(new { lrc = new { lyric = text } }));
        _lyrics = Read("[00:00.00]纯音乐，请欣赏");
        Check(_lyrics == null && ShowWaveform && _spectrum == null && AppSettings.MusicRight == "lyrics",
            "instrumental marker falls back to visual bars without changing audio preferences");
        Check(Read("[00:00]作曲：Example\n[00:01][00:02]纯音乐, 请欣赏。") == null &&
              Read("[00:00]純音樂，請欣賞！") == null, "instrumental notices after credits and repeated stamps");
        _lyrics = Read("[00:00]纯音乐，请欣赏这段文字");
        Check(_lyrics is { Count: 1 } && !ShowWaveform, "a partial marker is a real lyric");
        Check(Read("[00:01]纯音乐，请欣赏\n[00:02]Example") is [{}, {Text:"Example"}],
            "mixed lyrics are not treated as instrumental tracks");
        AppSettings.MusicRight = "spectrum";
        Check(ShowWaveform,"explicit spectrum still wins over lyrics");
        AppSettings.MusicRight = "lyrics";
        _lyrics = lines;
        Check(!ShowWaveform, "the next vocal track returns to scrolling lyrics");
        ShowInTaskbar=false;
        ShowActivated=false;
        Topmost=false;
        Opacity=0;
        Width=640; Height=180;
        var group = new Grid();
        Root.Children.Add(group);
        var label = new TextBlock();
        group.Children.Add(label);
        var lyric = (Grid)MovingLyrics(820,420,lines,
            ()=>Bd2LyricLines(new(),Palette.For("pink"),FontFamily,820,420,false,lines));
        group.Children.Add(lyric);
        Calibration.PrepareOffscreen(this);
        Show();
        try
        {
            Check(!MotionVisible,"calibration still");
            _testMotion=true;
            Check(MotionVisible,"live panel");
            _paintingStudio=true;
            Check(!MotionVisible,"studio still");
            _paintingStudio=false;
            QuietMotion();
            Check(!MotionVisible,"keyboard page change");
            _quietUntil=0;
            UpdateLayout();
            var old = lyric.Children[0];
            _anchorPos = TimeSpan.FromMilliseconds(19830);
            _duration = TimeSpan.FromMinutes(1);
            _anchorUtc = DateTime.UtcNow;
            UpdateLyrics(_anchorPos);
            Check(_lyricCue?.IsEnabled==true,"one-shot armed");
            Pump(340);
            Check(_lyricIdx==2 && !ReferenceEquals(old,lyric.Children[0]) && ReferenceEquals(lyric.Parent,group) &&
                label.Parent==group && _gridLyrics.Count==1,"replace only lyrics on cue");
            _playing=false;
            UpdateLyrics(TimeSpan.FromMilliseconds(29999));
            Check(_lyricCue?.IsEnabled!=true && _lyricIdx==2,"pause holds last line");
            UpdateLyrics(TimeSpan.FromSeconds(5));
            Check(_lyricIdx==0 && !LineLabels(lyric).Any(t=>t.RenderTransform is TransformGroup),"seek snaps directly");
            var image = new Image { Source=StudioCover() };
            group.Children.Add(image);
            _previousCover = new DrawingImage(new DrawingGroup());
            _artBegan = Environment.TickCount64;
            FadeGridArtwork(group,image,false);
            _previousCover = new DrawingImage(new DrawingGroup());
            _artBegan = Environment.TickCount64;
            FadeGridArtwork(group,image,false);
            Check(group.Children.Count==4,"rapid skip retains one previous layer");
            var values = new List<double>();
            MarkChart(label,"test",47,values.Add);
            Pump(1100);
            Check(group.Children.Count==3 && image.Opacity==1 && _previousCover==null,"cover settles and detaches");
            _ambientAlbum=image;
            _previousBand=new DrawingImage(new DrawingGroup());
            _artBegan=Environment.TickCount64;
            FadeGridArtwork(group,image,true);
            Check(group.Children.Count==4,"wallpaper overlap started");
            ResetArtworkTransition();
            Check(group.Children.Count==3 && image.Opacity==1 && _previousBand==null,"changing page removes old album immediately");
            _ambientAlbum=null;
            if (SystemParameters.ClientAreaAnimation)
            {
                Check(values.Any(x=>x>0 && x<47) && values.Last()==47,"entry and final amount");
                values.Clear();
                MarkChart(label,"test",19,values.Add);
                Pump(650);
                Check(values.Any(x=>x>19 && x<47) && values.Last()==19,"transition from actual previous value");
            }
            values.Clear();
            MarkChart(label,"test",19,values.Add);
            Pump(90);
            Check(values.Count==0,"identical values do not replay");
            ExpireArtwork(2400);
            _playing=true;
            ScheduleLyricCue(0,TimeSpan.FromMilliseconds(9860));
            Check(_artTimeout?.IsEnabled==true && _lyricCue?.IsEnabled==true,"work pending at shutdown");
            StopMotion();
            Check(_lyricCue?.IsEnabled!=true && _artTimeout?.IsEnabled!=true && _gridLyrics.Count==0 &&
                _chartValues.Count==0,"no pending timers, callbacks or chart history");
            Console.WriteLine($"PASS motion, one-shot lyrics, rolling amounts, release after crossfade. Full motion {SystemParameters.ClientAreaAnimation}");
        }
        finally
        {
            StopMotion();
            _testMotion=false;
            if (IsVisible) Close();
        }
    }
}
#endif
