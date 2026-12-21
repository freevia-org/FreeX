using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowStripsTransitionPlan(int DurationMs, TransitionDirection Direction)
{
    public bool SlopeDown => Direction is TransitionDirection.LeftDown or TransitionDirection.RightUp;
    public bool RevealsLeftward => Direction is TransitionDirection.LeftUp or TransitionDirection.LeftDown;

    public static SlideShowStripsTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ActionKind != SlideShowTransitionPlaybackActionKind.Strips
            || playback.SourceKind != SlideShowTransitionPlaybackKind.Strips
            || playback.ResolvedKind != TransitionKind.Strips
            || playback.EffectiveTransition.Kind != TransitionKind.Strips)
            throw new ArgumentException("Strips plan requires authored Strips playback.", nameof(playback));

        // OOXML CT_CornerDirectionTransition defaults an omitted dir to lu.
        var direction = playback.EffectiveTransition.Direction switch
        {
            { } corner when corner is TransitionDirection.LeftUp or TransitionDirection.LeftDown or
                TransitionDirection.RightUp or TransitionDirection.RightDown => corner,
            null => TransitionDirection.LeftUp,
            _ => TransitionDirection.RightDown
        };
        return new(playback.DurationMs, direction);
    }
}

public sealed record SlideShowStripsTransitionFrameState(
    IReadOnlyList<SlideShowMaskPolygon> IncomingPolygons,
    bool IsFullyOpen);

public static class SlideShowStripsTransitionFrameStatePlanner
{
    public static SlideShowStripsTransitionFrameState Build(
        SlideShowStripsTransitionPlan plan,
        double normalizedProgress,
        double width,
        double height)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var progress = double.IsNaN(normalizedProgress)
            ? 0
            : Math.Clamp(normalizedProgress, 0, 1);
        var geometry = SlideShowMaskGeometryPlanner.BuildStrips(
            width, height, progress, SlideShowPlaybackPlanner.StripsBandCount, plan.SlopeDown);
        if (!plan.RevealsLeftward || geometry.IsFullyOpen)
            return new(geometry.Polygons, geometry.IsFullyOpen);

        // A half-turn reverses the reveal while preserving the diagonal slope.
        var polygons = geometry.Polygons.Select(polygon => new SlideShowMaskPolygon(
            polygon.Points.Select(point => new SlideShowMaskPoint(width - point.X, height - point.Y)).ToArray())).ToArray();
        return new(polygons, false);
    }
}
