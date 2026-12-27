using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>The title and legend Excel gives a chart inserted from the ribbon or with Alt+F1.</summary>
public sealed class NewChartTitleLegendTests
{
    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }

    private static (Workbook Workbook, Sheet Sheet) Seed()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("S");
        string[] header = ["Item", "Qty", "Price"];
        for (uint col = 1; col <= 3; col++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), Cell.FromValue(new TextValue(header[col - 1])));
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), Cell.FromValue(new TextValue("R" + row)));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), Cell.FromValue(new NumberValue(row)));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), Cell.FromValue(new NumberValue(row * 2)));
        }

        return (workbook, sheet);
    }

    private static ChartModel Insert(ChartType type, uint lastCol)
    {
        var (workbook, sheet) = Seed();
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, lastCol));
        new AddChartCommand(sheet.Id, range, type, AddChartCommand.DefaultTitle).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        return sheet.Charts.Single();
    }

    [Fact]
    public void OneSeries_IsTitledWithSeriesName_AndHasNoLegend()
    {
        var chart = Insert(ChartType.Column, 2);
        chart.Title.Should().Be("Qty");
        chart.ShowLegend.Should().BeFalse();
    }

    [Fact]
    public void SeveralSeries_AreTitledChartTitle_AndKeepTheLegend()
    {
        var chart = Insert(ChartType.Column, 3);
        chart.Title.Should().Be("Chart Title");
        chart.ShowLegend.Should().BeTrue();
    }

    [Fact]
    public void OneSeriesPie_KeepsItsLegend()
    {
        var chart = Insert(ChartType.Pie, 2);
        chart.Title.Should().Be("Qty");
        chart.ShowLegend.Should().BeTrue();
    }
}
