using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.QuickAnalysis;

/// <summary>
/// Plans the sparkline inserts a Quick Analysis Sparklines suggestion performs over a selection: one
/// sparkline per data row, drawn from that row's selected cells, placed in the column immediately to the
/// right of the selection. UI-free so the placement is unit testable.
/// </summary>
public static class QuickAnalysisSparklinePlanner
{
    /// <summary>
    /// Builds an <see cref="AddSparklineCommand"/> for each data row in <paramref name="range"/>. When the
    /// range has a header row the header is skipped so the sparkline spans only the row's values. Returns an
    /// empty list when the selection is degenerate (single column, or no data rows), since a sparkline needs
    /// at least two points and a target column inside the sheet.
    /// </summary>
    /// <remarks>
    /// When more than one row produces a sparkline, every command shares one nonzero
    /// <see cref="FreeX.Core.Model.SparklineModel.GroupId"/> (allocated via
    /// <see cref="FreeX.Core.Model.SparklineGroupIdAllocator"/> against <paramref name="existingSparklines"/>),
    /// matching how Excel's own Quick Analysis Sparklines gesture inserts one shared group across the
    /// selection -- and how <see cref="FreeX.App.Presentation.SparklineUI.SparklinePlanner.BuildInsertCommand"/>
    /// groups a multi-cell "Insert Sparklines" Location Range. A lone sparkline (single data row) stays
    /// ungrouped (<c>GroupId == 0</c>), matching Excel and <c>BuildInsertCommand</c>'s single-member case.
    /// </remarks>
    public static IReadOnlyList<AddSparklineCommand> BuildCommands(
        SheetId sheetId,
        GridRange range,
        bool hasHeaderRow,
        SparklineKind kind,
        IEnumerable<SparklineModel>? existingSparklines = null,
        IReadOnlyList<QuickAnalysisColumnKind>? columnKinds = null,
        int? allocatedGroupId = null,
        GridRange? dataRows = null)
    {
        if (!TryGetDataColumns(range, columnKinds, out var firstDataColumn, out var lastDataColumn))
            return [];

        var targetCol = range.End.Col + 1;
        if (targetCol > CellAddress.MaxCol)
            return [];

        var firstDataRow = dataRows?.Start.Row ?? (hasHeaderRow && range.RowCount > 1 ? range.Start.Row + 1 : range.Start.Row);
        var lastDataRow = dataRows?.End.Row ?? range.End.Row;
        if (firstDataRow < range.Start.Row || lastDataRow > range.End.Row || firstDataRow > lastDataRow)
            return [];

        var rowCount = (int)(lastDataRow - firstDataRow + 1);
        var groupId = rowCount > 1
            ? allocatedGroupId ?? SparklineGroupIdAllocator.NextGroupId(existingSparklines ?? [])
            : 0;

        var commands = new List<AddSparklineCommand>(rowCount);
        for (var row = firstDataRow; row <= lastDataRow; row++)
        {
            var dataRange = new GridRange(
                new CellAddress(sheetId, row, firstDataColumn),
                new CellAddress(sheetId, row, lastDataColumn));
            var location = new CellAddress(sheetId, row, targetCol);
            commands.Add(groupId == 0
                ? new AddSparklineCommand(sheetId, dataRange, location, kind)
                : new AddSparklineCommand(sheetId, dataRange, location, kind, groupId));
        }

        return commands;
    }
    /// <summary>Resolves the same source columns for insertion and its hover preview.</summary>
    public static bool TryGetDataColumns(
        GridRange range, IReadOnlyList<QuickAnalysisColumnKind>? columnKinds,
        out uint firstDataColumn, out uint lastDataColumn)
    {
        firstDataColumn = range.Start.Col;
        lastDataColumn = range.End.Col;
        if (range.ColCount < 2)
            return false;

        if (columnKinds is { Count: > 0 })
        {
            var numericColumns = columnKinds
                .Select((columnKind, offset) => (columnKind, offset))
                .Where(entry => entry.columnKind == QuickAnalysisColumnKind.Numeric)
                .Select(entry => entry.offset)
                .ToArray();
            if (numericColumns.Length < 2)
                return false;

            firstDataColumn = range.Start.Col + (uint)numericColumns[0];
            lastDataColumn = range.Start.Col + (uint)numericColumns[^1];
        }
        return lastDataColumn > firstDataColumn;
    }

}
