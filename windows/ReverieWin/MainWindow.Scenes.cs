using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ReverieWin.Services;
namespace ReverieWin;

public partial class MainWindow
{
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd,out uint id);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput {public uint Size,Time;}
    private Border? _sceneDim,_thinking;
    private string? _automaticTarget,_beforeScene;
    private PetPresence _petSignal;
    private static bool InFront(string app)
    {
        if(string.IsNullOrWhiteSpace(app))return false;
        try
        {
            if(GetWindowThreadProcessId(GetForegroundWindow(),out var id)==0 || id==0 || id==Environment.ProcessId)return false;
            using var active=Process.GetProcessById((int)id);
            return app.Equals(active.ProcessName,StringComparison.OrdinalIgnoreCase);
        }
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException){return false;}
    }

    internal BoardProfile CurrentProfile=>_boardCanvas.Profile;

    internal void DailyChanged(bool resetFocus)
    {
        if(resetFocus)
        {
            foreach(var timer in _deskTimers.Values)timer.Reset();
            _deskMinutes.Clear();
        }
        _automaticTarget=null;_beforeScene=null;
        ReloadBoardFromSettings();
    }

    internal static (string? Target,double Dimming,bool Hold) ChooseScene(
        DayPlan day,DateTime now,bool foreground,bool idle,bool playing,bool sleeping)
    {
        var darkness=day.Night && (now.Hour>=23 || now.Hour<7) ? .28:0;
        if(sleeping)darkness=Math.Max(darkness,.23);
        if(foreground && day.Quiet)return (null,.48,true);
        if(playing)return (null,darkness,false);
        if(foreground)return (day.Target,darkness,false);
        if(idle)return (AmbientPlan.Clock,darkness,false);
        return (null,darkness,false);
    }

    private readonly System.Windows.Threading.DispatcherTimer _petTimer=new(){Interval=TimeSpan.FromMilliseconds(330)};
    private Task<Rect[]>? _petWork;
    private long _watchPetUntil;
    private string? _beforePetWatch;

    // A live page hold, not a wallpaper trial. No simulated obstacles or changes
    // to the playlist, track, pin setting, or the clock's saved coordinates.
    internal bool WatchPetClock()
    {
        if(!AppSettings.Daily.AvoidPet || _simulation!=null || _shotPath!=null || _released ||
            _panelHiddenForDisplay || _panelTarget is not {Primary:false} || _preview.Active ||
            _toneChart!=null || _draftPanel!=null || _wallpaperTrial || _boardLayout?.Pages is not {} pages)return false;
        int index=pages.FindIndex(p=>p.Id==AmbientPlan.Clock);
        if(index<0)return false;
        if(_watchPetUntil==0)_beforePetWatch=_boardPage?.Id;
        if(index!=_page)SwitchPage(index);
        _watchPetUntil=Environment.TickCount64+120_000;
        return true;
    }

    private bool CanWatchPets => !_closingPanel && !_released && !_panelHiddenForDisplay &&
        _simulation==null && _shotPath==null && !_demoSimulator && !_preview.Active &&
        _draftPanel==null && !_wallpaperTrial && _toneChart==null && IsVisible &&
        _panelTarget is {Primary:false} && _boardPage?.Id==AmbientPlan.Clock &&
        (_displayClock!=null || _sceneClock!=null) && AppSettings.Daily.AvoidPet;

    private void AvoidPets(Rect[] bounds)
    {
        _displayClock?.Avoid(bounds);
        _sceneClock?.Avoid(bounds);
    }

    private async void PollClockObstacles(object? sender,EventArgs e)
    {
        if(!CanWatchPets || _panelTarget is not {} screen)
        {
            _petTimer.Stop();
            AvoidPets([]);
            return;
        }
        // PrintWindow may stall in an unresponsive pet. Never block the dispatcher
        // or queue additional requests behind a slow one.
        if(_petWork is { IsCompleted:false })return;
        var clock=_displayClock;
        var overlay=_sceneClock;
        var canvas=_boardCanvas;
        bool inspect=AppSettings.Daily.InspectPetLayer;
        var work=_petWork=Task.Run(()=>WindowEvictor.PetBounds(screen,canvas,inspect));
        Rect[] result;
        try {result=await work.WaitAsync(TimeSpan.FromMilliseconds(900));}
        catch(Exception ex){Debug.WriteLine(ex.GetType().Name);result=[];}
        if(work==_petWork && CanWatchPets && screen==_panelTarget && clock==_displayClock &&
            overlay==_sceneClock && inspect==AppSettings.Daily.InspectPetLayer)AvoidPets(result);
    }

    private bool ScenesTick()
    {
        var day=AppSettings.Daily;
        if(_demoSimulator || _boardLayout?.Pages is not { Count:>0 } pages)return false;
        var input=new LastInput{Size=(uint)Marshal.SizeOf<LastInput>()};
        bool idle=day.IdleMinutes>0 && GetLastInputInfo(ref input) &&
            unchecked((uint)Environment.TickCount-input.Time)>=day.IdleMinutes*60000u;
        bool foreground=InFront(day.App);
        bool quiet=InFront(day.QuietApp);
        if(CanWatchPets && !_petTimer.IsEnabled)
        {
            _petTimer.Start();
            PollClockObstacles(null,EventArgs.Empty);
        }
        else if(!day.AvoidPet && _boardPage?.Id==AmbientPlan.Clock)AvoidPets([]);
        var pet=PetPresence.Read(day.Pets && AppSettings.UsageEnabled);
        var scene=ChooseScene(day,DateTime.Now,foreground,idle,_playing,pet.Sleeping);
        if(quiet)scene=(null,.48,true);
        if(scene.Dimming>0 && _sceneDim==null)
        {
            _sceneDim=new Border{Background=Brushes.Black,IsHitTestVisible=false};
            Panel.SetZIndex(_sceneDim,2);
            Root.Children.Add(_sceneDim);
        }
        if(_sceneDim!=null)_sceneDim.Opacity=scene.Dimming;
        if(pet!=_petSignal)
        {
            _petSignal=pet;
            if(_thinking!=null)
            {
                _thinking.BeginAnimation(OpacityProperty,null);
                Root.Children.Remove(_thinking);_thinking=null;
            }
            if(pet.Thinking)
            {
                var (a,b)=ProviderArt.Pet(Palette.For(_theme).IsLight,pet.Model);
                _thinking=new Border{Width=18,Height=18,CornerRadius=new(9),IsHitTestVisible=false,
                    Margin=new Thickness(20),HorizontalAlignment=HorizontalAlignment.Right,
                    VerticalAlignment=VerticalAlignment.Bottom,Background=new LinearGradientBrush(a,b,45)};
                Panel.SetZIndex(_thinking,3);
                Root.Children.Add(_thinking);
                if(SystemParameters.ClientAreaAnimation)_thinking.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(.38,1,TimeSpan.FromMilliseconds(870)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});
            }
        }
        if(_watchPetUntil!=0)
        {
            if(Environment.TickCount64<_watchPetUntil && CanWatchPets)return true;
            _watchPetUntil=0;
            int previous=pages.FindIndex(p=>p.Id==_beforePetWatch);
            _beforePetWatch=null;
            _priorityPlaying=false;
            if(previous>=0 && previous!=_page && CanWatchPets &&
                (_pinned || !_playing || !AppSettings.Ambient.MusicFirst))SwitchPage(previous);
        }
        if(_pinned || _preview.Active || _toneChart!=null || _wallpaperTrial || scene.Hold)return true;
        int index=pages.FindIndex(p=>AmbientPlan.Key(p)==scene.Target);
        if(idle && !foreground && !_playing)
        {
            int rest=AppSettings.Ambient.RestIndex(pages);
            if(rest>=0)index=rest;
            else if(index<0)index=pages.FindIndex(p=>p.Id==AmbientPlan.Wall);
        }
        string? target=index<0?null:pages[index].Id;
        if(target==_automaticTarget && (target==null || _boardPage?.Id==target))return target!=null;
        if(DateTime.Now<_manualUntil && !_playing)return false;
        if(target==null)
        {
            if(!_playing && _boardPage?.Id==_automaticTarget && pages.FindIndex(p=>p.Id==_beforeScene) is int old && old>=0)SwitchPage(old);
            _automaticTarget=_beforeScene=null;
            return false;
        }
        _beforeScene??=_boardPage?.Id;
        _automaticTarget=target;
        if(_boardPage?.Id!=target){SwitchPage(index);_manualUntil=DateTime.MinValue;}
        return true;
    }
}
