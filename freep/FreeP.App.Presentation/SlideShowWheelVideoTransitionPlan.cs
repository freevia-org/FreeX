using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowWheelVideoTransitionPlan(int SpokeCount, bool Reverse)
{
    public static SlideShowWheelVideoTransitionPlan FromPlayback(SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ActionKind != SlideShowTransitionPlaybackActionKind.Wheel
            || playback.SourceKind != SlideShowTransitionPlaybackKind.Wheel
            || playback.ResolvedKind is not (TransitionKind.Wheel or TransitionKind.WheelReverse)
            || playback.EffectiveTransition.Kind != playback.ResolvedKind)
            throw new ArgumentException("Wheel plan requires authored Wheel playback.", nameof(playback));

        return new(playback.WheelSpokeCount, playback.WheelReverse);
    }

    public SlideShowMaskSweepPlan Sample(double progress, double width, double height) =>
        SlideShowMaskGeometryPlanner.BuildWheel(width, height,
            double.IsNaN(progress) ? 0 : progress, SpokeCount, clockwise: !Reverse);
}
