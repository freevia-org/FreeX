using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class EmptyDrawingObjectTextMetricsTests
{
    [Fact]
    public void EmptyVisualRunSuppliesItsCaretHeightAndTheFollowingParagraphAdvance()
    {
        var empty = new DrawingObjectTextRunPlan(string.Empty, new RunFormatting { FontSizePt = 20 }, 0, 0);
        var second = new DrawingObjectTextRunPlan("g", new RunFormatting { FontSizePt = 12 }, 1, 0);
        var plan = new DrawingObjectTextPlan("g", ShapeTextDirection.Horizontal)
        {
            Paragraphs = [new(TextAlignment.Left, [empty]), new(TextAlignment.Left, [second])]
        };
        var layout = DrawingObjectTextLayoutPlanner.LayoutPlan(plan, 200, 200,
            (text, _) => text.Length * 10, formatting => formatting.FontSizePt ?? 12);
        var firstStop = layout.CaretStops.Single(stop => stop.ParagraphIndex == 0);
        var secondStart = layout.CaretStops.Single(stop => stop.ParagraphIndex == 1 && stop.Offset == 0);
        firstStop.Height.Should().Be(20);
        (secondStart.Y - firstStop.Y).Should().Be(20);
        layout.Glyphs.Should().NotContain(glyph => glyph.ParagraphIndex == 0);
        plan.Paragraphs[0].Runs.Should().ContainSingle().Which.Should().BeSameAs(empty);
        empty.Text.Should().BeEmpty();
    }

    [Fact]
    public void ConsecutiveEmptyVisualParagraphsAdvanceByEachOwnMetricsAndUnformattedNoRunStillHasACaret()
    {
        var plan = new DrawingObjectTextPlan(string.Empty, ShapeTextDirection.Horizontal)
        {
            Paragraphs =
            [
                new(TextAlignment.Left, [new(string.Empty, new RunFormatting { FontSizePt = 20 }, 0, 0)]),
                new(TextAlignment.Left, [new(string.Empty, new RunFormatting { FontSizePt = 30 }, 1, 0)]),
                new(TextAlignment.Left, [])
            ]
        };
        var layout = DrawingObjectTextLayoutPlanner.LayoutPlan(plan, 200, 200,
            (text, _) => text.Length * 10, formatting => formatting.FontSizePt ?? 12);
        var first = layout.CaretStops.Single(stop => stop.ParagraphIndex == 0);
        var second = layout.CaretStops.Single(stop => stop.ParagraphIndex == 1);
        var third = layout.CaretStops.Single(stop => stop.ParagraphIndex == 2);
        (second.Y - first.Y).Should().Be(20); (third.Y - second.Y).Should().Be(30);
        first.Height.Should().Be(20); second.Height.Should().Be(30); third.Height.Should().Be(12);
        layout.Glyphs.Should().BeEmpty(); plan.Paragraphs[2].Runs.Should().BeEmpty();
    }
}
