using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReverieWin;

/// <summary>Media follows the visual tree. Only the live wallpaper may opt into audio.</summary>
internal sealed class AmbientSurface : Grid, IDisposable
{
    internal Services.WallpaperItem? ScenePreview { get; set; }
    internal bool HasSceneFrame { get; private set; }
    private CancellationTokenSource? _render;
    private bool _attempted;

    internal void CancelPreview()
    {
        _render?.Cancel();
        _render=null;
    }

    private async Task RenderSceneAsync(Services.WallpaperItem project)
    {
        using var request=new CancellationTokenSource();
        _render=request;
        try
        {
            var frame=await Services.WallpaperEngine.SceneFrameAsync(project,request.Token);
            if(request.IsCancellationRequested || _disposed || !Active || ScenePreview!=project || _render!=request)return;
            _attempted=true;
            if(frame==null)return;
            // The downloaded preview can still be decoding on another thread.
            _load?.Cancel();
            _load=null;
            _image=frame;
            HasSceneFrame=true;
            FellBack=false;
            _lake?.Animate(false);
            RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
            InvalidateVisual();
            SourceChanged?.Invoke();
        }
        catch(OperationCanceledException) { }
        catch(Exception ex) { _attempted=true; System.Diagnostics.Debug.WriteLine(ex); }
        finally { if(_render==request)_render=null; }
    }
    private string? _path;
    private double _focus = .5;
    private bool _animate = true, _disposed, _ready, _running;
    private BitmapSource? _image;
    private MediaPlayer? _player;
    private bool _audioEnabled;
    internal void EnableAudio(bool enabled)
    {
        _audioEnabled=enabled;
        if(_player==null)return;
        bool audible=enabled && _running && Active;
        _player.IsMuted=!audible;
        _player.Volume=audible ? .5 : 0;
    }
    private Window? _host;
    private CancellationTokenSource? _load;
    private MoonLake? _lake;
    internal bool Moonlit { get; private set; }
    internal bool PlayingSilently=>_ready && _running && _player is {IsMuted:true,HasVideo:true};
#if CALIBRATION
    internal double Framing=>_focus;
#endif
    internal bool CanPanVertically
    {
        get
        {
            int w=_image?.PixelWidth??_player?.NaturalVideoWidth??0;
            int h=_image?.PixelHeight??_player?.NaturalVideoHeight??0;
            return w==0 || h==0 || RenderSize.Width==0 || RenderSize.Width*h/w-RenderSize.Height>.5;
        }
    }

    internal bool FellBack { get; private set; }
    internal event Action? SourceChanged;

