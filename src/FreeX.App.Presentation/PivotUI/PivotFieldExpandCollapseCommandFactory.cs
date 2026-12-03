using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PivotUI;

/// <summary>Creates safe whole-field expansion commands for visible pivot hierarchy labels.</summary>
public static class PivotFieldExpandCollapseCommandFactory
{
    /// <summary>
    /// Builds a deterministic all-items command when the model's visible shared-item list maps one to one
    /// to the cache's declared item-index space. The XLSX reader currently drops blank shared items, so a
    /// mismatched count is ambiguous and must not be interpreted as a different field item.
    /// </summary>
    public static bool TryCreate(
        Workbook workbook,
        PivotFieldExpandCollapseTarget target,
        bool expanded,
        out SetPivotFieldItemExpandedCommand command)
    {
        ArgumentNullException.ThrowIfNull(workbook);

        command = null!;
        var sheet = workbook.GetSheet(target.SheetId);
        if (sheet is null ||
            !CommandGuards.TryFindPivotTable(sheet, target.PivotTableName, out var pivotTable))
        {
            return false;
        }

        var fields = target.Axis == PivotFieldAxis.Row ? pivotTable.RowFields : pivotTable.ColumnFields;
        if (fields.All(field => field.SourceFieldIndex != target.SourceFieldIndex))
            return false;

        var cache = CommandGuards.FindPivotCache(workbook, pivotTable);
        if (cache is null ||
            target.SourceFieldIndex < 0 ||
            target.SourceFieldIndex >= cache.Fields.Count ||
            cache.Fields[target.SourceFieldIndex].SharedItems is not { Count: > 0 } sharedItems)
        {
            return false;
        }

        var cacheField = cache.Fields[target.SourceFieldIndex];
        if (cacheField.SharedItemCount is { } declaredCount && declaredCount != sharedItems.Count)
            return false;

        command = new SetPivotFieldItemExpandedCommand(
            target.SheetId,
            target.PivotTableName,
            target.SourceFieldIndex,
            Enumerable.Range(0, sharedItems.Count).ToArray(),
            expanded,
            target.Axis);
        return true;
    }
}
