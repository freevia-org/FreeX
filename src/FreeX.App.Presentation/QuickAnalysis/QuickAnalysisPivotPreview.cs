using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.QuickAnalysis;

/// <summary>A bounded, read-only view of the default PivotTable output.</summary>
public sealed record QuickAnalysisPivotPreview(
    IReadOnlyList<IReadOnlyList<string>> Rows, bool SourceSampled, bool OutputTruncated)
{
    private const int MaxSourceCells = 20_000;
    private const uint MaxSourceRows = 2_000;
    private const uint MaxOutputRows = 8;
    private const uint MaxOutputColumns = 4;

    public static QuickAnalysisPivotPreview? Create(Sheet sheet, GridRange selection)
    {
        var sourcePlan = PivotCreatePlanner.CreateSourceRangePlan(sheet, selection);
        if (!sourcePlan.IsValid || sourcePlan.SourceRange is not { } source ||
            source.ColCount > MaxSourceCells / 2)
            return null;

        var rowCount = Math.Min(source.RowCount, Math.Min(MaxSourceRows, (uint)MaxSourceCells / source.ColCount));
        var sampled = rowCount < source.RowCount;
        // The pivot engine writes only to this temporary workbook. Source values are snapshots.
        var scratch = new Workbook("Pivot preview");
        var input = scratch.AddSheet("Source");
        var output = scratch.AddSheet("Preview");
        for (uint row = 0; row < rowCount; row++)
        for (uint col = 0; col < source.ColCount; col++)
            input.SetCell(new CellAddress(input.Id, row + 1, col + 1),
                sheet.GetValue(source.Start.Row + row, source.Start.Col + col));

        var inputRange = new GridRange(new CellAddress(input.Id, 1, 1),
            new CellAddress(input.Id, rowCount, source.ColCount));
        var fields = PivotCreatePlanner.ReadFields(input, inputRange);
        var roles = PivotCreatePlanner.DefaultRoles(fields);
        var rows = PivotCreatePlanner.RowIndexes(roles);
        var values = PivotCreatePlanner.ValueIndexes(roles);
        if (values.Count == 0)
            return null;

        var origin = new CellAddress(output.Id, 1, 1);
        var pivot = new PivotTableModel
        {
            Name = "Preview",
            SourceRange = inputRange,
            TargetRange = new GridRange(origin, origin)
        };
        pivot.RowFields.AddRange(rows.Select(index => new PivotFieldModel(index)));
        pivot.DataFields.AddRange(values.Select(index =>
            new PivotDataFieldModel(index, $"Sum of {fields[index].Header}", "sum")));
        output.PivotTables.Add(pivot);
        PivotTableRefreshService.Refresh(scratch, output, pivot);
        if (pivot.LastRenderedRange is not { } rendered)
            return null;

        var result = new List<IReadOnlyList<string>>();
        for (uint row = 0; row < Math.Min(rendered.RowCount, MaxOutputRows); row++)
        {
            var cells = new List<string>();
            for (uint col = 0; col < Math.Min(rendered.ColCount, MaxOutputColumns); col++)
            {
                var r = rendered.Start.Row + row;
                var c = rendered.Start.Col + col;
                var style = scratch.GetStyle(output.GetEffectiveStyleId(r, c));
                cells.Add(NumberFormatter.Format(output.GetValue(r, c), style.NumberFormat));
            }
            result.Add(cells);
        }
        return new(result, sampled, rendered.RowCount > MaxOutputRows || rendered.ColCount > MaxOutputColumns);
    }
}
