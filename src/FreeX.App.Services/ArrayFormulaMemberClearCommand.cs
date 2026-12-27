using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>
/// Empties the cells an array formula's results will fill, keeping their formatting. Unlike Clear
/// Contents it leaves no blank cell behind: a stored cell would hide the array's value there.
/// </summary>
internal sealed class ArrayFormulaMemberClearCommand(SheetId sheetId, GridRange range, CellAddress anchor) : IWorkbookCommand
{
    private readonly List<(CellAddress Address, Cell Cell, bool SetStyleOnly)> _removed = [];

    public string Label => "Array Formula";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(sheetId);
        _removed.Clear();
        foreach (var address in range.AllCells())
        {
            if (address == anchor || sheet.GetCell(address.Row, address.Col) is not { } cell)
                continue;

            var keepStyle = cell.StyleId != StyleId.Default;
            _removed.Add((address, cell.Clone(), keepStyle));
            sheet.ClearCell(address);
            if (keepStyle)
                sheet.SetStyleOnly(address.Row, address.Col, cell.StyleId);
        }

        return new CommandOutcome(true, AffectedCells: _removed.Select(entry => entry.Address).ToList());
    }

    public void Revert(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(sheetId);
        foreach (var (address, cell, setStyleOnly) in _removed)
        {
            if (setStyleOnly)
                sheet.ClearStyleOnly(address.Row, address.Col);
            sheet.SetCell(address, cell.Clone());
        }
    }
}
