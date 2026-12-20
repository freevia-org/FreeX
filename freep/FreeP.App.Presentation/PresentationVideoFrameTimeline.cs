using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record PresentationVideoTimelineSample(
    TimeSpan Offset,
    TimeSpan Duration,
    double? TransitionProgress);

public sealed record PresentationVideoTransitionFrame(
    TransitionKind Kind, double Progress, SlideShowTransitionPlaybackPlan Playback)
{
    public bool FadeThroughBlack { get; init; }
}

public delegate byte[] PresentationVideoTransitionComposer(
    byte[] outgoing, byte[] incoming, PresentationVideoTransitionFrame frame);

public interface IPresentationVideoTransitionRenderer : IDisposable
{
    byte[] Render(byte[] outgoing, byte[] incoming, PresentationVideoTransitionFrame frame);
}

/// <summary>
/// Plans bounded still-image clips within a storyboard segment. The transition
/// occupies the beginning of the incoming segment, not additional video time.
/// </summary>
public static class PresentationVideoFrameTimeline
{
    public const int SamplesPerSecond = 8;
    public const int MaxTransitionSamplesPerSegment = 12;
    public const int MaxExtraSamplesPerPackage = 120;

    public static IReadOnlyList<PresentationVideoTimelineSample> Plan(
        SlideTransition? transition, TimeSpan duration, int extraSampleBudget)
    {
        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));

        var transitionTicks = Supports(transition?.Kind)
            ? Math.Min(duration.Ticks, Math.Max(0, (long)transition!.DurationMs) * TimeSpan.TicksPerMillisecond)
            : 0;
        if (transitionTicks <= 0 || extraSampleBudget < 1)
            return [new(TimeSpan.Zero, duration, null)];

        var count = (int)Math.Min(MaxTransitionSamplesPerSegment,
            Math.Ceiling(transitionTicks / (double)TimeSpan.TicksPerSecond * SamplesPerSecond));
        // A transition sample plus the final still is required; each sample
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

    public static bool Supports(TransitionKind? kind) =>
        kind is TransitionKind.Fade or TransitionKind.Wipe or TransitionKind.Push or TransitionKind.Fly;

    /// <summary>Distributes samples round-robin so early slides cannot consume the entire budget.</summary>
    public static int[] AllocateBudget(IReadOnlyList<int> requested, int budget)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentOutOfRangeException.ThrowIfNegative(budget);
        var allocated = new int[requested.Count];
        while (budget > 0)
        {
            var changed = false;
            for (var i = 0; i < requested.Count && budget > 0; i++)
            {
                if (allocated[i] >= requested[i]) continue;
                allocated[i]++;
                budget--;
                changed = true;
            }
            if (!changed) break;
        }
        return allocated;
    }
}
