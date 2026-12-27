using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    // Windows equivalent of Motion.swift. Only the live panel owns clocks. Settings
    // renders widgets using this same window, so IsVisible alone is not sufficient.
    private bool _paintingStudio;
#if CALIBRATION
    private bool _testMotion;
#endif
    private long _quietUntil;
    private void StopMotion()
    {
        _lyricCue?.Stop();
        _artTimeout?.Stop();
        _gridLyrics.Clear();
        ResetArtworkTransition();
        _chartValues.Clear();
        _lyricRequest++;
    }

    private void QuietMotion() => _quietUntil = Environment.TickCount64 + 400;
    private bool MotionVisible =>
#if CALIBRATION
        _testMotion &&
#endif
        !_paintingStudio && _shotPath == null && _settingsShot == null && !DraftHandles &&
        !_closingPanel && !_released && !_panelHiddenForDisplay && IsVisible &&
        Environment.TickCount64 >= _quietUntil;

    private static DoubleAnimationUsingKeyFrames Glide(double from, double to, int ms,
        int delay=0, bool blend=false, bool change=false)
    {
        var curve = blend ? new KeySpline(.45,0,.2,1) : change
            ? new KeySpline(.25,.1,.25,1) : new KeySpline(.23,1,.32,1);
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior=FillBehavior.Stop };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from,TimeSpan.Zero));
        if (delay>0) animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from,TimeSpan.FromMilliseconds(delay)));
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(to,TimeSpan.FromMilliseconds(ms+delay),curve));
        return animation;
    }

    private long _titleAt = -1000, _toggleAt = -1000;
    private void IntroduceLabel(FrameworkElement label)
    {
        long elapsed = Environment.TickCount64-_titleAt;
        if (!MotionVisible || elapsed>=450) return;
        var fade=Glide(0,(double)label.GetAnimationBaseValue(OpacityProperty),450);
        fade.BeginTime=TimeSpan.FromMilliseconds(-elapsed);
        label.BeginAnimation(OpacityProperty,fade);
        if (!SystemParameters.ClientAreaAnimation) return;
        if (label.RenderTransform != Transform.Identity && label.RenderTransform is not TranslateTransform) return;
        var rise = label.RenderTransform as TranslateTransform ?? new TranslateTransform();
        label.RenderTransform = rise;
        var lift=Glide(8,0,450);
        lift.BeginTime=fade.BeginTime;
        rise.BeginAnimation(TranslateTransform.YProperty,lift);
    }

    private void FadeToggle(UIElement control,double from,double to)
    {
        long elapsed=Environment.TickCount64-_toggleAt;
        if (!MotionVisible || elapsed>=280) return;
        var fade=Glide(from,to,280);
        fade.BeginTime=TimeSpan.FromMilliseconds(-elapsed);
        control.BeginAnimation(OpacityProperty,fade);
    }

    // Decoding and SMTC can race. The old artwork may stay visible for a moment,
    // but never participates in resolution checks for the new track.
    private DispatcherTimer? _artTimeout;
    private ImageSource? _previousCover, _previousBand;
    private long _artBegan;

    private void DiscardArtwork()
    {
        ResetArtworkTransition();
        CoverArt.Source = null;
        _coverVersion++;
        ClearBackdrop();
    }

    private void HoldArtwork()
    {
        if (CoverArt.Source == null) return;
        if (!MotionVisible || _boardPage is not { HasMusic:true }) { DiscardArtwork(); return; }
        ExpireArtwork(2400);
    }

    private void ExpireArtwork(int ms)
    {
        if (_artTimeout == null)
        {
            _artTimeout = new DispatcherTimer();
            _artTimeout.Tick += (_,_) =>
            {
                _artTimeout.Stop();
                _previousBand = _previousCover = null;
                if (!_closingPanel && _hdCover == null && _coverSource == null) DiscardArtwork();
            };
        }
        _artTimeout.Interval=TimeSpan.FromMilliseconds(ms);
        _artTimeout.Start();
    }

    private void ResetArtworkTransition()
    {
        _previousCover = _previousBand = null;
        // Persistent views, in particular the wallpaper tint reused by the next
        // page, must not keep an in-flight music layer on page changes or exit.
        static void Release(Image? layer)
        {
            if (layer?.Parent is not Grid parent) return;
            int i=parent.Children.IndexOf(layer);
            if (i<1 || parent.Children[i-1] is not Image { Tag:ArtworkFrame } pending) return;
            layer.BeginAnimation(OpacityProperty,null);
            pending.Source=null;
            parent.Children.Remove(pending);
        }
        Release(CoverArt);
        Release(MusicBg);
        Release(_ambientAlbum);
    }

    private void RememberArtwork()
    {
        bool visible = MotionVisible && _boardPage is { HasMusic:true };
        _previousCover = visible ? CoverArt.Source : null;
        _previousBand = visible ? MusicBg.Source : null;
        _artBegan = Environment.TickCount64;
        // Some mixed layouts omit the cover or the backdrop altogether.
        if (_previousCover != null || _previousBand != null) ExpireArtwork(1300);
    }

    private void FadeArtwork()
    {
        if (_previousCover != null && CoverArt.IsVisible)
        {
            if (CoverArt.Parent is Border border)
            {
                border.Child = null;
                border.Child = new Grid { Children = { CoverArt } };
            }
            if (CoverArt.Parent is Grid grid) FadeGridArtwork(grid,CoverArt,false);
        }
        if (_previousBand == null) return;
        if (MusicBg.IsVisible && MusicBg.Parent is Grid background) FadeGridArtwork(background,MusicBg,true);
        if (_ambientAlbum is { IsVisible:true, Source:not null, Parent:Grid ambient })
            FadeGridArtwork(ambient,_ambientAlbum,true);
    }

    // New opaque cover over old, never two half-transparent album images over a
    // white canvas. A grid rebuild during the overlap resumes from elapsed time.
    private void FadeGridArtwork(Grid parent,FrameworkElement layer,bool backdrop)
    {
        var old = backdrop ? _previousBand : _previousCover;
        int ms = backdrop ? 1100 : 700;
        long elapsed = Environment.TickCount64 - _artBegan;
        if (old == null || elapsed >= ms || !MotionVisible) return;
        var prior = new Image
        {
            Source=old, Stretch=layer is Image img ? img.Stretch : Stretch.UniformToFill,
            Clip=layer.Clip, IsHitTestVisible=false, Opacity=(double)layer.GetAnimationBaseValue(OpacityProperty)
        };
        RenderOptions.SetBitmapScalingMode(prior,BitmapScalingMode.HighQuality);
        int i = parent.Children.IndexOf(layer);
        // Classic music views persist across rapid skips.
        if (i>0 && parent.Children[i-1] is Image { Tag:ArtworkFrame } pending)
        {
            pending.Source = null;
            parent.Children.RemoveAt(--i);
        }
        prior.Tag = ArtworkFrame;
        parent.Children.Insert(i,prior);
        var enter = Glide(0,prior.Opacity,ms,blend:true);
        enter.BeginTime = TimeSpan.FromMilliseconds(-elapsed);
        enter.Completed += (_,_) =>
        {
            if (!ReferenceEquals(prior.Parent,parent)) return;
            parent.Children.Remove(prior);
            prior.Source = null;
            layer.BeginAnimation(OpacityProperty,null);
            if (backdrop && ReferenceEquals(old,_previousBand)) _previousBand = null;
            if (!backdrop && ReferenceEquals(old,_previousCover)) _previousCover = null;
        };
        if (prior.Opacity < 1)
        {
            var leave = Glide(prior.Opacity,0,ms,blend:true);
            leave.BeginTime = enter.BeginTime;
            prior.BeginAnimation(OpacityProperty,leave);
        }
        layer.BeginAnimation(OpacityProperty,enter);
    }
    private const string ArtworkFrame = "Reverie.Crossfade";

    private bool _findingLyrics;
    private int _lyricRequest;
    private bool ShowWaveform => AppSettings.MusicRight is "spectrum" or "visualizer" || !AppSettings.Lyrics ||
        (!_findingLyrics && _lyrics is not { Count:>0 });

    internal static int LineAt(IReadOnlyList<LrcLine> lines, double seconds)
    {
        int low=0, high=lines.Count;
        while (low < high)
        {
            int mid = low + (high-low)/2;
            if (lines[mid].Time <= seconds) low = mid+1; else high = mid;
        }
        return low-1;
    }

    private DispatcherTimer? _lyricCue;
    private readonly List<Action<bool>> _gridLyrics = new();

    // The normal playhead runs at 10 Hz. Arm a one-shot for the next timestamp
    // when it comes into range and re-read the anchor at delivery, including seeks.
    private void ScheduleLyricCue(int index,TimeSpan position)
    {
        _lyricCue?.Stop();
        if (!_playing || _preview.Active || _lyricDemo || _lyrics == null || index+1>=_lyrics.Count ||
            _boardPage is not { HasMusic:true } || _closingPanel || !IsVisible) return;
        double ms = (_lyrics[index+1].Time-position.TotalSeconds)*1000;
        if (!(ms>0 && ms<=260) || _duration>TimeSpan.Zero && position>=_duration) return;
        if (_lyricCue == null)
        {
            _lyricCue = new DispatcherTimer(DispatcherPriority.Render);
            _lyricCue.Tick += (_,_) =>
            {
                _lyricCue.Stop();
                if (_playing && !_preview.Active && !_closingPanel && !_released && !_panelHiddenForDisplay &&
                    _boardPage is { HasMusic:true }) UpdateLyrics(BdPosition());
            };
        }
        _lyricCue.Interval = TimeSpan.FromMilliseconds(Math.Max(2,Math.Ceiling(ms)));
        _lyricCue.Start();
    }

    // Keep clocks, video, player controls and pointer capture alive while a line changes.
    private UIElement MovingLyrics(double width,double height,List<LrcLine> lines,Func<UIElement> build)
    {
        if (_paintingStudio || _studioFixture) return build();
        var host = new Grid { Width=width,Height=height,ClipToBounds=true,Children={build()} };
        _gridLyrics.Add(slide =>
        {
            if (!ReferenceEquals(lines,_lyrics) || host.Parent == null) return;
            var prior = slide && host.IsVisible ? CaptureLines(host) : null;
            host.Children.Clear();
            host.Children.Add(build());
            if (prior == null) return;
            host.UpdateLayout();
            MoveLines(host,prior);
        });
        return host;
    }

    private record struct LinePose(double Y,double Size,double Opacity);
    private static IEnumerable<TextBlock> LineLabels(Panel root)
    {
        foreach (UIElement element in root.Children)
        {
            if (element.Visibility != Visibility.Visible) continue;
            if (element is TextBlock label && !string.IsNullOrWhiteSpace(label.Text)) yield return label;
            if (element is Panel panel)
                foreach (var child in LineLabels(panel)) yield return child;
        }
    }
    private static double CenterY(TextBlock label,Panel host) =>
        label.TranslatePoint(new Point(0,label.ActualHeight/2),host).Y;

    private static Dictionary<int,LinePose> CaptureLines(Panel host)
    {
        var result = new Dictionary<int,LinePose>();
        foreach (var line in LineLabels(host))
            if (line.Tag is int index) result[index] = new(CenterY(line,host),line.FontSize,line.Opacity);
        return result;
    }

    private static void MoveLines(Panel host,Dictionary<int,LinePose> prior)
    {
        foreach (var label in LineLabels(host))
        {
            if (!SystemParameters.ClientAreaAnimation || label.Tag is not int index ||
                !prior.TryGetValue(index,out var from))
            {
                label.BeginAnimation(OpacityProperty,Glide(0,label.Opacity,240));
                continue;
            }
            var scale = new ScaleTransform();
            var slide = new TranslateTransform();
            double y = CenterY(label,host);
            label.RenderTransformOrigin = new Point(0,.5);
            label.RenderTransform = new TransformGroup { Children = { scale,slide } };
            var resize = Glide(from.Size/label.FontSize,1,550);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,resize);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,resize);
            slide.BeginAnimation(TranslateTransform.YProperty,Glide(from.Y-y,0,550));
            label.BeginAnimation(OpacityProperty,Glide(from.Opacity,label.Opacity,550));
        }
    }

    // The classic page can be built off screen and reused later. Start only when
    // the chart becomes visible. A minute tick that recreates an identical tile
    // must not replay its entrance. Keep values, never the visuals, in this map.
    private readonly Dictionary<string,double> _chartValues = new();
    private long _chartEnteredAt;
    private sealed record Chart(string Key,double Value,Action<double> Paint,int Delay);
    private static readonly DependencyProperty ChartProperty =
        DependencyProperty.RegisterAttached("PanelChart",typeof(Chart),typeof(MainWindow));
    private static readonly DependencyProperty ChartFrameProperty =
        DependencyProperty.RegisterAttached("ChartFrame",typeof(double),typeof(MainWindow),
            new PropertyMetadata(0d,(owner,args) =>
            {
                if (owner.GetValue(ChartProperty) is Chart chart) chart.Paint((double)args.NewValue);
            }));

    private void MarkChart(FrameworkElement element,string key,double value,Action<double> paint,int delay=0)
    {
        if (_paintingStudio || _shotPath != null || _settingsShot != null) return;
        element.IsVisibleChanged -= RevealChart;
        element.ClearValue(ChartProperty);
        element.BeginAnimation(ChartFrameProperty,null);
        element.SetValue(ChartFrameProperty,value);
        element.SetValue(ChartProperty,new Chart(key,value,paint,delay));
        element.IsVisibleChanged += RevealChart;
        if (element.IsVisible) AnimateChart(element);
    }

    private void RevealChart(object sender,DependencyPropertyChangedEventArgs args)
    {
        if ((bool)args.NewValue) AnimateChart((FrameworkElement)sender);
    }

    private void AnimateChart(FrameworkElement visual)
    {
        if (visual.GetValue(ChartProperty) is not Chart data) return;
        bool update = _chartValues.TryGetValue(data.Key,out var prior);
        if (_chartValues.Count > 512) _chartValues.Clear();
        _chartValues[data.Key] = data.Value;
        if (!MotionVisible || !SystemParameters.ClientAreaAnimation || Math.Abs(data.Value-prior)<.000001)
            return;
        visual.BeginAnimation(ChartFrameProperty,Glide(prior,data.Value,update?400:700,
            update?0:data.Delay,change:update));
    }

    private void RollQuota(TextBlock number,QuotaCard card,bool used) =>
        MarkChart(number,"value/"+card.Id,used ? card.Used : card.Remaining,
            value=>number.Text=QuotaNumbers.Percent(value));

    private void GrowBar(FrameworkElement bar,int index)
    {
        if (_paintingStudio || _shotPath!=null || _settingsShot!=null) return;
        bar.IsVisibleChanged += (_,args) =>
        {
            if (!(bool)args.NewValue || !MotionVisible || !SystemParameters.ClientAreaAnimation ||
                Environment.TickCount64 - _chartEnteredAt > 360) return;
            var scale = new ScaleTransform();
            bar.RenderTransformOrigin = new Point(.5,1);
            bar.RenderTransform = scale;
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,Glide(0,1,700,Math.Min(index*32,260)));
        };
    }

    private void DrawArc(ArcVisual arc,Point center,double radius,double start,double sweep,string key,
        FrameworkElement? dot=null)
    {
        var full = arc.Geometry;
        MarkChart(arc,key,sweep,degrees =>
        {
            arc.Geometry = degrees==sweep ? full : new PathGeometry(
                new[] { ArcFigure(center,radius,start,Math.Max(.001,degrees)) });
            arc.InvalidateVisual();
            if (dot == null) return;
            var pt = PointOnCircle(center,radius,start+degrees*360/359.9);
            Canvas.SetLeft(dot,pt.X-dot.Width*.5);
            Canvas.SetTop(dot,pt.Y-dot.Height*.5);
        });
    }
}
