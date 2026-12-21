namespace FreeP.App.Compositor;

public sealed record SlideShowPushFrameState(
    double OutgoingOffsetX, double OutgoingOffsetY,
    double IncomingOffsetX, double IncomingOffsetY);

/// <summary>Samples the shared Push/Fly travel using the slideshow's cubic easing.</summary>
public static class SlideShowPushFrameStatePlanner
{
    public static SlideShowPushFrameState Build(
        SlideShowTransitionPlaybackPlan playback, double progress, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(playback);
        if (playback.ActionKind != SlideShowTransitionPlaybackActionKind.Push)
            throw new ArgumentException("Push frame geometry requires a Push playback plan.", nameof(playback));
        progress = double.IsNaN(progress) ? 0 : Math.Clamp(progress, 0, 1);
        var eased = progress < 0.5
            ? 4 * progress * progress * progress
            : 1 - Math.Pow(-2 * progress + 2, 3) / 2;
        var x = playback.IncomingOffsetX * Math.Max(0, width);
        var y = playback.IncomingOffsetY * Math.Max(0, height);
        return new(-x * eased, -y * eased, x * (1 - eased), y * (1 - eased));
    }
}
