using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class ChartTwoCellEditAsPositionTests
{
    [Theory]
    [InlineData(true, true, ChartDrawingAnchorEditAs.Absolute)]
    [InlineData(true, false, ChartDrawingAnchorEditAs.Absolute)]
    [InlineData(false, true, ChartDrawingAnchorEditAs.Absolute)]
    [InlineData(false, false, ChartDrawingAnchorEditAs.Absolute)]
    [InlineData(true, true, ChartDrawingAnchorEditAs.OneCell)]
    [InlineData(true, false, ChartDrawingAnchorEditAs.OneCell)]
    [InlineData(false, true, ChartDrawingAnchorEditAs.OneCell)]
    [InlineData(false, false, ChartDrawingAnchorEditAs.OneCell)]
    [InlineData(true, true, ChartDrawingAnchorEditAs.TwoCell)]
    [InlineData(true, false, ChartDrawingAnchorEditAs.TwoCell)]
    [InlineData(false, true, ChartDrawingAnchorEditAs.TwoCell)]
    [InlineData(false, false, ChartDrawingAnchorEditAs.TwoCell)]
    [InlineData(true, true, null)]
    [InlineData(true, false, null)]
    [InlineData(false, true, null)]
    [InlineData(false, false, null)]
    public void StructuralEdit_UsesTwoCellAnchorBehaviorAndUndoRestoresPosition(
        bool rows, bool insert, ChartDrawingAnchorEditAs? editAs)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DrawingAnchorKind = ChartDrawingAnchorKind.TwoCell,
            DrawingAnchorEditAs = editAs,
            Left = ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.DefaultColumnWidth) * 10,
            Top = sheet.DefaultRowHeight * 10
        };
        sheet.Charts.Add(chart);
        var left = chart.Left;
        var top = chart.Top;
        IWorkbookCommand command = (rows, insert) switch
        {
            (true, true) => new InsertRowsCommand(sheet.Id, 1, 2),
            (true, false) => new DeleteRowsCommand(sheet.Id, 1, 2),
            (false, true) => new InsertColumnsCommand(sheet.Id, 1, 2),
            _ => new DeleteColumnsCommand(sheet.Id, 1, 2)
        };

        command.Apply(context).Success.Should().BeTrue();
        var direction = editAs == ChartDrawingAnchorEditAs.Absolute ? 0 : insert ? 1 : -1;
        chart.Left.Should().BeApproximately(left + (rows ? 0 : direction * ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.DefaultColumnWidth) * 2), 0.001);
        chart.Top.Should().BeApproximately(top + (rows ? direction * sheet.DefaultRowHeight * 2 : 0), 0.001);
        chart.DrawingAnchorEditAs.Should().Be(editAs);

        command.Revert(context);
        chart.Left.Should().BeApproximately(left, 0.001);
        chart.Top.Should().BeApproximately(top, 0.001);
        chart.DrawingAnchorEditAs.Should().Be(editAs);
    }
}
