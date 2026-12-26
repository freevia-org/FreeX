using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class CenterAcrossSelectionPrintTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PrintedTextCentersAcrossStyledEmptyNeighbors(bool rtl)
    {
        var workbook = new Workbook("Center");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.IsRightToLeft = rtl;
        var style = workbook.RegisterStyle(new CellStyle { HorizontalAlignment = HorizontalAlignment.CenterAcrossSelection });
        for (uint col = 1; col <= 3; col++)
        {
            var cell = Cell.FromValue(col == 1 ? new TextValue("Across") : BlankValue.Instance);
            cell.StyleId = style;
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), cell);
        }
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, new FakeTextMeasurer(), out var context).Should().BeTrue();
        var page = context.BuildPage(0)!;
        var first = page.Cells.Single(c => c.Row == 1 && c.Column == 1);
        var line = first.TextLayout!.Lines.Single();
        var expectedCenter = first.Bounds.Left + first.Bounds.Width * (rtl ? -0.5 : 1.5);
        (line.X + line.Width / 2).Should().BeApproximately(expectedCenter, 0.1);
    }
}
