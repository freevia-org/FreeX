using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowGalleryVideoFrame(SlideShowMaskRect Outgoing, SlideShowMaskRect Incoming);

public sealed record SlideShowGalleryVideoTransitionPlan(SlideShowTransformTransitionPlan Transform)
{
    public static SlideShowGalleryVideoTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ActionKind != SlideShowTransitionPlaybackActionKind.Gallery
            || playback.SourceKind != SlideShowTransitionPlaybackKind.Gallery
            || playback.ResolvedKind != TransitionKind.Gallery
            || playback.EffectiveTransition.Kind != TransitionKind.Gallery)
            throw new ArgumentException("Gallery plan requires authored Gallery playback.", nameof(playback));

        return new(SlideShowTransformTransitionPlanner.Build(playback));
    }

    public SlideShowGalleryVideoFrame Sample(double progress, double width, double height)
    {
        var t = double.IsNaN(progress) ? 0 : Math.Clamp(progress, 0, 1);
        var eased = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        width = Math.Max(0, width);
        height = Math.Max(0, height);
        return new(Resolve(Transform.ResolveOutgoing(eased, width, height)),
            Resolve(Transform.ResolveIncoming(eased, width, height)));

        SlideShowMaskRect Resolve(SlideShowTransitionSurfaceGeometry state)
        {
            var scaledWidth = width * state.Scale;
            var scaledHeight = height * state.Scale;
            return new((width - scaledWidth) / 2 + state.TranslateX,
                (height - scaledHeight) / 2 + state.TranslateY, scaledWidth, scaledHeight);
        }
    }
}
