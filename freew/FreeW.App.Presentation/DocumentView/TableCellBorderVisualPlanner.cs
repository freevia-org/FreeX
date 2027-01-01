using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public enum TableCellBorderVisualEdge
{
    Top,
    Bottom,
    Left,
    Right
}

public sealed record TableCellBorderWavePoint(double AlongDip, double OutwardDip);

public sealed record TableCellBorderVisualPoint(double XDip, double YDip);

public sealed record TableCellBorderVisualSegment(
    double X1Dip,
    double Y1Dip,
    double X2Dip,
    double Y2Dip);

public enum TableCellBorderDiagonal
{
    TopLeftToBottomRight,
    TopRightToBottomLeft
}

public sealed record TableCellBorderDiagonalVisualPlan(
    TableCellBorderDiagonal Direction,
    BorderLineStyle Style,
    string ColorHex,
    double WidthDip)
{
    public bool IsWave => Style == BorderLineStyle.Wave;
    public double StrokeOpacity => IsWave ? TableCellBorderVisualPlanner.WaveStrokeOpacity : 1.0;
}

public sealed record TableCellBorderEdgeVisualPlan(
    TableCellBorderVisualEdge Edge,
    bool IsVisible,
    BorderLineStyle Style,
    string ColorHex,
    double WidthDip,
    string? FallbackNote)
{
    public bool IsDashed => Style == BorderLineStyle.Dashed;
    public bool IsDotted => Style == BorderLineStyle.Dotted;
    public bool IsDouble => Style == BorderLineStyle.Double;
    public bool IsWave => Style == BorderLineStyle.Wave;
    public double StrokeOpacity => IsWave ? TableCellBorderVisualPlanner.WaveStrokeOpacity : 1.0;
}

public sealed record TableCellBorderVisualPlan(IReadOnlyList<TableCellBorderEdgeVisualPlan> Edges)
{
    public bool HasExplicitBorders { get; init; }
    public IReadOnlyList<TableCellBorderDiagonalVisualPlan> Diagonals { get; init; } = [];
    public bool HasVisibleDiagonals => Diagonals.Count > 0;
    public bool HasVisibleEdges => Edges.Any(edge => edge.IsVisible);

    public bool HasWordVisibleStyleEdges => Edges.Any(edge =>
        edge.IsVisible && edge.Style is BorderLineStyle.Dashed or BorderLineStyle.Dotted or BorderLineStyle.Double or BorderLineStyle.Thick or BorderLineStyle.Wave);

    public bool HasMixedVisibleColors => Edges
        .Where(edge => edge.IsVisible)
        .Select(edge => edge.ColorHex)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Skip(1)
        .Any();

    public TableCellBorderEdgeVisualPlan Edge(TableCellBorderVisualEdge edge) =>
        Edges.First(plan => plan.Edge == edge);

    /// <summary>
    /// The height the cell's own top and bottom border lines occupy. Word lays an "at least" row's
    /// borders outside its authored height, so a header row with a double top rule and a thick bottom
    /// rule stands taller than a plain row of the same w:trHeight (fixture table-layout-complex: the
    /// two such rows are ~10 px taller in Word than the authored minimum). A double line takes its
    /// two strokes and the gap between them (3x the width), a thick line twice its width, any other
    /// visible line its width.
    /// </summary>
    public double VerticalBorderExtentDip =>
        EdgeExtentDip(Edge(TableCellBorderVisualEdge.Top)) + EdgeExtentDip(Edge(TableCellBorderVisualEdge.Bottom));

    private static double EdgeExtentDip(TableCellBorderEdgeVisualPlan edge) =>
        !edge.IsVisible
            ? 0
            : edge.Style switch
            {
                BorderLineStyle.Double => 3 * edge.WidthDip,
                BorderLineStyle.Thick => 2 * edge.WidthDip,
                _ => edge.WidthDip,
            };
}

