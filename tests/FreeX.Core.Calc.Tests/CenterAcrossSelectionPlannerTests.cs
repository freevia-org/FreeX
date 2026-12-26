using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Calc.Tests;

public sealed class CenterAcrossSelectionPlannerTests
{
    [Theory]
    [InlineData("value")]
    [InlineData("formula")]
    [InlineData("style")]
    [InlineData("merge")]
    public void SpanStopsAtTheFirstBoundary(string boundary)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var style = workbook.RegisterStyle(new CellStyle { HorizontalAlignment = HorizontalAlignment.CenterAcrossSelection });
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Title"));
        sheet.GetCell(anchor)!.StyleId = style;
        sheet.SetStyleOnly(1, 2, style);
        sheet.SetStyleOnly(1, 3, style);
        sheet.SetStyleOnly(1, 4, style);
        switch (boundary)
        {
            case "value": sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Next")); break;
            case "formula": sheet.SetFormula(new CellAddress(sheet.Id, 1, 3), "\"\""); break;
            case "style": sheet.SetStyleOnly(1, 3, StyleId.Default); break;
            case "merge": sheet.AddMergedRegion(GridRange.Parse("C1:D1", sheet.Id)); break;
        }

        var span = CenterAcrossSelectionPlanner.Resolve(workbook, sheet, 1, 1);
        Assert.NotNull(span);
        Assert.Equal(2u, span.Value.End.Col);
        Assert.Null(CenterAcrossSelectionPlanner.Resolve(workbook, sheet, 1, 2));
    }

    [Fact]
    public void ViewportProjectsSpanAndWidthRejectsIncompleteBands()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var style = workbook.RegisterStyle(new CellStyle { HorizontalAlignment = HorizontalAlignment.CenterAcrossSelection });
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Title"));
        sheet.GetCell(anchor)!.StyleId = style;
        sheet.SetStyleOnly(1, 2, style);
        sheet.SetStyleOnly(1, 3, style);

        var viewport = new ViewportService().GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));
        var span = viewport.Cells.Single(cell => cell.Row == 1 && cell.Col == 1).CenterAcrossSelectionSpan;
        Assert.NotNull(span);
        Assert.Equal(3u, span.Value.End.Col);
        Assert.True(CenterAcrossSelectionPlanner.TryGetWidth(span.Value, col => col == 2 ? 0 : 20, out var width));
        Assert.Equal(40, width);
        Assert.False(CenterAcrossSelectionPlanner.TryGetWidth(span.Value, col => col == 3 ? null : 20, out _));
    }
}
