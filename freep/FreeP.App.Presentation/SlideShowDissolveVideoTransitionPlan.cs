using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowDissolveVideoTransitionPlan(int RowCount, int ColumnCount)
{
    public static SlideShowDissolveVideoTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ActionKind != SlideShowTransitionPlaybackActionKind.Dissolve
            || playback.SourceKind != SlideShowTransitionPlaybackKind.Dissolve
            || playback.ResolvedKind != TransitionKind.Dissolve
            || playback.EffectiveTransition.Kind != TransitionKind.Dissolve)
            throw new ArgumentException("Dissolve plan requires authored Dissolve playback.", nameof(playback));

        return new(SlideShowPlaybackPlanner.DissolveRowCount, SlideShowPlaybackPlanner.DissolveColumnCount);
    }

    public IReadOnlyList<SlideShowMaskRect> Sample(double progress, double width, double height) =>
        SlideShowMaskGeometryPlanner.BuildDissolveTransitionRects(
            width, height, RowCount, ColumnCount, double.IsNaN(progress) ? 0 : progress);
}