public static class TableCellBorderVisualPlanner
{
    public const double MinimumBorderWidthDip = 0.5;
    public const double MinimumThickBorderWidthDip = 1.5;
    public const double WaveLengthDip = 8.0;
    public const double WaveAmplitudeDip = 4.0;
    public const double WaveStrokeOpacity = 86.0 / 255.0;

    /// <summary>Resolves imported style edges before projecting direct cell overrides, including explicit nil.</summary>
    public static CellBorders? ResolveCellBorders(ImportedTableStyle? style, Table table,
        int row, int column, int span, int columns, CellBorders? direct) =>
        style is null ? direct : style.ResolveCell(table.Formatting, row, table.Rows.Count,
            column, span, columns).ApplyCellBorders(direct);

    /// <summary>Projects resolved cell edges over any authored table-level borders.</summary>
    public static TableCellBorderVisualPlan BuildForStyledTableCell(Table table, ImportedTableStyle? style,
        CellBorders? direct, int row, int endRow, int column, int endColumn, int columns, double dipPerPoint,
        TableBorders? fallbackTableBorders = null)
    {
        var borders = ResolveCellBorders(style, table, row, column, endColumn - column + 1, columns, direct);
        return table.Formatting.Borders && (table.Borders ?? fallbackTableBorders) is { } tableBorders
            ? BuildForTableCell(tableBorders, borders, row, endRow, column, endColumn, table.Rows.Count,
                columns, table.RightToLeft, dipPerPoint)
            : Build(borders, dipPerPoint);
    }

    /// <summary>Projects authored table borders onto a physical cell, with cell edges taking precedence.</summary>
    public static TableCellBorderVisualPlan BuildForTableCell(TableBorders table, CellBorders? cell,
        int row, int endRow, int startColumn, int endColumn, int rows, int columns,
        bool rightToLeft, double dipPerPoint)
    {
        static CellBorderEdge? Convert(TableBorderEdge? edge) => edge is null ? null : new(
            edge.Style, string.Equals(edge.ColorToken, "auto", StringComparison.OrdinalIgnoreCase)
                ? "#000000" : edge.ColorToken, edge.WidthPt);

        var left = rightToLeft ? endColumn == columns - 1 : startColumn == 0;
        var right = rightToLeft ? startColumn == 0 : endColumn == columns - 1;
        return Build(new CellBorders
        {
            Top = cell?.NoTop == true ? null : cell?.Top ?? (row == 0
                ? table.NoTop ? null : Convert(table.Top)
                : table.NoInsideHorizontal ? null : Convert(table.InsideHorizontal)),
            Bottom = cell?.NoBottom == true ? null : cell?.Bottom ?? (endRow == rows - 1
                ? table.NoBottom ? null : Convert(table.Bottom)
                : table.NoInsideHorizontal ? null : Convert(table.InsideHorizontal)),
            Left = cell?.NoLeft == true ? null : cell?.Left ?? (left
                ? table.NoLeft ? null : Convert(table.Left)
                : table.NoInsideVertical ? null : Convert(table.InsideVertical)),
            Right = cell?.NoRight == true ? null : cell?.Right ?? (right
                ? table.NoRight ? null : Convert(table.Right)
                : table.NoInsideVertical ? null : Convert(table.InsideVertical)),
            TopLeftToBottomRight = cell?.NoTopLeftToBottomRight == true ? null : cell?.TopLeftToBottomRight,
            TopRightToBottomLeft = cell?.NoTopRightToBottomLeft == true ? null : cell?.TopRightToBottomLeft
        }, dipPerPoint);
    }

