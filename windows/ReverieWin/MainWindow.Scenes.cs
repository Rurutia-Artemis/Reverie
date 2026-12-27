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

    private bool ScenesTick()
    {
        var day=AppSettings.Daily;
        if(_demoSimulator || _boardLayout?.Pages is not { Count:>0 } pages)return false;
        var input=new LastInput{Size=(uint)Marshal.SizeOf<LastInput>()};
        bool idle=day.IdleMinutes>0 && GetLastInputInfo(ref input) &&
            unchecked((uint)Environment.TickCount-input.Time)>=day.IdleMinutes*60000u;
        bool foreground=InFront(day.App);
        bool quiet=InFront(day.QuietApp);
        if(_boardPage?.Id==AmbientPlan.Clock && !_wallpaperTrial)
        {
            var obstacles=day.AvoidPet && _panelTarget is {} screen
                ? WindowEvictor.PetBounds(screen,_boardCanvas) : [];
            _displayClock?.Avoid(obstacles);
            _sceneClock?.Avoid(obstacles);
        }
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
        if(_pinned || _preview.Active || _toneChart!=null || _wallpaperTrial || scene.Hold)return true;
        int index=pages.FindIndex(p=>AmbientPlan.Key(p)==scene.Target);
        if(index<0 && idle && !foreground && !_playing)index=pages.FindIndex(p=>p.Id==AmbientPlan.Wall);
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
