using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class BodyTabWrappingTests
{
    [Theory]
    [InlineData(TabStopAlignment.Right, 264, "3", false)]
    [InlineData(TabStopAlignment.Right, 264, "23", true)]
    [InlineData(TabStopAlignment.Center, 260, "3", false)]
    [InlineData(TabStopAlignment.Decimal, 252, "3.5", true)]
    [InlineData(TabStopAlignment.Left, 120, "23", true)]
    public async Task FittingAlignedSegmentUsesItsActualAdvanceForWrapping(
        TabStopAlignment alignment, double stopPt, string tail, bool separateRuns)
    {
        (await HeadlessUiThread.Run(() =>
        {
            var paragraph = ParagraphWithStop(alignment, stopPt);
            if (separateRuns)
            {
                paragraph.Runs.Add(new Run("Reflow Case 1\t", RunFormatting.Default));
                paragraph.Runs.Add(new Run(tail, RunFormatting.Default));
            }
            else paragraph.Runs.Add(new Run("Reflow Case 1\t" + tail, RunFormatting.Default));
            var view = Layout(paragraph);
            var placed = view.GetPlacedForBlock(0).ToArray();
            var loaded = (Paragraph)view.Document.Blocks[0];
            FreeW.App.Presentation.DocumentView.DocumentParagraphFormattingResolver.Resolve(view.Document, loaded)
                .TabStops.Should().Equal(paragraph.Formatting.TabStops);
            var trace = string.Join(",", placed.Select(glyph => $"{glyph.Ch}({glyph.X:R},{glyph.W:R},{glyph.Y:R})"));
            placed.Select(glyph => glyph.Y).Distinct().Should().ContainSingle(
                "a fitting aligned tab segment must not wrap before placement: {0}", trace);
            var after = placed.SkipWhile(glyph => glyph.Ch != '\t').Skip(1).ToArray();
            after.Should().HaveCount(tail.Length);
            var origin = placed[0].X;
            var target = origin + stopPt * 4d / 3;
            var actual = alignment switch
            {
                TabStopAlignment.Right => after[^1].X + after[^1].W,
                TabStopAlignment.Center => (after[0].X + after[^1].X + after[^1].W) / 2,
                TabStopAlignment.Decimal => after.Single(glyph => glyph.Ch == '.').X,
                _ => after[0].X,
            };
            actual.Should().BeApproximately(target, 0.01, "native glyphs: {0}", trace);
            (after[^1].X + after[^1].W).Should().BeLessThanOrEqualTo(origin + 264 * 4d / 3 + 0.01);
            paragraph.PlainText.Should().Be("Reflow Case 1\t" + tail);
        })).Should().BeTrue();
    }

    [Fact]
    public async Task RightTabLookaheadStopsAtTheNextTabAndSoftLineBreak()
    {
        (await HeadlessUiThread.Run(() =>
        {
            var paragraph = ParagraphWithStop(TabStopAlignment.Right, 264);
            paragraph.Formatting = paragraph.Formatting with
            {
                TabStops = [new TabStop(120, TabStopAlignment.Right), new TabStop(264, TabStopAlignment.Right)],
            };
            paragraph.Runs.Add(new Run("label\tmiddle\t9\nfollowing line", RunFormatting.Default));
            var view = Layout(paragraph);
            var placed = view.GetPlacedForBlock(0).ToArray();
            var nine = placed.Single(glyph => glyph.Ch == '9');
            nine.Y.Should().Be(placed[0].Y);
            (nine.X + nine.W).Should().BeApproximately(placed[0].X + 264 * 4d / 3, 0.01);
            placed.Select(glyph => glyph.Y).Distinct().Should().HaveCount(2);
            paragraph.PlainText.Should().Be("label\tmiddle\t9\nfollowing line");
        })).Should().BeTrue();
    }

    [Fact]
    public async Task LeftTabAtTheRightBoundaryStillWrapsFollowingText()
    {
        (await HeadlessUiThread.Run(() =>
        {
            var paragraph = ParagraphWithStop(TabStopAlignment.Left, 264);
            paragraph.Runs.Add(new Run("label\t9", RunFormatting.Default));
            var placed = Layout(paragraph).GetPlacedForBlock(0).ToArray();
            placed.Single(glyph => glyph.Ch == '9').Y.Should().BeGreaterThan(placed[0].Y);
        })).Should().BeTrue();
    }

    private static Paragraph ParagraphWithStop(TabStopAlignment alignment, double stopPt) => new()
    {
        Formatting = ParagraphFormatting.Default with
        {
            TabStops = [new TabStop(stopPt, alignment)],
            SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
        },
    };

    private static DocumentView Layout(Paragraph paragraph)
    {
        var document = new TextDocument { DefaultRun = RunFormatting.Default with { FontFamily = "Arial", FontSizePt = 11 } };
        document.Page.WidthPt = 300; document.Page.HeightPt = 180;
        document.Page.MarginLeftPt = document.Page.MarginRightPt = document.Page.MarginTopPt = document.Page.MarginBottomPt = 18;
        document.Blocks.Add(paragraph);
        var view = new DocumentView(); view.LoadDocument(document);
        view.Measure(new Size(1100, 4000)); view.Arrange(new Rect(0, 0, 1100, 4000));
        return view;
    }
}
