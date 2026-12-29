using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Keeps drawing objects on their cells through a change to row heights, column widths or which rows
/// and columns are hidden (<see cref="IRowColumnLayoutCommand"/>). <see cref="Capture"/> reads, before
/// the change, the cell and offset each object starts and ends at, as Excel's from and to markers
/// hold them; <see cref="Reapply"/> puts each object back on those cells after it, and
/// <see cref="Restore"/> gives back the exact sizes and positions for Undo.
/// <para>
/// Checked in Excel: rows hidden by a filter or a collapsed group shrink a shape, chart or button over
/// them as hidden rows do, and they grow back when shown; a chart or button over hidden columns does
/// the same; a check box (move but don't size with cells) keeps its size. A chart, whose position
/// FreeX holds in pixels, moves with the cells above and to the left of it.
/// </para>
/// </summary>
internal sealed class DrawingCellAnchorKeeper
{
    private const double Tolerance = 0.01;
    private const double EmuPerPixel = 9525;

    private readonly List<Entry> _entries = [];
    private List<Entry>? _changed;

    private sealed record Entry(Func<bool> Reapply, Action Restore);

    /// <summary>One axis of a sheet: the drawn size of each row or column, zero when it is hidden.</summary>
    private readonly record struct Axis(Func<uint, double> Size, uint Max);

    private readonly record struct Marker(uint Index, double Offset);

    public static DrawingCellAnchorKeeper Capture(Workbook workbook, bool includeCellAnchoredDrawings)
    {
        var keeper = new DrawingCellAnchorKeeper();
        foreach (var sheet in workbook.Sheets)
        {
            if (sheet.Charts.Count == 0 && sheet.FormControls.Count == 0 &&
                (!includeCellAnchoredDrawings || sheet.DrawingShapes.Count + sheet.Pictures.Count + sheet.TextBoxes.Count == 0))
            {
                continue;
            }

            var rows = Rows(sheet);
            var columns = Columns(sheet);
            foreach (var chart in sheet.Charts)
                keeper.AddChart(chart, rows, columns);
            if (includeCellAnchoredDrawings)
            {
                foreach (var shape in sheet.DrawingShapes)
                    keeper.AddCellAnchored(shape, rows, columns, shape.Anchor, shape.AnchorOffsetX, shape.AnchorOffsetY,
                        () => (shape.Width, shape.Height), (w, h) => (shape.Width, shape.Height) = (w, h));
                foreach (var picture in sheet.Pictures)
                    keeper.AddCellAnchored(picture, rows, columns, picture.Anchor, picture.AnchorOffsetX, picture.AnchorOffsetY,
                        () => (picture.Width, picture.Height), (w, h) => (picture.Width, picture.Height) = (w, h));
                foreach (var textBox in sheet.TextBoxes)
                    keeper.AddCellAnchored(textBox, rows, columns, textBox.Anchor, textBox.AnchorOffsetX, textBox.AnchorOffsetY,
                        () => (textBox.Width, textBox.Height), (w, h) => (textBox.Width, textBox.Height) = (w, h));
            }

            foreach (var control in sheet.FormControls)
                keeper.AddFixedSizeControl(control, rows, columns);
        }

        return keeper;
    }

    /// <summary>After the change: puts every object back on the cells it was captured on.</summary>
    public void Reapply() => _changed = _entries.Where(entry => entry.Reapply()).ToList();

    /// <summary>For Undo, after the change itself is reverted: the sizes and positions from before it.</summary>
    public void Restore()
    {
        foreach (var entry in _changed ?? [])
            entry.Restore();
    }

