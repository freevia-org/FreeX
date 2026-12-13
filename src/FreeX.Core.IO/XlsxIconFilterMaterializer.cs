using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class XlsxIconFilterMaterializer
{
    public static void Apply(
        Workbook workbook,
        Sheet sheet,
        uint firstDataRow,
        uint lastDataRow,
        IEnumerable<(uint Column, WorksheetAutoFilterIconFilterModel Filter)> filters)
    {
        var materializedFilters = filters.ToArray();
        if (materializedFilters.Length == 0 || firstDataRow > lastDataRow)
            return;

        var viewport = new ViewportService();
        foreach (var (column, filter) in materializedFilters)
        {
            if (column >= CellAddress.MaxCol ||
                filter.IconSet is null ||
                (filter.IconId is null && !string.Equals(filter.IconSet, "NoIcons", StringComparison.OrdinalIgnoreCase)))
                continue;

            if (!sheet.ColumnFilterOwnedRows.TryGetValue(column, out var ownedRows))
            {
                ownedRows = [];
                sheet.ColumnFilterOwnedRows[column] = ownedRows;
            }

            for (var row = firstDataRow; row <= lastDataRow; row++)
            {
                var address = new CellAddress(sheet.Id, row, column);
                var icon = viewport.GetEffectiveConditionalIcon(workbook, address, sheet.GetValue(address));
                if (!ConditionalFormatIconFilterMatcher.Matches(icon, filter))
                {
                    ownedRows.Add(row);
                    sheet.FilterHiddenRows.Add(row);
                    continue;
                }

                var wasOwnedByIconFilter = ownedRows.Remove(row);
                if (!wasOwnedByIconFilter && sheet.FilterHiddenRows.Contains(row))
                    continue;
                if (sheet.ValueFilterHiddenRows.Contains(row) || IsOwnedByOtherColumn(sheet, column, row))
                    continue;

                sheet.FilterHiddenRows.Remove(row);
            }

            if (ownedRows.Count == 0)
                sheet.ColumnFilterOwnedRows.Remove(column);
        }
    }

    private static bool IsOwnedByOtherColumn(Sheet sheet, uint excludedColumn, uint row)
    {
        foreach (var (column, ownedRows) in sheet.ColumnFilterOwnedRows)
        {
            if (column != excludedColumn && ownedRows.Contains(row))
                return true;
        }

        return false;
    }
}
