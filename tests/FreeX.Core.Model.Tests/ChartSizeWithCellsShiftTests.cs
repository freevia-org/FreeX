using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// A "move and size with cells" chart stretches when rows or columns are inserted inside it and
/// shrinks when ones inside it are deleted, as Excel does; undo restores its size.
/// </summary>
public sealed class ChartSizeWithCellsShiftTests
{
    private static (Workbook Workbook, Sheet Sheet, ChartModel Chart) Setup(ChartDrawingAnchorEditAs? editAs = null)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        var chart = new ChartModel
        {
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 2)),
            DrawingAnchorKind = ChartDrawingAnchorKind.TwoCell,
            DrawingAnchorEditAs = editAs,
            Left = 400,
            Top = sheet.DefaultRowHeight, // top of row 2
            Width = 360,
            Height = sheet.DefaultRowHeight * 10, // rows 2-11
        };
        sheet.Charts.Add(chart);
        return (workbook, sheet, chart);
    }

    [Fact]
    public void InsertRowsInsideChart_StretchesIt_AndUndoRestores()
    {
        var (workbook, sheet, chart) = Setup();
        var height = chart.Height;
        var ctx = new TestCommandContext(workbook);
        var command = new InsertRowsCommand(sheet.Id, beforeRow: 5, count: 2);

        command.Apply(ctx).Success.Should().BeTrue();
        chart.Top.Should().Be(sheet.DefaultRowHeight);
        chart.Height.Should().BeApproximately(height + 2 * sheet.DefaultRowHeight, 0.001);

        command.Revert(ctx);
        chart.Height.Should().BeApproximately(height, 0.001);
    }

    [Fact]
    public void DeleteRowsInsideChart_ShrinksIt()
    {
        var (workbook, sheet, chart) = Setup();
        var height = chart.Height;
        new DeleteRowsCommand(sheet.Id, 5, 3).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        chart.Top.Should().Be(sheet.DefaultRowHeight);
        chart.Height.Should().BeApproximately(height - 3 * sheet.DefaultRowHeight, 0.001);
    }

    [Fact]
    public void OneCellEditAs_MovesButDoesNotSize()
    {
        var (workbook, sheet, chart) = Setup(ChartDrawingAnchorEditAs.OneCell);
        var height = chart.Height;
        new InsertRowsCommand(sheet.Id, beforeRow: 5, count: 2).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        chart.Height.Should().Be(height);
    }

    [Fact]
    public void DeletingTheCategoryColumn_KeepsTheSeries_WithoutCategories_AndUndoRestores()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        var chart = new ChartModel
        {
            Type = ChartType.Pie,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 3), new CellAddress(sheet.Id, 4, 4)), // C1:D4
        };
        sheet.Charts.Add(chart);
        var ctx = new TestCommandContext(workbook);
        var command = new DeleteColumnsCommand(sheet.Id, 3, 1);

        command.Apply(ctx).Success.Should().BeTrue();
        chart.DataRange.Should().Be(new GridRange(new CellAddress(sheet.Id, 1, 3), new CellAddress(sheet.Id, 4, 3)));
        chart.FirstColIsCategories.Should().BeFalse();
        ChartTypeSupport.GetDataSeriesCount(chart).Should().Be(1);

        command.Revert(ctx);
        chart.FirstColIsCategories.Should().BeTrue();
        chart.DataRange.Should().Be(new GridRange(new CellAddress(sheet.Id, 1, 3), new CellAddress(sheet.Id, 4, 4)));
    }
}
