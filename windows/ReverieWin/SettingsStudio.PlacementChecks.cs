#if CALIBRATION
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ReverieWin.Services;

namespace ReverieWin;

internal static class StudioPlacementChecks
{
    public static void Run()
    {
        static void Check(bool ok,string what)
        {
            if (!ok) throw new InvalidOperationException("Studio placement: "+what);
        }
        var sizes = new[]
        {
            (BoardProfile.ultrawide,(2,1),(4,1),(5,2)),
            (BoardProfile.landscape,(2,1),(2,2),(3,3)),
            (BoardProfile.square,(1,1),(2,1),(2,2)),
            (BoardProfile.portrait,(1,1),(2,1),(2,2))
        };
        foreach (var (profile,small,medium,large) in sizes)
        {
            var grid=MagneticGrid.Standard(profile);
            foreach (var (tier,span) in new[] { (WidgetSize.S,small),(WidgetSize.M,medium),(WidgetSize.L,large) })
            {
                var tile=BoardLayout.Widget(WidgetKind.focusTimer,grid.Columns-1,grid.Rows-1,1,1);
                var slot=StudioPlacement.Retier(grid,tile,tier,[tile])!;
                Check(slot!=null && grid.Contains(slot) && StudioPlacement.Tier(grid,slot)==tier &&
                    (slot.ColSpan,slot.RowSpan)==span && slot.Col==grid.Columns-span.Item1 &&
                    slot.Row==grid.Rows-span.Item2,"edge retier "+profile+tier);
            }
            var engine=new MagneticGridEngine(grid,1920,1080);
            foreach (var kind in WidgetKinds.All.Where(StudioPlacement.HasTiers))
            {
                var slot=StudioPlacement.Landing(engine,kind,new Point(1918,1075),[]);
                // Gallery defaults differ from the explicit S/M/L controls for
                // the two pre-existing data widgets, as in BoardModel.swift.
                var preferred=kind.IsDesk() ? medium : grid.SpanFor(WidgetSize.M,kind);
                Check(slot!=null && grid.Contains(slot) && (slot.ColSpan,slot.RowSpan)==preferred,
                    "gallery "+profile+kind);
            }
        }

        var wide=MagneticGrid.Standard(BoardProfile.ultrawide);
        var stage=new MagneticGridEngine(wide,1920,462);
        var a=BoardLayout.Widget(WidgetKind.systemStatus,0,0,4,1);
        var b=BoardLayout.Widget(WidgetKind.weather,4,0,2,1);
        var page=new BoardPage { Widgets=[a,b] };
        var original=page.Clone();
        var desired=StudioPlacement.Move(stage,a,new Vector((stage.Cell.W+wide.Gap)*2,0),page.Widgets);
        Check(desired is { IsSwap:true, NewSlot.Col:2, OtherNewSlot.Col:0 } && page.Same(original),"preflight swap does not edit");
        var cancel=StudioPlacement.Move(stage,a,new Vector(0,0),page.Widgets);
        Check(cancel is { IsSwap:false } && cancel.NewSlot.Same(a.Slot) && page.Same(original),"return to start");
        var stale=MagneticGrid.DropResult.Swap(b.Id,desired!.NewSlot,desired.NewSlot);
        Check(!StudioPlacement.ApplyMove(wide,page,a.Id,stale) && page.Same(original),"stale swap is atomic");
        Check(StudioPlacement.ApplyMove(wide,page,a.Id,desired) && a.Slot.Col==2 && b.Slot.Col==0 &&
            !a.Slot.Overlaps(b.Slot),"commit exact preview");
        var smaller=BoardStudio.ResizedSlot(a,3,ResizeAxis.Horizontal,true,wide,page.Widgets);
        Check(smaller.Col==3 && smaller.ColSpan==3 && StudioPlacement.Tier(wide,smaller)==null,"custom size, opposite edge fixed");
        var wall=BoardLayout.Widget(WidgetKind.musicCover,1,0,16,2);
        var one=BoardLayout.Widget(WidgetKind.weather,0,0,1,1);
        var only=new Point(stage.Frame(one.Slot).Left+1,stage.Frame(one.Slot).Bottom+2*wide.Gap);
        Check(StudioPlacement.Landing(stage,WidgetKind.weather,only,[wall,one]) is { Row:1, Col:0, ColSpan:1, RowSpan:1 },
            "exact free cell fallback");
        Check(StudioPlacement.Landing(stage,WidgetKind.weather,new Point(-1,10),[])==null,"cancel outside");
        Check(StudioPlacement.Landing(stage,WidgetKind.weather,new Point(1440,200),[wall])==null,"reject occupied cell");
        Check(StudioPlacement.Retier(wide,one,WidgetSize.L,[wall,one])==null && one.Slot.ColSpan==1,"full page unchanged");
        var blocker=BoardLayout.Widget(WidgetKind.costDetail,1,0,3,2);
        Check(StudioPlacement.Retier(wide,one,WidgetSize.M,[one,blocker]) is { Col:4, Row:0, ColSpan:4 },
            "nearest opening");
        if (Application.Current?.MainWindow is MainWindow host) new SettingsWindow(host).CheckStudioTiers();
    }
}

public partial class SettingsWindow
{
    // Exercise the actual WPF buttons without showing a window, simulating input
    // on the desktop or applying the draft to the saved profile.
    internal void CheckStudioTiers()
    {
        const BoardProfile profile=BoardProfile.ultrawide;
        var saved=AppSettings.BoardLayout;
        var tile=BoardLayout.Widget(WidgetKind.focusTimer,13,0,4,1);
        var page=new BoardPage { Source="shared", Widgets=[tile] };
        var draft=new BoardSettings();
        var layout=draft.EditLayout(profile);
        layout.Pages.Add(page);
        draft.Save(layout,profile);
        _studioScreen="ultrawide";
        _studioDraft=draft;
        _studioPageId=page.Id;
        _studioSelected=tile.Id;
        _pane=SettingsPane.Studio;
        RebuildAll();
        GridSlot Current() => _studioDraft!.EditLayout(profile).Pages.Single(p=>p.Id==page.Id).Widgets.Single().Slot;
        void Pick(string label,int width)
        {
            Card.Measure(new Size(width,720));
            Card.Arrange(new Rect(0,0,width,720));
            Card.UpdateLayout();
            var button=MainWindow.Descendants(Card).OfType<Button>().Single(x=>AutomationProperties.GetName(x)==label);
            var bounds=button.TransformToAncestor(Card).TransformBounds(new Rect(button.RenderSize));
            if (button.ActualWidth<12 || !new Rect(Card.RenderSize).Contains(bounds))
                throw new InvalidOperationException("Clipped studio size "+label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Pick(Sk.Tr("大","L"),980);
        if (Current() is not { Col:12, ColSpan:5, RowSpan:2 } || _studioUndo.Count!=1)
            throw new InvalidOperationException("Studio large size failed");
        Pick(Sk.Tr("小","S"),1160);
        if (Current() is not { Col:12, ColSpan:2, RowSpan:1 } || _studioUndo.Count!=2)
            throw new InvalidOperationException("Studio small size failed");
        StudioUndo();
        if (Current().ColSpan!=5) throw new InvalidOperationException("Studio size undo failed");
        StudioRedo();
        if (Current().ColSpan!=2 || AppSettings.BoardLayout!=saved)
            throw new InvalidOperationException("Studio size redo or draft isolation failed");
    }
}
#endif
