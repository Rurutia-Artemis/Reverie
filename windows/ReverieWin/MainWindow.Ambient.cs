using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    private bool _released, _pinned, _priorityPlaying;
    private int _pausedSeconds;
    private Grid? _ambientBase;
    private AmbientSurface? _ambientSurface;
    private AmbientSurface? _clockTile;
    private bool _wallpaperTrial;
    private Image? _ambientAlbum;
    private Border? _ambientShade;
    private TextBlock? _ambientTime;
    private AmbientClock? _displayClock;
    private readonly WallpaperEngine _engine=new();
    private SceneClockOverlay? _sceneClock;
    private static bool IsScenePage(BoardPage? page) => page?.Id is AmbientPlan.Wall or AmbientPlan.Clock;

    private void RefreshWallpaperButton()
    {
        bool available=AppSettings.Ambient is {Enabled:true,HasWallpaperAudio:true};
        HoverWallpaperMute.Visibility=available ? Visibility.Visible : Visibility.Collapsed;
        bool muted=AppSettings.WallpaperMuted;
        WallpaperSpeaker.Text=muted ? "\uE74F" : "\uE767";
        string action=muted ? Sk.Tr("开启壁纸声音","Unmute wallpaper") : Sk.Tr("壁纸静音","Mute wallpaper");
        HoverWallpaperMute.ToolTip=action;
        System.Windows.Automation.AutomationProperties.SetName(HoverWallpaperMute,action);
        HoverTabsFit.MaxWidth=Math.Max(100,Math.Min(_boardCanvas.Width,760)-158-(available?40:0));
    }

    private void WallpaperMute_Click(object sender,RoutedEventArgs e)
    {
        e.Handled=true;
        if(!AppSettings.SaveWallpaperMuted(!AppSettings.WallpaperMuted))
        {
            PlayerNotice(Sk.Tr("未能保存壁纸静音设置","Could not save wallpaper sound settings"));
            return;
        }
        RefreshWallpaperAudio();
        _settingsWindow?.SyncWallpaperMute();
    }

    internal void RefreshWallpaperAudio()
    {
        RefreshWallpaperButton();
        UpdateVideoAudio();
        if(_engineTarget==null)return;
        if(AppSettings.WallpaperMuted)
        {
            if(!_engine.MuteCurrent())HideEngine();
        }
        else
        {
            // Reopening just this pop-out restores its own original gain.
            HideEngine();
            if(_boardPage is {} pg)SetAmbientPage(pg);
        }
    }

    private void UpdateVideoAudio()
    {
        bool enabled=!_simulator && !AppSettings.WallpaperMuted && !_wallpaperTrial && !_released && _shotPath==null &&
            AppSettings.Ambient.Enabled && IsScenePage(_boardPage);
        _ambientSurface?.EnableAudio(enabled && (_boardPage?.Id==AmbientPlan.Wall || AppSettings.Ambient.Style=="behind"));
        _clockTile?.EnableAudio(enabled && _boardPage?.Id==AmbientPlan.Clock);
    }

    internal void SetWallpaperTrial(bool active)
    {
        _wallpaperTrial=active;
        UpdateVideoAudio();
        if(active)HideEngine();
        else if(!_closingPanel && _boardPage is {} page && AppSettings.Ambient.EngineScene)SetAmbientPage(page);
    }
    private bool _engineShown;
    private int _engineRevision;
    private long _nextProjectRead;
    private bool _readingProject;
    private AmbientPlan? _watchedPlan;
    private (string File,long Stamp)? _seenProject;

    // Probe just the selected descriptor off the UI thread, even if rotation is pinned.
    // Wait for two identical observations before interrupting a working player.
    private async void CheckWallpaperUpdate()
    {
        var plan=AppSettings.Ambient;
        if(_readingProject || _closingPanel || !plan.Enabled || plan.Source!="engine" ||
            _shotPath!=null || ReferenceEquals(plan,_watchedPlan) && Environment.TickCount64<_nextProjectRead)return;
        if(!ReferenceEquals(plan,_watchedPlan)){_watchedPlan=plan;_seenProject=null;_activeProject=null;}
        _nextProjectRead=Environment.TickCount64+15000;
        var original=plan.FileName;
        if(WallpaperLibrary.ProjectFor(original)==null)return;
        _readingProject=true;
        try
        {
            var current=await Task.Run(()=>plan.UpdatedProject(true));
            if(_closingPanel || _released || _preview.Active || _panelHiddenForDisplay ||
                !ReferenceEquals(plan,AppSettings.Ambient) || original!=plan.FileName)return;
            if(current is not {} updated){_seenProject=null;return;}
            if(_activeProject==null && original==updated.File && _ambientSurface?.FellBack!=true &&
                !(!_simulator && plan.EngineScene && IsScenePage(_boardPage) && _engineTarget==null))
                _activeProject=updated;
            if(_activeProject==current)return;
            if(_seenProject!=current)
            {
                _seenProject=current;
                _nextProjectRead=Environment.TickCount64+2500;
                return;
            }
            _activeProject=current;
            plan.FileName=updated.File;
            _liveSceneCover=null;
            if(original!=plan.FileName)AppSettings.TrySave();
            if(_boardPage is not {} page)return;
            HideEngine();
            _ambientSurface?.SetSource(null,plan.Focus,_theme);
            SetAmbientPage(page);
            if(page.Widgets.Any(w=>w.Kind==WidgetKind.wallpaper) ||
                page.Id==AmbientPlan.Clock && plan.Style=="tile")RenderBoardCurrent();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { }
        finally {_readingProject=false;}
    }
    private (string File,long Stamp)? _activeProject;
    private (string File,PanelMonitor Screen)? _engineTarget;
    private bool WindowMode=>AppSettings.Ambient.Windowed;
    private bool WantsMusic=>!AppSettings.Ambient.Enabled || AppSettings.Ambient.Order.Contains(AmbientPlan.Music)
        || _boardLayout?.Pages.Any(p=>p.HasMusic)!=false;

    private bool _musicWasPlaying;
    private long? _pauseSince;

    private BoardLayout PanelLayout(BoardSettings settings)
    {
        var layout = settings.DisplayLayout(_boardCanvas.Profile);
        AppSettings.Ambient.EnsureIdleWallpaper(layout.Pages);
        return layout;
    }

    private int StartPage(int requested)
    {
        var plan = AppSettings.Ambient;
        if (!plan.Enabled || _boardSettings == null || _shotPath != null) return requested;
        var pages = PanelLayout(_boardSettings).Pages;
        if (_playing && plan.MusicFirst)
        {
            int music = pages.FindIndex(pg=>pg.Role==BoardPageRole.music);
            if (music >= 0) return music;
        }
        if (!_playing)
        {
            int wall = plan.RestIndex(pages);
            if (wall>=0) return wall;
        }
        return requested;
    }

    private void FollowMusic(bool hasTrack, long now)
    {
        if (_preview.Active || _released || _draftPanel!=null) return;
        var plan = AppSettings.Ambient;
        bool started = _playing && !_musicWasPlaying;
        if (!_playing && _musicWasPlaying) _pauseSince = now;
        if (_playing) _pauseSince = null;
        _musicWasPlaying = _playing;
        bool stopped = _pauseSince is long since && (!hasTrack || now - since >= 5000);
        if (stopped) _pauseSince = null;
        if ((!started && !stopped) || _pinned || _watchPetUntil!=0 || !plan.Enabled || _boardLayout?.Pages is not {} pages) return;
        int music = pages.FindIndex(p=>p.Role==BoardPageRole.music);
        if (music<0) return;
        int index;
        if (started && plan.MusicFirst)
        {
            _priorityPlaying = true;
            index = music;
        }
        else if (stopped && plan.IdleWallpaper && plan.CanRestOnWallpaper && pages[music].OnlyMusic)
        {
            _priorityPlaying = false;
            if (_page != music) return;
            index = pages.FindIndex(p=>p.Id==plan.IdleTarget);
        }
        else return;
        _pausedSeconds = 0;
        if (index < 0 || index == _page) return;
        SwitchPage(index);
        _manualUntil = DateTime.MinValue;
    }

    private PanelMonitor? PanelTarget()
    {
        if(!WindowMode || _shotPath!=null)return ScreenLocator.Pick();
        var primary=ScreenLocator.All().FirstOrDefault(m=>m.Primary);
        if(primary.Width<=0 || primary.Height<=0)return null;
        int w=Math.Min(1080,(int)(primary.Width*.72)), h=(int)Math.Round(w*462d/1920);
        return primary with {Left=primary.Left+(primary.Width-w)/2,Top=primary.Top+(primary.Height-h)/2,Width=w,Height=h};
    }

    private void StartPanelHelpers()
    {
        _evictor?.Dispose(); _evictor=null;
        _cursorFence?.Dispose(); _cursorFence=null;
        if(_released || WindowMode || _shotPath!=null)return;
        _evictor = new WindowEvictor(() => _settingsWindow is { IsVisible: true } settings
            ? new WindowInteropHelper(settings).Handle : IntPtr.Zero);
        _evictor.Start();
        _cursorFence=new CursorFence();_cursorFence.Start();
    }

    internal void ApplyAmbientLive(string? selectedPage)
    {
        _pinned=_priorityPlaying=false;
        _pausedSeconds=0;
        _musicWasPlaying=_playing;
        _pauseSince=null;
        _petLedgerRevision++;
        HideEngine();
        // Reopen a replaced or previously unavailable file on explicit Apply only.
        if(_ambientBase!=null)
        {
            Root.Children.Remove(_ambientBase);
            _ambientSurface?.Dispose();
            _ambientBase=null;_ambientSurface=null;_ambientAlbum=null;_ambientShade=null;
        }
        if(_outgoing!=null)Root.Children.Remove(_outgoing);
        _outgoing=null;
        _boardPage=null;
        _page=0;
        _smtc.CancelSeek();
        CancelPendingPosition();
        if(!AppSettings.UsageEnabled)
        {
            _usageTimer.Stop();
            _lastUsage=new UsageSnapshot();
            _allGroups=new();
            _usageGroups=new();
            _usageCards=new();
        }
        else if(!_released) { _usageTimer.Start();_ = RefreshUsageAsync(); }
        InitBoard();
        // Start with the previewed page without reordering the rest of the schedule.
        int index=selectedPage==null || _boardSettings==null ? -1 :
            PanelLayout(_boardSettings).Pages.FindIndex(p=>p.Id==selectedPage);
        SwitchPage(StartPage(index<0 ? 0 : index));
        if(!WantsMusic)UpdateSpectrum();
        _manualUntil=DateTime.MinValue;
    }

    private void ReleasePanel(bool release)
    {
        _released=release;
        if(release)
        {
            _smtc.CancelSeek();
            CancelPendingPosition();
            HideEngine();
            _panelHiddenForDisplay=true;
            RefreshPanelTone();
            Visibility=Visibility.Hidden;
            _usageTimer.Stop();
            _meta.Stop(); _frames.Stop();_spectrum?.Stop();
        }
        else
        {
            SyncPanel(true);
            _meta.Start();_frames.Start();
            if(AppSettings.UsageEnabled){_usageTimer.Start();_ = RefreshUsageAsync();}
        }
        StartPanelHelpers();
    }

    private void AddAmbientMenu(ContextMenu menu)
    {
        var update=new MenuItem { Visibility=Visibility.Collapsed };
        menu.Items.Add(update);
        menu.Opened+=(_,_)=>{
            update.Visibility=AppSettings.CheckWindowsUpdates && WindowsUpdates.NewVersion!=null?Visibility.Visible:Visibility.Collapsed;
            update.Header=WindowsUpdates.Status;
        };
        update.Click+=(_,_)=>{menu.IsOpen=false;WindowsUpdates.OpenReleases();};
        var pin=new MenuItem();
        var release=new MenuItem();
        menu.Items.Add(pin);menu.Items.Add(release);
        menu.Opened+=(_,_)=>{
            pin.Header=_pinned?Sk.Tr("解除固定","Unpin page"):Sk.Tr("固定当前页","Pin current page");
            pin.IsEnabled=!_released;
            release.Header=_released ? Sk.Tr("恢复副屏","Resume panel") : Sk.Tr("交还屏幕","Give screen back");
        };
        pin.Click+=(_,_)=>{_pinned=!_pinned;_dwell=0;_priorityPlaying=false;};
        release.Click+=(_,_)=>{menu.IsOpen=false;ReleasePanel(!_released);};
    }

    private void AmbientTick()
    {
        if(_preview.Active || _boardLayout?.Pages is not { Count:>0 } pages || _page>=pages.Count)return;
        var plan=AppSettings.Ambient;
        if(_engineShown && !_hoverShown)UpdateEngineViewport();
        var music=pages.FindIndex(pg=>pg.Role==BoardPageRole.music);
        void Go(int index)
        {
            if(index!=_page)SwitchPage(index);
            _manualUntil=DateTime.MinValue;
            _dwell=0;
        }
        if(plan.MusicFirst && music>=0)
        {
            if(_playing)
            {
                _pausedSeconds=0;
                if(!_priorityPlaying){Go(music);_priorityPlaying=true;}
            }
            else if(_priorityPlaying)
            {
                // FollowMusic owns the pause grace period for wallpaper schedules.
                if (plan.IdleWallpaper && plan.CanRestOnWallpaper && pages[music].OnlyMusic && _pauseSince.HasValue) return;
                if(++_pausedSeconds<5)return;
                _priorityPlaying=false;
                int idle=pages.FindIndex(p=>p.Role!=BoardPageRole.music);
                if(_page==music && idle>=0){Go(idle);return;}
            }
            if(_priorityPlaying && _page==music)return;
        }
        if(!(_simulation?.AutoOverride ?? plan.Auto) || DateTime.Now<_manualUntil || pages.Count<2 || _hoverShown)return;
        // A paused player used to return once, then advance again after
        // 30 seconds. A manual detour can still use its configured dwell.
        int rest = !_playing && _simulation?.AutoOverride!=true ? plan.RestIndex(pages) : -1;
        if (rest>=0 && (_page==rest || _pauseSince.HasValue)) { _dwell=0; return; }
        var key = AmbientPlan.Key(pages[_page]);
        if (key == AmbientPlan.Wall && !plan.Order.Contains(key)) key = AmbientPlan.Music;
        if(++_dwell<plan.Stay(key))return;
        Go(rest>=0 ? rest : AmbientPlan.Advance(pages,_page,_playing));
    }

    private static bool BehindPage(BoardPage pg) => AppSettings.Ambient is { Enabled:true,Style:"behind" }
        && !pg.Widgets.Any(w=>w.Kind==WidgetKind.wallpaper);

    // The wallpaper replaces the normal music backdrop. Reuse its small blurred
    // cover here, without reopening the movie or sampling its frames.
    private void RefreshAmbientShade(BoardPage page)
    {
        if (_ambientShade == null || _ambientAlbum == null) return;
        var light = Palette.For(_theme).IsLight;
        if (AmbientPlan.IsSpecial(page) || !page.HasMusic || !BdTrackPhase())
        {
            _ambientAlbum.Source = null;
            _ambientShade.Background = AmbientPlan.IsSpecial(page) ? Brushes.Transparent :
                light ? Sk.Alpha(Colors.White, .72) : Sk.Alpha(Colors.Black, .54);
            return;
        }

        var tint = CurrentTint;
        _ambientAlbum.Source = tint.Enabled && _hasBackdrop ? MusicBg.Source : null;
        _ambientAlbum.Opacity = tint.CoverOpacity;
        // Without artwork, the same amount of the wallpaper should remain visible.
        double opacity = light ? tint.DayShade : tint.NightShade;
        if (!_hasBackdrop) opacity += (1 - opacity) * tint.CoverOpacity;
        _ambientShade.Background = Sk.Alpha(AlbumShade(light), opacity);
    }

    private void SetAmbientPage(BoardPage pg)
    {
        _clockTile?.EnableAudio(false);
        _clockTile=null;
        _ambientTime=null;_displayClock=null;
        var plan=AppSettings.Ambient;
        bool pure=pg.Id==AmbientPlan.Wall, behind=BehindPage(pg);
        bool cover=_liveSimulator && plan.EngineScene && IsScenePage(pg);
        bool show=pure || behind || cover;
        if(show && _ambientBase==null)
        {
            _ambientSurface=new AmbientSurface();
            _ambientAlbum=new Image{Stretch=Stretch.Fill};
            _ambientShade=new Border();
            _ambientBase=new Grid{IsHitTestVisible=false,ClipToBounds=true,Children={_ambientSurface,_ambientAlbum,_ambientShade}};
            Root.Children.Insert(0,_ambientBase);
        }
        if(_ambientBase!=null)
        {
            _ambientBase.Visibility=show ? Visibility.Visible:Visibility.Collapsed;
            if(show)
            {
                // Never ask Wallpaper Engine to take over a monitor for a simulator.
                var file=cover ? LiveSceneCover(plan.FileName) : plan.LocalFile;
                _ambientSurface!.SetSource(file,plan.Focus,_theme,_shotPath==null);
                RefreshAmbientShade(pg);
            }
        }
        PageMusic.Background=behind ? Brushes.Transparent : Sk.Brush(Palette.For(_theme).ForMusic.Bg);
        IdlePanel.Background=behind ? Brushes.Transparent : Sk.Brush(Palette.For(_theme).Bg);
        IdleGlowWarm.Opacity=IdleGlowCool.Opacity=behind ? 0:1;
        IdleFinish.Opacity=AlbumFinish.Opacity=behind ? 0:1;
        MusicBackdrop.Opacity=AlbumGlowLayer.Opacity=behind ? 0:1;
        UpdateVideoAudio();
        if(IsScenePage(pg) && plan.Enabled && plan.EngineScene && !_released && !_wallpaperTrial && _panelTarget is {Primary:false} target && IsVisible && _shotPath==null)
        {
            var request=(plan.FileName,target);
            if(request!=_engineTarget) _=ShowEngineAsync(request);
            else UpdateEngineViewport();
        }
        else HideEngine();
    }

    private async Task ShowEngineAsync((string File,PanelMonitor Screen) key)
    {
        CloseSceneClock();
        int revision=++_engineRevision;
        _engineTarget=key;
        _engineShown=false;
        _engine.Attach(new WindowInteropHelper(this).Handle);
        var m=key.Screen;
        var ok=await _engine.ShowAsync(key.File,m.Left,m.Top,m.Width,m.Height,AppSettings.Ambient.Focus,AppSettings.WallpaperMuted);
        if(_engineRevision!=revision || _engineTarget!=key || _closingPanel)return;
        _engineShown=ok;
        if(ok)UpdateEngineViewport();
        else _engineTarget=null;
    }

    private void UpdateEngineViewport()
    {
        if(!_engineShown || _engineTarget is not {} key)return;
        bool hidden = _hoverShown || _toneChart != null;
        bool showClock=!hidden && _boardPage?.Id==AmbientPlan.Clock;
        if(!showClock)CloseSceneClock();
        if(!_engine.SetViewport(0,0,hidden?0:key.Screen.Width,hidden?0:key.Screen.Height,AppSettings.Ambient.Focus))
        {HideEngine();return;}
        if(showClock && _sceneClock==null)
        {
            _sceneClock=SceneClockOverlay.Open(this,key.Screen,AppSettings.Ambient,_theme);
            if(_sceneClock==null)HideEngine(); // Keep the built-in clock visible on failure.
        }
    }

    private void CloseSceneClock()
    {
        _sceneClock?.Dispose();
        _sceneClock=null;
    }

    private void HideEngine()
    {
        CloseSceneClock();
        if(_engineTarget==null)return;
        _engineRevision++;
        _engineTarget=null;_engineShown=false;_engine.Hide();
    }

    private void StopAmbient()
    {
        CloseSceneClock();
        _engineRevision++;
        _engineTarget=null;
        _engine.Dispose(); _ambientSurface?.Dispose();
    }

    private UIElement AmbientTile(double w,double h,bool sample)
    {
        var surface=new AmbientSurface{Width=w,Height=h,Clip=new RectangleGeometry(new Rect(0,0,w,h),28,28)};
        var plan=AppSettings.Ambient;
        surface.SetSource(sample?null:plan.LocalFile,plan.Focus,_theme,!sample && _shotPath==null);
        return surface;
    }

    private void AddAmbientContent(Canvas layer,BoardPage pg,BoardCanvas canvas)
    {
        if(pg.Id!=AmbientPlan.Clock)return;
        var style=AppSettings.Ambient.Style;
        double w=canvas.Width,h=canvas.Height;
        var frame=new Grid{Width=w,Height=h,IsHitTestVisible=false};
        if(style!="behind" && !(_liveSimulator && AppSettings.Ambient.EngineScene))
        {
            frame.Children.Add(BdBoardBackground(pg,Palette.For(_theme),canvas));
            if(style=="tile")
            {
                _clockTile?.EnableAudio(false);
                var tile=_clockTile=(AmbientSurface)AmbientTile(w*.41,h*.85,false);
                UpdateVideoAudio();
                tile.HorizontalAlignment=HorizontalAlignment.Right;
                tile.Margin=new Thickness(0,0,w*.04,0);
                frame.Children.Add(tile);
            }
        }
        var clock=new AmbientClock(AppSettings.Ambient,canvas,Palette.For(_theme).Text);
        _displayClock=clock;
        _ambientTime=clock.Time;
        frame.Children.Add(clock);
        layer.Children.Add(frame);
    }
}

internal static class AmbientLook
{
    internal static string Date(DateTime now)=>now.ToString(Sk.Tr("M月d日  dddd","ddd, MMM d"),
        System.Globalization.CultureInfo.GetCultureInfo(Sk.Tr("zh-CN","en-US")));
}
