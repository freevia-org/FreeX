using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// "Autofit column widths on update" after a pivot re-renders. The expected widths are the ones Excel
/// sets for the same report (read through COM); FreeX measures text without the screen's font
/// renderer, so they are compared to within a fraction of a character.
/// </summary>
public sealed class PivotAutofitColumnWidthTests
{
    private const double Tolerance = 0.35;

    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) Build(
        PivotReportLayout layout, bool revenue = true, bool units = true, bool grandTotals = true)
    {
        var workbook = new Workbook("Widths");
        var sheet = workbook.AddSheet("Data");
        object[][] rows =
        [
            ["Region", "Month", "Revenue", "Units"],
            ["East", "Jan", 97.0, 17.0],
            ["North", "Jan", 83.0, 15.5],
            ["West", "Jan", 55.5, 10.5],
            ["East", "Feb", 66.5, 12.5],
            ["North", "Feb", 64.0, 11.0],
            ["West", "Feb", 94.0, 17.5]
        ];
        for (var r = 0; r < rows.Length; r++)
        for (var c = 0; c < rows[r].Length; c++)
        {
            ScalarValue value = rows[r][c] is double number ? new NumberValue(number) : new TextValue((string)rows[r][c]);
            sheet.SetCell(new CellAddress(sheet.Id, (uint)r + 1, (uint)c + 1), value);
        }

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 7, 4)),
            TargetRange = new GridRange(new CellAddress(sheet.Id, 10, 1), new CellAddress(sheet.Id, 20, 8)),
            ReportLayout = layout,
            ShowRowGrandTotals = grandTotals,
            ShowColumnGrandTotals = grandTotals
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        if (revenue)
            pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Revenue", "sum"));
        if (units)
            pivot.DataFields.Add(new PivotDataFieldModel(3, "Avg Units", "average"));
        sheet.PivotTables.Add(pivot);
        PivotTableRefreshService.Refresh(workbook, sheet, pivot);
        PivotTableRefreshService.AutofitColumns(workbook, sheet, pivot);
        return (workbook, sheet, pivot);
    }

    private static void ShouldMatch(Sheet sheet, params double[] excelWidths)
    {
        for (var index = 0; index < excelWidths.Length; index++)
            sheet.ColumnWidths[(uint)index + 1].Should().BeApproximately(excelWidths[index], Tolerance, $"column {index + 1}");
    }

    [Fact]
    public void CompactTwoValues_MatchesExcel() =>
        ShouldMatch(Build(PivotReportLayout.Compact).Sheet, 11.82, 15, 11.18, 13.73, 11.18, 18.27, 12.45);

    [Fact]
    public void TabularTwoValues_FitsTheValueColumnsToTheWidestValueName() =>
        ShouldMatch(Build(PivotReportLayout.Tabular).Sheet, 9.73, 13.73, 13.73, 13.73, 13.73, 18.27, 12.45);

    [Fact]
    public void CompactWithoutGrandTotals_LeavesNarrowColumnsNarrowerThanTheStandardWidth() =>
        ShouldMatch(Build(PivotReportLayout.Compact, grandTotals: false).Sheet, 11.82, 15, 7.91, 13.73, 7.91);

    [Fact]
    public void CompactOneValue_FitsNumbersAtWholePixelDigits() =>
        ShouldMatch(Build(PivotReportLayout.Compact, units: false).Sheet, 13.73, 15, 5.18, 9.73);

    [Fact]
    public void RefreshCommand_AutofitsAndUndoRestoresTheWidths()
    {
        var (workbook, sheet, pivot) = Build(PivotReportLayout.Compact);
        sheet.ColumnWidths[2] = 30;
        var ctx = new TestCommandContext(workbook);
        var command = new RefreshPivotTableCommand(sheet.Id, pivot.Name);

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.ColumnWidths[2].Should().BeApproximately(15, Tolerance);

        command.Revert(ctx);
        sheet.ColumnWidths[2].Should().Be(30);
    }

    [Fact]
    public void AutofitOff_RefreshLeavesTheWidths()
    {
        var (workbook, sheet, pivot) = Build(PivotReportLayout.Compact);
        pivot.AutofitColumnsOnUpdate = false;
        sheet.ColumnWidths[2] = 30;

        new RefreshPivotTableCommand(sheet.Id, pivot.Name).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        sheet.ColumnWidths[2].Should().Be(30);
    }
}
