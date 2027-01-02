using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class DrawingObjectTabStopTests
{
    private static DrawingObjectTextPlan Plan(TabStopAlignment alignment, params string[] runs) =>
        new(string.Concat(runs), ShapeTextDirection.Horizontal)
        {
            Paragraphs = [new DrawingObjectTextParagraphPlan(TextAlignment.Left,
                runs.Select((text, index) => new DrawingObjectTextRunPlan(text, RunFormatting.Default, 0, index)).ToArray())
            {
                Formatting = new ParagraphFormatting { TabStops = [new TabStop(100, alignment)] }
            }]
        };

    private static DrawingObjectTextLayoutPlan Layout(DrawingObjectTextPlan plan) =>
        DrawingObjectTextLayoutPlanner.LayoutPlan(plan, 300, 100, (text, _) => text.Length * 5, _ => 12);

    [Theory]
    [InlineData(TabStopAlignment.Left, 0)]
    [InlineData(TabStopAlignment.Center, 10)]
    [InlineData(TabStopAlignment.Right, 20)]
    public void AuthoredStop_AlignsFollowingSegmentAcrossRuns(TabStopAlignment alignment, double shift)
    {
        var layout = Layout(Plan(alignment, "Name\t", "Va", "lu"));
        var value = layout.Glyphs.Where(g => g.RunIndex > 0).ToArray();
        value.Should().HaveCount(4);
        value[0].X.Should().BeApproximately(4 + 100 * 96.0 / 72 - shift, 0.01);
        layout.Glyphs.Should().NotContain(g => g.Text == "\t");
        layout.CaretStops.Should().Contain(c => c.RunIndex == 0 && c.Offset == 5
            && Math.Abs(c.X - value[0].X) < 0.01);
        value.Select(g => (g.RunIndex, g.Offset)).Should().Equal((1, 0), (1, 1), (2, 0), (2, 1));
    }

    [Fact]
    public void DecimalStop_UsesSeparatorPositionAcrossRuns()
    {
        var layout = Layout(Plan(TabStopAlignment.Decimal, "N\t12", ".", "34"));
        layout.Glyphs.Single(g => g.Text == ".").X.Should().BeApproximately(4 + 100 * 96.0 / 72, 0.01);
    }

    [Fact]
    public void DefaultTab_UsesWordIntervalRatherThanGlyphWidth()
    {
        var plan = Plan(TabStopAlignment.Left, "N\tX");
        plan = plan with { Paragraphs = [plan.Paragraphs[0] with { Formatting = ParagraphFormatting.Default }] };
        var layout = Layout(plan);
        layout.Glyphs.Single(g => g.Text == "X").X.Should().BeApproximately(4 + 36 * 96.0 / 72, 0.01);
    }

    [Fact]
    public void LinkedContinuation_ReflowsTabsWithDocumentDefaultAndSourceOffsets()
    {
        var owner = Shape.TextBoxWith("first\nN\tX", 90, 18);
        owner.TextBoxStoryId = 7;
        owner.Placement = new() { Wrapping = ImageWrapping.Square };
        var next = new Shape(ShapeKind.TextBox, 120, 45)
        {
            LinkedTextBox = new(7, 1), Placement = new() { Wrapping = ImageWrapping.Square }
        };
        var document = new TextDocument();
        document.Page.DefaultTabStopPt = 54;
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromShape(owner));
        paragraph.Runs.Add(Run.FromShape(next));
        document.Blocks.Add(paragraph);

        var plan = LinkedTextBoxFlowPlanner.BuildTextPlan(next, document)!;
        plan.DefaultTabStopPt.Should().Be(54);
        var layout = DrawingObjectTextLayoutPlanner.LayoutPlan(plan, 160, 60,
            (text, _) => text.Length * 5, _ => 12, defaultFontSizePt: 9);
        var glyph = layout.Glyphs.Single(g => g.Text == "X");
        glyph.X.Should().BeApproximately(4 + 54 * 96.0 / 72, 0.01);
        glyph.Offset.Should().Be(8);
        layout.CaretStops.Should().Contain(c => c.Offset == 8);
    }

    [Fact]
    public void Justification_DoesNotMoveTextPastAnExplicitStop()
    {
        var plan = Plan(TabStopAlignment.Left, "a b\tX more more more more");
        plan = plan with
        {
            Paragraphs = [plan.Paragraphs[0] with
            {
                Alignment = TextAlignment.Justify,
                Formatting = new ParagraphFormatting { TabStops = [new TabStop(36)] }
            }]
        };
        var layout = DrawingObjectTextLayoutPlanner.LayoutPlan(plan, 100, 100, (text, _) => text.Length * 5, _ => 12);
        var x = layout.Glyphs.Single(g => g.Text == "X");
        x.LineIndex.Should().Be(0);
        x.X.Should().BeApproximately(4 + 36 * 96.0 / 72, 0.01);
    }

    [Fact]
    public void TabNearRightEdge_DoesNotCreateAnEmptyVisualLine()
    {
        var plan = Plan(TabStopAlignment.Left, "N\tWord");
        plan = plan with { Paragraphs = [plan.Paragraphs[0] with
        {
            Formatting = new ParagraphFormatting { TabStops = [new TabStop(60)] }
        }] };
        var layout = DrawingObjectTextLayoutPlanner.LayoutPlan(plan, 100, 100, (text, _) => text.Length * 5, _ => 12);
        layout.Glyphs.Single(g => g.Text == "W").LineIndex.Should().BeLessThanOrEqualTo(1);
    }
}
