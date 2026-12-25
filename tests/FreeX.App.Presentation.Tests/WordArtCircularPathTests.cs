using FluentAssertions;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests;

public sealed class WordArtCircularPathTests
{
    [Theory]
    [InlineData("textArchUp", -1)]
    [InlineData("textArchDown", 1)]
    [InlineData("textArchUpPour", -1)]
    [InlineData("textArchDownPour", 1)]
    public void ArchFollowsTheExpectedHalfEllipse(string preset, int direction)
    {
        var path = new WordArtCircularPath(preset, 240, 100, 20, null);
        var start = path.Baseline(0, 0.5);
        var middle = path.Baseline(0.5, 0.5);
        var end = path.Baseline(1, 0.5);
        path.Length.Should().BeGreaterThan(100);
        start.X.Should().BeLessThan(middle.X);
        middle.X.Should().BeLessThan(end.X);
        ((middle.Y - start.Y) * direction).Should().BeGreaterThan(10);
        Math.Abs(start.Y - end.Y).Should().BeLessThan(0.01);
    }

    [Fact]
    public void CircleClosesAndAuthoredAngleChangesTheSweep()
    {
        var circle = new WordArtCircularPath("textCircle", 200, 200, 20, null);
        var start = circle.Baseline(0, 0.5);
        var end = circle.Baseline(1, 0.5);
        Math.Abs(start.X - end.X).Should().BeLessThan(0.01);
        Math.Abs(start.Y - end.Y).Should().BeLessThan(0.01);
        var half = new WordArtCircularPath("textCircle", 200, 200, 20,
            [new DrawingShapeAdjustValue("adj", "val 5400000")]);
        (half.Length / circle.Length).Should().BeApproximately(0.5, 0.001);
    }

    [Theory]
    [InlineData("textRingInside", -1)]
    [InlineData("textRingOutside", 1)]
    public void RingUsesFullEllipseAndAuthoredSeparation(string preset, int direction)
    {
        WordArtWarpPlanner.IsCircular(preset).Should().BeTrue();
        var path = new WordArtCircularPath(preset, 240, 100, 20, null);
        var start = path.Baseline(0, 0.5);
        var quarter = path.Baseline(0.25, 0.5);
        var end = path.Baseline(1, 0.5);
        Math.Abs(start.X - end.X).Should().BeLessThan(0.01);
        Math.Abs(start.Y - end.Y).Should().BeLessThan(0.01);
        ((quarter.Y - start.Y) * direction).Should().BeGreaterThan(10);
        start.Height.Should().BeApproximately(40, 0.001);

        var adjusted = new WordArtCircularPath(preset, 240, 100, 20,
            [new DrawingShapeAdjustValue("adj", "val 80000")]);
        adjusted.Baseline(0.5, 0.5).Height.Should().BeApproximately(20, 0.001);
        adjusted.Length.Should().BeGreaterThan(path.Length);
    }

    [Fact]
    public void PourGuideChangesRadialTextHeight()
    {
        var thin = new WordArtCircularPath("textCirclePour", 200, 200, 20,
            [new DrawingShapeAdjustValue("adj2", "val 80000")]);
        var thick = new WordArtCircularPath("textCirclePour", 200, 200, 20,
            [new DrawingShapeAdjustValue("adj2", "val 20000")]);
        thin.Baseline(0.25, 0.5).Height.Should().BeLessThan(thick.Baseline(0.25, 0.5).Height);
    }

    [Theory]
    [InlineData("textArchUp")]
    [InlineData("textArchDown")]
    [InlineData("textCircle")]
    [InlineData("textArchUpPour")]
    [InlineData("textCirclePour")]
    [InlineData("textRingInside")]
    [InlineData("textRingOutside")]
    public void MultipleLinesOccupySeparatePaths(string preset)
    {
        var path = new WordArtCircularPath(preset, 240, 120, 20, null, 3);
        foreach (var fraction in new[] { 0.1, 0.5, 0.9 })
        {
            var first = path.Baseline(fraction, 0.8, 0);
            var middle = path.Baseline(fraction, 0.8, 1);
            var last = path.Baseline(fraction, 0.8, 2);
            static double Distance((double X, double Y, double Angle, double Height) a,
                (double X, double Y, double Angle, double Height) b) =>
                Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
            Distance(first, middle).Should().BeGreaterThan(1);
            Distance(middle, last).Should().BeGreaterThan(1);
            first.Height.Should().BeGreaterThan(0);
            first.Height.Should().BeApproximately(last.Height, 0.001);
        }
    }
}
