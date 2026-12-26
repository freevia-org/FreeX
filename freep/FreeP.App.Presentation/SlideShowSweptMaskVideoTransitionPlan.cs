using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Incoming-slide polygon masks shared by slideshow and video rendering.</summary>
public sealed record SlideShowSweptMaskVideoTransitionPlan
{
    private SlideShowSweptMaskVideoTransitionPlan() { }

    public SlideShowWindTransitionPlan? Wind { get; private init; }
    public SlideShowWarpTransitionPlan? Warp { get; private init; }
    public SlideShowVortexTransitionPlan? Vortex { get; private init; }

    public static SlideShowSweptMaskVideoTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        var transition = playback.EffectiveTransition;
        if (playback.ResolvedKind != transition.Kind)
            throw new ArgumentException("Swept mask requires matching authored playback.", nameof(playback));
        return (transition.Kind, playback.SourceKind, playback.ActionKind) switch
        {
            (TransitionKind.Wind, SlideShowTransitionPlaybackKind.Wind, SlideShowTransitionPlaybackActionKind.Wind) =>
                new() { Wind = SlideShowWindTransitionPlanner.Plan(transition) },
            (TransitionKind.Warp, SlideShowTransitionPlaybackKind.Warp, SlideShowTransitionPlaybackActionKind.Warp) =>
                new() { Warp = SlideShowWarpTransitionPlanner.Plan(transition) },
            (TransitionKind.Vortex, SlideShowTransitionPlaybackKind.Vortex, SlideShowTransitionPlaybackActionKind.Vortex) =>
                new() { Vortex = SlideShowVortexTransitionPlanner.Plan(transition) },
            _ => throw new ArgumentException("Swept mask requires Wind, Warp or Vortex playback.", nameof(playback))
        };
    }

    public IReadOnlyList<SlideShowMaskPolygon> Sample(double progress, double width, double height) =>
        (Wind, Warp, Vortex) switch
        {
            ({ } wind, null, null) => SlideShowWindTransitionPlanner.BuildPolygons(width, height, progress, wind),
            (null, { } warp, null) => SlideShowWarpTransitionPlanner.BuildPolygons(width, height, progress, warp),
            (null, null, { } vortex) => SlideShowVortexTransitionPlanner.BuildPolygons(width, height, progress, vortex),
            _ => throw new InvalidOperationException("Invalid swept mask plan.")
        };
}