    private static Axis Rows(Sheet sheet) =>
        new(row => sheet.IsRowEffectivelyHidden(row) ? 0 : sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight),
            CellAddress.MaxRow);

    private static Axis Columns(Sheet sheet) =>
        new(col => sheet.IsColEffectivelyHidden(col)
                ? 0
                : ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(col, sheet.DefaultColumnWidth)),
            CellAddress.MaxCol);

    private void AddChart(ChartModel chart, Axis rows, Axis columns)
    {
        // An absolute chart, or a two-cell one set to "don't move or size with cells", stays put.
        if (chart.DrawingAnchorKind == ChartDrawingAnchorKind.Absolute ||
            chart.DrawingAnchorEditAs == ChartDrawingAnchorEditAs.Absolute)
        {
            return;
        }

        var sizes = chart.DrawingAnchorKind == ChartDrawingAnchorKind.TwoCell &&
            chart.DrawingAnchorEditAs is null or ChartDrawingAnchorEditAs.TwoCell;
        // Where its first row or column is hidden, the chart's pixel position is where the next
        // visible one starts: its own count says how many hidden ones before that it starts on.
        var top = StartMarkerAt(rows, chart.Top, chart.HiddenRowsAtTopEdge);
        var left = StartMarkerAt(columns, chart.Left, chart.HiddenColumnsAtLeftEdge);
        var bottom = sizes ? EndMarker(rows, top, chart.Height, chart.HiddenRowsAtBottomEdge) : default;
        var right = sizes ? EndMarker(columns, left, chart.Width, chart.HiddenColumnsAtRightEdge) : default;
        var old = (chart.Left, chart.Top, chart.Width, chart.Height, chart.HiddenColumnsAtRightEdge, chart.HiddenRowsAtBottomEdge);
        var oldStart = (chart.HiddenColumnsAtLeftEdge, chart.HiddenRowsAtTopEdge);

        _entries.Add(new Entry(
            () =>
            {
                var newTop = Start(rows, top.Index) + Math.Min(top.Offset, rows.Size(top.Index));
                var newLeft = Start(columns, left.Index) + Math.Min(left.Offset, columns.Size(left.Index));
                var (width, height) = (chart.Width, chart.Height);
                var (hiddenColumns, hiddenRows) = (chart.HiddenColumnsAtRightEdge, chart.HiddenRowsAtBottomEdge);
                if (sizes)
                {
                    height = Math.Max(0, Span(rows, top, bottom));
                    width = Math.Max(0, Span(columns, left, right));
                    hiddenRows = HiddenAtEdge(rows, top.Index, bottom);
                    hiddenColumns = HiddenAtEdge(columns, left.Index, right);
                }

                var hiddenAtTop = HiddenAtStart(rows, top, sizes ? bottom.Index : uint.MaxValue);
                var hiddenAtLeft = HiddenAtStart(columns, left, sizes ? right.Index : uint.MaxValue);
                var current = (chart.Left, chart.Top, chart.Width, chart.Height, chart.HiddenColumnsAtRightEdge, chart.HiddenRowsAtBottomEdge, chart.HiddenColumnsAtLeftEdge, chart.HiddenRowsAtTopEdge);
                if (current == (newLeft, newTop, width, height, hiddenColumns, hiddenRows, hiddenAtLeft, hiddenAtTop))
                    return false;

                (chart.Left, chart.Top, chart.Width, chart.Height) = (newLeft, newTop, width, height);
                (chart.HiddenColumnsAtRightEdge, chart.HiddenRowsAtBottomEdge) = (hiddenColumns, hiddenRows);
                (chart.HiddenColumnsAtLeftEdge, chart.HiddenRowsAtTopEdge) = (hiddenAtLeft, hiddenAtTop);
                return true;
            },
            () =>
            {
                (chart.Left, chart.Top, chart.Width, chart.Height) = (old.Left, old.Top, old.Width, old.Height);
                (chart.HiddenColumnsAtRightEdge, chart.HiddenRowsAtBottomEdge) = (old.HiddenColumnsAtRightEdge, old.HiddenRowsAtBottomEdge);
                (chart.HiddenColumnsAtLeftEdge, chart.HiddenRowsAtTopEdge) = oldStart;
            }));
    }

    private void AddCellAnchored(
        IDrawingHiddenEdgeSpan item,
        Axis rows,
        Axis columns,
        CellAddress anchor,
        double offsetX,
        double offsetY,
        Func<(double Width, double Height)> getSize,
        Action<double, double> setSize)
    {
        // A shape that moves but doesn't size with cells keeps its size, and its anchor cell moves it.
        if (item.DrawingAnchorKind != ChartDrawingAnchorKind.TwoCell)
            return;

        // Its first cell is its anchor cell, which stays the same when that cell is hidden, so it
        // is measured from there. One whose first cell is hidden and stays hidden has no place on
        // the sheet (see DrawingAnchorResizeHelper; one whose whole span is hidden keeps a
        // placeholder size from load), so it keeps the size it has.
        var firstCellHidden = rows.Size(anchor.Row) <= 0 || columns.Size(anchor.Col) <= 0;

        var (width, height) = getSize();
        var top = new Marker(anchor.Row, offsetY);
        var left = new Marker(anchor.Col, offsetX);
        var bottom = EndMarker(rows, top, height, item.HiddenRowsAtBottomEdge);
        var right = EndMarker(columns, left, width, item.HiddenColumnsAtRightEdge);
        var old = (width, height, item.HiddenColumnsAtRightEdge, item.HiddenRowsAtBottomEdge);

        _entries.Add(new Entry(
            () =>
            {
                if (firstCellHidden && (rows.Size(anchor.Row) <= 0 || columns.Size(anchor.Col) <= 0))
                    return false;

                var newHeight = Math.Max(0, Span(rows, top, bottom));
                var newWidth = Math.Max(0, Span(columns, left, right));
                var hiddenRows = HiddenAtEdge(rows, top.Index, bottom);
                var hiddenColumns = HiddenAtEdge(columns, left.Index, right);
                var (currentWidth, currentHeight) = getSize();
                if ((currentWidth, currentHeight, item.HiddenColumnsAtRightEdge, item.HiddenRowsAtBottomEdge) ==
                    (newWidth, newHeight, hiddenColumns, hiddenRows))
                {
                    return false;
                }

                setSize(newWidth, newHeight);
                item.HiddenColumnsAtRightEdge = hiddenColumns;
                item.HiddenRowsAtBottomEdge = hiddenRows;
                return true;
            },
            () =>
            {
                setSize(old.width, old.height);
                item.HiddenColumnsAtRightEdge = old.HiddenColumnsAtRightEdge;
                item.HiddenRowsAtBottomEdge = old.HiddenRowsAtBottomEdge;
            }));
    }

    private void AddFixedSizeControl(FormControlModel control, Axis rows, Axis columns)
    {
        // A control that moves and sizes with cells (a button) is drawn over its anchor cells and
        // follows them as it is; one that moves but doesn't size with cells (a check box) keeps its
        // size, so its to marker moves instead. One that doesn't move either is left alone.
        if (control.SizesWithCells || !control.MovesWithCells ||
            control.Anchor is not { } anchor || control.AnchorOffsets is not { } offsets)
        {
            return;
        }

        var top = new Marker(offsets.From.Row + 1, offsets.From.RowOffsetEmu / EmuPerPixel);
        var left = new Marker(offsets.From.Column + 1, offsets.From.ColumnOffsetEmu / EmuPerPixel);
        var height = Span(rows, top, new Marker(offsets.To.Row + 1, offsets.To.RowOffsetEmu / EmuPerPixel));
        var width = Span(columns, left, new Marker(offsets.To.Column + 1, offsets.To.ColumnOffsetEmu / EmuPerPixel));
        if (height <= 0 || width <= 0)
            return;

        _entries.Add(new Entry(
            () =>
            {
                var bottom = EndMarker(rows, top, height, 0);
                var right = EndMarker(columns, left, width, 0);
                var to = new DrawingAnchorPoint(
                    right.Index - 1,
                    (long)Math.Round(right.Offset * EmuPerPixel),
                    bottom.Index - 1,
                    (long)Math.Round(bottom.Offset * EmuPerPixel));
                if (to == offsets.To)
                    return false;

                control.AnchorOffsets = offsets with { To = to };
                control.Anchor = new GridRange(anchor.Start, new CellAddress(anchor.End.Sheet, bottom.Index, right.Index));
                return true;
            },
            () =>
            {
                control.AnchorOffsets = offsets;
                control.Anchor = anchor;
            }));
    }

    /// <summary>Where the cell at <paramref name="index"/> starts.</summary>
    private static double Start(Axis axis, uint index)
    {
        double position = 0;
        for (uint i = 1; i < index; i++)
            position += axis.Size(i);
        return position;
    }

    /// <summary>The cell and offset a position falls in; a position where hidden cells start falls in the next visible one.</summary>
    private static Marker MarkerAt(Axis axis, double position)
    {
        var remaining = Math.Max(0, position);
        for (uint i = 1; i <= axis.Max; i++)
        {
            var size = axis.Size(i);
            if (size <= 0)
                continue;
            if (remaining < size)
                return new Marker(i, remaining);
            remaining -= size;
        }

        return new Marker(axis.Max, 0);
    }

    /// <summary>
    /// A start position's cell and offset: <see cref="MarkerAt"/>, but where the position falls
    /// right after hidden cells, on up to <paramref name="hiddenAtStart"/> of them.
    /// </summary>
    private static Marker StartMarkerAt(Axis axis, double position, uint hiddenAtStart)
    {
        var marker = MarkerAt(axis, position);
        if (hiddenAtStart == 0 || marker.Offset > Tolerance)
            return marker;

        var index = marker.Index;
        for (uint taken = 0; taken < hiddenAtStart && index > 1 && axis.Size(index - 1) <= 0; taken++)
            index--;
        return new Marker(index, 0);
    }

    /// <summary>How many hidden cells an object's start marker is on before its first visible one (not past its end).</summary>
    private static uint HiddenAtStart(Axis axis, Marker start, uint endIndex)
    {
        if (start.Offset > Tolerance)
            return 0;

        uint count = 0;
        for (var i = start.Index; i < endIndex && i <= axis.Max && axis.Size(i) <= 0; i++)
            count++;
        return count;
    }

    /// <summary>
    /// The cell and offset an object starting at <paramref name="start"/> and <paramref name="extent"/>
    /// long ends at. Hidden cells inside it, or under its start, are part of it; where it ends right
    /// before hidden cells, it spans <paramref name="hiddenAtEdge"/> of them, as its to marker does.
    /// </summary>
    private static Marker EndMarker(Axis axis, Marker start, double extent, uint hiddenAtEdge)
    {
        var remaining = Math.Min(start.Offset, axis.Size(start.Index)) + Math.Max(0, extent);
        uint taken = 0;
        for (var i = start.Index; i <= axis.Max; i++)
        {
            var size = axis.Size(i);
            if (remaining <= Tolerance)
            {
                if (size <= 0 && i > start.Index && taken < hiddenAtEdge)
                {
                    taken++;
                    continue;
                }

                return new Marker(i, 0);
            }

            if (size <= 0)
                continue;
            if (remaining < size - Tolerance)
                return new Marker(i, remaining);
            remaining = Math.Max(0, remaining - size);
        }

        return new Marker(axis.Max, Math.Min(remaining, axis.Size(axis.Max)));
    }

    /// <summary>How long an object from <paramref name="from"/> to <paramref name="to"/> is drawn now.</summary>
    private static double Span(Axis axis, Marker from, Marker to)
    {
        double total = 0;
        for (var i = from.Index; i < to.Index; i++)
            total += axis.Size(i);
        return total + Math.Min(to.Offset, axis.Size(to.Index)) - Math.Min(from.Offset, axis.Size(from.Index));
    }

    /// <summary>How many hidden cells right before an object's to marker it spans (see <see cref="IDrawingHiddenEdgeSpan"/>).</summary>
    private static uint HiddenAtEdge(Axis axis, uint fromIndex, Marker to)
    {
        if (to.Offset > Tolerance)
            return 0;

        uint count = 0;
        for (var i = to.Index - 1; i > fromIndex && axis.Size(i) <= 0; i--)
            count++;

        // Everything it spans is hidden: no edge to speak of.
        return count > 0 && count == to.Index - 1 - fromIndex && axis.Size(fromIndex) <= 0 ? 0 : count;
    }
}
