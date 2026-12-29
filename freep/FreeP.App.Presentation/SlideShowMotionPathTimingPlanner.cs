namespace FreeP.App.Compositor;

/// <summary>Maps a motion path's distance samples to the time of a playback pass.</summary>
public static class SlideShowMotionPathTimingPlanner
{
    public static IReadOnlyList<SlideShowMotionPathKeyFrame> Build(
        SlideShowShapeAnimationPlaybackPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var frames = plan.MotionKeyFrames;
        if (frames.Count == 0)
            return Array.Empty<SlideShowMotionPathKeyFrame>();

        var limit = Math.Clamp(plan.PassProgressLimit, 0, 1);
        if (limit == 1 && (plan.Acceleration ?? 0) <= 0 && (plan.Deceleration ?? 0) <= 0)
            return frames;

        // Native storyboards interpolate linearly between these time samples, just as
        // the timer renderer does. Keep both endpoints even for a zero-length pass.
        const int timeSteps = 60;
        return Enumerable.Range(0, timeSteps + 1)
            .Select(index =>
            {
                var time = index / (double)timeSteps;
                var distance = SlideShowPlaybackPlanner.ApplyTimingEasing(
                    time * limit, plan.Acceleration, plan.Deceleration);
                var (x, y) = Sample(frames, distance);
                return new SlideShowMotionPathKeyFrame(time, x, y);
            })
            .ToArray();
    }

    public static (double X, double Y) Sample(
        IReadOnlyList<SlideShowMotionPathKeyFrame> frames,
        double progress)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count == 0)
            throw new ArgumentException("A motion path needs at least one frame.", nameof(frames));

        progress = Math.Clamp(progress, 0, 1);
        var previous = frames[0];
        if (progress <= previous.Progress)
            return (previous.OffsetXFactor, previous.OffsetYFactor);

        for (var index = 1; index < frames.Count; index++)
        {
            var current = frames[index];
            if (progress > current.Progress)
            {
                previous = current;
                continue;
            }

            var span = current.Progress - previous.Progress;
            var fraction = span <= 0 ? 1 : (progress - previous.Progress) / span;
            return (
                previous.OffsetXFactor + (current.OffsetXFactor - previous.OffsetXFactor) * fraction,
                previous.OffsetYFactor + (current.OffsetYFactor - previous.OffsetYFactor) * fraction);
        }

        return (previous.OffsetXFactor, previous.OffsetYFactor);
    }
}
