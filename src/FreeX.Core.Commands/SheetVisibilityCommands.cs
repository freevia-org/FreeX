using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Hides or unhides rows with undo support.</summary>
public sealed class SetRowsHiddenCommand : IWorkbookCommand, IRowColumnLayoutCommand
{
    /// <inheritdoc />
    public bool ResizesCellAnchoredDrawings => true;

    private readonly SheetId _sheetId;
    private readonly uint _startRow;
    private readonly uint _endRow;
    private readonly bool _hidden;
    private HashSet<uint>? _previousHiddenRows;
    private HashSet<uint>? _previousGroupHiddenRows;
    private List<(DrawingShapeModel Item, double OldExtent, uint OldHiddenAtEdge)>? _previousShapes;
    private List<(PictureModel Item, double OldExtent, uint OldHiddenAtEdge)>? _previousPictures;
    private List<(TextBoxModel Item, double OldExtent, uint OldHiddenAtEdge)>? _previousTextBoxes;

    public string Label => _hidden ? "Hide Rows" : "Unhide Rows";

    public SetRowsHiddenCommand(SheetId sheetId, uint startRow, uint endRow, bool hidden)
    {
        _sheetId = sheetId;
        _startRow = Math.Min(startRow, endRow);
        _endRow = Math.Max(startRow, endRow);
        _hidden = hidden;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (_startRow < 1 || _endRow > CellAddress.MaxRow)
            return CommandGuards.RejectRowRangeOutsideWorksheetBounds();

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatRows) is { } protectedOutcome)
            return protectedOutcome;

        // r200: Hide on an already-hidden span, or Unhide on an all-visible one, changes nothing --
        // and an undo entry for it clears the redo stack. Both tests walk the hidden-row SETS rather
        // than the selected range: Ctrl+A selects 1,048,576 rows, and r164 established that a scan
        // of that shape on the UI thread is its own defect.
        var rowCount = _endRow - _startRow + 1;
        var hiddenInRange = sheet.HiddenRows.Count(row => row >= _startRow && row <= _endRow);
        var changesAnything = _hidden
            ? hiddenInRange < rowCount
            : hiddenInRange > 0 || sheet.GroupHiddenRows.Any(row => row >= _startRow && row <= _endRow);

        if (!changesAnything)
            return new CommandOutcome(true, IsNoOp: true);

        _previousHiddenRows = RangeSnapshot.Capture(sheet.HiddenRows, _startRow, _endRow);
        // Objects that move and size with cells shrink over the rows being hidden and grow back
        // when they are shown, as with a width of zero; must run before the hidden state changes.
        _previousShapes = DrawingAnchorResizeHelper.ResizeForRowVisibility(
            sheet.DrawingShapes, sheet, _startRow, _endRow, _hidden,
            s => s.Anchor, s => s.AnchorOffsetY, s => s.Height, (s, v) => s.Height = v);
        _previousPictures = DrawingAnchorResizeHelper.ResizeForRowVisibility(
            sheet.Pictures, sheet, _startRow, _endRow, _hidden,
            p => p.Anchor, p => p.AnchorOffsetY, p => p.Height, (p, v) => p.Height = v);
        _previousTextBoxes = DrawingAnchorResizeHelper.ResizeForRowVisibility(
            sheet.TextBoxes, sheet, _startRow, _endRow, _hidden,
            t => t.Anchor, t => t.AnchorOffsetY, t => t.Height, (t, v) => t.Height = v);
        for (uint row = _startRow; row <= _endRow; row++)
        {
            if (_hidden)
                sheet.HiddenRows.Add(row);
            else
                sheet.HiddenRows.Remove(row);
        }

        // Excel's Unhide Rows reveals rows hidden by any mechanism, including a collapsed outline
        // group — it doesn't just undo the plain Hide Rows command. Clear GroupHiddenRows for the
        // selection too so IsRowEffectivelyHidden actually flips to visible (see GroupRowsCommand /
        // ClearWorksheetOutlineCommand, which own the same flag for the group-collapse mechanism).
        if (!_hidden)
        {
            _previousGroupHiddenRows = RangeSnapshot.Capture(sheet.GroupHiddenRows, _startRow, _endRow);
            sheet.GroupHiddenRows.RemoveWhere(row => row >= _startRow && row <= _endRow);
        }

        return new CommandOutcome(true);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previousHiddenRows is null) return;
        var sheet = ctx.GetSheet(_sheetId);
        RangeSnapshot.Restore(sheet.HiddenRows, _startRow, _endRow, _previousHiddenRows);
        if (_previousGroupHiddenRows is not null)
            RangeSnapshot.Restore(sheet.GroupHiddenRows, _startRow, _endRow, _previousGroupHiddenRows);
        DrawingAnchorResizeHelper.Restore(_previousShapes, (s, v) => s.Height = v, (s, n) => s.HiddenRowsAtBottomEdge = n);
        DrawingAnchorResizeHelper.Restore(_previousPictures, (p, v) => p.Height = v, (p, n) => p.HiddenRowsAtBottomEdge = n);
        DrawingAnchorResizeHelper.Restore(_previousTextBoxes, (t, v) => t.Height = v, (t, n) => t.HiddenRowsAtBottomEdge = n);
    }

}

