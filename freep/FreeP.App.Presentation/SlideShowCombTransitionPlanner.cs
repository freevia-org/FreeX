using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowCombTransitionPlan(bool HorizontalAxis, bool Reverse, int ToothCount)
{
    public static SlideShowCombTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ActionKind != SlideShowTransitionPlaybackActionKind.Comb
            || playback.SourceKind != SlideShowTransitionPlaybackKind.Comb
            || playback.ResolvedKind != TransitionKind.Comb || playback.EffectiveTransition.Kind != TransitionKind.Comb)
            throw new ArgumentException("Comb plan requires authored Comb playback.", nameof(playback));
        return SlideShowCombTransitionPlanner.Plan(playback.EffectiveTransition);
    }
}

public sealed record SlideShowCombBand(
    SlideShowMaskRect Bounds, double IncomingX, double IncomingY, double OutgoingX, double OutgoingY);

/// <summary>Alternating two-slide push shared with the slideshow renderers.</summary>
public static class SlideShowCombTransitionPlanner
{
    public const int DefaultToothCount = 12;

    public static SlideShowCombTransitionPlan Plan(SlideTransition transition)
    {
        ArgumentNullException.ThrowIfNull(transition);
        var horizontal = transition.Direction is not (
            TransitionDirection.Vertical or TransitionDirection.Up or TransitionDirection.Down);
        var reverse = transition.Direction is TransitionDirection.Right or TransitionDirection.Down
            or TransitionDirection.RightUp or TransitionDirection.RightDown;
        return new(horizontal, reverse, DefaultToothCount);
    }

    public static IReadOnlyList<SlideShowCombBand> BuildBands(
        double width, double height, double progress, SlideShowCombTransitionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (width <= 0 || height <= 0)
            return Array.Empty<SlideShowCombBand>();

        progress = double.IsNaN(progress) ? 0 : Math.Clamp(progress, 0, 1);
        progress = SlideShowTransitionGeometry.SmoothStep(progress);
        var count = Math.Clamp(plan.ToothCount, 1, DefaultToothCount);
        var bands = new SlideShowCombBand[count];
        for (var i = 0; i < count; i++)
        {
            var start = i / (double)count;
            var end = (i + 1) / (double)count;
            var bounds = plan.HorizontalAxis
                ? new SlideShowMaskRect(0, height * start, width, height * (end - start))
                : new SlideShowMaskRect(width * start, 0, width * (end - start), height);
            var sign = plan.Reverse ^ ((i & 1) != 0) ? -1 : 1;
            var distance = (plan.HorizontalAxis ? width : height) * sign;
            var incoming = distance * (1 - progress);
            var outgoing = -distance * progress;
            bands[i] = new(bounds,
                plan.HorizontalAxis ? incoming : 0, plan.HorizontalAxis ? 0 : incoming,
                plan.HorizontalAxis ? outgoing : 0, plan.HorizontalAxis ? 0 : outgoing);
        }
        return bands;
    }
}
