using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowCoverUncoverSplitVideoFrame(
    double IncomingX, double IncomingY, bool ClipOutgoing, IReadOnlyList<SlideShowMaskRect> Clips);

/// <summary>Samples the same incoming translation and slide masks used by slideshow playback.</summary>
public sealed record SlideShowCoverUncoverSplitVideoPlan(
    TransitionKind Kind, SlideShowTransitionPlaybackPlan Playback)
{
    public static SlideShowCoverUncoverSplitVideoPlan FromPlayback(TransitionKind kind, SlideShowTransitionPlaybackPlan playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        var action = kind switch
        {
            TransitionKind.Cover => SlideShowTransitionPlaybackActionKind.Cover,
            TransitionKind.Uncover => SlideShowTransitionPlaybackActionKind.Uncover,
            TransitionKind.Split => SlideShowTransitionPlaybackActionKind.Split,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        if (playback.ActionKind != action || playback.ResolvedKind != kind)
            throw new ArgumentException("Playback does not match the authored transition.", nameof(playback));
        return new(kind, playback);
    }

    public SlideShowCoverUncoverSplitVideoFrame Sample(double progress, double width, double height)
    {
        progress = double.IsNaN(progress) ? 0 : Math.Clamp(progress, 0, 1);
        width = Math.Max(0, width);
        height = Math.Max(0, height);
        return Kind switch
        {
            TransitionKind.Cover => Cover(progress, width, height),
            TransitionKind.Uncover => new(0, 0, true,
                [SlideShowMaskGeometryPlanner.BuildUncoverTransitionRect(width, height, progress,
                    Playback.IncomingOffsetX, Playback.IncomingOffsetY)]),
            TransitionKind.Split => new(0, 0, false,
                SlideShowMaskGeometryPlanner.BuildSplitRects(width, height, progress,
                    Playback.SplitHorizontal, Playback.SplitOut)),
            _ => throw new NotSupportedException($"Unsupported transition {Kind}.")
        };
    }

    private SlideShowCoverUncoverSplitVideoFrame Cover(double progress, double width, double height)
    {
        var eased = progress < 0.5
            ? 4 * progress * progress * progress
            : 1 - Math.Pow(-2 * progress + 2, 3) / 2;
        return new(Playback.IncomingOffsetX * width * (1 - eased),
            Playback.IncomingOffsetY * height * (1 - eased), false, []);
    }
}
