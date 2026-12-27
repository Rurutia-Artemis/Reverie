using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    private long _lastPlayerRead, _liveTrackSince;
    private string _observedTrack="";
    private bool _wasConnected, _lostPlayer, _displayReturned;

    private void ObservePlayer()
    {
        long now=Environment.TickCount64;
        if (!_smtc.Connected)
        {
            if(_wasConnected)_lostPlayer=true;
            _wasConnected=false;
            return;
        }
        _lostPlayer=false;
        if(!_wasConnected || _observedTrack!=_smtc.TrackKey)
        {
            _observedTrack=_smtc.TrackKey;
            _liveTrackSince=now;
        }
        _wasConnected=true;
        if(!_smtc.LastDiagnostic.StartsWith("props:") && !_smtc.LastDiagnostic.StartsWith("manager:"))
            _lastPlayerRead=now;
    }

    private int PreviewCoverPixels()
    {
        if (_simulation==null || _boardLayout==null || _boardPage is not {HasMusic:true} page)return 0;
        var art=page.Widgets.Find(w=>w.Kind==WidgetKind.musicCover);
        if (art==null)return 0;
        var canvas=_boardCanvas;
        var frame=new MagneticGridEngine(_boardLayout.Grid,canvas.Width,canvas.Height).WidgetFrame(art,BdGlobalCover());
        double side=page.RendersClassic(canvas) ? AppSettings.LayoutCover : Math.Min(frame.Width,frame.Height);
        return (int)Math.Ceiling(side*_simulation.Height/canvas.Height);
    }

    private string PlaybackDetails()
    {
        if(!WantsMusic)return "";
        if(!_smtc.Connected)
        {
            if(_lostPlayer)return Sk.Tr("\n播放器已断开，等待重连。","\nPlayer disconnected. Waiting for reconnect.");
            return _smtc.LastDiagnostic.StartsWith("manager:") ?
                Sk.Tr("\n暂时无法读取系统播放状态。","\nSystem playback status unavailable.") : "";
        }
        var notes=new List<string>();
        long now=Environment.TickCount64;
        if (_lastPlayerRead>0 && now-_lastPlayerRead>6000)
            notes.Add(Sk.Tr("播放信息已超过 6 秒未更新","Playback data over 6 s old"));
        if (_liveTrackSince>0 && now-_liveTrackSince>9000)
        {
            if (_hdCover==null && _coverSource==null) notes.Add(Sk.Tr("尚无封面","No cover yet"));
            if (_duration<=TimeSpan.Zero)notes.Add(Sk.Tr("未收到播放时长","Duration unavailable"));
        }
        if(AppSettings.Lyrics && AppSettings.MusicRight=="lyrics")
        {
            if (_lyrics is { Count:>0 } lines)
            {
                double seconds=BdPosition().TotalSeconds;
                int index=lines.FindLastIndex(l=>l.Time<=seconds+.05);
                if(index>=0) notes.Add(Sk.Tr($"时间轴第 {index+1} 行",$"Timeline line {index+1}"));
                if (_boardPage?.HasMusic==true && _playing && !_preview.Active &&
                    index>=0 && _lyricIdx>=0 && Math.Abs(index-_lyricIdx)>1)
                    notes.Add(Sk.Tr("歌词行与进度不一致","Lyric line differs from timeline"));
            }
            else if(_liveTrackSince>0 && now-_liveTrackSince>9000)
                notes.Add(Sk.Tr("暂无时间轴歌词","No timed lyrics yet"));
        }
        if (!_preview.Active)
        {
            var message=_preview.LastResult switch
            {
                SeekResult.Confirmed => Sk.Tr($"上次拖动确认用时 {_preview.ResponseMs} 毫秒",$"Seek confirmed in {_preview.ResponseMs} ms"),
                SeekResult.TimedOut => Sk.Tr("上次拖动 5 秒内未确认","Seek not confirmed within 5 s"),
                SeekResult.Rejected => Sk.Tr("播放器未接受上次拖动","Player did not accept seek"),
                _ => ""
            };
            if(message.Length>0)notes.Add(message);
        }
        return notes.Count==0 ? "" : "\n"+string.Join("     ·     ",notes);
    }

    internal static bool RememberedPanelPresent(IReadOnlyList<PanelMonitor> screens,string id) =>
        !string.IsNullOrWhiteSpace(id) && screens.Any(m=>!m.Primary && m.Width>0 && m.Height>0 &&
            string.Equals(id,m.Uuid,StringComparison.OrdinalIgnoreCase));

    private void ReturnToPanel()
    {
        if (!RememberedPanelPresent(ScreenLocator.All(),AppSettings.TargetDisplay))
        {
            _displayReturned=false;
            UpdateSimulatorChrome();
            return;
        }
        var choice=MessageBox.Show(this,Sk.Tr("原副屏已重新连接。确认正式版已在音响上显示后，关闭主屏模拟器吗？\n\n选「否」打开原设置核对，选「取消」继续预览。",
            "The panel reconnected. If the display is working, close this preview?\n\nNo opens settings. Cancel keeps previewing."),
            "Reverie",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Cancel);
        if (choice==MessageBoxResult.Yes)Close();
        else if(choice==MessageBoxResult.No)OpenOriginalSettings();
    }

    // Observe the original stable ID, never the smallest screen or an adapter slot.
    // The formal panel still owns placement, hotkeys, cursor policy and wallpaper playback.
    private void WatchRememberedDisplay()
    {
#if !CALIBRATION
        var timer=new DispatcherTimer{ Interval=TimeSpan.FromSeconds(1) };
        bool present=false;
        string previous="";
        void CheckDisplay(bool initial)
        {
            timer.Stop();
            if(_closingPanel)return;
            var id=AppSettings.TargetDisplay;
            bool current=RememberedPanelPresent(ScreenLocator.All(),id);
            var wasReturned=_displayReturned;
            if(initial || previous!=id || !current)_displayReturned=false;
            else if(!present)_displayReturned=true;
            present=current;
            previous=id;
            if(wasReturned!=_displayReturned && !DraftHandles)UpdateSimulatorChrome();
            UpdateLiveStatus();
        }
        void Changed(object? sender, EventArgs e)
        {
            Dispatcher.InvokeAsync(()=>{
                if (_closingPanel)return;
                timer.Stop();
                timer.Start();
            });
        }
        timer.Tick+=(_,_)=>CheckDisplay(false);
        Loaded+=(_,_)=>{
            CheckDisplay(true);
            SystemEvents.DisplaySettingsChanged+=Changed;
        };
        Closed+=(_,_)=>{SystemEvents.DisplaySettingsChanged-=Changed;timer.Stop();};
#endif
    }
}
