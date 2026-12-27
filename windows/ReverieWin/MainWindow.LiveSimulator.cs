using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    private bool _hasLiveProfile, _forceLiveSync;
    private long _nextLiveSync;
    private LiveSync _liveResult;
    private string? _liveSceneCover;
    private long _syncedAt;

    private void LoadLiveProfile()
    {
        _liveResult=AppSettings.ReadLive(true);
        _hasLiveProfile=_liveResult==LiveSync.Loaded;
        if (!_hasLiveProfile)
        {
            // Never substitute sample usage, example songs or an invented ledger.
            AppSettings.Ambient=new AmbientPlan
            {
                Enabled=true, IncludeUsage=false, Auto=false,
                Order=[AmbientPlan.Clock,AmbientPlan.Music,DayPlan.Key]
            };
        }
        _theme=AppSettings.Resolve(AppSettings.Theme);
    }

    private void InitializeLiveSimulator()
    {
        Closing+=(_,e)=>{if(!DiscardDraft())e.Cancel=true;};
        BindPanelData();
        WatchRememberedDisplay();
        ApplyLiveProfile();
        _clock.Tick+=(_,_)=>SyncLiveProfile(false);
        Loaded+=(_,_)=>{
            ApplyTypographyLive();
#if !CALIBRATION
            _frames.Start();
            _meta.Start();
            _rotate.Start();
            _clock.Start();
            StartLiveData();
#endif
        };
        Closed+=(_,_)=>{
            CancelDrag();
            _typoTimer?.Stop();
            StopPanelData();
        };
    }

    private void ApplyLiveProfile()
    {
        var pageId=_boardPage?.Id;
        _theme=AppSettings.Resolve(AppSettings.Theme);
        _mode=DetectMode();
        _showTranslation=AppSettings.Translation;
        _originalMonth=_dshMonth=AppSettings.MonthDefault;
        _usageTimer.Interval=TimeSpan.FromSeconds(Math.Clamp(AppSettings.UsageInterval,15,86400));
        _liveSceneCover=null;
        InitBoard();
        ApplyTheme();
        int saved=pageId==null ? -1 : _boardLayout?.Pages.FindIndex(pg=>pg.Id==pageId) ?? -1;
        SwitchPage(saved>=0 ? saved : StartPage(0));
        UpdateClock();
        if (IsLoaded)
        {
            ApplyTypographyLive();
            ApplyCoverTintLive();
            UpdateSpectrum();
        }
    }

    private void StartLiveData()
    {
        if (_hasLiveProfile && AppSettings.UsageEnabled)
        {
            _usageTimer.Start();
            _=RefreshUsageAsync();
        }
        else _usageTimer.Stop();
        OnMeta(null,EventArgs.Empty);
    }

    private void SyncLiveProfile(bool force)
    {
        if (!_liveSimulator || _closingPanel || _draftPanel!=null) return;
        _forceLiveSync |= force;
        long now=Environment.TickCount64;
        UpdateLiveStatus();
        if ((!_forceLiveSync && now<_nextLiveSync) || _preview.Active || _startingPlayer || _polling) return;
        _nextLiveSync=now+2000;
        var result=AppSettings.ReadLive(_forceLiveSync);
        _forceLiveSync=false;
        _liveResult=result;
        if (result==LiveSync.Loaded)
        {
            _hasLiveProfile=true;
            _syncedAt=now;
            DayWeather.Clear();
            ApplyLiveProfile();
#if !CALIBRATION
            if (IsLoaded) StartLiveData();
#endif
        }
        UpdateLiveStatus();
    }

    private void UpdateLiveStatus()
    {
        if (_simulation?.Status is not {} status) return;
        string source=_smtc.IsNetEase ? Sk.Tr("网易云音乐","NetEase") : _smtc.PlayerId switch
        {
            "com.tencent.QQMusicMac" => Sk.Tr("QQ 音乐","QQ Music"),
            "com.spotify.client" => "Spotify",
            "com.apple.Music" => "Apple Music",
            _ => Sk.Tr("播放器","Player")
        };
        var label=!WantsMusic ? Sk.Tr("音乐页已关闭","Music disabled")
            : _startingPlayer ? Sk.Tr("正在连接播放器…","Connecting…")
            : !_smtc.Connected ? Sk.Tr("等待播放器","Waiting for player")
            : source+(_playing ? Sk.Tr(" · 播放中"," · Playing") : Sk.Tr(" · 已暂停"," · Paused"));
        if (_displayReturned)label=Sk.Tr("原副屏已连接 · ","Panel reconnected · ")+label;
        if (_liveResult is LiveSync.Missing or LiveSync.Unreadable)
            label=_hasLiveProfile ? Sk.Tr("同步中断，保留上次设置","Sync interrupted, keeping last settings")
                : Sk.Tr("未读取到设置，使用默认布局","No saved settings, using defaults");
        else if (_forceLiveSync) label=Sk.Tr("等待同步…","Sync pending…");
        else if (_syncedAt!=0 && Environment.TickCount64-_syncedAt<3000)
            label=Sk.Tr("已同步  ·  ","Synced  ·  ")+label;
        if (AppSettings.Ambient is {Enabled:true,EngineScene:true})
            label+=Sk.Tr("  ·  场景仅预览封面","  ·  Scene cover only");
        if (status.Text!=label) status.Text=label;
        if (_simulation.Details is {} details)
        {
            var next=LiveDetails();
            if (details.Text!=next) details.Text=next;
        }
    }

    private string LiveDetails()
    {
        string cover=Sk.Tr("暂无","None");
        if ((_hdCover ?? _coverSource) is {} art)
        {
            int needed=PreviewCoverPixels();
            cover=$"{art.PixelWidth} × {art.PixelHeight}";
            if(needed>0 && Math.Min(art.PixelWidth,art.PixelHeight)<needed)
                cover+=Sk.Tr("（放大显示）"," (upscaled)");
        }
        var seek=_preview.Active ? Sk.Tr("正在定位","Seeking")
            : !_smtc.Connected ? Sk.Tr("等待连接","Offline")
            : _smtc.CanSeek && _duration>TimeSpan.Zero ? Sk.Tr("可拖动","Ready")
            : _smtc.Paused ? Sk.Tr("播放后可试","Resume to try") : Sk.Tr("等待进度","Waiting");
        var data=!AppSettings.UsageEnabled ? Sk.Tr("未启用","Disabled")
            : _lastUsage.At>DateTime.MinValue ? _lastUsage.At.ToLocalTime().ToString("HH:mm:ss")
            : Sk.Tr("等待读取","Pending");
        var wallpaper=_ambientSurface?.FellBack==true ? Sk.Tr("已回退","Fallback")
            : _ambientSurface?.PlayingSilently==true ? Sk.Tr("视频静音中","Muted video")
            : Sk.Tr("静音","Muted");
        return string.Join("     ·     ",
            Sk.Tr("页面 ","Pages ")+BoardPageCount(), Sk.Tr("进度 ","Seek ")+seek,
            Sk.Tr("封面 ","Cover ")+cover, Sk.Tr("歌词 ","Lyrics ")+(_lyrics?.Count ?? 0)+Sk.Tr(" 行"," lines"),
            Sk.Tr("账本更新 ","Ledger ")+data, Sk.Tr("壁纸 ","Wallpaper ")+wallpaper)
            +PlaybackDetails();
    }

    // Only chrome around the original canvas changes. F11/Esc never touch the display configuration.
    private void SetCompact(bool compact)
    {
        if (_simulation is not { Live:true } s || s.Compact==compact) return;
        s.Compact=compact;
        s.Controls.Visibility=s.Tabs.Visibility=compact ? Visibility.Collapsed : Visibility.Visible;
        if (s.Details is {} info) info.Visibility=s.Controls.Visibility;
        StageView.Margin=new Thickness(compact ? 0 : 20,0,compact ? 0 : 20,0);
        MinHeight=compact ? 132 : 340;
        if (compact)
        {
            s.NormalHeight=Height;
            if (WindowState==WindowState.Normal)
                Height=Math.Min(SystemParameters.WorkArea.Height,Width*s.Height/s.Width+32);
        }
        else if (s.NormalHeight>0) Height=s.NormalHeight;
        Title=compact ? Sk.Tr("Reverie   ·   Esc 返回控制栏","Reverie   ·   Esc to show controls")
            : Sk.Tr("Reverie   ·   跟随本机","Reverie   ·   Live preview");
        s.Frame?.Refresh(SettingsTheme.For(_theme));
    }

    private string? LiveSceneCover(string file)
    {
        if (_liveSceneCover!=null) return _liveSceneCover;
        string? project=WallpaperLibrary.ProjectFor(file);
        return _liveSceneCover=project!=null ? WallpaperLibrary.Read(project)?.Preview : null;
    }

    private void OpenOriginalSettings()
    {
        try
        {
            using var signal=EventWaitHandle.OpenExisting("ReverieWin.ShowSettings");
            if (signal.Set()) return;
        }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException) { }
        MessageBox.Show(this, Sk.Tr("请先启动正式版 Reverie，再打开设置。","Start the installed Reverie first to open settings."),"Reverie");
    }

    private void OpenLiveSimulator()
    {
        try
        {
            using var process=Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"ReverieWin.exe"),
                "--simulator-live"){ UseShellExecute=false, WorkingDirectory=AppContext.BaseDirectory });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            MessageBox.Show(this,Sk.Tr("无法启动跟随本机，请检查程序文件。","Could not launch the live preview. Check the application files."),"Reverie");
        }
    }
}
