using System.Globalization;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>One rendered cell occurrence in one table. CellId is unique within this invocation.</summary>
public sealed record TableSharedBorderCell(int CellId, double X, double Y, double Width, double Height,
    CellBorders? Borders, bool HasDefaultBorder);

/// <summary>An interval measured from the original edge start: 0..Width or 0..Height.</summary>
public sealed record TableSharedBorderInterval(TableCellBorderVisualEdge Edge, double StartDip, double EndDip);

public sealed record TableSharedBorderOwnership(int CellId,
    IReadOnlyList<TableSharedBorderInterval> PositiveEdges,
    IReadOnlyList<TableSharedBorderInterval> DefaultEdges);

/// <summary>
/// Resolves opposing authored positive borders and their generic table-edge overlap within one
/// table's rendered occurrences. It neither changes source geometry nor resolves missing/nil inheritance.
/// Retained intervals keep their original along-edge origin so the caller can clip without restarting a dash pattern.
/// </summary>
public static class TableSharedBorderOwnershipPlanner
{
    private static readonly TableCellBorderVisualEdge[] Sides =
    [TableCellBorderVisualEdge.Top, TableCellBorderVisualEdge.Bottom,
        TableCellBorderVisualEdge.Left, TableCellBorderVisualEdge.Right];

    public static IReadOnlyList<TableSharedBorderOwnership> Build(IReadOnlyList<TableSharedBorderCell> cells,
        double? cellSpacingPt, bool useSingleBorderForContiguousCells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var ids = new HashSet<int>();
        var states = new List<CellState>(cells.Count);
        var edges = new List<Edge>();
        foreach (var cell in cells)
        {
            ArgumentNullException.ThrowIfNull(cell);
            if (!ids.Add(cell.CellId)) throw new ArgumentException("CellId must be unique within one table occurrence.", nameof(cells));
            if (!double.IsFinite(cell.X) || !double.IsFinite(cell.Y)
                || !double.IsFinite(cell.Width) || !double.IsFinite(cell.Height)
                || cell.Width <= 0 || cell.Height <= 0
                || !double.IsFinite(cell.X + cell.Width) || !double.IsFinite(cell.Y + cell.Height)
                || cell.X + cell.Width <= cell.X || cell.Y + cell.Height <= cell.Y)
                throw new ArgumentOutOfRangeException(nameof(cells), "Cell rectangles must have finite, positive geometry.");
            var state = new CellState(cell);
            states.Add(state);
            foreach (var side in Sides)
            {
                var model = ModelEdge(cell.Borders, side);
                if (model is not null || cell.HasDefaultBorder) edges.Add(new Edge(state, side, model));
            }
        }

        // Positive spacing retains complete independent borders. Null is the current direct/legacy
        // omitted-zero convention, not a proof of a wider style cascade; nonfinite spacing is unresolved.
        if (cellSpacingPt is { } spacing && (spacing > 0 || !double.IsFinite(spacing)))
            return Finish(states);

        // An authored cell edge supersedes its own generic table edge even at the outer perimeter.
        // Otherwise a thinner/dashed positive stroke can expose gray generic shoulders underneath it.
        foreach (var edge in edges)
            if (edge.State.Cell.HasDefaultBorder && IsPositive(edge))
                edge.State.RemovedDefault.Add(new(edge.Side, 0,
                    edge.Vertical ? edge.State.Cell.Height : edge.State.Cell.Width));

        foreach (var orientation in new[] { false, true })
        {
            var ordered = edges.Where(edge => edge.Vertical == orientation).OrderBy(edge => edge.Coordinate).ToArray();
            for (var start = 0; start < ordered.Length;)
            {
                var end = start + 1;
                var representative = ordered[start].Coordinate;
                // Compare every coordinate to the fixed representative, never to the last member:
                // chained numerical near-equality must not bridge genuinely separate boundaries.
                while (end < ordered.Length && Coincident(representative, ordered[end].Coordinate)) end++;
                ResolveBoundary(ordered.AsSpan(start, end - start), useSingleBorderForContiguousCells);
                start = end;
            }
        }
        return Finish(states);
    }