    public static TableCellBorderVisualPlan Build(CellBorders? borders, double dipPerPoint = 1.0)
    {
        var scale = Math.Max(0.01, dipPerPoint);
        var diagonals = new List<TableCellBorderDiagonalVisualPlan>();
        void AddDiagonal(TableCellBorderDiagonal direction, CellBorderEdge? border)
        {
            if (border is null) return;
            var stroke = BuildEdge(TableCellBorderVisualEdge.Top, border, scale);
            diagonals.Add(new(direction, stroke.Style, stroke.ColorHex, stroke.WidthDip));
        }
        AddDiagonal(TableCellBorderDiagonal.TopLeftToBottomRight, borders?.TopLeftToBottomRight);
        AddDiagonal(TableCellBorderDiagonal.TopRightToBottomLeft, borders?.TopRightToBottomLeft);
        return new TableCellBorderVisualPlan(
        [
            BuildEdge(TableCellBorderVisualEdge.Top, borders?.Top, scale),
            BuildEdge(TableCellBorderVisualEdge.Bottom, borders?.Bottom, scale),
            BuildEdge(TableCellBorderVisualEdge.Left, borders?.Left, scale),
            BuildEdge(TableCellBorderVisualEdge.Right, borders?.Right, scale),
        ]) { Diagonals = diagonals, HasExplicitBorders = borders is { IsEmpty: false } };
    }

    /// <summary>Projects diagonal strokes over the full merged-cell rectangle, without consuming padding.</summary>
    public static IReadOnlyList<TableCellBorderVisualSegment> BuildDiagonalStrokeSegments(
        TableCellBorderDiagonalVisualPlan diagonal, double left, double top, double right, double bottom,
        bool expandDashPattern = false)
    {
        ArgumentNullException.ThrowIfNull(diagonal);
        var dx = right - left;
        var dy = bottom - top;
        if (dx <= 0 || dy <= 0) return [];
        var x = diagonal.Direction == TableCellBorderDiagonal.TopLeftToBottomRight ? left : right;
        if (diagonal.Direction == TableCellBorderDiagonal.TopRightToBottomLeft) dx = -dx;
        var length = Math.Sqrt(dx * dx + dy * dy);
        var nx = -dy / length;
        var ny = dx / length;
        var segments = new List<TableCellBorderVisualSegment>();
        void Add(double x1, double y1, double x2, double y2)
        {
            var clipped = ClipSegment(new(x1, y1, x2, y2), left, top, right, bottom);
            if (clipped is not null) segments.Add(clipped);
        }
        if (diagonal.IsWave)
        {
            var offsets = BuildWaveOffsets(length);
            TableCellBorderVisualPoint Point(TableCellBorderWavePoint p) => new(
                x + dx * p.AlongDip / length + nx * p.OutwardDip,
                top + dy * p.AlongDip / length + ny * p.OutwardDip);
            for (var i = 1; i < offsets.Count; i++)
            {
                var a = Point(offsets[i - 1]);
                var b = Point(offsets[i]);
                Add(a.XDip, a.YDip, b.XDip, b.YDip);
            }
        }
        else if (diagonal.Style == BorderLineStyle.Double)
        {
            var offset = Math.Max(1.0, diagonal.WidthDip * 1.5) / 2;
            foreach (var d in new[] { -offset, offset })
                Add(x + nx * d, top + ny * d, x + dx + nx * d, bottom + ny * d);
        }
        else if (expandDashPattern && diagonal.Style is BorderLineStyle.Dashed or BorderLineStyle.Dotted)
        {
            var unit = Math.Max(0.5, diagonal.WidthDip);
            var on = unit * (diagonal.Style == BorderLineStyle.Dashed ? 4 : 1);
            var period = on + unit * (diagonal.Style == BorderLineStyle.Dashed ? 3 : 2);
            for (double distance = 0; distance < length; distance += period)
            {
                var end = Math.Min(length, distance + on);
                Add(x + dx * distance / length, top + dy * distance / length,
                    x + dx * end / length, top + dy * end / length);
            }
        }
        else Add(x, top, x + dx, bottom);
        return segments;
    }

