using System.Windows;
using ReverieWin.Services;

namespace ReverieWin;

// Keep placement independent of the monitor, the Windows DPI scale and the visual tree.
// All points here are in board coordinates, all decisions use the *original* page.
internal static class StudioPlacement
{
    internal static bool HasTiers(WidgetKind kind) =>
        kind.IsDesk() || kind is WidgetKind.quotaProvider or WidgetKind.costDetail;

    internal static (int Columns, int Rows) TierSpan(MagneticGrid grid, WidgetSize size) =>
        (grid.Columns, size) switch
        {
            (>=12, WidgetSize.S) => (2,1),
            (>=12, WidgetSize.M) => (4,1),
            (>=12, _) => (5,2),
            (>=6, WidgetSize.S) => (2,1),
            (>=6, WidgetSize.M) => (2,2),
            (>=6, _) => (3,3),
            (_, WidgetSize.S) => (1,1),
            (_, WidgetSize.M) => (2,1),
            _ => (2,2)
        };

    internal static WidgetSize? Tier(MagneticGrid grid, GridSlot slot)
    {
        foreach (var size in Enum.GetValues<WidgetSize>())
            if (TierSpan(grid,size)==(slot.ColSpan,slot.RowSpan)) return size;
        return null;
    }

    internal static GridSlot? Retier(MagneticGrid grid, BoardWidget widget, WidgetSize size, IList<BoardWidget> widgets)
    {
        var slot = widget.Slot.Clone();
        (slot.ColSpan, slot.RowSpan) = TierSpan(grid,size);
        return grid.Nearest(slot, widgets, widget.Id);
    }

    internal static GridSlot Medium(MagneticGrid grid, WidgetKind kind)
    {
        var (width, height) = grid.SpanFor(WidgetSize.M,kind);
        return new GridSlot { ColSpan=width, RowSpan=height };
    }

    // The last single-cell gap can still be filled, but only when directly under
    // the pointer. Never teleport a large tile across the board on release.
    internal static GridSlot? Landing(MagneticGridEngine engine, WidgetKind kind, Point point, IList<BoardWidget> widgets)
    {
        if (!new Rect(0,0,engine.CanvasW,engine.CanvasH).Contains(point)) return null;
        var grid = engine.Grid;
        var medium = Medium(grid,kind);
        var bounds = engine.Frame(medium);
        var slot = engine.Snap(new Point(point.X-bounds.Width/2,point.Y-bounds.Height/2),medium);
        slot.Col = Math.Clamp(slot.Col,0,grid.Columns-slot.ColSpan);
        slot.Row = Math.Clamp(slot.Row,0,grid.Rows-slot.RowSpan);
        if (grid.Nearest(slot,widgets) is { } near)
        {
            int dx = near.Col-slot.Col, dy = near.Row-slot.Row;
            if (dx*dx + dy*dy <= 4) return near;
        }
        for (int row=0; row<grid.Rows; row++)
        for (int col=0; col<grid.Columns; col++)
        {
            var cell = new GridSlot { Col=col, Row=row, ColSpan=1, RowSpan=1 };
            if (engine.Frame(cell).Contains(point) && grid.CanPlace(cell,widgets)) return cell;
        }
        return null;
    }

    internal static MagneticGrid.DropResult? Move(MagneticGridEngine engine, BoardWidget widget,
        Vector displacement, IList<BoardWidget> widgets)
    {
        var origin = engine.Frame(widget.Slot).TopLeft + displacement;
        return engine.Grid.Drop(widget, engine.Snap(origin,widget.Slot), widgets);
    }

    // Validate both sides before touching either. A stale preview must not leave
    // an overlapping page, even when a separate editor changed the draft.
    internal static bool ApplyMove(MagneticGrid grid, BoardPage page, string widgetId, MagneticGrid.DropResult drop)
    {
        var widget = page.Widgets.Find(w=>w.Id==widgetId);
        if (widget is null) return false;
        if (!drop.IsSwap)
        {
            if (!grid.CanPlace(drop.NewSlot,page.Widgets,widgetId)) return false;
            widget.Slot=drop.NewSlot.Clone();
            return true;
        }
        var other=page.Widgets.Find(w=>w.Id==drop.SwappedId);
        if (other is null || other==widget || drop.OtherNewSlot is not { } swap || swap.Overlaps(drop.NewSlot)) return false;
        var rest=page.Widgets.Where(w=>w!=widget && w!=other).ToList();
        if (!grid.CanPlace(drop.NewSlot,rest) || !grid.CanPlace(swap,rest)) return false;
        widget.Slot=drop.NewSlot.Clone();
        other.Slot=swap.Clone();
        return true;
    }
}
