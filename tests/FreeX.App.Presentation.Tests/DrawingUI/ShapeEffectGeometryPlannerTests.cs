using FluentAssertions;
using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.DrawingUI;

public sealed class ShapeEffectGeometryPlannerTests
{
    [Fact]
    public void PlanAuthoredReflection_MatchesWhatFreeXWrites()
    {
        var plan = ShapeEffectGeometryPlanner.PlanAuthoredReflection(top: 10, height: 100);

        // dist 12000 EMU = 1.26 px below the shape's bottom edge (110).
        plan.MirrorTop.Should().BeApproximately(111.26, 0.01);
        plan.StartOpacity.Should().Be(0.45);
        plan.EndOpacity.Should().Be(0);
        plan.FadeEndFraction.Should().Be(0.65);
        plan.VisibleHeight.Should().BeApproximately(65, 0.0001);
    }

    [Fact]
    public void PlanReflection_NonZeroEndAlpha_ShowsWholeMirror()
    {
        var plan = ShapeEffectGeometryPlanner.PlanReflection(0, 40, 0.5, 0.1, 0.5, 0);

        plan.VisibleHeight.Should().Be(40);
        plan.MirrorTop.Should().Be(40);
    }

    [Fact]
    public void PlanThemeReflection_NoReflection_ReturnsNull()
    {
        ShapeEffectGeometryPlanner.PlanThemeReflection(0, 50, new WorkbookThemeEffectDefaults(ShadowOpacity: 0.4))
            .Should().BeNull();
        ShapeEffectGeometryPlanner.PlanThemeReflection(0, 50, null).Should().BeNull();
    }

    [Fact]
    public void PlanThemeReflection_UsesStyleValues()
    {
        var style = new WorkbookThemeEffectDefaults
        {
            ReflectionStartOpacity = 0.52,
            ReflectionEndPosition = 0.35,
            ReflectionDistance = 4,
        };

        var plan = ShapeEffectGeometryPlanner.PlanThemeReflection(0, 100, style);

        plan.Should().NotBeNull();
        plan!.Value.MirrorTop.Should().Be(104);
        plan.Value.VisibleHeight.Should().BeApproximately(35, 0.0001);
        plan.Value.StartOpacity.Should().Be(0.52);
    }

    [Fact]
    public void PlanBevel_ClampsThicknessToShapeSize()
    {
        ShapeEffectGeometryPlanner.PlanBevel(12, 12).Thickness.Should().Be(2);
        ShapeEffectGeometryPlanner.PlanBevel(300, 200).Thickness.Should().Be(5);
        ShapeEffectGeometryPlanner.PlanBevel(48, 60).Thickness.Should().Be(4);
    }

    [Fact]
    public void PlanThreeD_OffsetsRearFaceUpAndRight()
    {
        var plan = ShapeEffectGeometryPlanner.PlanThreeD(50, 50);

        plan.OffsetX.Should().BeApproximately(7, 1e-9);
        plan.OffsetY.Should().BeApproximately(-6, 1e-9);
    }

    [Fact]
    public void ResolveGeometryEffects_CombinesAuthoredPresetAndThemeStyle()
    {
        var theme = new WorkbookThemeEffectDefaults(HasBevel: true);

        ShapeEffectGeometryPlanner.ResolveGeometryEffects(DrawingShapeEffectPreset.Reflection, theme)
            .Should().Be((true, true, false));
        ShapeEffectGeometryPlanner.ResolveGeometryEffects(DrawingShapeEffectPreset.Shadow, null)
            .Should().Be((false, false, false));
        ShapeEffectGeometryPlanner.ResolveGeometryEffects(DrawingShapeEffectPreset.ThreeDRotation, null)
            .Should().Be((false, false, true));
    }
}
