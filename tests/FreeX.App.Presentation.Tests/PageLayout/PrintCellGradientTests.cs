using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PrintCellGradientTests
{
    [Theory]
    [InlineData(CellGradientFillType.Linear)]
    [InlineData(CellGradientFillType.Path)]
    public void PreviewPreservesGradientOnStyledEmptyCells(CellGradientFillType type)
    {
        var workbook = new Workbook("Gradients");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetStyleOnly(1, 1, workbook.RegisterStyle(new CellStyle
        {
            GradientFill = new CellGradientFill
            {
                Type = type, Degree = 90, Left = .2, Right = .4,
                Stops = [new(0, new CellColor(255, 0, 0)), new(.4, new CellColor(0, 255, 0)), new(1, new CellColor(0, 0, 255))]
            }
        }));
        var range = new GridRange(address, address);
        var pages = PagePaginationPlanner.Paginate(range, sheet.ScaleToFit, sheet.PrintTitleRows, sheet.PrintTitleColumns,
            sheet.PaperSize, sheet.PageOrientation, sheet.PageMargins, sheet.RowPageBreaks, sheet.ColumnPageBreaks);
        PageContentLayout Layout() => PageContentRenderModelBuilder.Build(workbook, sheet, pages, 0, new FakeTextMeasurer())!;
        var cell = Layout().Cells.Single(c => c.Row == 1 && c.Column == 1);
        cell.FillGradient.Should().NotBeNull();
        cell.FillGradient!.Stops.Should().HaveCount(3);
        PrintPreviewInstructionBuilder.Build(Layout()).Instructions.Should().ContainSingle(i => i.CellFillGradient != null);
        sheet.PrintBlackAndWhite = true;
        Layout().Cells.Should().NotContain(c => c.FillGradient != null);
    }
}
