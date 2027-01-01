using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class RunDecorationVisualPlannerTests
{
    [Fact]
    public void WaveBorderStrokes_ProjectsOnlyRequestedEdgesOutward()
    {
        var strokes = BorderStrokePlanner.WaveBorderStrokes(10, 20, 42, 40, true, false, false, true);

        strokes.Should().NotBeEmpty();
        strokes.Should().Contain(s => s.Y1 < 20 && s.Y2 < 20);
        strokes.Should().Contain(s => s.X1 > 42 && s.X2 > 42);
        strokes.Should().OnlyContain(s => s.Y1 <= 20 && s.Y2 <= 20 || s.X1 >= 42 && s.X2 >= 42);
        BorderStrokePlanner.WaveBorderStrokes(10, 20, 10, 40, true, true, true, true)
            .Should().BeEmpty();
    }

    [Fact]
    public void DoubleBorderStrokes_DrawsInsetAndOuterEdges()
    {
        var strokes = BorderStrokePlanner.DoubleBorderStrokes(
            0, 0, 100, 20, 2, true, true, true, true);

        strokes.Should().HaveCount(8);
        strokes.Should().Contain(new BorderStroke(0, 0, 100, 0));
        strokes.Should().Contain(new BorderStroke(3, 3, 97, 3));
        strokes.Should().Contain(new BorderStroke(97, 3, 97, 17));
    }

    [Fact]
    public void DoubleBorderStrokes_RespectsOpenEdgesAndNarrowGlyphs()
    {
        var strokes = BorderStrokePlanner.DoubleBorderStrokes(
            0, 0, 3, 20, 2, true, false, true, false);

        strokes.Should().HaveCount(4);
        strokes.Should().Contain(new BorderStroke(0, 3, 3, 3));
        strokes.Should().Contain(new BorderStroke(0, 17, 3, 17));
        BorderStrokePlanner.DoubleBorderStrokes(0, 0, 0, 20, 2,
            true, true, true, true).Should().BeEmpty();
    }

    [Fact]
    public void Build_UsesCharacterShadingAheadOfHighlight()
    {
        var plan = RunDecorationVisualPlanner.Build(new RunFormatting
        {
            HighlightColorHex = "#FFFF00",
            CharacterShadingHex = "#92D050",
            CharacterShadingPattern = ShadingPattern.Pct25,
        });

        plan.BackgroundColorHex.Should().Be("#92D050");
        plan.BackgroundIsCharacterShading.Should().BeTrue();
        plan.CharacterShadingPattern.Should().Be(ShadingPattern.Pct25);
    }

    [Fact]
    public void Build_UsesHighlightWhenCharacterShadingIsMissing()
    {
        var plan = RunDecorationVisualPlanner.Build(new RunFormatting
        {
            HighlightColorHex = "#FFFF00",
        });

        plan.BackgroundColorHex.Should().Be("#FFFF00");
        plan.BackgroundIsCharacterShading.Should().BeFalse();
        plan.CharacterShadingPattern.Should().Be(ShadingPattern.Clear);
    }

    [Fact]
    public void Build_ExpandsBottomOnlyCharacterBorderToBottomEdge()
    {
        var border = new ParagraphBorder("#0070C0", 0.25, BottomOnly: true)
        {
            LineStyle = BorderLineStyle.Dashed,
        };

        var plan = RunDecorationVisualPlanner.Build(new RunFormatting
        {
            CharacterBorder = border,
        }, dipPerPoint: 4.0 / 3.0);

        plan.HasBorder.Should().BeTrue();
        plan.Border.Should().Be(border);
        plan.DrawTopBorder.Should().BeFalse();
        plan.DrawLeftBorder.Should().BeFalse();
        plan.DrawBottomBorder.Should().BeTrue();
        plan.DrawRightBorder.Should().BeFalse();
        plan.BorderWidthDip.Should().Be(RunDecorationVisualPlanner.MinimumBorderWidthDip);
    }

    [Fact]
    public void Build_PreservesFullCharacterBorderEdges()
    {
        var border = new ParagraphBorder("#C00000", 1.5)
        {
            LineStyle = BorderLineStyle.Double,
            Left = false,
        };

        var plan = RunDecorationVisualPlanner.Build(new RunFormatting
        {
            CharacterBorder = border,
        }, dipPerPoint: 2);

        plan.DrawTopBorder.Should().BeTrue();
        plan.DrawLeftBorder.Should().BeFalse();
        plan.DrawBottomBorder.Should().BeTrue();
        plan.DrawRightBorder.Should().BeTrue();
        plan.BorderWidthDip.Should().Be(3);
    }
}
