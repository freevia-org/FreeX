using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class TextExportCells
{
    // Keep stored cells (including formulas with blank cached values) and add the
    // dynamic-array members held only in the sheet's spill overlay.
    public static IEnumerable<((uint Row, uint Col) Position, Cell Cell)> Enumerate(Sheet sheet)
    {
        foreach (var pair in sheet.GetOccupiedCellMap())
            yield return (pair.Key, pair.Value);

        if (!sheet.HasSpillValues)
            yield break;

        foreach (var address in sheet.EnumerateValueBearingCells())
        {
            if (sheet.GetCell(address) is not null)
                continue;

            var cell = Cell.FromValue(sheet.GetValue(address));
            cell.StyleId = sheet.GetEffectiveStyleId(address.Row, address.Col);
            yield return ((address.Row, address.Col), cell);
        }
    }
}
