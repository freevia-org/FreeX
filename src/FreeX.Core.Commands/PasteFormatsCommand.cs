using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Pastes cell formatting without changing existing values or formulas.
/// </summary>
public sealed class PasteFormatsCommand : IWorkbookCommand, IEstimatesMemory
{
    // R120-commands-undo-byte-budget-2: the undo snapshot holds a full Cell clone plus style PER
    // FORMATTED CELL (see Apply below), scaling with _formats.Count, not a flat per-command
    // constant. Without this, CommandBus's 50 MB undo byte-budget bills every Paste Formats at the
    // 200-byte IEstimatesMemory default regardless of size.
    private const int BytesPerCell = 300;

    private readonly SheetId _sheetId;
    private readonly IReadOnlyList<(CellAddress Address, StyleId StyleId)> _formats;
    private List<(CellAddress Address, StyleId? OldCellStyle, StyleOnlyCellState StyleState)>? _snapshot;

    public string Label => _formats.Count == 1 ? "Paste Format" : $"Paste {_formats.Count} Formats";

    /// <inheritdoc/>
    public int EstimatedBytes => (int)Math.Min((long)_formats.Count * BytesPerCell, int.MaxValue);

    public PasteFormatsCommand(SheetId sheetId, IReadOnlyList<(CellAddress Address, StyleId StyleId)> formats)
    {
        _sheetId = sheetId;
        _formats = formats;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatCells) is { } protectedOutcome)
            return protectedOutcome;

        _snapshot = [];
        var affected = new List<CellAddress>(_formats.Count);

        foreach (var (addr, styleId) in _formats)
        {
            // A destination cell that is a non-anchor (hidden/covered) member of an existing
            // merged region must keep its own pre-merge style hidden, matching the guard
            // PasteCellsCommand/PasteSpecialCellsCommand already apply: only the merge's
            // top-left anchor cell is ever visibly/actually restyled. Writing a pasted style
            // into a covered cell would silently corrupt the formatting Unmerge later reveals.
            var mergeRegion = sheet.GetMergeRegion(addr);
            if (mergeRegion is { } region && !region.Start.Equals(addr))
                continue;

            var cell = sheet.GetCell(addr);
            _snapshot.Add((addr, cell?.StyleId, sheet.CaptureStyleOnlyState(addr.Row, addr.Col)));
            if (cell is not null)
                cell.StyleId = styleId;
            else
            {
                sheet.SetStyleOnly(addr.Row, addr.Col, styleId);
                sheet.ClearStyleOnlySource(addr.Row, addr.Col);
            }
            affected.Add(addr);
        }

        // r221: decided AFTER the loop, on the record of what it did -- no mirror to keep in step.
        // NOTE the limit, stated rather than implied: this catches "there was nothing to paste",
        // not "the pasted values equalled what was already there". The second needs a value-by-value
        // comparison and is not claimed here.
        if (affected.Count == 0)
            return new CommandOutcome(true, IsNoOp: true);

        return new CommandOutcome(true, AffectedCells: affected);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_snapshot is null)
            return;

        var sheet = ctx.GetSheet(_sheetId);
        for (var index = _snapshot.Count - 1; index >= 0; index--)
        {
            var (addr, oldCellStyle, styleState) = _snapshot[index];
            if (oldCellStyle is { } style && sheet.GetCell(addr) is { } cell)
                cell.StyleId = style;
            else
                sheet.RestoreStyleOnlyState(addr.Row, addr.Col, styleState);
        }
    }
}
