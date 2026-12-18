using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>Provides stored cells and transient cells for dynamic-array spill members during printing.</summary>
public static class WorksheetPrintCellResolver
{
    public static Cell? Resolve(Sheet sheet, CellAddress address)
    {
        var cell = sheet.GetCell(address);
        if (cell is not null)
            return cell;

        var value = sheet.GetValue(address);
        return value is BlankValue ? null : new Cell
        {
            Value = value,
            StyleId = sheet.GetStyleOnly(address.Row, address.Col) ?? StyleId.Default
        };
    }
}