    public static TableCellBorderVisualSegment? ClipSegment(
        TableCellBorderVisualSegment segment, double left, double top, double right, double bottom)
    {
        var dx = segment.X2Dip - segment.X1Dip;
        var dy = segment.Y2Dip - segment.Y1Dip;
        double start = 0, end = 1;
        bool Clip(double p, double q)
        {
            if (Math.Abs(p) < 1e-10) return q >= 0;
            var t = q / p;
            if (p < 0) start = Math.Max(start, t);
            else end = Math.Min(end, t);
            return start <= end;
        }
        if (right <= left || bottom <= top || !Clip(-dx, segment.X1Dip - left)
            || !Clip(dx, right - segment.X1Dip) || !Clip(-dy, segment.Y1Dip - top)
            || !Clip(dy, bottom - segment.Y1Dip) || end - start < 1e-10)
            return null;
        return new(segment.X1Dip + start * dx, segment.Y1Dip + start * dy,
            segment.X1Dip + end * dx, segment.Y1Dip + end * dy);
    }

    public static IReadOnlyList<TableCellBorderWavePoint> BuildWaveOffsets(double lengthDip)
    {
        var length = Math.Max(0, lengthDip);
        if (length <= 0)
            return [];

        var points = new List<TableCellBorderWavePoint>((int)Math.Ceiling(length) + 1)
        {
            new(0, 0)
        };
        for (var along = 1.0; along < length; along += 1.0)
        {
            var phase = (along % WaveLengthDip) / WaveLengthDip;
            var outward = WaveAmplitudeDip * (1 - Math.Cos(phase * Math.PI * 2)) / 2;
            points.Add(new TableCellBorderWavePoint(along, outward));
        }

        points.Add(new TableCellBorderWavePoint(length, 0));
        return points;
    }

    public static IReadOnlyList<TableCellBorderVisualSegment> BuildStrokeSegments(
        TableCellBorderEdgeVisualPlan edge,
        double leftDip,
        double topDip,
        double rightDip,
        double bottomDip,
        double waveRegistrationDip)
    {
        ArgumentNullException.ThrowIfNull(edge);
        if (!edge.IsVisible)
            return [];

        if (edge.IsWave)
        {
            var length = edge.Edge is TableCellBorderVisualEdge.Top or TableCellBorderVisualEdge.Bottom
                ? Math.Max(0, rightDip - leftDip)
                : Math.Max(0, bottomDip - topDip);
            var offsets = BuildWaveOffsets(length);
            if (offsets.Count < 2)
                return [];

            var segments = new List<TableCellBorderVisualSegment>(offsets.Count - 1);
            var previous = ProjectWavePoint(
                edge.Edge,
                leftDip,
                topDip,
                rightDip,
                bottomDip,
                offsets[0].AlongDip,
                waveRegistrationDip + offsets[0].OutwardDip);
            foreach (var offset in offsets.Skip(1))
            {
                var current = ProjectWavePoint(
                    edge.Edge,
                    leftDip,
                    topDip,
                    rightDip,
                    bottomDip,
                    offset.AlongDip,
                    waveRegistrationDip + offset.OutwardDip);
                segments.Add(new TableCellBorderVisualSegment(
                    previous.XDip,
                    previous.YDip,
                    current.XDip,
                    current.YDip));
                previous = current;
            }

            return segments;
        }

        if (edge.IsDouble)
        {
            var offset = Math.Max(1.0, edge.WidthDip * 1.5) / 2.0;
            return
            [
                ProjectEdgeSegment(edge.Edge, leftDip, topDip, rightDip, bottomDip, -offset),
                ProjectEdgeSegment(edge.Edge, leftDip, topDip, rightDip, bottomDip, offset),
            ];
        }

        return [ProjectEdgeSegment(edge.Edge, leftDip, topDip, rightDip, bottomDip, 0)];
    }

