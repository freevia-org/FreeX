using FreeP.App.Compositor;
using FreeP.App.Host;

namespace FreeP.App.Host.Tests;

public sealed class PowerPointAnimationEasingParityTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(25000, 35000)]
    [InlineData(0, 0)]
    public void WpfEasingUsesSharedHostEnvelope(int? acceleration, int? deceleration)
    {
        var easing = new PowerPointAnimationEasing(acceleration, deceleration);
        foreach (var progress in new[] { 0.0, 0.1, 0.25, 0.5, 0.8, 1.0 })
            easing.Ease(progress).Should().BeApproximately(
                SlideShowPlaybackPlanner.ApplyHostTimingEasing(progress, acceleration, deceleration), 1e-9);
    }
}
