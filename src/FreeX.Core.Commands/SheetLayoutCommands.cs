using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Sets or clears explicit row heights with undo support.</summary>
public sealed class SetRowHeightCommand : IWorkbookCommand, IRowColumnLayoutCommand
{
    /// <inheritdoc />
    public bool ResizesCellAnchoredDrawings => true;

    private readonly SheetId _sheetId;
    private readonly uint _startRow;
    private readonly uint _endRow;
    private readonly double? _height;
    private readonly bool _fitted;
    private Dictionary<uint, double>? _previousHeights;
    private HashSet<uint>? _previousHiddenRows;
    private HashSet<uint>? _previousAutoFitRows;
    private List<(DrawingShapeModel Shape, double OldHeight, uint OldHiddenAtEdge)>? _previousShapeHeights;
    private List<(PictureModel Picture, double OldHeight, uint OldHiddenAtEdge)>? _previousPictureHeights;
    private List<(TextBoxModel TextBox, double OldHeight, uint OldHiddenAtEdge)>? _previousTextBoxHeights;

    public string Label => _height.HasValue ? "Set Row Height" : "AutoFit Row Height";

    /// <param name="fitted">
    /// The height is the one the rows' content needs, as Excel fits a row it was not told the
    /// height of: the rows stay fitted (<see cref="Sheet.AutoFitRowHeights"/>), and a height equal
    /// to the sheet's default leaves them at the default. Otherwise the height is the user's.
    /// </param>
    public SetRowHeightCommand(SheetId sheetId, uint startRow, uint endRow, double? height, bool fitted = false)
    {
        _sheetId = sheetId;
        _startRow = Math.Min(startRow, endRow);
        _endRow = Math.Max(startRow, endRow);
        _height = height;
        _fitted = fitted;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (!IsValidRowRange(_startRow, _endRow))
            return CommandGuards.RejectRowRangeOutsideWorksheetBounds();
        // R102: Sheet.RowHeights stores pixels at 96 DPI (see RowColumnSizingPlanner's doc comment
        // and AutoFitSizingService.MaximumRowHeight), while Excel's own "0 to 409.5" ceiling is
        // expressed in points. Every caller of this constructor already passes a pixel value
        // (RowColumnSizingPlanner.CreateRowHeightCommand converts the dialog's point entry via
        // PixelsPerPoint; AutoFit and interactive drag paths feed pixel values directly), so the
        // guard must compare against that same cap converted to pixels -- AutoFitSizingService
        // .MaximumRowHeight (409.5 * 96/72 = 546) -- not the raw points number, or legal heights
        // between ~307pt and 409.5pt (409.5px..546px) are wrongly rejected/dropped.
        if (_height is { } height && (!double.IsFinite(height) || height is < 0 || height > AutoFitSizingService.MaximumRowHeight))
            return new CommandOutcome(false, $"Row height must be from 0 to {AutoFitSizingService.MaximumRowHeight:0.###} pixels (409.5 points).");

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatRows) is { } protectedOutcome)
            return protectedOutcome;

        _previousHeights = RangeSnapshot.Capture(sheet.RowHeights, _startRow, _endRow);
        _previousHiddenRows = RangeSnapshot.Capture(sheet.HiddenRows, _startRow, _endRow);
        _previousAutoFitRows = RangeSnapshot.Capture(sheet.AutoFitRowHeights, _startRow, _endRow);

        // R90-commands-shape-geometry-5-2: every drawing shape/picture/text box on the sheet is
        // rendered with Excel's default "Move and size with cells" anchor behavior (FreeX has no
        // alternate "Don't move or size with cells" anchor mode yet -- see DrawingAnchorResizeHelper),
        // so an object whose vertical extent overlaps the rows being resized must grow/shrink right
        // along with them. Must run BEFORE the row heights below are mutated, since it measures the
        // objects' current on-sheet extent using the sheet's still-unmutated row heights.
        _previousShapeHeights = DrawingAnchorResizeHelper.ResizeForRowRange(
            sheet.DrawingShapes, sheet, _startRow, _endRow, _height,
            s => s.Anchor, s => s.AnchorOffsetY, s => s.Height, (s, h) => s.Height = h);
        _previousPictureHeights = DrawingAnchorResizeHelper.ResizeForRowRange(
            sheet.Pictures, sheet, _startRow, _endRow, _height,
            p => p.Anchor, p => p.AnchorOffsetY, p => p.Height, (p, h) => p.Height = h);
        _previousTextBoxHeights = DrawingAnchorResizeHelper.ResizeForRowRange(
            sheet.TextBoxes, sheet, _startRow, _endRow, _height,
            t => t.Anchor, t => t.AnchorOffsetY, t => t.Height, (t, h) => t.Height = h);

        for (uint row = _startRow; row <= _endRow; row++)
        {
            if (_fitted)
            {
                // A fitted height is stored as given (AutoFit can fit a row to the default height);
                // none leaves the row at the default. Either way a height this command gives
                // shows the row, as AutoFit across hidden rows does in Excel.
                if (_height is { } fittedHeight && fittedHeight > 0)
                {
                    sheet.RowHeights[row] = fittedHeight;
                    sheet.AutoFitRowHeights.Add(row);
                    sheet.HiddenRows.Remove(row);
                }
                else
                {
                    sheet.RowHeights.Remove(row);
                    sheet.AutoFitRowHeights.Remove(row);
                }
                continue;
            }

            // A height set here is the user's, no longer one Excel auto-fitted.
            sheet.AutoFitRowHeights.Remove(row);
            if (_height == 0)
            {
                sheet.RowHeights.Remove(row);
                sheet.HiddenRows.Add(row);
            }
            else if (_height.HasValue)
            {
                sheet.RowHeights[row] = _height.Value;
                sheet.HiddenRows.Remove(row);
            }
            else
            {
                sheet.RowHeights.Remove(row);
            }
        }

        // r245: r216 re-ranked this command to tier 3 because DrawingAnchorResizeHelper
        // .ResizeForRowRange RESIZES every anchored object while looking like a snapshot
        // line -- so deciding "no change" meant predicting that resize. It does not any
        // more: the resize hands back each object with its old size, which is the record of
        // what it did, and comparing that record is exact where predicting was not.
        if (NothingChanged(sheet))
            return new CommandOutcome(true, IsNoOp: true);

        return new CommandOutcome(true);
    }

    /// <summary>
    /// r245: every snapshot this command keeps, per the r237 invariant -- the row heights and
    /// hidden flags in range, and the three drawing-object lists the resize helper returns.
    /// Those lists hold each object WITH its old size, so comparing live against captured is
    /// exact; the heights and hidden set are re-captured through the same RangeSnapshot the
    /// command used, so the comparison cannot disagree with the capture.
    /// </summary>
    private bool NothingChanged(Sheet sheet) =>
        _previousHeights is not null
        && _previousHiddenRows is not null
        && SameMap(_previousHeights, RangeSnapshot.Capture(sheet.RowHeights, _startRow, _endRow))
        && RangeSnapshot.Capture(sheet.HiddenRows, _startRow, _endRow).SetEquals(_previousHiddenRows)
        && (_previousAutoFitRows is null || RangeSnapshot.Capture(sheet.AutoFitRowHeights, _startRow, _endRow).SetEquals(_previousAutoFitRows))
        && (_previousShapeHeights?.TrueForAll(e => e.Shape.Height.Equals(e.OldHeight) && e.Shape.HiddenRowsAtBottomEdge == e.OldHiddenAtEdge) ?? true)
        && (_previousPictureHeights?.TrueForAll(e => e.Picture.Height.Equals(e.OldHeight) && e.Picture.HiddenRowsAtBottomEdge == e.OldHiddenAtEdge) ?? true)
        && (_previousTextBoxHeights?.TrueForAll(e => e.TextBox.Height.Equals(e.OldHeight) && e.TextBox.HiddenRowsAtBottomEdge == e.OldHiddenAtEdge) ?? true);

    internal static bool SameMap(Dictionary<uint, double> left, Dictionary<uint, double> right) =>
        left.Count == right.Count
        && left.All(entry => right.TryGetValue(entry.Key, out var value) && value.Equals(entry.Value));

    public void Revert(ICommandContext ctx)
    {
        if (_previousHeights is null) return;
        var sheet = ctx.GetSheet(_sheetId);
        RangeSnapshot.Restore(sheet.RowHeights, _startRow, _endRow, _previousHeights);
        if (_previousHiddenRows is not null)
            RangeSnapshot.Restore(sheet.HiddenRows, _startRow, _endRow, _previousHiddenRows);
        if (_previousAutoFitRows is not null)
            RangeSnapshot.Restore(sheet.AutoFitRowHeights, _startRow, _endRow, _previousAutoFitRows);

        if (_previousShapeHeights is not null)
            foreach (var (shape, oldHeight, oldHiddenAtEdge) in _previousShapeHeights)
            {
                shape.Height = oldHeight;
                shape.HiddenRowsAtBottomEdge = oldHiddenAtEdge;
            }
        if (_previousPictureHeights is not null)
            foreach (var (picture, oldHeight, oldHiddenAtEdge) in _previousPictureHeights)
            {
                picture.Height = oldHeight;
                picture.HiddenRowsAtBottomEdge = oldHiddenAtEdge;
            }
        if (_previousTextBoxHeights is not null)
            foreach (var (textBox, oldHeight, oldHiddenAtEdge) in _previousTextBoxHeights)
            {
                textBox.Height = oldHeight;
                textBox.HiddenRowsAtBottomEdge = oldHiddenAtEdge;
            }
    }

    private static bool IsValidRowRange(uint startRow, uint endRow) =>
        startRow >= 1 && endRow <= CellAddress.MaxRow;

}