    /// <summary>
    /// The full thickness one edge's strokes cover across the cell edge, as <see cref="BuildStrokeSegments"/>
    /// draws them (a double rule is two strokes plus the gap between them). Word lays the border inside
    /// the cell box and starts the cell margin at its inner side, so a renderer insets both the strokes
    /// and the text by this amount. Wave borders keep their outward registration and report zero.
    /// </summary>
    public static double StrokeExtentDip(TableCellBorderEdgeVisualPlan edge)
    {
        ArgumentNullException.ThrowIfNull(edge);
        if (!edge.IsVisible || edge.IsWave)
            return 0;
        // Word's double rule is line + gap + line, each the authored width, so it occupies three
        // widths; the two strokes BuildStrokeSegments draws stay inside that band.
        return edge.IsDouble
            ? Math.Max(Math.Max(1.0, edge.WidthDip * 1.5) + edge.WidthDip, edge.WidthDip * 3)
            : edge.WidthDip;
    }

    public static TableCellBorderVisualSegment ProjectEdgeSegment(
        TableCellBorderVisualEdge edge,
        double leftDip,
        double topDip,
        double rightDip,
        double bottomDip,
        double inwardOffsetDip) => edge switch
        {
            TableCellBorderVisualEdge.Top => new TableCellBorderVisualSegment(
                leftDip,
                topDip + inwardOffsetDip,
                rightDip,
                topDip + inwardOffsetDip),
            TableCellBorderVisualEdge.Bottom => new TableCellBorderVisualSegment(
                leftDip,
                bottomDip - inwardOffsetDip,
                rightDip,
                bottomDip - inwardOffsetDip),
            TableCellBorderVisualEdge.Left => new TableCellBorderVisualSegment(
                leftDip + inwardOffsetDip,
                topDip,
                leftDip + inwardOffsetDip,
                bottomDip),
            TableCellBorderVisualEdge.Right => new TableCellBorderVisualSegment(
                rightDip - inwardOffsetDip,
                topDip,
                rightDip - inwardOffsetDip,
                bottomDip),
            _ => new TableCellBorderVisualSegment(leftDip, topDip, rightDip, topDip),
        };

    private static TableCellBorderVisualPoint ProjectWavePoint(
        TableCellBorderVisualEdge edge,
        double leftDip,
        double topDip,
        double rightDip,
        double bottomDip,
        double alongDip,
        double outwardDip) => edge switch
        {
            TableCellBorderVisualEdge.Top => new TableCellBorderVisualPoint(
                leftDip + alongDip,
                topDip - outwardDip),
            TableCellBorderVisualEdge.Bottom => new TableCellBorderVisualPoint(
                leftDip + alongDip,
                bottomDip + outwardDip),
            TableCellBorderVisualEdge.Left => new TableCellBorderVisualPoint(
                leftDip - outwardDip,
                topDip + alongDip),
            TableCellBorderVisualEdge.Right => new TableCellBorderVisualPoint(
                rightDip + outwardDip,
                topDip + alongDip),
            _ => new TableCellBorderVisualPoint(leftDip + alongDip, topDip - outwardDip),
        };

    private static TableCellBorderEdgeVisualPlan BuildEdge(
        TableCellBorderVisualEdge edge,
        CellBorderEdge? modelEdge,
        double dipPerPoint)
    {
        if (modelEdge is null)
        {
            return new TableCellBorderEdgeVisualPlan(
                edge,
                IsVisible: false,
                BorderLineStyle.Single,
                "#000000",
                0,
                null);
        }

        var widthDip = Math.Max(MinimumBorderWidthDip, modelEdge.WidthPt * dipPerPoint);
        if (modelEdge.Style == BorderLineStyle.Thick)
            widthDip = Math.Max(MinimumThickBorderWidthDip, widthDip);

        return new TableCellBorderEdgeVisualPlan(
            edge,
            IsVisible: true,
            modelEdge.Style,
            NormalizeColor(modelEdge.ColorHex),
            widthDip,
            null);
    }

    private static string NormalizeColor(string? colorHex)
    {
        if (string.IsNullOrWhiteSpace(colorHex))
            return "#000000";

        var value = colorHex.Trim();
        return value.StartsWith("#", StringComparison.Ordinal)
            ? value
            : "#" + value;
    }
}
