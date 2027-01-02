using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class DrawingObjectTabDecorationTests
{
    private static DrawingObjectTextPlan Plan(string text, params TabStop[] stops) =>
        new(text, ShapeTextDirection.Horizontal)
        {
            Paragraphs = [new DrawingObjectTextParagraphPlan(TextAlignment.Left,
                [new DrawingObjectTextRunPlan(text, new RunFormatting { FontSizePt = 12, ColorHex = "#123456" }, 0, 0)])
            {
                Formatting = new ParagraphFormatting { TabStops = stops }
            }]
        };

    private static DrawingObjectTextLayoutPlan Layout(DrawingObjectTextPlan plan, double width = 300, double height = 100) =>
        DrawingObjectTextLayoutPlanner.LayoutPlan(plan, width, height, (text, _) => text.Length * 5, _ => 12, 9);

    [Theory]
    [InlineData(TabLeader.Dots)]
    [InlineData(TabLeader.Dashes)]
    [InlineData(TabLeader.Underline)]
    [InlineData(TabLeader.Heavy)]
    [InlineData(TabLeader.MiddleDot)]
    public void Leader_UsesTabIntervalWithoutAddingTextOrCaretStops(TabLeader leader)
    {
        var layout = Layout(Plan("A\tB", new TabStop(72, TabStopAlignment.Left, leader)));
        var stroke = layout.TabDecorations.Single();
        stroke.IsBar.Should().BeFalse();
        stroke.Leader.Should().Be(leader);
        stroke.X1.Should().BeApproximately(9, 0.01);
        stroke.X2.Should().BeApproximately(100, 0.01);
        stroke.Y1.Should().Be(stroke.Y2);
        stroke.Formatting.ColorHex.Should().Be("#123456");
        string.Concat(layout.Glyphs.Select(g => g.Text)).Should().Be("AB");
        layout.CaretStops.Select(c => c.Offset).Should().Contain([0, 1, 2, 3]);
        DrawingObjectTabDecorationStroke.Thickness(stroke).Should().BeGreaterThan(0);
    }

    [Fact]
    public void BarStop_PaintsWithoutAdvancingText()
    {
        var layout = Layout(Plan("AB", new TabStop(36, TabStopAlignment.Bar)));
        var bar = layout.TabDecorations.Single();
        bar.IsBar.Should().BeTrue();
        bar.X1.Should().BeApproximately(52, 0.01);
        bar.X2.Should().Be(bar.X1);
        bar.Y2.Should().BeGreaterThan(bar.Y1);
        layout.Glyphs.Single(g => g.Text == "B").X.Should().BeApproximately(9, 0.01);
        DrawingObjectTabDecorationStroke.DashPattern(bar).Should().BeNull();
    }

    [Fact]
    public void LinkedFrames_KeepOnlyTheirOwnLeadersAfterReflow()
    {
        var plan = Plan("A\tB\nC\tD", new TabStop(36, TabStopAlignment.Left, TabLeader.Dots));
        var frame = new LinkedTextBoxFramePlan(0, [24, 60], 0, 0) { WidthsDip = [100, 160] };
        var first = Layout(plan with { LinkedFrame = frame }, 100, 24);
        var next = Layout(plan with { LinkedFrame = frame with { FrameIndex = 1 } }, 160, 60);
        first.TabDecorations.Should().ContainSingle();
        next.TabDecorations.Should().ContainSingle();
        string.Concat(first.Glyphs.Select(g => g.Text)).Should().Be("AB");
        string.Concat(next.Glyphs.Select(g => g.Text)).Should().Be("CD");
        next.TabDecorations[0].Y1.Should().BeInRange(0, 60);
    }
}
