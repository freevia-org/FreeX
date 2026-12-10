using Avalonia;
using Avalonia.Media;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record BodyTableBorderSource(int RectIndex, CellBorders? Borders);
    private sealed record BodyTableBorderGroup(BodyTableBorderSource[] Cells, double? CellSpacingPt, bool PreferFollowing);
    private readonly List<BodyTableBorderGroup> _bodyTableBorderGroups = new();
    private readonly Dictionary<int, TableSharedBorderOwnership> _bodyTableBorderOwnership = new();
    private bool _bodyTableBorderOwnershipDirty = true;

    private void ClearBodyTableBorderOwnership()
    {
        _bodyTableBorderGroups.Clear();
        _bodyTableBorderOwnership.Clear();
        _bodyTableBorderOwnershipDirty = true;
    }

    private void RegisterBodyTableBorderGroup(List<BodyTableBorderSource> cells, Table table)
    {
        if (cells.Count == 0) return;
        _bodyTableBorderGroups.Add(new(cells.ToArray(), table.CellSpacingPt,
            _doc.CompatibilityFlags.Contains("useSingleBorderforContiguousCells", StringComparer.Ordinal)));
        _bodyTableBorderOwnershipDirty = true;
    }

    private void EnsureBodyTableBorderOwnership()
    {
        if (!_bodyTableBorderOwnershipDirty) return;
        _bodyTableBorderOwnership.Clear();
        foreach (var group in _bodyTableBorderGroups)
        {
            // Resolve from the final physical rectangles after note/page-flow moves.
            // Repeated headers have distinct rectangle indices; source cells are not IDs.
            var cells = group.Cells.Select(source =>
            {
                var item = _rects[source.RectIndex];
                return new TableSharedBorderCell(source.RectIndex, item.Rect.X, item.Rect.Y,
                    item.Rect.Width, item.Rect.Height, source.Borders, item.Border);
            }).ToArray();
            if (cells.Any(cell => !double.IsFinite(cell.X) || !double.IsFinite(cell.Y)
                || !double.IsFinite(cell.Width) || !double.IsFinite(cell.Height) || cell.Width <= 0 || cell.Height <= 0
                || !double.IsFinite(cell.X + cell.Width) || !double.IsFinite(cell.Y + cell.Height)
                || cell.X + cell.Width <= cell.X || cell.Y + cell.Height <= cell.Y))
                continue; // Preserve the existing degraded painter; never emit invalid interval geometry.
            foreach (var ownership in TableSharedBorderOwnershipPlanner.Build(cells, group.CellSpacingPt, group.PreferFollowing))
                _bodyTableBorderOwnership.Add(ownership.CellId, ownership);
        }
        _bodyTableBorderOwnershipDirty = false;
    }

    private IEnumerable<int[]> BodyTableBorderBatches()
    {
        // Nested groups finish registration before their enclosing table. Their surface
        // indices interleave, so registration order and a last-index cursor can repaint cells.
        var groups = _bodyTableBorderGroups.Select(group => group.Cells.Select(cell => cell.RectIndex).ToArray())
            .OrderBy(indices => indices[0]).ToArray();
        var owned = groups.SelectMany(indices => indices).ToHashSet();
        var cursor = 0;
        foreach (var indices in groups)
        {
            while (cursor < indices[0])
            {
                if (!owned.Contains(cursor)) yield return [cursor];
                cursor++;
            }
            yield return indices;
            cursor = Math.Max(cursor, indices[0] + 1);
        }
        // A guarded incomplete layout may have added surfaces before registering a table.
        while (cursor < _rects.Count)
        {
            if (!owned.Contains(cursor)) yield return [cursor];
            cursor++;
        }
    }

    private void DrawBodyTableDefaultBorders(DrawingContext context, int index)
    {
        var item = _rects[index];
        if (!item.Border) return;
        if (!_bodyTableBorderOwnership.TryGetValue(index, out var ownership)
            || HasWholeDefaultBodyBorder(ownership, item.Rect))
        {
            context.DrawRectangle(null, TableBorderPen, item.Rect);
            return;
        }
        foreach (var interval in ownership.DefaultEdges)
        {
            var (first, last) = BodyBorderIntervalPoints(item.Rect, interval);
            context.DrawLine(TableBorderPen, first, last);
        }
    }

    private static bool HasWholeDefaultBodyBorder(TableSharedBorderOwnership ownership, Rect rect) =>
        ownership.DefaultEdges.Count == 4 && Enum.GetValues<TableCellBorderVisualEdge>().All(edge =>
            ownership.DefaultEdges.Any(interval => interval.Edge == edge && interval.StartDip == 0
                && interval.EndDip == (edge is TableCellBorderVisualEdge.Top or TableCellBorderVisualEdge.Bottom ? rect.Width : rect.Height)));

    private void DrawBodyTablePositiveBorders(DrawingContext context, int index)
    {
        var item = _rects[index];
        if (item.CellBorderPlan is not { } plan) return;
        if (!_bodyTableBorderOwnership.TryGetValue(index, out var ownership))
        {
            DrawCellBorderEdges(context, item.Rect, plan);
            return;
        }
        foreach (var interval in ownership.PositiveEdges)
        {
            var edge = plan.Edge(interval.Edge);
            if (!edge.IsVisible) continue;
            var length = interval.Edge is TableCellBorderVisualEdge.Top or TableCellBorderVisualEdge.Bottom
                ? item.Rect.Width : item.Rect.Height;
            if (interval.StartDip <= 0 && interval.EndDip >= length)
                DrawCellEdgeLine(context, edge, item.Rect);
            else
            {
                // Draw the ORIGINAL oriented path through an owner-local clip. Its dash
                // origin/phase and double/wave expansion never restart at a split point.
                var margin = Math.Max(16, 3 * edge.WidthDip + 8);
                var clip = interval.Edge is TableCellBorderVisualEdge.Top or TableCellBorderVisualEdge.Bottom
                    ? new Rect(item.Rect.Left + interval.StartDip, item.Rect.Top - margin,
                        interval.EndDip - interval.StartDip, item.Rect.Height + 2 * margin)
                    : new Rect(item.Rect.Left - margin, item.Rect.Top + interval.StartDip,
                        item.Rect.Width + 2 * margin, interval.EndDip - interval.StartDip);
                // Keep the logical transform authoritative when the backend restores its
                // clip canvas. In particular, a HiDPI physical matrix is not a new logical
                // transform for the text drawn after these borders. Dispose clip first.
                using var transformScope = context.PushTransform(Matrix.Identity);
                using var scope = context.PushClip(clip);
                DrawCellEdgeLine(context, edge, item.Rect);
            }
        }
    }

    private static (Point First, Point Last) BodyBorderIntervalPoints(Rect rect, TableSharedBorderInterval interval) => interval.Edge switch
    {
        TableCellBorderVisualEdge.Top => (new(rect.Left + interval.StartDip, rect.Top), new(rect.Left + interval.EndDip, rect.Top)),
        TableCellBorderVisualEdge.Bottom => (new(rect.Left + interval.StartDip, rect.Bottom), new(rect.Left + interval.EndDip, rect.Bottom)),
        TableCellBorderVisualEdge.Left => (new(rect.Left, rect.Top + interval.StartDip), new(rect.Left, rect.Top + interval.EndDip)),
        TableCellBorderVisualEdge.Right => (new(rect.Right, rect.Top + interval.StartDip), new(rect.Right, rect.Top + interval.EndDip)),
        _ => throw new ArgumentOutOfRangeException(nameof(interval)),
    };
}
