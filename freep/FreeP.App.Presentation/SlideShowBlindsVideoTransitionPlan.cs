using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowBlindsVideoTransitionPlan(bool Horizontal, int BandCount)
{
    public static SlideShowBlindsVideoTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ActionKind != SlideShowTransitionPlaybackActionKind.Blinds
            || playback.SourceKind != SlideShowTransitionPlaybackKind.Blinds
            || playback.ResolvedKind != TransitionKind.Blinds
            || playback.EffectiveTransition.Kind != TransitionKind.Blinds)
            throw new ArgumentException("Blinds plan requires authored Blinds playback.", nameof(playback));

        return new(playback.BlindsHorizontal, SlideShowPlaybackPlanner.BlindsBandCount);
    }

    public IReadOnlyList<SlideShowMaskRect> Sample(double progress, double width, double height) =>
        SlideShowMaskGeometryPlanner.BuildBlindsTransitionRects(
            width, height, BandCount, double.IsNaN(progress) ? 0 : progress, Horizontal);
}
