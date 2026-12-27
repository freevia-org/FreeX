using FreeP.App.Compositor;

namespace FreeP.App.Avalonia.Tests;

public sealed class SlideShowHostEnvelopeParityTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(25000, 35000)]
    [InlineData(0, 0)]
    public void AvaloniaEasingUsesSharedHostEnvelope(int? acceleration, int? deceleration)
    {
        foreach (var progress in new[] { 0.0, 0.1, 0.25, 0.5, 0.8, 1.0 })
            AvaloniaSlideShowAnimationTiming.Apply(progress, acceleration, deceleration)
                .Should().BeApproximately(
                    SlideShowPlaybackPlanner.ApplyHostTimingEasing(progress, acceleration, deceleration), 1e-9);
    }
}