    public AmbientSurface()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        Loaded += Enter;
        Unloaded += Exit;
        IsVisibleChanged += VisibilityChanged;
    }

    internal void SetSource(string? path, double focus, string theme, bool animate = true)
    {
        if (_disposed) return;
        Moonlit=theme=="pink";
        SetFocus(focus);
        _animate = animate;
        if (string.IsNullOrWhiteSpace(path)) path = null;
        if (!string.Equals(path,_path,StringComparison.OrdinalIgnoreCase))
        {
            ReleaseMedia();
            _path = path;
            FellBack = false;
        }
        Refresh();
        InvalidateVisual();
    }

    // Dragging moves the crop only. Neither re-open the source nor seek a video.
    internal void SetFocus(double value)
    {
        _focus=double.IsFinite(value)?Math.Clamp(value,0,1):.5;
        InvalidateVisual();
    }

    private void Enter(object sender,RoutedEventArgs args)
    {
        if (_host != null) _host.StateChanged -= WindowChanged;
        _host = Window.GetWindow(this);
        if (_host != null) _host.StateChanged += WindowChanged;
        Refresh();
    }

    private void Exit(object? sender,RoutedEventArgs? args)
    {
        if (_host != null) _host.StateChanged -= WindowChanged;
        _host = null;
        CancelPreview();
        ReleaseMedia();
        _lake?.Animate(false);
        FellBack = false;
    }

    private void WindowChanged(object? sender,EventArgs args) => Refresh();
    private void VisibilityChanged(object sender,DependencyPropertyChangedEventArgs args) => Refresh();
    private bool Active => !_disposed && IsLoaded && IsVisible && _host?.WindowState != WindowState.Minimized;

    private void Refresh()
    {
        bool active = Active;
        if(!active) CancelPreview();
        else if(!_attempted && _render==null && ScenePreview is {} scene) _=RenderSceneAsync(scene);
        if (active && _path is {} path && _load==null && _image==null && _player==null && !FellBack)
            Load(path);
        bool motion = active && _animate;
        if(Moonlit && _image==null && !_ready) _lake??=new MoonLake();
        _lake?.Animate(Moonlit && motion && _image==null && !_ready && SystemParameters.ClientAreaAnimation);
        if (_ready && _player != null && motion != _running)
        {
            _running = motion;
            try
            {
                EnableAudio(_audioEnabled);
                if (motion) _player.Play();
                else _player.Pause();
            }
            catch { Fallback(); }
        }
    }

    private async void Load(string path)
    {
        using var request = new CancellationTokenSource();
        _load = request;
        var cancel = request.Token;
        var ui = Dispatcher;
        try
        {
            if (!Path.IsPathFullyQualified(path) || !Uri.TryCreate(path,UriKind.Absolute,out var uri)
                || !uri.IsFile || uri.IsUnc) throw new IOException();
            bool video = Services.WallpaperEngine.Video(path);
            var image = await Task.Run(() =>
            {
                if (!File.Exists(path)) throw new FileNotFoundException();
                return video ? null : Decode(path,cancel);
            },cancel).ConfigureAwait(false);
            await ui.InvokeAsync(() =>
            {
                if (cancel.IsCancellationRequested) return;
                _load = null;
                if (image != null)
                {
                    _image = image;
                    Refresh();
                    InvalidateVisual();
                    SourceChanged?.Invoke();
                }
                else
                {
                    var player = new MediaPlayer { Volume = 0, IsMuted = true, ScrubbingEnabled = true };
                    _player = player;
                    player.MediaOpened += Opened;
                    player.MediaFailed += Failed;
                    player.MediaEnded += Ended;
                    player.Open(uri);
                }
            });
        }
        catch
        {
            if (cancel.IsCancellationRequested || ui.HasShutdownStarted) return;
            try
            {
                await ui.InvokeAsync(() =>
                {
                    if (cancel.IsCancellationRequested || _path != path || _disposed) return;
                    _load = null;
                    Fallback();
                });
            }
            catch (OperationCanceledException) { }
        }
    }

    private static BitmapSource Decode(string path,CancellationToken cancel)
    {
        using var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        var source = BitmapFrame.Create(file,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
        int width = source.PixelWidth, height = source.PixelHeight;
        if (width < 1 || height < 1) throw new InvalidDataException();
        cancel.ThrowIfCancellationRequested();
        file.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = file;
        if (Math.Max(width,height)>4096)
        {
            if (width>height) image.DecodePixelWidth = 4096;
            else image.DecodePixelHeight = 4096;
        }
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void Opened(object? sender,EventArgs args)
    {
        if (_player is not {} player || player!=sender) return;
        if (!player.HasVideo || player.NaturalVideoWidth<=0 || player.NaturalVideoHeight<=0)
        {
            Fallback();
            return;
        }
        _ready = true;
        try
        {
            player.Pause();
            player.Position = TimeSpan.Zero;
        }
        catch { Fallback(); return; }
        Refresh();
        InvalidateVisual();
        SourceChanged?.Invoke();
    }

    private void Ended(object? sender,EventArgs args)
    {
        if (_player is not {} player || player!=sender) return;
        try
        {
            player.Position = TimeSpan.Zero;
            if (_running) player.Play();
        }
        catch { Fallback(); }
    }

    private void Failed(object? sender,ExceptionEventArgs args)
    {
        if (sender == _player) Fallback();
    }

    private void Fallback()
    {
        ReleaseMedia();
        FellBack = true;
        Refresh();
        InvalidateVisual();
        SourceChanged?.Invoke();
    }

    private void ReleaseMedia()
    {
        _load?.Cancel();
        _load = null;
        _image = null;
        if(HasSceneFrame){HasSceneFrame=false;_attempted=false;}
        _ready = _running = false;
        if (_player is {} player)
        {
            player.IsMuted=true;
            _player = null;
            player.MediaOpened -= Opened;
            player.MediaFailed -= Failed;
            player.MediaEnded -= Ended;
            player.Close();
        }
    }

    internal static Rect Crop(Size box,int width,int height,double focus)
    {
        double scale = Math.Max(box.Width/width,box.Height/height);
        double w = width*scale, h = height*scale;
        return new Rect((box.Width-w)/2,(box.Height-h)*focus,w,h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (RenderSize.Width<=0 || RenderSize.Height<=0 || _disposed) return;
        if (_image is {} image)
            dc.DrawImage(image,Crop(RenderSize,image.PixelWidth,image.PixelHeight,_focus));
        else if (_ready && _player is {} video && video.NaturalVideoWidth>0 && video.NaturalVideoHeight>0)
            dc.DrawVideo(video,Crop(RenderSize,video.NaturalVideoWidth,video.NaturalVideoHeight,_focus));
        else if(Moonlit)
            (_lake??=new MoonLake()).Draw(dc,Crop(RenderSize,1920,462,.5));
        else
            SeaSunset.Draw(dc,RenderSize);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelPreview();
        Loaded -= Enter;
        Unloaded -= Exit;
        IsVisibleChanged -= VisibilityChanged;
        Exit(null,null);
        SourceChanged = null;
        InvalidateVisual();
    }
}