/// <summary>Sets or clears explicit column widths with undo support.</summary>
public sealed class SetColumnWidthCommand : IWorkbookCommand, IRowColumnLayoutCommand
{
    /// <inheritdoc />
    public bool ResizesCellAnchoredDrawings => true;

    private readonly SheetId _sheetId;
    private readonly uint _startCol;
    private readonly uint _endCol;
    private readonly double? _width;
    private readonly bool _entryWidening;
    private Dictionary<uint, double>? _previousWidths;
    private HashSet<uint>? _previousHiddenCols;
    private HashSet<uint>? _previousEntryWidenedCols;
    private List<(DrawingShapeModel Shape, double OldWidth, uint OldHiddenAtEdge)>? _previousShapeWidths;
    private List<(PictureModel Picture, double OldWidth, uint OldHiddenAtEdge)>? _previousPictureWidths;
    private List<(TextBoxModel TextBox, double OldWidth, uint OldHiddenAtEdge)>? _previousTextBoxWidths;

    public string Label => _width.HasValue ? "Set Column Width" : "AutoFit Column Width";

    public SetColumnWidthCommand(SheetId sheetId, uint startCol, uint endCol, double? width, bool entryWidening = false)
    {
        _sheetId = sheetId;
        _startCol = Math.Min(startCol, endCol);
        _endCol = Math.Max(startCol, endCol);
        _width = width;
        _entryWidening = entryWidening;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (!IsValidColumnRange(_startCol, _endCol))
            return CommandGuards.RejectColumnRangeOutsideWorksheetBounds();
        if (_width is { } width && (!double.IsFinite(width) || width is < 0 or > 255))
            return new CommandOutcome(false, "Column width must be from 0 to 255.");

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatColumns) is { } protectedOutcome)
            return protectedOutcome;

        _previousWidths = RangeSnapshot.Capture(sheet.ColumnWidths, _startCol, _endCol);
        _previousHiddenCols = RangeSnapshot.Capture(sheet.HiddenCols, _startCol, _endCol);
        _previousEntryWidenedCols = RangeSnapshot.Capture(sheet.EntryWidenedColumns, _startCol, _endCol);

        // R90-commands-shape-geometry-5-2: honor Excel's default "Move and size with cells" anchor
        // behavior -- see the matching comment in SetRowHeightCommand.Apply above. Must run BEFORE
        // the column widths below are mutated.
        _previousShapeWidths = DrawingAnchorResizeHelper.ResizeForColumnRange(
            sheet.DrawingShapes, sheet, _startCol, _endCol, _width,
            s => s.Anchor, s => s.AnchorOffsetX, s => s.Width, (s, w) => s.Width = w);
        _previousPictureWidths = DrawingAnchorResizeHelper.ResizeForColumnRange(
            sheet.Pictures, sheet, _startCol, _endCol, _width,
            p => p.Anchor, p => p.AnchorOffsetX, p => p.Width, (p, w) => p.Width = w);
        _previousTextBoxWidths = DrawingAnchorResizeHelper.ResizeForColumnRange(
            sheet.TextBoxes, sheet, _startCol, _endCol, _width,
            t => t.Anchor, t => t.AnchorOffsetX, t => t.Width, (t, w) => t.Width = w);

        for (uint col = _startCol; col <= _endCol; col++)
        {
            if (_entryWidening && _width is > 0)
                sheet.EntryWidenedColumns.Add(col);
            else
                sheet.EntryWidenedColumns.Remove(col);

            if (_width == 0)
            {
                sheet.ColumnWidths.Remove(col);
                sheet.HiddenCols.Add(col);
            }
            else if (_width.HasValue)
            {
                sheet.ColumnWidths[col] = _width.Value;
                sheet.HiddenCols.Remove(col);
            }
            else
            {
                sheet.ColumnWidths.Remove(col);
            }
        }

        // r245: the column twin -- see the row command above for why this is now decidable.
        if (NothingChanged(sheet))
            return new CommandOutcome(true, IsNoOp: true);

        return new CommandOutcome(true);
    }

    /// <summary>r245: the column twin of the row decision above.</summary>
    private bool NothingChanged(Sheet sheet) =>
        _previousWidths is not null
        && _previousHiddenCols is not null
        && SetRowHeightCommand.SameMap(_previousWidths, RangeSnapshot.Capture(sheet.ColumnWidths, _startCol, _endCol))
        && RangeSnapshot.Capture(sheet.HiddenCols, _startCol, _endCol).SetEquals(_previousHiddenCols)
        && _previousEntryWidenedCols is not null
        && RangeSnapshot.Capture(sheet.EntryWidenedColumns, _startCol, _endCol).SetEquals(_previousEntryWidenedCols)
        && (_previousShapeWidths?.TrueForAll(e => e.Shape.Width.Equals(e.OldWidth) && e.Shape.HiddenColumnsAtRightEdge == e.OldHiddenAtEdge) ?? true)
        && (_previousPictureWidths?.TrueForAll(e => e.Picture.Width.Equals(e.OldWidth) && e.Picture.HiddenColumnsAtRightEdge == e.OldHiddenAtEdge) ?? true)
        && (_previousTextBoxWidths?.TrueForAll(e => e.TextBox.Width.Equals(e.OldWidth) && e.TextBox.HiddenColumnsAtRightEdge == e.OldHiddenAtEdge) ?? true);

    public void Revert(ICommandContext ctx)
    {
        if (_previousWidths is null) return;
        var sheet = ctx.GetSheet(_sheetId);
        RangeSnapshot.Restore(sheet.ColumnWidths, _startCol, _endCol, _previousWidths);
        if (_previousHiddenCols is not null)
            RangeSnapshot.Restore(sheet.HiddenCols, _startCol, _endCol, _previousHiddenCols);
        if (_previousEntryWidenedCols is not null)
            RangeSnapshot.Restore(sheet.EntryWidenedColumns, _startCol, _endCol, _previousEntryWidenedCols);

        if (_previousShapeWidths is not null)
            foreach (var (shape, oldWidth, oldHiddenAtEdge) in _previousShapeWidths)
            {
                shape.Width = oldWidth;
                shape.HiddenColumnsAtRightEdge = oldHiddenAtEdge;
            }
        if (_previousPictureWidths is not null)
            foreach (var (picture, oldWidth, oldHiddenAtEdge) in _previousPictureWidths)
            {
                picture.Width = oldWidth;
                picture.HiddenColumnsAtRightEdge = oldHiddenAtEdge;
            }
        if (_previousTextBoxWidths is not null)
            foreach (var (textBox, oldWidth, oldHiddenAtEdge) in _previousTextBoxWidths)
            {
                textBox.Width = oldWidth;
                textBox.HiddenColumnsAtRightEdge = oldHiddenAtEdge;
            }
    }

    private static bool IsValidColumnRange(uint startCol, uint endCol) =>
        startCol >= 1 && endCol <= CellAddress.MaxCol;

}

