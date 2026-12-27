using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using ReverieWin.Services;

namespace ReverieWin;

public partial class SettingsWindow
{
    private Action? _cancelStudioGesture;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _cancelStudioGesture is { } cancel)
        {
            e.Handled = true;
            cancel();
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    // One instance per stage. The Viewbox can scale independently of monitor DPI,
    // so use the transformed mouse coordinates of the Canvas rather than screen pixels.
    private sealed class StudioStage
    {
        private readonly SettingsWindow _owner;
        private readonly Canvas _host;
        private readonly Canvas _overlay;
        private readonly MagneticGridEngine _engine;
        private readonly BoardPage _page;
        private readonly double _zoom;
        private readonly Rectangle _guide;
        private GridSlot? _target;

        public StudioStage(SettingsWindow owner, Canvas host, Canvas overlay, MagneticGridEngine engine, BoardPage page, double zoom)
        {
            _owner=owner;
            _host=host;
            _overlay=overlay;
            _engine=engine;
            _page=page;
            _zoom=zoom;
            _guide=new Rectangle
            {
                RadiusX=7, RadiusY=7, Stroke=Sk.Brush(owner._t.Accent), StrokeThickness=1.5,
                Fill=Sk.Alpha(owner._t.Accent,.18), Visibility=Visibility.Collapsed, IsHitTestVisible=false
            };
            Panel.SetZIndex(_guide,1);
            host.Children.Add(_guide);
        }

        public void Pick(GridSlot cell)
        {
            _target=_target?.Same(cell)==true ? null : cell;
            Highlight(_target);
        }

        public GridSlot? ClickSlot(WidgetKind kind)
        {
            if (_target is null) return _owner.StudioFirstFreeSlot(_engine.Grid,_page.Widgets,kind);
            var preferred=StudioPlacement.Medium(_engine.Grid,kind);
            preferred.Col=_target.Col;
            preferred.Row=_target.Row;
            return _engine.Grid.CanPlace(preferred,_page.Widgets) ? preferred : _target;
        }

        private void Highlight(GridSlot? slot)
        {
            if (slot is null) { _guide.Visibility=Visibility.Collapsed; return; }
            var frame=_engine.Frame(slot);
            Canvas.SetLeft(_guide,frame.X*_zoom);
            Canvas.SetTop(_guide,frame.Y*_zoom);
            _guide.Width=frame.Width*_zoom;
            _guide.Height=frame.Height*_zoom;
            _guide.Visibility=Visibility.Visible;
        }

        // A click and a drag share the same mouse capture. Movement is visual only
        // until release, so cancellation never changes the draft or its undo history.
        private void Gesture(FrameworkElement source, Action click, Action<Point,Vector> preview, Action commit, Action clear)
        {
            Point start=default, initial=default;
            bool pressed=false, moving=false;
            void Cancel()
            {
                if (!pressed) return;
                pressed=false;
                _owner._cancelStudioGesture=null;
                if (source.IsMouseCaptured) source.ReleaseMouseCapture();
                if (moving) clear();
                Highlight(_target);
            }
            void Track(MouseEventArgs e)
            {
                var delta=e.GetPosition(_overlay)-initial;
                if (!moving && delta.LengthSquared<100) return;
                moving=true;
                var point=e.GetPosition(_host);
                preview(new Point(point.X/_zoom,point.Y/_zoom),(point-start)/_zoom);
            }
            source.PreviewMouseLeftButtonDown+=(_,e)=>
            {
                // The four resize handles manage their own capture.
                if (source is Grid && e.OriginalSource is Rectangle { Cursor: { } c }
                    && (c==Cursors.SizeWE || c==Cursors.SizeNS)) return;
                _owner._cancelStudioGesture?.Invoke();
                if (!source.CaptureMouse()) return;
                initial=e.GetPosition(_overlay);
                start=e.GetPosition(_host);
                moving=false;
                pressed=true;
                _owner._cancelStudioGesture=Cancel;
                e.Handled=true;
            };
            source.PreviewMouseMove+=(_,e)=>
            {
                if (!pressed) return;
                if (e.LeftButton!=MouseButtonState.Pressed) { Cancel(); return; }
                Track(e);
                e.Handled=true;
            };
            source.PreviewMouseLeftButtonUp+=(_,e)=>
            {
                if (!pressed) return;
                Track(e);
                bool inside=new Rect(source.RenderSize).Contains(e.GetPosition(source));
                Cancel();
                e.Handled=true;
                if (moving) commit();
                else if (inside) click();
            };
            source.LostMouseCapture+=(_,_)=>Cancel();
            source.Unloaded+=(_,_)=>Cancel();
        }

        public void AttachTile(Button button, WidgetKind kind, Action<GridSlot?> add)
        {
            Border? floating=null;
            GridSlot? slot=null;
            bool onBoard=false;
            Gesture(button,()=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button)),
                (point,_)=>
                {
                    if (floating==null)
                    {
                        var t=_owner._t;
                        floating=new Border
                        {
                            Background=t.PanelBrush, BorderBrush=Sk.Alpha(t.Accent,.6), BorderThickness=new Thickness(1),
                            CornerRadius=new CornerRadius(12), Padding=new Thickness(8), IsHitTestVisible=false,
                            Child=_owner._thumbs.TryGetValue(kind,out var image)
                                ? new Image { Source=image, Width=image.Width, Height=image.Height }
                                : Sk.Tb(WidgetKinds.Title(kind),14,600,Sk.Brush(t.Text)),
                            Effect=new DropShadowEffect { Color=t.ShadowTint, BlurRadius=12, ShadowDepth=6, Direction=270, Opacity=.32 }
                        };
                        _overlay.Children.Add(floating);
                        floating.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                    }
                    var p=_host.TranslatePoint(new Point(point.X*_zoom,point.Y*_zoom),_overlay);
                    Canvas.SetLeft(floating,p.X-floating.DesiredSize.Width/2);
                    Canvas.SetTop(floating,p.Y-floating.DesiredSize.Height/2);
                    onBoard=new Rect(0,0,_engine.CanvasW,_engine.CanvasH).Contains(point);
                    slot=StudioPlacement.Landing(_engine,kind,point,_page.Widgets);
                    floating.Opacity=slot==null ? .95 : .8;
                    Highlight(slot);
                },
                ()=>{ if (onBoard) add(slot); },
                ()=>{ if (floating!=null) _overlay.Children.Remove(floating); floating=null; });
        }

        public void AttachHandle(Grid tile, BoardWidget widget, BoardProfile profile, ResizeAxis axis, bool leading)
        {
            bool across=axis==ResizeAxis.Horizontal;
            var handle = new Rectangle
            {
                Width=across ? 8 : 22, Height=across ? 22 : 8,
                Fill=Brushes.White, Stroke=Sk.Brush(_owner._t.Accent), StrokeThickness=1, RadiusX=4, RadiusY=4,
                HorizontalAlignment=across ? (leading ? HorizontalAlignment.Left : HorizontalAlignment.Right) : HorizontalAlignment.Center,
                VerticalAlignment=across ? VerticalAlignment.Center : (leading ? VerticalAlignment.Top : VerticalAlignment.Bottom),
                Cursor=across ? Cursors.SizeWE : Cursors.SizeNS,
                ToolTip=Sk.Tr("拖动改大小","Drag to resize")
            };
            tile.Children.Add(handle);
            GridSlot slot=widget.Slot;
            bool limited=false;
            void Preview(Point _,Vector delta)
            {
                var grid=_engine.Grid;
                double step=(across ? _engine.Cell.W : _engine.Cell.H)+grid.Gap;
                double movement=(across ? delta.X : delta.Y)*(leading ? -1 : 1);
                int span=across ? widget.Slot.ColSpan : widget.Slot.RowSpan;
                int request=span+(int)Math.Round(movement/step,MidpointRounding.AwayFromZero);
                slot=BoardStudio.ResizedSlot(widget,request,axis,leading,grid,_page.Widgets);
                limited=request!=(across ? slot.ColSpan : slot.RowSpan);
                Highlight(slot);
            }
            void Finish()
            {
                var notice=limited ? Sk.Tr($"已到可用边界 · {slot.ColSpan}×{slot.RowSpan}",
                    $"Reached available space · {slot.ColSpan}×{slot.RowSpan}") : null;
                _owner.PlaceStudioWidget(profile,_page.Id,widget.Id,MagneticGrid.DropResult.Place(slot),notice);
            }
            Gesture(handle,()=>{},Preview,Finish,()=>{});
        }

        public void AttachWidget(Grid tile, BoardWidget widget, BoardProfile profile)
        {
            MagneticGrid.DropResult? drop=null;
            Grid? neighbour=null;
            GridSlot? previous=null;
            tile.Cursor=Cursors.Hand;
            void Shift(Grid other, Vector delta)
            {
                var current=other.RenderTransform.Value;
                var transform=new TranslateTransform(delta.X,delta.Y);
                other.RenderTransform=transform;
                if (!SystemParameters.ClientAreaAnimation) return;
                var duration=new Duration(TimeSpan.FromMilliseconds(140));
                DoubleAnimation Ease(double from,double to) => new(from,to,duration)
                {
                    EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop
                };
                transform.BeginAnimation(TranslateTransform.XProperty,Ease(current.OffsetX,delta.X));
                transform.BeginAnimation(TranslateTransform.YProperty,Ease(current.OffsetY,delta.Y));
            }
            void Select()
            {
                _owner._studioSelected=widget.Id;
                _owner._studioNotice=null;
                _owner.RebuildAll();
            }
            void Finish()
            {
                if (drop==null) { _owner.NoStudioRoom(); return; }
                _owner.PlaceStudioWidget(profile,_page.Id,widget.Id,drop);
            }
            var follow=new TranslateTransform();
            Gesture(tile,Select,(_,delta)=>
            {
                if (tile.RenderTransform!=follow)
                {
                    Panel.SetZIndex(tile,2);
                    tile.RenderTransform=follow;
                    tile.Opacity=.94;
                    if (SystemParameters.ClientAreaAnimation)
                        tile.Effect=new DropShadowEffect { Color=Colors.Black, BlurRadius=10, ShadowDepth=5, Direction=270, Opacity=.32 };
                }
                follow.X=delta.X*_zoom;
                follow.Y=delta.Y*_zoom;
                drop=StudioPlacement.Move(_engine,widget,delta,_page.Widgets);
                Highlight(drop?.NewSlot);
                var partner=drop?.SwappedId is string id
                    ? _host.Children.OfType<Grid>().FirstOrDefault(g=>g.Tag is BoardWidget w && w.Id==id) : null;
                if (neighbour!=null && neighbour!=partner) Shift(neighbour,new Vector());
                if (partner?.Tag is BoardWidget other && drop?.OtherNewSlot is { } next &&
                    (partner!=neighbour || previous==null || !next.Same(previous)))
                {
                    var offset=_engine.Frame(next).TopLeft-_engine.Frame(other.Slot).TopLeft;
                    Shift(partner,offset*_zoom);
                }
                neighbour=partner;
                previous=drop?.OtherNewSlot;
            },Finish,()=>
            {
                tile.RenderTransform=Transform.Identity;
                Panel.SetZIndex(tile,0);
                tile.Opacity=1;
                tile.Effect=null;
                if (neighbour!=null) neighbour.RenderTransform=Transform.Identity;
                neighbour=null;
                previous=null;
            });
        }
    }

    private void NoStudioRoom()
    {
        _studioNotice=L("这里放不下，请先挪开或缩小旁边的积木。","No room here. Move or shrink a nearby widget.");
        RebuildAll();
    }

    private void PlaceStudioWidget(BoardProfile profile, string pageId, string widgetId, MagneticGrid.DropResult drop, string? notice=null)
    {
        if (_studioDraft==null) return;
        var layout=_studioDraft.EditLayout(profile);
        var page=layout.Pages.Find(p=>p.Id==pageId);
        if (page==null || !StudioPlacement.ApplyMove(layout.Grid,page,widgetId,drop)) return;
        StudioSaveLayout(layout,profile);
        _studioNotice=notice;
        _studioSelected=widgetId;
        RebuildAll();
    }
}
