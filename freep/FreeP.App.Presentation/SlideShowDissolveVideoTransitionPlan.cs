using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Shared discrete slide-transition clock, sampled at the beginning of each step.</summary>
public static class SlideShowDissolveTransitionTiming
{
    public const int StepCount = 30;

    public static double MaskProgress(double elapsedProgress)
    {
        var t = double.IsNaN(elapsedProgress) ? 0 : Math.Clamp(elapsedProgress, 0, 1);
        // The tolerance keeps exact keyframe boundaries stable after floating-point division.
        t = Math.Min(StepCount, Math.Floor(t * StepCount + 1e-9)) / StepCount;
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(2 - 2 * t, 3) / 2;
    }
}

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
            width, height, RowCount, ColumnCount, SlideShowDissolveTransitionTiming.MaskProgress(progress));
}