/// <summary>
/// R90-commands-shape-geometry-5-2: resizes drawing shapes/pictures/text boxes so they grow or
/// shrink when the column(s)/row(s) they're anchored over are resized, matching Excel's default
/// "Move and size with cells" anchor behavior. FreeX does not yet model an alternate "Don't move or
/// size with cells" anchor mode for these objects (see the editAs-preserve investigation note on
/// <c>XlsxDrawingAnchorApplier</c>), so every drawing object is treated as the default.
/// </summary>
internal static class DrawingAnchorResizeHelper
{
    private static double ColumnPixelWidth(Sheet sheet, uint col) =>
        sheet.IsColEffectivelyHidden(col) ? 0 : ColumnPixels(sheet.ColumnWidths.GetValueOrDefault(col, sheet.DefaultColumnWidth));

    // Excel's column pixels (width * 7 + 5), the same measure an object's width is derived from at
    // load time (WorksheetMetricSpanCalculator), so a live resize keeps the same units.
    private static double ColumnPixels(double width) => ExcelColumnWidthConverter.ColumnWidthToPixels(width);

    private static double RowPixelHeight(Sheet sheet, uint row) =>
        sheet.IsRowEffectivelyHidden(row) ? 0 : sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight);

    private static double EffectiveNewColumnWidth(Sheet sheet, uint col, double? width)
    {
        if (width == 0)
            return 0;
        if (width.HasValue)
            return ColumnPixels(width.Value);
        // A null width clears the explicit override without touching hidden state, matching the
        // mutation loop in SetColumnWidthCommand.Apply.
        return sheet.IsColEffectivelyHidden(col) ? 0 : ColumnPixels(sheet.DefaultColumnWidth);
    }

    private static double EffectiveNewRowHeight(Sheet sheet, uint row, double? height)
    {
        if (height == 0)
            return 0;
        if (height.HasValue)
            return height.Value;
        return sheet.IsRowEffectivelyHidden(row) ? 0 : sheet.DefaultRowHeight;
    }

    /// <summary>
    /// Resizes every item in <paramref name="items"/> whose horizontal extent overlaps the
    /// [<paramref name="startCol"/>, <paramref name="endCol"/>] column range about to be resized to
    /// <paramref name="width"/> (matching <c>SetColumnWidthCommand</c>'s own null/zero/value
    /// semantics). Must be called BEFORE the column widths are actually mutated on <paramref
    /// name="sheet"/> -- it measures each item's current pixel span using the sheet's still-live old
    /// widths. An item that only partially overlaps a resized column keeps its distance into it, as
    /// Excel's markers do: it grows by all of the change of the column it starts in, and not at all
    /// with the one it ends in (within the column's new width). A hidden column the item spans (inside it, under its anchor, or
    /// one of the <see cref="IDrawingHiddenEdgeSpan.HiddenColumnsAtRightEdge"/> at its right edge)
    /// widens it by the column's new width when shown again, and a column it spans to its right
    /// edge that is hidden is counted there, as Excel's to-marker keeps it. Returns the items
    /// actually changed with their old width and edge count, for undo.
    /// </summary>
    internal static List<(T Item, double OldExtent, uint OldHiddenAtEdge)> ResizeForColumnRange<T>(
        IReadOnlyList<T> items,
        Sheet sheet,
        uint startCol,
        uint endCol,
        double? width,
        Func<T, CellAddress> getAnchor,
        Func<T, double> getOffsetX,
        Func<T, double> getWidth,
        Action<T, double> setWidth)
        where T : IDrawingHiddenEdgeSpan =>
        ResizeAlongAxis(
            items,
            startCol,
            endCol,
            CellAddress.MaxCol,
            col => ColumnPixelWidth(sheet, col),
            col => EffectiveNewColumnWidth(sheet, col, width),
            item => getAnchor(item).Col,
            getOffsetX,
            getWidth,
            setWidth,
            item => item.HiddenColumnsAtRightEdge,
            (item, count) => item.HiddenColumnsAtRightEdge = count);

    /// <summary>Row-axis counterpart of <see cref="ResizeForColumnRange{T}"/>; see its remarks.</summary>
    internal static List<(T Item, double OldExtent, uint OldHiddenAtEdge)> ResizeForRowRange<T>(
        IReadOnlyList<T> items,
        Sheet sheet,
        uint startRow,
        uint endRow,
        double? height,
        Func<T, CellAddress> getAnchor,
        Func<T, double> getOffsetY,
        Func<T, double> getHeight,
        Action<T, double> setHeight)
        where T : IDrawingHiddenEdgeSpan =>
        ResizeAlongAxis(
            items,
            startRow,
            endRow,
            CellAddress.MaxRow,
            row => RowPixelHeight(sheet, row),
            row => EffectiveNewRowHeight(sheet, row, height),
            item => getAnchor(item).Row,
            getOffsetY,
            getHeight,
            setHeight,
            item => item.HiddenRowsAtBottomEdge,
            (item, count) => item.HiddenRowsAtBottomEdge = count);

    /// <summary>
    /// Hiding or showing columns: the same resize as <see cref="ResizeForColumnRange{T}"/> with the
    /// columns going to zero, or back to their own width. Must be called BEFORE the hidden state changes.
    /// </summary>
    internal static List<(T Item, double OldExtent, uint OldHiddenAtEdge)> ResizeForColumnVisibility<T>(
        IReadOnlyList<T> items,
        Sheet sheet,
        uint startCol,
        uint endCol,
        bool hidden,
        Func<T, CellAddress> getAnchor,
        Func<T, double> getOffsetX,
        Func<T, double> getWidth,
        Action<T, double> setWidth)
        where T : IDrawingHiddenEdgeSpan =>
        ResizeAlongAxis(
            items,
            startCol,
            endCol,
            CellAddress.MaxCol,
            col => ColumnPixelWidth(sheet, col),
            col => hidden ? 0 : ColumnPixels(sheet.ColumnWidths.GetValueOrDefault(col, sheet.DefaultColumnWidth)),
            item => getAnchor(item).Col,
            getOffsetX,
            getWidth,
            setWidth,
            item => item.HiddenColumnsAtRightEdge,
            (item, count) => item.HiddenColumnsAtRightEdge = count);

    /// <summary>Row-axis counterpart of <see cref="ResizeForColumnVisibility{T}"/>.</summary>
    internal static List<(T Item, double OldExtent, uint OldHiddenAtEdge)> ResizeForRowVisibility<T>(
        IReadOnlyList<T> items,
        Sheet sheet,
        uint startRow,
        uint endRow,
        bool hidden,
        Func<T, CellAddress> getAnchor,
        Func<T, double> getOffsetY,
        Func<T, double> getHeight,
        Action<T, double> setHeight)
        where T : IDrawingHiddenEdgeSpan =>
        ResizeAlongAxis(
            items,
            startRow,
            endRow,
            CellAddress.MaxRow,
            row => RowPixelHeight(sheet, row),
            row => hidden ? 0 : sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight),
            item => getAnchor(item).Row,
            getOffsetY,
            getHeight,
            setHeight,
            item => item.HiddenRowsAtBottomEdge,
            (item, count) => item.HiddenRowsAtBottomEdge = count);

    /// <summary>Puts back what one of the resizes above changed, for undo.</summary>
    internal static void Restore<T>(
        List<(T Item, double OldExtent, uint OldHiddenAtEdge)>? changed,
        Action<T, double> setExtent,
        Action<T, uint> setHiddenAtEdge)
    {
        if (changed is null)
            return;
        foreach (var (item, oldExtent, oldHiddenAtEdge) in changed)
        {
            setExtent(item, oldExtent);
            setHiddenAtEdge(item, oldHiddenAtEdge);
        }
    }

    private const double EdgeTolerancePixels = 0.01;

    private static List<(T Item, double OldExtent, uint OldHiddenAtEdge)> ResizeAlongAxis<T>(
        IReadOnlyList<T> items,
        uint start,
        uint end,
        uint maxIndex,
        Func<uint, double> oldSize,
        Func<uint, double> newSize,
        Func<T, uint> getAnchorIndex,
        Func<T, double> getOffset,
        Func<T, double> getExtent,
        Action<T, double> setExtent,
        Func<T, uint> getHiddenAtEdge,
        Action<T, uint> setHiddenAtEdge)
        where T : IDrawingHiddenEdgeSpan
    {
        var changed = new List<(T, double, uint)>();
        if (items.Count == 0)
            return changed;

        start = Math.Max(start, 1u);
        foreach (var item in items)
        {
            // Only an object that moves and sizes with cells changes size with them.
            if (item.DrawingAnchorKind != ChartDrawingAnchorKind.TwoCell)
                continue;

            var anchorIndex = getAnchorIndex(item);
            if (anchorIndex < 1 || anchorIndex > end)
                continue; // anchored past the resized range -- unaffected

            // An object whose first cell is hidden, and stays hidden, has no place on the sheet to
            // measure from (one whose whole span is hidden keeps a placeholder size from load), so
            // only a change to that cell itself moves it.
            if (oldSize(anchorIndex) <= 0 && (anchorIndex < start || newSize(anchorIndex) <= 0))
                continue;

            double anchorLeft = 0;
            for (uint index = 1; index < anchorIndex; index++)
                anchorLeft += oldSize(index);

            // The offset into the anchor cell is kept as it is, as Excel's marker keeps it, but the
            // item is drawn from no further than the cell's far edge. Checked in Excel: a shape 37.5 pt
            // into a 48 pt column D starts at D's edge when D is made 14.5 pt wide, and back at
            // 37.5 pt, as wide as before, when D is widened again.
            var storedOffset = getOffset(item);
            var anchorSize = oldSize(anchorIndex);
            var itemStart = anchorLeft + (anchorSize > 0 ? Math.Min(storedOffset, anchorSize) : storedOffset);
            var extent = getExtent(item);
            var itemEnd = itemStart + extent;
            var hiddenAtEdge = getHiddenAtEdge(item);

            // Walk the cells the item spans from its anchor, summing how the resize changes it and
            // remembering, in order, the cells it spans in full with their new size.
            double totalDelta = 0;
            uint edgeTaken = 0;
            var seenVisible = false;
            var fullySpanned = new List<double>();
            var position = anchorLeft;
            for (var index = anchorIndex; index <= maxIndex; index++)
            {
                var size = oldSize(index);
                var isResized = index >= start && index <= end;
                double fraction;
                double overlapInCell = 0;
                if (size > 0)
                {
                    if (position >= itemEnd - EdgeTolerancePixels && (seenVisible || extent > 0))
                        break;
                    var overlap = Math.Min(itemEnd, position + size) - Math.Max(itemStart, position);
                    seenVisible = true;
                    if (overlap <= 0 && !(isResized && index == anchorIndex))
                    {
                        position += size;
                        continue;
                    }

                    fraction = Math.Max(0, overlap) / size;
                    overlapInCell = Math.Max(0, overlap);
                }
                else if (position > itemStart + EdgeTolerancePixels && position < itemEnd - EdgeTolerancePixels)
                {
                    fraction = 1; // hidden inside the item
                }
                else if (!seenVisible && Math.Abs(position - itemStart) <= EdgeTolerancePixels && extent > 0)
                {
                    fraction = 1; // hidden under the item's anchor, before its first visible cell
                }
                else if (Math.Abs(position - itemEnd) <= EdgeTolerancePixels && edgeTaken < hiddenAtEdge)
                {
                    edgeTaken++;
                    fraction = 1; // hidden at the item's far edge, which its to-marker spans
                }
                else
                {
                    break;
                }

                var resized = isResized ? newSize(index) : size;
                if (isResized && size > 0)
                {
                    // The markers hold their offsets into a cell as distances, which Excel keeps
                    // (within the cell's new size): a cell the item starts in grows it by all the
                    // cell grows, and one it ends in leaves it as it was. Checked in Excel: a shape
                    // from 8.5 pt into column D to 5.25 pt into E grows by D's whole change, and not
                    // at all with E's.
                    var startInCell = index == anchorIndex ? Math.Max(0, storedOffset) : Math.Max(0, itemStart - position);
                    var newStart = Math.Min(startInCell, resized);
                    var newEnd = itemEnd < position + size ? Math.Min(itemEnd - position, resized) : resized;
                    totalDelta += Math.Max(0, newEnd - newStart) - overlapInCell;
                }
                else if (isResized)
                {
                    totalDelta += (resized - size) * fraction;
                }
                if (fraction >= 1 - 1e-9)
                    fullySpanned.Add(resized);
                else
                    fullySpanned.Clear(); // a partly spanned cell ends any run of hidden ones before it
                position += size;
            }

            // The hidden cells the item spans at its far edge after the resize: the run of fully
            // spanned cells that are now zero-sized at the end of what it spans.
            uint newHiddenAtEdge = 0;
            for (var k = fullySpanned.Count - 1; k >= 0 && fullySpanned[k] <= 0; k--)
                newHiddenAtEdge++;
            // Everything it spans is hidden: it is drawn with no size, and how many cells it spans
            // is all that says where it ends (its to marker), and how much it grows back when they
            // are shown. Checked in Excel: a shape on rows 2:4 with those rows hidden is saved still
            // ending on row 5, and is its full height again when they are shown.

            if (totalDelta == 0 && newHiddenAtEdge == hiddenAtEdge)
                continue;

            changed.Add((item, extent, hiddenAtEdge));
            setExtent(item, Math.Max(0, extent + totalDelta));
            setHiddenAtEdge(item, newHiddenAtEdge);
        }

        return changed;
    }
}

/// <summary>
/// Excel's Format > Default Width (Standard Width): changes the sheet's standard column width,
/// which every column without its own width follows.
/// </summary>
public sealed class SetDefaultColumnWidthCommand : IWorkbookCommand, IRowColumnLayoutCommand
{
    private readonly SheetId _sheetId;
    private readonly double _width;
    private double? _previousWidth;

    public SetDefaultColumnWidthCommand(SheetId sheetId, double width)
    {
        _sheetId = sheetId;
        _width = width;
    }

    public string Label => "Standard Width";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (!double.IsFinite(_width) || _width is < 0 or > 255)
            return new CommandOutcome(false, "Column width must be from 0 to 255.");

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatColumns) is { } protectedOutcome)
            return protectedOutcome;

        _previousWidth = sheet.DefaultColumnWidth;
        if (sheet.DefaultColumnWidth.Equals(_width))
            return new CommandOutcome(true, IsNoOp: true);

        sheet.DefaultColumnWidth = _width;
        return new CommandOutcome(true);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previousWidth is not { } previous)
            return;
        ctx.GetSheet(_sheetId).DefaultColumnWidth = previous;
    }
}
