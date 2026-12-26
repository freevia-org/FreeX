using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PrintFitManualBreakTests
{
    [Theory]
    [InlineData(100, null, null, true, true, 4)]
    [InlineData(null, 1, null, true, false, 2)]
    [InlineData(null, null, 1, false, true, 2)]
    [InlineData(null, 1, 1, false, false, 1)]
    public void FitConstraintsIgnoreManualBreaksOnlyOnTheConstrainedAxis(
        int? percent, int? wide, int? tall, bool keepRowBreak, bool keepColumnBreak, int pageCount)
    {
        var workbook = new Workbook("Print");
        var sheet = workbook.AddSheet("Sheet");
        var range = GridRange.Parse("A1:B10", sheet.Id);
        sheet.PrintArea = range;
        sheet.RowPageBreaks.Add(5);
        sheet.ColumnPageBreaks.Add(2);
        sheet.ScaleToFit = new WorksheetScaleToFit(percent, wide, tall);

        WorksheetPrintRenderPlanner.TryBuild(sheet, null, false, out var preview).Should().BeTrue();
        preview.Pages.Should().HaveCount(pageCount);

        var (_, rows, columns) = SheetPdfPageSetupResolver.ResolvePagination(sheet, range);
        rows.Contains(5u).Should().Be(keepRowBreak);
        columns.Contains(2u).Should().Be(keepColumnBreak);
    }
}
