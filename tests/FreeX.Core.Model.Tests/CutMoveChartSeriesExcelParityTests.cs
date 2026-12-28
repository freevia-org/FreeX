using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Cutting a pie chart's whole value range to another place moves that series' reference with it,
/// as Excel does, while its categories and name stay where they were.
/// </summary>
public sealed class CutMoveChartSeriesExcelParityTests
{
    [Fact]
    public void CutWholeValueRange_MovesTheSeriesReference_AndUndoRestoresTheChart()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), new TextValue("Units"));
        for (var row = 2u; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new TextValue($"M{row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 4), new NumberValue(row * 10));
        }

        var chart = new ChartModel
        {
            Type = ChartType.Pie,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 3), new CellAddress(sheet.Id, 4, 4)),
        };
        sheet.Charts.Add(chart);

        var ctx = new TestCommandContext(workbook);
        var command = new MoveRangeCommand(
            sheet.Id,
            new GridRange(new CellAddress(sheet.Id, 2, 4), new CellAddress(sheet.Id, 4, 4)),
            new CellAddress(sheet.Id, 2, 8));
        command.Apply(ctx).Success.Should().BeTrue();

        chart.DataRange.Should().Be(new GridRange(new CellAddress(sheet.Id, 1, 3), new CellAddress(sheet.Id, 4, 4)));
        var series = chart.VerbatimSeriesFormulas.Should().ContainSingle().Subject;
        series.ValFormula.Should().Be("Data!$H$2:$H$4");
        series.CatFormula.Should().BeNull();
        series.TxFormula.Should().BeNull();

        command.Revert(ctx);
        chart.VerbatimSeriesFormulas.Should().BeNullOrEmpty();
        chart.SeriesColumnMappings.Should().BeEmpty();
    }
}