    private static void ResolveBoundary(ReadOnlySpan<Edge> edges, bool compatibility)
    {
        var hasBefore = false; var hasAfter = false;
        foreach (var edge in edges)
            if (edge.Before) hasBefore = true; else hasAfter = true;
        if (!hasBefore || !hasAfter) return;
        var events = new List<EdgeEvent>(edges.Length * 2);
        for (var index = 0; index < edges.Length; index++)
        {
            events.Add(new(edges[index].Start, edges[index], true));
            events.Add(new(edges[index].End, edges[index], false));
        }
        events.Sort((a, b) => a.Position.CompareTo(b.Position));
        var order = Comparer<Edge>.Create((a, b) =>
        {
            var cell = a.State.Cell.CellId.CompareTo(b.State.Cell.CellId);
            return cell != 0 ? cell : a.Side.CompareTo(b.Side);
        });
        var before = new SortedSet<Edge>(order);
        var after = new SortedSet<Edge>(order);
        var previous = events.Count > 0 ? events[0].Position : 0;
        for (var index = 0; index < events.Count;)
        {
            var position = events[index].Position;
            // Valid table adjacency has one owner on each side of an interval. Overlapping owners
            // on the same side are ambiguous, so retain their legacy drawing instead of inventing
            // an extra same-side conflict rule. This also keeps the sweep O(n log n).
            if (position > previous && before.Count == 1 && after.Count == 1)
            {
                var first = before.Min!; var second = after.Min!;
                if (!ReferenceEquals(first.State, second.State) && Coincident(first.Coordinate, second.Coordinate))
                {
                    if (TryWinner(first, second, compatibility, out var winner))
                    {
                        var loser = ReferenceEquals(winner, first) ? second : first;
                        loser.State.RemovedPositive.Add(new(loser.Side, previous - loser.Start, position - loser.Start));
                    }
                    else if (IsPositive(first) && IsGenericOnly(second))
                        second.State.RemovedDefault.Add(new(second.Side, previous - second.Start, position - second.Start));
                    else if (IsGenericOnly(first) && IsPositive(second))
                        first.State.RemovedDefault.Add(new(first.Side, previous - first.Start, position - first.Start));
                }
            }
            while (index < events.Count && events[index].Position == position)
            {
                var item = events[index++];
                var active = item.Edge.Before ? before : after;
                if (item.Starts) active.Add(item.Edge); else active.Remove(item.Edge);
            }
            previous = position;
        }
    }

    private static bool TryWinner(Edge before, Edge after, bool compatibility, out Edge winner)
    {
        winner = before;
        if (before.Model is not { } firstModel || after.Model is not { } secondModel
            || Suppressed(before.State.Cell.Borders, before.Side) || Suppressed(after.State.Cell.Borders, after.Side)
            || !TryWeight(firstModel, out var firstWeight, out var firstRank)
            || !TryWeight(secondModel, out var secondWeight, out var secondRank)) return false;
        if (compatibility) { winner = after; return true; }
        if (firstWeight != secondWeight) { winner = firstWeight > secondWeight ? before : after; return true; }
        if (firstRank != secondRank) { winner = firstRank < secondRank ? before : after; return true; }
        if (!TryRgb(firstModel.ColorHex, out var firstRgb) || !TryRgb(secondModel.ColorHex, out var secondRgb)) return false;
        var firstBrightness = new[] { firstRgb.R + firstRgb.B + 2 * firstRgb.G, firstRgb.B + 2 * firstRgb.G, firstRgb.G };
        var secondBrightness = new[] { secondRgb.R + secondRgb.B + 2 * secondRgb.G, secondRgb.B + 2 * secondRgb.G, secondRgb.G };
        for (var index = 0; index < firstBrightness.Length; index++)
            if (firstBrightness[index] != secondBrightness[index])
            { winner = firstBrightness[index] < secondBrightness[index] ? before : after; return true; }
        // Right/Bottom belongs to the left/above cell, the ordinary reading-order winner.
        return true;
    }

    private static bool IsPositive(Edge edge) => edge.Model is { } model
        && !Suppressed(edge.State.Cell.Borders, edge.Side) && TryWeight(model, out _, out _);

    private static bool IsGenericOnly(Edge edge) => edge.Model is null && edge.State.Cell.HasDefaultBorder
        && !Suppressed(edge.State.Cell.Borders, edge.Side);

    private static bool TryWeight(CellBorderEdge edge, out double weight, out int rank)
    {
        rank = edge.Style switch
        {
            BorderLineStyle.Single => 0, BorderLineStyle.Thick => 1, BorderLineStyle.Double => 2,
            BorderLineStyle.Dotted => 3, BorderLineStyle.Dashed => 4, BorderLineStyle.Wave => 5, _ => -1,
        };
        var number = edge.Style switch
        {
            BorderLineStyle.Single => 1, BorderLineStyle.Thick => 2,
            BorderLineStyle.Double => 3, BorderLineStyle.Wave => 20, _ => 0,
        };
        weight = edge.Style is BorderLineStyle.Dotted or BorderLineStyle.Dashed ? 1 : edge.WidthPt * 8 * number;
        return rank >= 0 && double.IsFinite(edge.WidthPt) && edge.WidthPt > 0 && double.IsFinite(weight);
    }

