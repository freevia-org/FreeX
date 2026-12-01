using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public static partial class PivotTableRefreshService
{
    private static Dictionary<(uint Row, uint Col), StyleId>? CaptureOutputCellStyles(Sheet sheet, GridRange range)
    {
        if (range.Start.Sheet != sheet.Id)
            return null;

        var styles = new Dictionary<(uint Row, uint Col), StyleId>();
        for (var row = range.Start.Row; row <= range.End.Row; row++)
        {
            for (var col = range.Start.Col; col <= range.End.Col; col++)
            {
                if (sheet.GetCell(row, col) is { StyleId: var styleId } && styleId != StyleId.Default)
                    styles[(row, col)] = styleId;
            }
        }

        foreach (var ((row, col), styleId) in sheet.GetStyleOnlyEntries(range))
        {
            if (styleId != StyleId.Default)
                styles[(row, col)] = styleId;
        }

        return styles.Count == 0 ? null : styles;
    }

    private static void RestoreOutputCellStyles(
        Sheet sheet,
        GridRange refreshedRange,
        IReadOnlyDictionary<(uint Row, uint Col), StyleId> styles)
    {
        foreach (var (coordinate, styleId) in styles)
        {
            var address = new CellAddress(sheet.Id, coordinate.Row, coordinate.Col);
            if (!refreshedRange.Contains(address))
                continue;

            if (sheet.GetCell(coordinate.Row, coordinate.Col) is { } cell)
                cell.StyleId = styleId;
            else
                sheet.SetStyleOnly(coordinate.Row, coordinate.Col, styleId);
        }
    }
}
