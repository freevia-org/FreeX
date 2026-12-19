using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PrintDisplayedCommentPlannerTests
{
    [Theory]
    [InlineData(1.0)]
    [InlineData(0.5)]
    public void BuildBlock_FitsMultilineTextAndKeepsItOnThePage(double scale)
    {
        var workbook = new Workbook("Comments");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var overlay = new WorksheetDisplayedComment(address, "First line\nSecond line\nThird line\nFourth line\nFifth line", 0, 0);
        var page = new LayoutRect(0, 0, 400 * scale, 300 * scale);
        var measure = new FakeTextMeasurer();

        var block = PrintDisplayedCommentPlanner.BuildBlock(
            overlay, new LayoutRect(340 * scale, 260 * scale, 60 * scale, 20 * scale), page, measure, scale);
        var text = PrintDisplayedCommentPlanner.BuildInstructions(block, false, measure, scale)
            .Where(instruction => instruction.Kind == PrintPreviewPaintKind.Text).ToArray();

        block.Bounds.Height.Should().BeGreaterThan(48 * scale);
        block.Bounds.Right.Should().BeLessThanOrEqualTo(page.Right);
        block.Bounds.Bottom.Should().BeLessThanOrEqualTo(page.Bottom);
        text.Select(instruction => instruction.Text).Should().Equal("First line", "Second line", "Third line", "Fourth line", "Fifth line");
        text.Should().OnlyContain(instruction => instruction.Top < block.Bounds.Bottom);
    }

    [Fact]
    public void BuildBlock_ClampsLongCommentsToAvailablePageHeight()
    {
        var workbook = new Workbook("Comments");
        var sheet = workbook.AddSheet("Sheet1");
        var overlay = new WorksheetDisplayedComment(new CellAddress(sheet.Id, 1, 1),
            string.Join("\n", Enumerable.Repeat("Comment line", 100)), 0, 0);
        var page = new LayoutRect(0, 0, 200, 120);
        var measure = new FakeTextMeasurer();

        var block = PrintDisplayedCommentPlanner.BuildBlock(overlay, new LayoutRect(5, 5, 50, 20), page, measure);
        var text = PrintDisplayedCommentPlanner.BuildInstructions(block, false, measure)
            .Where(instruction => instruction.Kind == PrintPreviewPaintKind.Text).ToArray();

        block.Bounds.Bottom.Should().BeLessThanOrEqualTo(page.Bottom);
        text.Last().Text.Should().EndWith(PrintCommentSummaryPlanner.Ellipsis);
        text.Last().Top.Should().BeLessThan(block.Bounds.Bottom);
    }
}
