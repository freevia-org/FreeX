using Free.Shared.Drawing;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.DrawingUI;

/// <summary>Converts a visible OLE drag rectangle to a two-cell worksheet anchor.</summary>
public static class OleObjectAnchorPlanner
{
    public static bool TryCreateRange(
        ViewportModel viewport,
        SheetId sheetId,
        LayoutRect bounds,
        ViewportGeometrySettings settings,
        out DrawingAnchorRange? anchor)
    {
        anchor = null;
        // A split viewport can display the same cell in two different places. Until the
        // originating pane is carried through the gesture, that mapping is ambiguous.
        if (viewport.SplitPanes is not null || !double.IsFinite(settings.EffectiveScale) ||
            !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) ||
            !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom) ||
            bounds.Width <= 0 || bounds.Height <= 0)
            return false;

        if (!TryResolvePoint(viewport, sheetId, new LayoutPoint(bounds.Left, bounds.Top), settings, false, out var from) ||
            !TryResolvePoint(viewport, sheetId, new LayoutPoint(bounds.Right, bounds.Bottom), settings, true, out var to))
            return false;

        anchor = new DrawingAnchorRange(from, to);
        return true;
    }

    private static bool TryResolvePoint(
        ViewportModel viewport, SheetId sheetId, LayoutPoint point, ViewportGeometrySettings settings,
        bool trailingEdge, out DrawingAnchorPoint anchor)
    {
        anchor = default!;
        // At an exact cell boundary use the preceding cell for the trailing edge.
        var hitPoint = trailingEdge
            ? new LayoutPoint(Math.BitDecrement(point.X), Math.BitDecrement(point.Y))
            : point;
        if (ViewportGeometryPlanner.HitTestCell(viewport, sheetId, hitPoint, settings) is not { } cell ||
            !ViewportGeometryPlanner.TryGetCellBounds(viewport, cell.Row, cell.Col, settings, out var bounds))
            return false;

        // Snap to whole 100%-zoom pixels: Excel's legacy VML anchor (x:Anchor) stores pixel
        // offsets, so a sub-pixel offset from a zoomed drag could not be saved for Excel-made objects.
        var px = Math.Round((point.X - bounds.Left) / settings.EffectiveScale, MidpointRounding.AwayFromZero);
        var py = Math.Round((point.Y - bounds.Top) / settings.EffectiveScale, MidpointRounding.AwayFromZero);
        var x = px * DrawingObjectViewportPlanner.EmusPerPixel;
        var y = py * DrawingObjectViewportPlanner.EmusPerPixel;
        if (!double.IsFinite(x) || !double.IsFinite(y) || x < -0.5 || y < -0.5 ||
            x >= long.MaxValue || y >= long.MaxValue)
            return false;

        anchor = new DrawingAnchorPoint(cell.Col - 1, (long)Math.Max(0, x),
            cell.Row - 1, (long)Math.Max(0, y));
        return true;
    }
}
