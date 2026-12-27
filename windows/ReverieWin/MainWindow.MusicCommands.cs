using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ReverieWin.Services;

namespace ReverieWin;

internal enum MusicCommand { Play, Previous, Next }

public partial class MainWindow
{
    private bool _startingPlayer;
    private string? _lastMusicApp;
    private Border? _playerNotice;

    // Only local gestures can start an installed app. The remote control
    // continues to address an already connected media session exclusively.
    private async Task MusicButtonAsync(MusicCommand command)
    {
        if (_demoSimulator) { SimulateCommand(command); return; }
        if (_startingPlayer || _closingPanel || _released || _shotPath!=null || _studioFixture) return;
        if (_smtc.Connected)
        {
            await (command switch
            {
                MusicCommand.Play => _smtc.ToggleAsync(),
                MusicCommand.Next => _smtc.NextAsync(),
                _ => _smtc.PreviousAsync()
            });
            return;
        }
        _startingPlayer = true;
        var allowed = AppSettings.AllowedSources.ToArray();
        bool Cancelled() => _closingPanel || _released || !_startingPlayer || !WantsMusic ||
            !allowed.SequenceEqual(AppSettings.AllowedSources);
        try
        {
            var last = _smtc.PlayerId ?? _lastMusicApp;
            var id = await Task.Run(()=>MusicLauncher.Choose(last,allowed));
            if (Cancelled()) return;
            if (id==null)
            {
                PlayerNotice(Sk.Tr("请在「音乐播放」里选择已安装的播放器","Choose an installed app in Music settings"));
                return;
            }
            if (_smtc.Connected && _smtc.PlayerId!=id) return;
            PlayerNotice(Sk.Tr("正在连接播放器…","Connecting to player…"));
            if (!await Task.Run(()=>MusicLauncher.Start(id)))
            {
                if (!Cancelled()) PlayerNotice(Sk.Tr("未能启动播放器","Could not start player"));
                return;
            }
            if (Cancelled()) return;
            bool handled = await _smtc.SendAfterLaunchAsync(id, command, Cancelled);
            if (!Cancelled())
            {
                PlayerNotice(handled ? null : Sk.Tr("已打开播放器，请在播放器中选歌","Player opened. Select a song in the app."));
                OnMeta(null,EventArgs.Empty);
            }
        }
        catch (Exception)
        {
            if (!Cancelled()) PlayerNotice(Sk.Tr("播放器暂时无法连接","Player could not connect"));
        }
        finally { _startingPlayer=false; }
    }

    private async void PlayerNotice(string? text)
    {
        if (_playerNotice!=null) Root.Children.Remove(_playerNotice);
        _playerNotice=null;
        if (text==null || _closingPanel || _released) return;
        var p=Palette.For(_theme);
        var box=new Border
        {
            IsHitTestVisible=false, HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Bottom, Margin=new Thickness(0,0,0,22),
            CornerRadius=new CornerRadius(24), Padding=new Thickness(24,10,24,10),
            Background=Sk.Alpha(p.Text,.94), Child=Sk.Tb(text,23,570,Sk.Brush(p.Bg))
        };
        Panel.SetZIndex(box,12);
        Root.Children.Add(_playerNotice=box);
        await Task.Delay(3200);
        if (_playerNotice==box) { Root.Children.Remove(box); _playerNotice=null; }
    }
}
