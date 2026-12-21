using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowPageCurlDoubleVideoTransitionPlan(
    int DurationMs,
    TransitionDirection? Direction,
    SlideShowPageCurlTransitionPlan GeometryPlan)
{
    public static SlideShowPageCurlDoubleVideoTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ActionKind != SlideShowTransitionPlaybackActionKind.PageCurl
            || playback.SourceKind != SlideShowTransitionPlaybackKind.PageCurl
            || playback.ResolvedKind != TransitionKind.PageCurlDouble
            || playback.EffectiveTransition.Kind != TransitionKind.PageCurlDouble)
            throw new ArgumentException("PageCurlDouble plan requires authored PageCurlDouble playback.", nameof(playback));

        return new(playback.DurationMs, playback.EffectiveTransition.Direction,
            SlideShowPageCurlTransitionPlanner.Plan(playback.EffectiveTransition));
    }

    // Both folds retain the outgoing page over the incoming slide.
    public IReadOnlyList<SlideShowMaskPolygon> Sample(double progress, double width, double height) =>
        SlideShowPageCurlTransitionPlanner.BuildPolygons(width, height, progress, GeometryPlan);
}
