using FluentAssertions;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests;

public sealed class WordArtButtonPathsTests
{
    [Theory]
    [InlineData("textButton")]
    [InlineData("textButtonPour")]
    public void ButtonMapsAcrossCurvedPathsAndHonorsGuides(string preset)
    {
        WordArtWarpPlanner.Supports(preset).Should().BeTrue();
        var paths = new WordArtButtonPaths(preset, 240, 100, null);
        var left = paths.Map(0.1, 0.75, 0, 1, 180, 28);
        var middle = paths.Map(0.5, 0.75, 0, 1, 180, 28);
        var right = paths.Map(0.9, 0.75, 0, 1, 180, 28);
        left.X.Should().BeLessThan(middle.X);
        middle.X.Should().BeLessThan(right.X);
        double.IsFinite(middle.ScaleY).Should().BeTrue();
        middle.ScaleY.Should().BeGreaterThan(0);
        var adjusted = new WordArtButtonPaths(preset, 240, 100,
            [new DrawingShapeAdjustValue(preset == "textButtonPour" ? "adj1" : "adj", "val 1800000")]);
        var changed = adjusted.Map(0.25, 0.75, 0, 1, 180, 28);
        var original = paths.Map(0.25, 0.75, 0, 1, 180, 28);
        (Math.Abs(changed.X - original.X) + Math.Abs(changed.Y - original.Y)).Should().BeGreaterThan(1);
    }

    [Fact]
    public void PourGuideChangesInnerPathSeparation()
    {
        var thin = new WordArtButtonPaths("textButtonPour", 240, 100,
            [new DrawingShapeAdjustValue("adj2", "val 80000")]);
        var thick = new WordArtButtonPaths("textButtonPour", 240, 100,
            [new DrawingShapeAdjustValue("adj2", "val 40000")]);
        var a = thin.Map(0.5, 0.1, 0, 1, 180, 28);
        var b = thick.Map(0.5, 0.1, 0, 1, 180, 28);
        Math.Abs(a.Y - b.Y).Should().BeGreaterThan(1);
    }
}
