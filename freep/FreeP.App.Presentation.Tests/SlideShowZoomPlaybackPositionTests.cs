using FluentAssertions;
using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowZoomPlaybackPositionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReturnRestoresMainAndTriggerCursors(bool back)
    {
        var slides = new[] { new Slide(), new Slide(), new Slide() };
        foreach (var id in new uint[] { 1, 2 })
            slides[0].Animations.Add(new ShapeAnimation
            {
                ShapeId = id, Kind = AnimationKind.Entrance,
                Preset = AnimationPreset.Appear, Trigger = AnimationTrigger.OnClick
            });
        foreach (var id in new uint[] { 3, 4 })
            slides[0].Animations.Add(new ShapeAnimation
            {
                ShapeId = id, TriggerShapeId = 42, Kind = AnimationKind.Entrance,
                Preset = AnimationPreset.Appear, Trigger = AnimationTrigger.OnClick
            });

        var controller = new SlideShowController(slides, 0);
        controller.Advance().Should().BeOfType<AdvanceResult.PlayStep>();
        controller.AdvanceTrigger(42).Should().NotBeNull();
        controller.EnterZoomNavigation(1, true);
        controller.EnterZoomNavigation(2, true);
        controller.Advance().Should().BeOfType<AdvanceResult.NavigateToSlide>();
        controller.CurrentSlideIndex.Should().Be(1);
        if (back)
            controller.Back().Should().BeOfType<BackResult.NavigateToSlide>();
        else
            controller.Advance().Should().BeOfType<AdvanceResult.NavigateToSlide>();

        controller.CurrentSlideIndex.Should().Be(0);
        controller.PendingStepIndex.Should().Be(1);
        controller.AdvanceTrigger(42)!.Entries[0].Animation.ShapeId.Should().Be(4);
        controller.AdvanceTrigger(42).Should().BeNull();
        ((AdvanceResult.PlayStep)controller.Advance()).Step.Entries[0].Animation.ShapeId.Should().Be(2);
    }

    [Fact]
    public void ClearingReturnPathDoesNotRestoreAbandonedParent()
    {
        var controller = new SlideShowController(new[] { new Slide(), new Slide(), new Slide() }, 0);
        controller.EnterZoomNavigation(2, true);
        controller.ClearZoomReturnPath();
        controller.Advance().Should().BeOfType<AdvanceResult.AtEnd>();
        controller.CurrentSlideIndex.Should().Be(2);
    }
}
