using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    private PanelDraft? _draftPanel;
    private Canvas? _draftOverlay;
    private bool _comparingDraft, _draftDrag;
    private int _draftSlot;
    private string? _draftHint;
    private bool DraftHandles => _draftPanel!=null && !_comparingDraft;

    private void BeginDraft()
    {
        if (!_liveSimulator || _boardSettings==null || _boardLayout==null ||
            _preview.Active || _startingPlayer || _draftPanel!=null)return;
        int page=_page;
        var editable=_boardSettings.EditLayout(_boardCanvas.Profile).Pages;
        bool CanEdit(BoardPage p)=>p.Widgets.Count>0 && !AmbientPlan.IsSpecial(p) && editable.Any(pg=>pg.Id==p.Id);
        if (_boardPage==null || !CanEdit(_boardPage))
            page=_boardLayout.Pages.FindIndex(p=>CanEdit(p));
        if (page<0)
        {
            MessageBox.Show(this,Sk.Tr("当前轮播中没有积木页。可先在原设置中添加音乐页或用量页。",
                "Enable a widget page in the original settings first."),"Reverie");
            return;
        }
        _draftPanel=new PanelDraft(_boardSettings,_boardCanvas.Profile);
        _draftHint=null;
        _boardSettings=_draftPanel.Current;
        SwitchPage(page);
    }

    private bool DiscardDraft()
    {
        if (_draftPanel is not {Dirty:true} draft)return true;
        if (AppSettings.SavedBoard(out var code) &&
            draft.Current.Same(BoardSettings.Parse(code,BoardDocument.StorageMaxBytes) ?? new BoardSettings()))return true;
        return MessageBox.Show(this,Sk.Tr("退出会放弃当前试排。已经存入方案的版式会保留。要退出吗？",
            "Leave this draft? Saved layouts will be kept."),"Reverie",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    }

    private void EndDraft()
    {
        if (_draftPanel==null || !DiscardDraft())return;
        _draftPanel=null;
        ClearDraftOverlay();
        ReloadBoardFromSettings();
        SyncLiveProfile(true);
    }

    private void RefreshDraft(string? notice=null)
    {
        if (_draftPanel==null)return;
        _draftHint=notice;
        _boardSettings=_draftPanel.Current;
        var pages=PanelLayout(_boardSettings).Pages;
        int index=pages.FindIndex(p=>p.Id==_boardPage?.Id);
        if(index<0)index=pages.FindIndex(p=>!AmbientPlan.IsSpecial(p) && p.Id!=DayPlan.Key && p.Widgets.Count>0);
        SwitchPage(Math.Max(index,0));
    }

    private void DraftStep(bool forward)
    {
        if (_draftPanel==null || _draftDrag)return;
        _draftPanel.Step(forward);
        RefreshDraft();
    }

    private void DraftSlot(bool save)
    {
        if (_draftPanel is not {} draft)return;
        if (save && File.Exists(draft.Slot(_draftSlot)) &&
            MessageBox.Show(this,Sk.Tr("替换这个方案中已保存的版式吗？","Replace this saved layout?"),"Reverie",
                MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        bool ok=save ? draft.SaveSlot(_draftSlot) : draft.LoadSlot(_draftSlot);
        RefreshDraft(!ok ? Sk.Tr("方案读写失败，已保留试排","Could not access preset. Draft kept.")
            : save ? Sk.Tr("已存到本机，正式版未改动","Saved locally. Original unchanged.")
            : Sk.Tr("已载入试排，可撤销","Loaded into draft. Undo available."));
    }

    private void DraftToolbar(SimulatorSession s,SkBuilder b,SettingsTheme t,Action<WrapPanel,FrameworkElement> add)
    {
        if (_draftPanel is not {} d || _boardLayout==null)return;
        s.Status=null;
        if(s.Details!=null){s.Body.Children.Remove(s.Details);s.Details=null;}
        void Tool(FrameworkElement c)=>add(s.Controls,c);
        Tool(b.Text(Sk.Tr("版式试排","Edit layout"),14,650));
        Tool(b.Button(Sk.Tr("撤销","Undo"),()=>DraftStep(false),enabled:d.CanUndo));
        Tool(b.Button(Sk.Tr("重做","Redo"),()=>DraftStep(true),enabled:d.CanRedo));
        Tool(b.Button(Sk.Tr("对照","Compare"),CompareDraft));
        Tool(b.Choice(Sk.Tr("本机方案","Local preset"),
            [(Sk.Tr("工作","Work"),"0"),(Sk.Tr("听歌","Music"),"1"),(Sk.Tr("睡眠","Sleep"),"2"),(Sk.Tr("游戏","Game"),"3")],
            _draftSlot.ToString(),id=>{_draftSlot=int.Parse(id);_draftHint=null;UpdateSimulatorChrome();}));
        Tool(b.Button(Sk.Tr("存入方案","Save preset"),()=>DraftSlot(true)));
        Tool(b.Button(Sk.Tr("载入","Load"),()=>DraftSlot(false),enabled:File.Exists(d.Slot(_draftSlot))));
        Tool(b.Button(Sk.Tr("送到工作台","Send to studio"),SendDraft,SkTone.Primary,enabled:d.Dirty));
        Tool(b.Button(Sk.Tr("退出试排","Exit editor"),EndDraft));
        var editable=d.Current.EditLayout(d.Profile).Pages;
        for(int i=0;i<_boardLayout.Pages.Count;i++)
        {
            var page=_boardLayout.Pages[i];
            if(AmbientPlan.IsSpecial(page) || page.Widgets.Count==0 || editable.All(pg=>pg.Id!=page.Id))continue;
            int index=i;
            add(s.Tabs,b.Button(page.TabTitle(index),()=>{_draftHint=null;SwitchPage(index);},index==_page?SkTone.Primary:SkTone.Ghost));
        }
        add(s.Tabs,b.Text(_draftHint ?? Sk.Tr("拖动换位  ·  拉边调整大小  ·  试排不会改动正式版",
            "Drag to move  ·  Pull edges to resize  ·  Preview only"),13,480,Sk.Brush(t.Text2),true));
    }

    private void ClearDraftOverlay()
    {
        if (_draftOverlay==null)return;
        Root.Children.Remove(_draftOverlay);
        _draftOverlay=null;
        _draftDrag=false;
    }

    private void DrawDraftOverlay()
    {
        ClearDraftOverlay();
        if (!DraftHandles || _boardLayout==null || _boardPage is not {} page)return;
        var canvas=_draftOverlay=new Canvas { Width=Root.Width,Height=Root.Height,
            Background=Brushes.Transparent,ClipToBounds=true };
        Panel.SetZIndex(canvas,1000);
        Root.Children.Add(canvas);
        var theme=SettingsTheme.For(_theme);
        var grid=_boardLayout.Grid;
        var engine=new MagneticGridEngine(grid,Root.Width,Root.Height);
        foreach(var widget in page.Widgets)
        {
            var r=engine.WidgetFrame(widget,BdGlobalCover());
            var outline=new Border {Width=r.Width,Height=r.Height,CornerRadius=new CornerRadius(18),
                BorderThickness=new Thickness(3),BorderBrush=Sk.Alpha(theme.Accent,.85),
                Background=Sk.Alpha(theme.Accent,.045),Cursor=Cursors.SizeAll};
            Canvas.SetLeft(outline,r.X);
            Canvas.SetTop(outline,r.Y);
            canvas.Children.Add(outline);
            AttachDrag(outline,null,false);
            foreach(var side in new[]{(true,false),(true,true),(false,false),(false,true)})
            {
                var (horizontal,leading)=side;
                var handle=new Border {Width=horizontal?26:64,Height=horizontal?64:26,
                    Background=Brushes.Transparent,Cursor=horizontal?Cursors.SizeWE:Cursors.SizeNS,
                    Child=new Border {Width=horizontal?9:44,Height=horizontal?44:9,CornerRadius=new(6),
                        BorderBrush=Brushes.White,BorderThickness=new(1.5),Background=Sk.Brush(theme.Accent)}};
                Canvas.SetLeft(handle,horizontal?(leading?r.Left:r.Right-handle.Width):r.Left+(r.Width-handle.Width)/2);
                Canvas.SetTop(handle,horizontal?r.Top+(r.Height-handle.Height)/2:(leading?r.Top:r.Bottom-handle.Height));
                canvas.Children.Add(handle);
                AttachDrag(handle,horizontal?ResizeAxis.Horizontal:ResizeAxis.Vertical,leading);
            }

            void AttachDrag(Border element,ResizeAxis? axis,bool leading)
            {
                Point origin=default;
                BoardSettings? candidate=null;
                (int,int) delta=default;
                var dropMark=new Border {BorderBrush=Sk.Brush(theme.Accent),BorderThickness=new Thickness(4),
                    CornerRadius=new(18),Background=Sk.Alpha(theme.Accent,.24),IsHitTestVisible=false};
                void Move(Point point)
                {
                    int dx=(int)Math.Round((point.X-origin.X)/(engine.Cell.W+grid.Gap));
                    int dy=(int)Math.Round((point.Y-origin.Y)/(engine.Cell.H+grid.Gap));
                    if(delta==(dx,dy))return;
                    delta=(dx,dy);
                    candidate=_draftPanel?.Change(page.Id,widget.Id,dx,dy,axis,leading);
                    canvas.Children.Remove(dropMark);
                    var next=candidate?.EditLayout(_boardCanvas.Profile).Pages.Find(p=>p.Id==page.Id)?.Widgets.Find(w=>w.Id==widget.Id);
                    if(next==null)return;
                    var bounds=engine.WidgetFrame(next,BdGlobalCover());
                    dropMark.Width=bounds.Width;dropMark.Height=bounds.Height;
                    Canvas.SetLeft(dropMark,bounds.Left);Canvas.SetTop(dropMark,bounds.Top);
                    canvas.Children.Add(dropMark);
                }
                element.MouseLeftButtonDown+=(_,e)=>{
                    e.Handled=true;
                    origin=e.GetPosition(canvas);
                    delta=default;candidate=null;
                    _draftDrag=element.CaptureMouse();
                };
                element.MouseMove+=(_,e)=>{if(element.IsMouseCaptured)Move(e.GetPosition(canvas));};
                element.LostMouseCapture+=(_,_)=>{_draftDrag=false;canvas.Children.Remove(dropMark);candidate=null;};
                element.MouseLeftButtonUp+=(_,e)=>{
                    if(!element.IsMouseCaptured)return;
                    Move(e.GetPosition(canvas));
                    var commit=candidate;
                    element.ReleaseMouseCapture();
                    e.Handled=true;
                    if(commit!=null && _draftPanel?.Set(commit)==true)RefreshDraft();
                };
            }
        }
    }

    private (BitmapSource Before,BitmapSource After)? CaptureDraftPair()
    {
        if (_draftPanel is not {} d || _boardPage is not {} page)return null;
        var id=page.Id;
        int index=_page;
        _comparingDraft=true;
        ClearDraftOverlay();
        try
        {
            BitmapSource? Capture(BoardSettings board)
            {
                _boardSettings=board;
                int pos=PanelLayout(board).Pages.FindIndex(p=>p.Id==id);
                if(pos<0)return null;
                SwitchPage(pos);
                return SimulatorImage();
            }
            var a=Capture(d.Baseline);
            var b=Capture(d.Current);
            return a==null || b==null ? null : (a,b);
        }
        finally
        {
            _comparingDraft=false;
            _boardSettings=d.Current;
            SwitchPage(index);
        }
    }

    private void CompareDraft()
    {
        if(CaptureDraftPair() is not {} pair)
        {
            _draftHint=Sk.Tr("原版式没有这一页","This page is new");
            UpdateSimulatorChrome();
            return;
        }
        var t=SettingsTheme.For(_theme);
        bool wide=Root.Width/Root.Height>1.65;
        var dialog=new Window {Owner=this,Title=Sk.Tr("版式对照","Compare layouts"),
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=SettingsTheme.WindowBrush(t),
            Width=Math.Min(1240,SystemParameters.WorkArea.Width*.92),Height=Math.Min(800,SystemParameters.WorkArea.Height*.9),
            MinWidth=400,MinHeight=300,ShowInTaskbar=false};
        var body=new System.Windows.Controls.Primitives.UniformGrid{Rows=wide?2:1,Columns=wide?1:2,Margin=new(14)};
        foreach(var (name,image) in new[]{(Sk.Tr("已保存","Saved"),pair.Before),(Sk.Tr("当前试排","Draft"),pair.After)})
        {
            var cell=new DockPanel{Margin=new Thickness(8)};
            var label=new SkBuilder(t,()=>{}).Text(name,15,650,Sk.Brush(t.Text));
            DockPanel.SetDock(label,Dock.Top);
            label.Margin=new Thickness(0,0,0,6);
            cell.Children.Add(label);
            cell.Children.Add(new Image{Source=image,Stretch=Stretch.Uniform});
            body.Children.Add(cell);
        }
        dialog.Content=body;
        ThemedFrame.Attach(dialog)?.Refresh(t);
        dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)dialog.Close();};
        dialog.ShowDialog();
    }
}
