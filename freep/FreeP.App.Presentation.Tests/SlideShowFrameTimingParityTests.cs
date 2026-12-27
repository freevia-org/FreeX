using FreeP.App.Compositor;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowFrameTimingParityTests
{
    [Theory]
    [InlineData(250, 0.0625)]
    [InlineData(500, 0.5)]
    [InlineData(750, 0.9375)]
    public void OmittedTimingSamplesTheLiveHostCurve(int elapsed, double expected)
    {
        SlideShowPlaybackPlanner.ApplyHostTimingEasing(elapsed / 1000d, null, null)
            .Should().BeApproximately(expected, 1e-9);
    }

    [Fact]
    public void ExplicitZeroTimingRemainsLinear()
    {
        SlideShowPlaybackPlanner.ApplyHostTimingEasing(0.25, 0, 0)
            .Should().BeApproximately(0.25, 1e-9);
    }
}
