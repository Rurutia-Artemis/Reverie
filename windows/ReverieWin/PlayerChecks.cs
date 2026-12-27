#if CALIBRATION
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;
using MediaStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace ReverieWin;

public partial class MainWindow
{
    internal void CheckPlayerStability()
    {
        var gate = new SeekGate();
        var ticket = gate.Next();
        Check(gate.CanSend(ticket,1000,1200),"allow short background seek preparation");
        Check(!gate.CanSend(ticket,1000,3400),"abandon late window capture before mouse-down");
        Check(!gate.CanSend(ticket,1000,999),"reject clock rollback");
        gate.Cancel();
        Check(!gate.CanSend(ticket,1000,1201),"skip invalidates prepared click");
        Check(!gate.BeginPress(ticket),"stale worker cannot press after a skip");
        var pressing = gate.Next();
        Check(gate.BeginPress(pressing),"valid press");
        gate.Cancel();
        var skip = gate.WaitForReleaseAsync();
        Check(!skip.IsCompleted,"skip waits for paired release");
        gate.EndPress();
        Check(skip.GetAwaiter().GetResult(),"release permits skip");

        var pending = new SeekPreview();
        var boundary = new SeekDispatch();
        pending.Begin(TimeSpan.FromSeconds(200));
        pending.Move(51,200);
        pending.Release(1000,boundary);
        boundary.MarkSent(1010);
        pending.Observe(TimeSpan.FromSeconds(50),1120,1100);
        Check(pending.Active && pending.Position.TotalSeconds==51,"old adjacent target generated after newer dispatch");
        pending.Observe(TimeSpan.FromSeconds(50.82),1150,1130);
        Check(!pending.Active,"precise seek tolerates normal pixel rounding");

        var log = new NeteaseElog();
        const string first = "\"playOneTrackInPlayingList\",{\"id\":\"1\",\"name\":\"one\"}";
        const string second = "\"playOneTrackInPlayingList\",{\"id\":\"2\",\"name\":\"two\"}";
        const string oldSeek = "\"setPlayingPosition\",50";
        log.ApplyTestEvent(first,1000);
        log.ApplyTestEvent("\"setPlayingPosition\",51",1300);
        log.ApplyTestEvent(oldSeek,1200);
        Check(log.ReportedSeekUptime==1300 && log.ReportedSeek?.TotalSeconds==51,"late append cannot rewind an acknowledged position");
        log.ApplyTestEvent(second,1500);
        log.ApplyTestEvent(oldSeek,1400);
        Check(log.ReportedSeek is null && log.ReportedSeekUptime is null,"stale seek after next track");
        log.ApplyTestEvent(oldSeek,1600);
        Check(log.ReportedSeekUptime==1600,"new track accepts a new seek");
        log.ApplyTestEvent("\"onPlayEnd handle reason\"",1550);
        log.ApplyTestEvent(first,1400);
        Check(log.ReportedSeekUptime==1600 && log.MatchesTrack("two",""),"delayed end and title cannot clear a newer seek");
        log.ApplyTestEvent("\"onPlayEnd handle reason\"",1700);
        Check(log.ReportedSeek is null && log.ReportedSeekUptime is null,"song end clears receipt");
        log.ApplyTestEvent("\"playOneTrackInPlayingList\",{\"id\":3,\"name\":\"Track（Live）\",\"artists\":[{\"name\":\"Artist\"}],\"duration\":\"180000\"}",1800);
        Check(log.MatchesTrack("Track(Live)","Artist / Guest") && !log.MatchesTrack("Track(Live)","Other") &&
            !log.MatchesTrack("two","Artist"),"match the right recording before using a file timeline");
        log.ApplyTestEvent("\"checkPlayPrivilege\",{\"id\":\"3\",\"name\":\"Track(Live)\"}",1900);
        log.ApplyTestEvent("\"setPlayingPosition\",300",2000);
        Check(log.ReportedSeek==null && !log.MatchesTrack("Track(Live)","Other"),"sparse duplicate keeps duration and performer");
        log.ApplyTestEvent("\"native播放state\",2",2200);
        log.ApplyTestEvent(oldSeek,2100);
        Check(log.ReportedSeek==null,"late seek cannot move a paused track backwards");
        log.ApplyTestEvent("\"playOneTrackInPlayingList\",{\"id\":\"local-4\",\"name\":\"Local\",\"artists\":[{\"name\":\"A & B\"}]}",2300);
        log.ApplyTestEvent("\"native播放state\",1",2500);
        log.ApplyTestEvent(oldSeek,2400);
        Check(log.MatchesTrack("Local","A & B / Guest") && log.ReportedSeek?.TotalSeconds==50,
            "non-numeric local track and late receipt after a routine playback update");

        Check(SmtcService.KeyOf("a","x|y","z","") != SmtcService.KeyOf("a","x","y|z",""),
            "separate track identities containing vertical bars");
        const string store = "1F8B0F94.122165AE053F_j2p0p5q0044a6!App";
        Check(SmtcService.SettingIdOf(store)=="com.netease.163music" &&
            SmtcService.SettingIdOf(store)==SmtcService.SettingIdOf("CloudMusic.exe"),
            "Store and desktop players share HD artwork and spectrum handling");
        var allowed = AppSettings.AllowedSources;
        try
        {
            AppSettings.AllowedSources = ["com.netease.163music"];
            Check(SmtcService.CanPublish(store,MediaStatus.Playing,"x") &&
                SmtcService.CanPublish(store,MediaStatus.Paused,"x") &&
                !SmtcService.CanPublish(store,MediaStatus.Closed,"x") &&
                !SmtcService.CanPublish(store,MediaStatus.Playing," "),
                "only publish metadata of a live, titled session");
            AppSettings.AllowedSources = ["com.spotify.client"];
            Check(!SmtcService.CanPublish(store,MediaStatus.Playing,"x"),
                "deselecting a source during a pending read discards its result");
        }
        finally { AppSettings.AllowedSources = allowed; }

        var history = new LyricsHistory();
        var keyA = ("x|y","z");
        var keyB = ("x","y|z");
        history.Select(keyA);
        history.Select(keyB);
        history.Remember(keyA, 123, [new LrcLine()]);
        Check(history.CurrentId==0 && history.Select(keyB)==null, "late results cannot relabel another song");
        history.Remember(keyB, 234, null);
        Check(history.Select(keyB)==null && history.CurrentId==0, "failed lookup can be retried");
        Check(history.Select(keyA)?.Count==1 && history.CurrentId==123, "cached track restores its identifier");
        for (int i=0; i<LyricsHistory.Capacity; i++)
            history.Remember((i.ToString(),""),i+1,[new LrcLine()]);
        Check(history.Select(keyA)==null && history.Select(("0",""))?.Count==1, "long sessions evict the oldest cached result");

        static BitmapSource Art(int w,int h) =>
            BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,new byte[w*h*4],w*4);
        var hd = Art(200,200);
        Check(BetterCover(hd,null) && BetterCover(hd,Art(100,100)),"upgrade cover");
        Check(!BetterCover(Art(100,100),hd) && !BetterCover(Art(300,50),hd),"ignore lower-detail delayed artwork");

        var repeated = true;
        for(int i=0;i<500;i++)
        {
            var old = gate.Next();
            var current = gate.Next();
            repeated &= !gate.CanSend(old,0,190) && gate.CanSend(current,100,290);
            gate.Cancel();
            repeated &= !gate.CanSend(current,100,300);
        }
        Check(repeated,"500 consecutive seek, replace and skip cycles");
    }
}
#endif
