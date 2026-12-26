using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PrintPreviewReadingOrderTests
{
    [Theory]
    [InlineData(false, CellReadingOrder.Context, false)]
    [InlineData(true, CellReadingOrder.Context, true)]
    [InlineData(false, CellReadingOrder.RightToLeft, true)]
    [InlineData(true, CellReadingOrder.LeftToRight, false)]
    public void PlainCellPreviewCarriesEffectiveReadingOrder(bool sheetRtl, CellReadingOrder order, bool expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.IsRightToLeft = sheetRtl;
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new TextValue("שלום 123"));
        cell.StyleId = workbook.RegisterStyle(new CellStyle { ReadingOrder = order });
        sheet.SetCell(address, cell);
        sheet.PrintArea = new GridRange(address, address);
        var pages = PagePaginationPlanner.Paginate(sheet.PrintArea.Value, sheet.ScaleToFit, sheet.PrintTitleRows,
            sheet.PrintTitleColumns, sheet.PaperSize, sheet.PageOrientation, sheet.PageMargins,
            sheet.RowPageBreaks, sheet.ColumnPageBreaks);
        var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pages, 0, new FakeTextMeasurer(),
            new DateTime(2026, 1, 1))!;

        Assert.Equal(expected, Assert.Single(layout.Cells).TextIsRightToLeft);
        var instruction = Assert.Single(PrintPreviewInstructionBuilder.Build(layout).Instructions,
            item => item.Kind == PrintPreviewPaintKind.Text && item.Text == "שלום 123");
        Assert.Equal(expected, instruction.TextRightToLeft);
    }
}
