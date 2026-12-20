using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record PresentationVideoTimelineSample(
    TimeSpan Offset,
    TimeSpan Duration,
    double? FadeProgress);

/// <summary>
/// Plans bounded still-image clips within a storyboard segment. The transition
/// occupies the beginning of the incoming segment, not additional video time.
/// </summary>
public static class PresentationVideoFrameTimeline
{
    public const int SamplesPerSecond = 8;
    public const int MaxFadeSamplesPerSegment = 12;
    public const int MaxExtraSamplesPerPackage = 120;

    public static IReadOnlyList<PresentationVideoTimelineSample> Plan(
        SlideTransition? transition, TimeSpan duration, int extraSampleBudget)
    {
        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));

        var transitionTicks = transition?.Kind == TransitionKind.Fade
            ? Math.Min(duration.Ticks, Math.Max(0, (long)transition.DurationMs) * TimeSpan.TicksPerMillisecond)
            : 0;
        if (transitionTicks <= 0 || extraSampleBudget < 1)
            return [new(TimeSpan.Zero, duration, null)];

        var count = (int)Math.Min(MaxFadeSamplesPerSegment,
            Math.Ceiling(transitionTicks / (double)TimeSpan.TicksPerSecond * SamplesPerSecond));
        // A fade sample plus the final still is required; each fade sample
        // consumes one extra clip relative to the original static segment.
        count = Math.Min(count, extraSampleBudget);
        var samples = new List<PresentationVideoTimelineSample>(count + 1);
        for (var i = 0; i < count; i++)
        {
            var start = transitionTicks * i / count;
            var end = transitionTicks * (i + 1) / count;
            samples.Add(new(TimeSpan.FromTicks(start), TimeSpan.FromTicks(end - start), (i + 0.5) / count));
        }

        if (transitionTicks < duration.Ticks)
            samples.Add(new(TimeSpan.FromTicks(transitionTicks), TimeSpan.FromTicks(duration.Ticks - transitionTicks), null));
        return samples;
    }
}
