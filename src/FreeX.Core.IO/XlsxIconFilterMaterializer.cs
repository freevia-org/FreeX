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

            // Keep native filter criteria round-trippable when the icon-set rules themselves are
            // unavailable. Without those rules the viewport cannot determine which rows Excel hid;
            // treating every missing icon as a mismatch would invent row visibility on load.
            if (!HasIconRuleForColumn(sheet, column, firstDataRow, lastDataRow))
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

    private static bool HasIconRuleForColumn(Sheet sheet, uint column, uint firstDataRow, uint lastDataRow)
    {
        foreach (var rule in sheet.ConditionalFormats)
        {
            if (rule.RuleType != CfRuleType.IconSet || rule.AppliesTo.Start.Sheet != sheet.Id)
                continue;

            if (rule.AppliesTo.Start.Col <= column && rule.AppliesTo.End.Col >= column &&
                rule.AppliesTo.Start.Row <= lastDataRow && rule.AppliesTo.End.Row >= firstDataRow)
                return true;
        }

        return false;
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