    private static bool TryRgb(string? value, out (int R, int G, int B) rgb)
    {
        rgb = default;
        var text = value?.Trim();
        if (text?.StartsWith('#') == true) text = text[1..];
        if (text is null || text.Length != 6 || !int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var packed)) return false;
        rgb = ((packed >> 16) & 255, (packed >> 8) & 255, packed & 255);
        return true;
    }

    private static bool Coincident(double a, double b)
    {
        if (a == b) return true;
        var scale = Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));
        var ulp = Math.BitIncrement(scale) - scale;
        if (!double.IsFinite(ulp)) ulp = scale - Math.BitDecrement(scale);
        return Math.Abs(a - b) <= 8 * ulp;
    }

    private static IReadOnlyList<TableSharedBorderOwnership> Finish(IReadOnlyList<CellState> states) => states.Select(state =>
    {
        var positive = new List<TableSharedBorderInterval>(); var defaults = new List<TableSharedBorderInterval>();
        foreach (var side in Sides)
        {
            var length = side is TableCellBorderVisualEdge.Top or TableCellBorderVisualEdge.Bottom ? state.Cell.Width : state.Cell.Height;
            if (ModelEdge(state.Cell.Borders, side) is not null) positive.AddRange(Remaining(side, length, state.RemovedPositive));
            if (state.Cell.HasDefaultBorder) defaults.AddRange(Remaining(side, length, state.RemovedDefault));
        }
        return new TableSharedBorderOwnership(state.Cell.CellId, positive.ToArray(), defaults.ToArray());
    }).ToArray();

    private static IEnumerable<TableSharedBorderInterval> Remaining(TableCellBorderVisualEdge side, double length,
        IReadOnlyList<TableSharedBorderInterval> removed)
    {
        var cursor = 0d;
        foreach (var interval in removed.Where(item => item.Edge == side).OrderBy(item => item.StartDip))
        {
            var start = Math.Clamp(interval.StartDip, 0, length); var end = Math.Clamp(interval.EndDip, 0, length);
            if (start > cursor) yield return new(side, cursor, start);
            cursor = Math.Max(cursor, end);
        }
        if (cursor < length) yield return new(side, cursor, length);
    }

    private static CellBorderEdge? ModelEdge(CellBorders? borders, TableCellBorderVisualEdge side) => side switch
    {
        TableCellBorderVisualEdge.Top => borders?.Top, TableCellBorderVisualEdge.Bottom => borders?.Bottom,
        TableCellBorderVisualEdge.Left => borders?.Left, TableCellBorderVisualEdge.Right => borders?.Right, _ => null,
    };

    private static bool Suppressed(CellBorders? borders, TableCellBorderVisualEdge side) => side switch
    {
        TableCellBorderVisualEdge.Top => borders?.NoTop == true, TableCellBorderVisualEdge.Bottom => borders?.NoBottom == true,
        TableCellBorderVisualEdge.Left => borders?.NoLeft == true, TableCellBorderVisualEdge.Right => borders?.NoRight == true, _ => false,
    };

    private sealed class CellState(TableSharedBorderCell cell)
    {
        public TableSharedBorderCell Cell { get; } = cell;
        public List<TableSharedBorderInterval> RemovedPositive { get; } = new();
        public List<TableSharedBorderInterval> RemovedDefault { get; } = new();
    }

    private sealed class Edge(CellState state, TableCellBorderVisualEdge side, CellBorderEdge? model)
    {
        public CellState State { get; } = state;
        public TableCellBorderVisualEdge Side { get; } = side;
        public CellBorderEdge? Model { get; } = model;
        public bool Vertical => Side is TableCellBorderVisualEdge.Left or TableCellBorderVisualEdge.Right;
        public bool Before => Side is TableCellBorderVisualEdge.Right or TableCellBorderVisualEdge.Bottom;
        public double Coordinate => Side switch
        {
            TableCellBorderVisualEdge.Left => State.Cell.X, TableCellBorderVisualEdge.Right => State.Cell.X + State.Cell.Width,
            TableCellBorderVisualEdge.Top => State.Cell.Y, _ => State.Cell.Y + State.Cell.Height,
        };
        public double Start => Vertical ? State.Cell.Y : State.Cell.X;
        public double End => Start + (Vertical ? State.Cell.Height : State.Cell.Width);
    }

    private sealed record EdgeEvent(double Position, Edge Edge, bool Starts);
}
