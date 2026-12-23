using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowRandomBarVideoTransitionPlan(bool Horizontal, int BandCount)
{
    public static SlideShowRandomBarVideoTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ActionKind != SlideShowTransitionPlaybackActionKind.RandomBars
            || playback.SourceKind != SlideShowTransitionPlaybackKind.RandomBars
            || playback.ResolvedKind != TransitionKind.RandomBar
            || playback.EffectiveTransition.Kind != TransitionKind.RandomBar)
            throw new ArgumentException("RandomBar plan requires authored RandomBar playback.", nameof(playback));

        return new(playback.RandomBarsHorizontal, SlideShowPlaybackPlanner.RandomBarsBandCount);
    }

    public IReadOnlyList<SlideShowMaskRect> Sample(double progress, double width, double height) =>
        SlideShowMaskGeometryPlanner.BuildRandomBarsTransitionRects(
            width, height, BandCount, double.IsNaN(progress) ? 0 : progress, Horizontal);
}
