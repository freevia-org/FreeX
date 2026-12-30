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

    private sealed record Entry(Func<Shift?, bool> Reapply, Action Restore);

    /// <summary>
    /// Rows or columns inserted or deleted: where a chart's markers go. A marker in a deleted band
    /// goes to where the band was; one at or after an insert moves down by it, except a to marker
    /// right at the insert point, which stays (rows inserted where a chart ends don't stretch it).
    /// </summary>
    public readonly record struct Shift(bool Rows, uint Start, uint Count, bool Delete)
    {
        internal Marker Map(Marker marker, bool rowsAxis, bool isEnd)
        {
            if (rowsAxis != Rows || Count == 0)
                return marker;
            if (Delete)
            {
                if (marker.Index >= Start + Count)
                    return marker with { Index = marker.Index - Count };
                return marker.Index >= Start ? new Marker(Start, 0) : marker;
            }

            var moves = isEnd ? marker.Index > Start || (marker.Index == Start && marker.Offset > Tolerance) : marker.Index >= Start;
            return moves ? marker with { Index = Math.Min(marker.Index + Count, rowsAxis ? CellAddress.MaxRow : CellAddress.MaxCol) } : marker;
        }
    }

    /// <summary>One axis of a sheet: the drawn size of each row or column, zero when it is hidden.</summary>
    private readonly record struct Axis(Func<uint, double> Size, uint Max);

    internal readonly record struct Marker(uint Index, double Offset);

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
    public void Reapply() => _changed = _entries.Where(entry => entry.Reapply(null)).ToList();

    /// <summary>
    /// Before rows or columns are inserted or deleted on <paramref name="sheet"/>: its charts, whose
    /// position FreeX holds in pixels (shapes and controls hold their cells, which the insert or
    /// delete moves itself). <see cref="Reapply(Shift)"/> puts them on their moved cells after it.
    /// </summary>
    public static DrawingCellAnchorKeeper CaptureCharts(Sheet sheet)
    {
        var keeper = new DrawingCellAnchorKeeper();
        if (sheet.Charts.Count == 0)
            return keeper;

        var rows = Rows(sheet);
        var columns = Columns(sheet);
        foreach (var chart in sheet.Charts)
            keeper.AddChart(chart, rows, columns, sheet);
        return keeper;
    }

    /// <summary>After an insert or delete: puts every chart on its cells, moved by <paramref name="shift"/>.</summary>
    public void Reapply(Shift shift) => _changed = _entries.Where(entry => entry.Reapply(shift)).ToList();

    /// <summary>For Undo, after the change itself is reverted: the sizes and positions from before it.</summary>
    public void Restore()
    {
        // Last first, so charts a delete removed go back in the order they were.
        for (var i = (_changed?.Count ?? 0) - 1; i >= 0; i--)
            _changed![i].Restore();
    }

    private static Axis Rows(Sheet sheet) =>
        new(row => sheet.IsRowEffectivelyHidden(row) ? 0 : sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight),
            CellAddress.MaxRow);

    private static Axis Columns(Sheet sheet) =>
        new(col => sheet.IsColEffectivelyHidden(col)
                ? 0
                : ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(col, sheet.DefaultColumnWidth)),
            CellAddress.MaxCol);

    private void AddChart(ChartModel chart, Axis rows, Axis columns, Sheet? sheetForDelete = null)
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
        var capturedTop = StartMarkerAt(rows, chart.Top, chart.HiddenRowsAtTopEdge);
        var capturedLeft = StartMarkerAt(columns, chart.Left, chart.HiddenColumnsAtLeftEdge);
        var bottom = sizes ? ChartEndMarker(rows, chart.Top, capturedTop, chart.Height, chart.HiddenRowsAtTopEdge, chart.HiddenRowsAtBottomEdge) : default;
        var right = sizes ? ChartEndMarker(columns, chart.Left, capturedLeft, chart.Width, chart.HiddenColumnsAtLeftEdge, chart.HiddenColumnsAtRightEdge) : default;
        var (capturedBottom, capturedRight) = (bottom, right);
        var old = (chart.Left, chart.Top, chart.Width, chart.Height, chart.HiddenColumnsAtRightEdge, chart.HiddenRowsAtBottomEdge);
        var oldStart = (chart.HiddenColumnsAtLeftEdge, chart.HiddenRowsAtTopEdge);
        var removedAt = -1;
        var tombstoned = false;

        _entries.Add(new Entry(
            shift =>
            {
                var (top, left, bottom, right) = (Map(capturedTop, true, false), Map(capturedLeft, false, false), Map(capturedBottom, true, true), Map(capturedRight, false, true));
                Marker Map(Marker marker, bool rowsAxis, bool isEnd) => shift is { } s ? s.Map(marker, rowsAxis, isEnd) : marker;

                // Checked in Excel: deleting every row or column a chart that moves and sizes with
                // cells is on deletes the chart (as it does a shape), and it stays gone in the file.
                if (sizes && sheetForDelete is { } owner && shift is { Delete: true } deleting &&
                    Covers(deleting, deleting.Rows ? capturedTop : capturedLeft, deleting.Rows ? capturedBottom : capturedRight))
                {
                    removedAt = owner.Charts.IndexOf(chart);
                    if (removedAt < 0)
                        return false;
                    owner.Charts.RemoveAt(removedAt);
                    tombstoned = !string.IsNullOrWhiteSpace(chart.Name) && !owner.DeletedSourceDrawingObjectNames.Contains(chart.Name);
                    if (tombstoned)
                        owner.DeletedSourceDrawingObjectNames.Add(chart.Name!);
                    return true;
                }

                var newTop = Start(rows, top.Index) + Math.Min(top.Offset, rows.Size(top.Index));
                var newLeft = Start(columns, left.Index) + Math.Min(left.Offset, columns.Size(left.Index));
                var (width, height) = (chart.Width, chart.Height);
                var (hiddenColumns, hiddenRows) = (chart.HiddenColumnsAtRightEdge, chart.HiddenRowsAtBottomEdge);
                if (sizes)
                {
                    height = Math.Max(0, Span(rows, top, bottom));
                    width = Math.Max(0, Span(columns, left, right));
                    hiddenRows = HiddenAtEdge(rows, top.Index, bottom, wholeSpan: true);
                    hiddenColumns = HiddenAtEdge(columns, left.Index, right, wholeSpan: true);
                }

                var hiddenAtTop = HiddenAtStart(rows, top);
                var hiddenAtLeft = HiddenAtStart(columns, left);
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
                if (removedAt >= 0 && sheetForDelete is { } owner && !owner.Charts.Contains(chart))
                {
                    owner.Charts.Insert(Math.Min(removedAt, owner.Charts.Count), chart);
                    if (tombstoned)
                        owner.DeletedSourceDrawingObjectNames.Remove(chart.Name!);
                }

                removedAt = -1;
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
        var bottom = CellAnchoredEndMarker(rows, top, height, item.HiddenRowsAtBottomEdge);
        var right = CellAnchoredEndMarker(columns, left, width, item.HiddenColumnsAtRightEdge);
        var old = (width, height, item.HiddenColumnsAtRightEdge, item.HiddenRowsAtBottomEdge);

        _entries.Add(new Entry(
            _ =>
            {
                if (firstCellHidden && (rows.Size(anchor.Row) <= 0 || columns.Size(anchor.Col) <= 0))
                    return false;

                var newHeight = Math.Max(0, Span(rows, top, bottom));
                var newWidth = Math.Max(0, Span(columns, left, right));
                var hiddenRows = HiddenAtEdge(rows, top.Index, bottom, wholeSpan: true);
                var hiddenColumns = HiddenAtEdge(columns, left.Index, right, wholeSpan: true);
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
            _ =>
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

    /// <summary>Whether a delete takes every cell from <paramref name="from"/> up to <paramref name="to"/>.</summary>
    private static bool Covers(Shift shift, Marker from, Marker to) =>
        from.Index >= shift.Start &&
        (to.Index < shift.Start + shift.Count || (to.Index == shift.Start + shift.Count && to.Offset <= Tolerance));

    /// <summary>
    /// How many hidden cells there are from an object's start marker to the next visible one: what
    /// its pixel position, which is where that visible cell starts, can't say. They run on past the
    /// object's end where all of it is hidden.
    /// </summary>
    private static uint HiddenAtStart(Axis axis, Marker start)
    {
        if (start.Offset > Tolerance)
            return 0;

        uint count = 0;
        for (var i = start.Index; i <= axis.Max && axis.Size(i) <= 0; i++)
            count++;
        return count;
    }

    /// <summary>
    /// A shape's, picture's or text box's end: <see cref="EndMarker"/>, but one drawn on hidden cells
    /// only, from its anchor cell, is no length at all, so its end is the cell its count of them says.
    /// </summary>
    private static Marker CellAnchoredEndMarker(Axis axis, Marker start, double extent, uint hiddenAtEnd)
    {
        if (extent <= Tolerance && hiddenAtEnd > 0 && start.Offset <= Tolerance && axis.Size(start.Index) <= 0)
            return new Marker(Math.Min(start.Index + hiddenAtEnd, axis.Max), 0);

        return EndMarker(axis, start, extent, hiddenAtEnd);
    }

    /// <summary>
    /// A chart's end: <see cref="EndMarker"/> from the first visible cell it is drawn on. A chart
    /// drawn on hidden cells only is no length at all, so its end is the cell its count of them says.
    /// </summary>
    private static Marker ChartEndMarker(Axis axis, double position, Marker start, double extent, uint hiddenAtStart, uint hiddenAtEnd)
    {
        if (extent <= Tolerance && hiddenAtStart > 0 && hiddenAtEnd > 0 && start.Offset <= Tolerance)
            return new Marker(Math.Min(start.Index + hiddenAtEnd, axis.Max), 0);

        return EndMarker(axis, MarkerAt(axis, position), extent, hiddenAtEnd);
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
    private static uint HiddenAtEdge(Axis axis, uint fromIndex, Marker to, bool wholeSpan = false)
    {
        if (to.Offset > Tolerance)
            return 0;

        uint count = 0;
        for (var i = to.Index - 1; i > fromIndex && axis.Size(i) <= 0; i--)
            count++;

        // Everything it spans is hidden: how many cells it spans, which is all that says where it
        // ends (see DrawingAnchorResizeHelper). Shapes loaded that way keep a placeholder size and 0.
        if (count == to.Index - 1 - fromIndex && to.Index > fromIndex && axis.Size(fromIndex) <= 0)
            return wholeSpan ? to.Index - fromIndex : 0;
        return count;
    }
}
