using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowPageCurlSingleVideoTransitionPlan(
    int DurationMs,
    TransitionDirection? Direction,
    SlideShowPageCurlTransitionPlan GeometryPlan)
{
    public static SlideShowPageCurlSingleVideoTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ActionKind != SlideShowTransitionPlaybackActionKind.PageCurl
            || playback.SourceKind != SlideShowTransitionPlaybackKind.PageCurl
            || playback.ResolvedKind != TransitionKind.PageCurlSingle
            || playback.EffectiveTransition.Kind != TransitionKind.PageCurlSingle)
            throw new ArgumentException("PageCurlSingle plan requires authored PageCurlSingle playback.", nameof(playback));

        return new(playback.DurationMs, playback.EffectiveTransition.Direction,
            SlideShowPageCurlTransitionPlanner.Plan(playback.EffectiveTransition));
    }

    // The polygons retain the outgoing page, not the incoming slide.
    public IReadOnlyList<SlideShowMaskPolygon> Sample(double progress, double width, double height) =>
        SlideShowPageCurlTransitionPlanner.BuildPolygons(width, height, progress, GeometryPlan);
}