/// <summary>Hides or unhides columns with undo support.</summary>
public sealed class SetColumnsHiddenCommand : IWorkbookCommand, IRowColumnLayoutCommand
{
    /// <inheritdoc />
    public bool ResizesCellAnchoredDrawings => true;

    private readonly SheetId _sheetId;
    private readonly uint _startCol;
    private readonly uint _endCol;
    private readonly bool _hidden;
    private HashSet<uint>? _previousHiddenCols;
    private HashSet<uint>? _previousGroupHiddenCols;
    private List<(DrawingShapeModel Item, double OldExtent, uint OldHiddenAtEdge)>? _previousShapes;
    private List<(PictureModel Item, double OldExtent, uint OldHiddenAtEdge)>? _previousPictures;
    private List<(TextBoxModel Item, double OldExtent, uint OldHiddenAtEdge)>? _previousTextBoxes;

    public string Label => _hidden ? "Hide Columns" : "Unhide Columns";

    public SetColumnsHiddenCommand(SheetId sheetId, uint startCol, uint endCol, bool hidden)
    {
        _sheetId = sheetId;
        _startCol = Math.Min(startCol, endCol);
        _endCol = Math.Max(startCol, endCol);
        _hidden = hidden;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (_startCol < 1 || _endCol > CellAddress.MaxCol)
            return CommandGuards.RejectColumnRangeOutsideWorksheetBounds();

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatColumns) is { } protectedOutcome)
            return protectedOutcome;

        // r200: mirrors SetRowsHiddenCommand's no-op test above -- fixed together, because a helper
        // and its copy drifting apart is exactly how this class has kept hiding.
        var colCount = _endCol - _startCol + 1;
        var hiddenInRange = sheet.HiddenCols.Count(col => col >= _startCol && col <= _endCol);
        var changesAnything = _hidden
            ? hiddenInRange < colCount
            : hiddenInRange > 0 || sheet.GroupHiddenCols.Any(col => col >= _startCol && col <= _endCol);

        if (!changesAnything)
            return new CommandOutcome(true, IsNoOp: true);

        _previousHiddenCols = RangeSnapshot.Capture(sheet.HiddenCols, _startCol, _endCol);
        // Objects that move and size with cells shrink over the cols being hidden and grow back
        // when they are shown, as with a width of zero; must run before the hidden state changes.
        _previousShapes = DrawingAnchorResizeHelper.ResizeForColumnVisibility(
            sheet.DrawingShapes, sheet, _startCol, _endCol, _hidden,
            s => s.Anchor, s => s.AnchorOffsetX, s => s.Width, (s, v) => s.Width = v);
        _previousPictures = DrawingAnchorResizeHelper.ResizeForColumnVisibility(
            sheet.Pictures, sheet, _startCol, _endCol, _hidden,
            p => p.Anchor, p => p.AnchorOffsetX, p => p.Width, (p, v) => p.Width = v);
        _previousTextBoxes = DrawingAnchorResizeHelper.ResizeForColumnVisibility(
            sheet.TextBoxes, sheet, _startCol, _endCol, _hidden,
            t => t.Anchor, t => t.AnchorOffsetX, t => t.Width, (t, v) => t.Width = v);
        for (uint col = _startCol; col <= _endCol; col++)
        {
            if (_hidden)
                sheet.HiddenCols.Add(col);
            else
                sheet.HiddenCols.Remove(col);
        }

        // Mirrors SetRowsHiddenCommand: Excel's Unhide Columns also reveals columns hidden by a
        // collapsed outline group, not just ones hidden by the plain Hide Columns command.
        if (!_hidden)
        {
            _previousGroupHiddenCols = RangeSnapshot.Capture(sheet.GroupHiddenCols, _startCol, _endCol);
            sheet.GroupHiddenCols.RemoveWhere(col => col >= _startCol && col <= _endCol);
        }

        return new CommandOutcome(true);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previousHiddenCols is null) return;
        var sheet = ctx.GetSheet(_sheetId);
        RangeSnapshot.Restore(sheet.HiddenCols, _startCol, _endCol, _previousHiddenCols);
        if (_previousGroupHiddenCols is not null)
            RangeSnapshot.Restore(sheet.GroupHiddenCols, _startCol, _endCol, _previousGroupHiddenCols);
        DrawingAnchorResizeHelper.Restore(_previousShapes, (s, v) => s.Width = v, (s, n) => s.HiddenColumnsAtRightEdge = n);
        DrawingAnchorResizeHelper.Restore(_previousPictures, (p, v) => p.Width = v, (p, n) => p.HiddenColumnsAtRightEdge = n);
        DrawingAnchorResizeHelper.Restore(_previousTextBoxes, (t, v) => t.Width = v, (t, n) => t.HiddenColumnsAtRightEdge = n);
    }

}
