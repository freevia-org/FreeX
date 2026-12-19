using FluentAssertions;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Rendering;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PrintCellFillPatternTests
{
    [Theory]
    [InlineData(CellFillPatternStyle.LightTrellis)]
    [InlineData(CellFillPatternStyle.MediumGray)]
    public void PreviewPaintsPatternsWithinTheCell(CellFillPatternStyle pattern)
    {
        var (workbook, sheet, address) = Create(pattern);
        var layout = Build(workbook, sheet);
        var cell = layout.Cells.Single(c => c.Row == 1 && c.Column == 1);
        cell.FillPattern.Should().NotBeNull();
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        if (pattern == CellFillPatternStyle.MediumGray)
        {
            var blended = CellFillPatternPlanner.Blend(new CellColor(10, 20, 30), new CellColor(200, 150, 100), 0.45);
            instructions.Should().Contain(i => i.Kind == PrintPreviewPaintKind.Rectangle && i.Left == cell.Bounds.Left &&
                i.Top == cell.Bounds.Top && i.Width == cell.Bounds.Width && i.Height == cell.Bounds.Height &&
                i.Fill == PresentationRgb.FromCellColor(blended));
        }
        else
        {
            var hatch = instructions.Single(i => i.CellFillPattern is not null);
            hatch.Kind.Should().Be(PrintPreviewPaintKind.Rectangle);
            hatch.CellFillPattern.Should().Be(cell.FillPattern);
            hatch.CellFillPatternScale.Should().Be(cell.FillPatternScale);
            hatch.Width.Should().Be(cell.Bounds.Width);
            hatch.Height.Should().Be(cell.Bounds.Height);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreviewSuppressesRawPatternForConditionalFillOrBlackAndWhite(bool blackAndWhite)
    {
        var (workbook, sheet, address) = Create(CellFillPatternStyle.LightTrellis);
        sheet.PrintBlackAndWhite = blackAndWhite;
        if (!blackAndWhite)
            sheet.ConditionalFormats.Add(new ConditionalFormat
            {
                RuleType = CfRuleType.CellValue, Operator = CfOperator.GreaterThan, Value1 = "0",
                AppliesTo = new GridRange(address, address), FormatIfTrue = new CellStyle { FillColor = new CellColor(255, 0, 0) }
            });
        var cell = Build(workbook, sheet).Cells.Single(c => c.Row == 1 && c.Column == 1);
        cell.FillPattern.Should().BeNull();
        if (!blackAndWhite)
            cell.Fill.Should().Be(new PresentationRgb(255, 0, 0));
    }

    private static (Workbook Workbook, Sheet Sheet, CellAddress Address) Create(CellFillPatternStyle pattern)
    {
        var workbook = new Workbook("Patterns");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new NumberValue(1));
        cell.StyleId = workbook.RegisterStyle(new CellStyle
        {
            FillColor = new CellColor(10, 20, 30), FillPatternStyle = pattern, FillPatternColor = new CellColor(200, 150, 100)
        });
        sheet.SetCell(address, cell);
        return (workbook, sheet, address);
    }

    private static PageContentLayout Build(Workbook workbook, Sheet sheet)
    {
        var range = sheet.GetUsedRange()!.Value;
        var pages = PagePaginationPlanner.Paginate(range, sheet.ScaleToFit, sheet.PrintTitleRows, sheet.PrintTitleColumns,
            sheet.PaperSize, sheet.PageOrientation, sheet.PageMargins, sheet.RowPageBreaks, sheet.ColumnPageBreaks);
        return PageContentRenderModelBuilder.Build(workbook, sheet, pages, 0, new FakeTextMeasurer())!;
    }
}
