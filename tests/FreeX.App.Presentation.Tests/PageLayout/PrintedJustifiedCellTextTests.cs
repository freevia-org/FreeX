using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PrintedJustifiedCellTextTests
{
    [Fact]
    public void DistributedText_SpacesWordsAndCentersSingleWords()
    {
        var workbook = new Workbook();
        var style = new CellStyle { HorizontalAlignment = HorizontalAlignment.Distributed, FontSize = 12 };
        var measurer = new FakeTextMeasurer();
        const string text = "A e\u0301B C\nSingle";
        var bounds = new LayoutRect(0, 0, 100, 80);
        var layout = PrintedCellTextLayoutPlanner.Plan(text, style, new TextValue(text), null, workbook,
            new PrintedCellTextFont("Arial", 12, false, false, true, false, false),
            bounds, 1, 1, 0, false, false, (_, edge) => edge, measurer)!;
        var rows = layout.Lines.GroupBy(line => line.Baseline).ToArray();
        Assert.Equal(new[] { "A ", "e\u0301B ", "C" }, rows[0].Select(line => line.Text));
        Assert.Equal(98, rows[0].Last().X + rows[0].Last().Width, 5);
        Assert.True(rows[1].Single().X > 2);
        var runs = CellRichRunLayoutPlanner.Resolve(
            [new("A ", true, null, null, null, "Arial", 12, null),
             new("e\u0301B C\nSingle", null, true, null, null, "Arial", 12, null)],
            style, workbook.Theme, workbook.IndexedColors);
        var rich = PrintedRichCellTextPlanner.Plan(text, runs, layout, style, false, null, measurer, bounds, 1, 0)!;
        var first = rich.Spans.GroupBy(span => span.Baseline).First().ToArray();
        Assert.Equal(98, first[^1].X + first[^1].Width, 5);
        Assert.All(rich.Spans, span => Assert.Equal(span.Text, text.Substring(span.SourceOffset, span.Text.Length)));
    }

    [Theory]
    [InlineData(VerticalAlignment.Justify)]
    [InlineData(VerticalAlignment.Distributed)]
    public void VerticalAlignment_SpacesPlainAndRichLines(VerticalAlignment alignment)
    {
        var workbook = new Workbook();
        var style = new CellStyle { VerticalAlignment = alignment, FontSize = 12, WrapText = true };
        var measurer = new FakeTextMeasurer();
        const string text = "First\nSecond\nThird";
        var bounds = new LayoutRect(0, 0, 120, 120);
        var layout = PrintedCellTextLayoutPlanner.Plan(text, style, new TextValue(text), null, workbook,
            new PrintedCellTextFont("Arial", 12, false, false, false, false, false),
            bounds, 1, 1, 0, false, false, (_, edge) => edge, measurer)!;
        Assert.Equal(3, layout.Lines.Count);
        Assert.True(layout.Lines[1].Baseline - layout.Lines[0].Baseline > 30);
        Assert.True(layout.Lines[2].Baseline > 100);
        var runs = CellRichRunLayoutPlanner.Resolve([new(text, true, null, null, null, "Arial", 12, null)],
            style, workbook.Theme, workbook.IndexedColors);
        var rich = PrintedRichCellTextPlanner.Plan(text, runs, layout, style, false, null, measurer, bounds, 1, 0)!;
        Assert.Equal(3, rich.Spans.Select(span => span.Baseline).Distinct().Count());
        Assert.True(rich.Spans[^1].Baseline > 100);
    }

    [Theory]
    [InlineData(VerticalAlignment.Justify, false)]
    [InlineData(VerticalAlignment.Distributed, true)]
    public void VerticalAlignment_SingleLineUsesTopOrCenter(VerticalAlignment alignment, bool centered)
    {
        var workbook = new Workbook();
        var style = new CellStyle { VerticalAlignment = alignment, FontSize = 12 };
        var layout = PrintedCellTextLayoutPlanner.Plan("Text", style, new TextValue("Text"), null, workbook,
            new PrintedCellTextFont("Arial", 12, false, false, false, false, false),
            new LayoutRect(0, 0, 120, 120), 1, 1, 0, false, false, (_, edge) => edge, new FakeTextMeasurer())!;
        Assert.Equal(centered, layout.Lines[0].Baseline > 50);
    }

    [Fact]
    public void Justification_ExpandsSoftWrappedLinesAndLeavesParagraphEndsAtTheLeft()
    {
        var workbook = new Workbook();
        var style = new CellStyle { HorizontalAlignment = HorizontalAlignment.Justify, FontSize = 12 };
        var measurer = new FakeTextMeasurer();
        const string text = "one two three four five six seven\nlast line";
        var layout = PrintedCellTextLayoutPlanner.Plan(text, style, new TextValue(text), null, workbook,
            new PrintedCellTextFont("Arial", 12, false, false, true, false, false),
            new LayoutRect(0, 0, 60, 160), 1, 1, 0, false, false, (_, edge) => edge, measurer)!;

        var rows = layout.Lines.GroupBy(l => l.Baseline).ToArray();
        Assert.True(rows.Length > 2);
        Assert.True(rows[0].Count() > 1);
        Assert.InRange(rows[0].Last().X + rows[0].Last().Width, 57.9, 58.1);
        Assert.Single(rows[^1]);
        Assert.Equal(2, rows[^1].Single().X, 5);
        Assert.Contains(layout.Decorations, d => Math.Abs(d.X2 - 58) < 0.1);
    }

    [Fact]
    public void RichJustification_PreservesRunFontsAndSourceOffsets()
    {
        var workbook = new Workbook();
        var style = new CellStyle { HorizontalAlignment = HorizontalAlignment.Justify, FontSize = 12 };
        var measurer = new FakeTextMeasurer();
        const string text = "one two three four five six seven";
        var bounds = new LayoutRect(0, 0, 60, 160);
        var layout = PrintedCellTextLayoutPlanner.Plan(text, style, new TextValue(text), null, workbook,
            new PrintedCellTextFont("Arial", 12, false, false, false, false, false),
            bounds, 1, 1, 0, false, false, (_, edge) => edge, measurer)!;
        var runs = CellRichRunLayoutPlanner.Resolve(
            [new("one two ", true, null, null, null, "Arial", 12, null),
             new("three four five six seven", null, true, null, null, "Arial", 12, null)],
            style, workbook.Theme, workbook.IndexedColors);
        var rich = PrintedRichCellTextPlanner.Plan(text, runs, layout, style, false, null, measurer, bounds, 1, 0)!;
        var first = rich.Spans.GroupBy(s => s.Baseline).First().ToArray();
        Assert.True(first.Length > 1);
        Assert.InRange(first[^1].X + first[^1].Width, 57.9, 58.1);
        Assert.All(rich.Spans, span => Assert.Equal(span.Text, text.Substring(span.SourceOffset, span.Text.Length)));
        Assert.Contains(rich.Spans, span => span.Font.Bold);
        Assert.Contains(rich.Spans, span => span.Font.Italic);
    }
}
