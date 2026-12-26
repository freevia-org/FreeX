using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Samples the incoming-slide polygon clip used by slideshow playback.</summary>
public sealed class SlideShowPolygonClipVideoTransitionPlan
{
    private readonly SlideShowPolygonClipTransitionPlan _geometry;

    private SlideShowPolygonClipVideoTransitionPlan(SlideShowPolygonClipTransitionPlan geometry) => _geometry = geometry;

    private static (SlideShowTransitionPlaybackKind Source, SlideShowTransitionPlaybackActionKind Action)? Route(TransitionKind kind) => kind switch
    {
        TransitionKind.Honeycomb => (SlideShowTransitionPlaybackKind.Honeycomb, SlideShowTransitionPlaybackActionKind.Honeycomb),
        TransitionKind.Glitter => (SlideShowTransitionPlaybackKind.Glitter, SlideShowTransitionPlaybackActionKind.Glitter),
        TransitionKind.Ripple => (SlideShowTransitionPlaybackKind.Ripple, SlideShowTransitionPlaybackActionKind.Ripple),
        TransitionKind.Curtains => (SlideShowTransitionPlaybackKind.Curtains, SlideShowTransitionPlaybackActionKind.Curtains),
        TransitionKind.Shred => (SlideShowTransitionPlaybackKind.Shred, SlideShowTransitionPlaybackActionKind.Shred),
        TransitionKind.Drape => (SlideShowTransitionPlaybackKind.Drape, SlideShowTransitionPlaybackActionKind.Drape),
        TransitionKind.Fracture => (SlideShowTransitionPlaybackKind.Fracture, SlideShowTransitionPlaybackActionKind.Fracture),
        TransitionKind.Crush => (SlideShowTransitionPlaybackKind.Crush, SlideShowTransitionPlaybackActionKind.Crush),
        TransitionKind.Prism => (SlideShowTransitionPlaybackKind.Prism, SlideShowTransitionPlaybackActionKind.Prism),
        TransitionKind.Prestige => (SlideShowTransitionPlaybackKind.Prestige, SlideShowTransitionPlaybackActionKind.Prestige),
        _ => null
    };

    public static bool Supports(TransitionKind kind) => Route(kind).HasValue;

    public static SlideShowPolygonClipVideoTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ResolvedKind != playback.EffectiveTransition.Kind ||
            Route(playback.ResolvedKind) is not { } route ||
            playback.SourceKind != route.Source || playback.ActionKind != route.Action)
            throw new ArgumentException("Polygon video requires matching authored polygon playback.", nameof(playback));
        return new(SlideShowPolygonClipTransitionPlanner.Build(route.Action, playback.EffectiveTransition));
    }

    public IReadOnlyList<SlideShowMaskPolygon> Sample(double progress, double width, double height) =>
        _geometry.BuildPolygons(width, height, double.IsNaN(progress) ? 0 : progress);
}
