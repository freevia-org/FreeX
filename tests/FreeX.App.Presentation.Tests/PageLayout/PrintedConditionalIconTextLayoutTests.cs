using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PrintedConditionalIconTextLayoutTests
{
    [Theory]
    [InlineData(false, HorizontalAlignment.Left, 1)]
    [InlineData(false, HorizontalAlignment.Center, 1)]
    [InlineData(false, HorizontalAlignment.Right, 0)]
    [InlineData(true, HorizontalAlignment.Left, 0)]
    [InlineData(true, HorizontalAlignment.Center, -1)]
    [InlineData(true, HorizontalAlignment.Right, -1)]
    public void IconGutterFollowsSheetDirectionForEveryAlignment(bool rtl, HorizontalAlignment alignment, int movement)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.IsRightToLeft = rtl;
        var first = new CellAddress(sheet.Id, 1, 1);
        var middle = new CellAddress(sheet.Id, 2, 1);
        var last = new CellAddress(sheet.Id, 3, 1);
        sheet.SetCell(first, new NumberValue(0));
        sheet.SetCell(middle, new NumberValue(50));
        sheet.SetCell(last, new NumberValue(100));
        sheet.GetCell(middle)!.StyleId = workbook.RegisterStyle(new CellStyle
        {
            HorizontalAlignment = alignment,
            ReadingOrder = rtl ? CellReadingOrder.LeftToRight : CellReadingOrder.RightToLeft
        });
        sheet.PrintArea = new GridRange(first, last);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.IconSet,
            AppliesTo = new GridRange(first, last),
            IconSetStyle = "3TrafficLights1"
        });

        PageCellBlock ReadMiddle()
        {
            var pages = PagePaginationPlanner.Paginate(sheet.PrintArea!.Value, sheet.ScaleToFit, sheet.PrintTitleRows,
                sheet.PrintTitleColumns, sheet.PaperSize, sheet.PageOrientation, sheet.PageMargins,
                sheet.RowPageBreaks, sheet.ColumnPageBreaks);
            var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pages, 0, new FakeTextMeasurer(),
                new DateTime(2026, 1, 1))!;
            return layout.Cells.Single(c => c.Row == 2 && c.Column == 1);
        }

        var withIcon = ReadMiddle();
        Assert.NotNull(withIcon.IconSet);
        Assert.Equal(rtl, withIcon.IconIsRightToLeft);
        sheet.ConditionalFormats.Clear();
        var withoutIcon = ReadMiddle();
        var delta = withIcon.TextLayout!.Lines.Single().X - withoutIcon.TextLayout!.Lines.Single().X;
        if (movement > 0) Assert.True(delta > 0);
        else if (movement < 0) Assert.True(delta < 0);
        else Assert.Equal(0, delta, 6);
    }
}
