using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowPanVideoTransitionPlan(SlideShowTransformTransitionPlan Transform)
{
    public static SlideShowPanVideoTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ActionKind != SlideShowTransitionPlaybackActionKind.Pan
            || playback.SourceKind != SlideShowTransitionPlaybackKind.Pan
            || playback.ResolvedKind != TransitionKind.Pan
            || playback.EffectiveTransition.Kind != TransitionKind.Pan)
            throw new ArgumentException("Pan plan requires authored Pan playback.", nameof(playback));

        return new(SlideShowTransformTransitionPlanner.Build(playback));
    }

    public SlideShowMaskRect Sample(double progress, double width, double height)
    {
        var t = double.IsNaN(progress) ? 0 : Math.Clamp(progress, 0, 1);
        var eased = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        width = Math.Max(0, width);
        height = Math.Max(0, height);
        var incoming = Transform.ResolveIncoming(eased, width, height);
        var scaledWidth = width * incoming.Scale;
        var scaledHeight = height * incoming.Scale;
        return new((width - scaledWidth) / 2 + incoming.TranslateX,
            (height - scaledHeight) / 2 + incoming.TranslateY, scaledWidth, scaledHeight);
    }
}
