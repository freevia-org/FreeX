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
    public SlideShowDissolveVideoTransitionPlan? DissolvePlan { get; init; }
    public SlideShowZoomVideoTransitionPlan? ZoomPlan { get; init; }
    public SlideShowPanVideoTransitionPlan? PanPlan { get; init; }
    public SlideShowGalleryVideoTransitionPlan? GalleryPlan { get; init; }
    public SlideShowRandomBarVideoTransitionPlan? RandomBarPlan { get; init; }
    public SlideShowWheelVideoTransitionPlan? WheelPlan { get; init; }
    public SlideShowBlindsVideoTransitionPlan? BlindsPlan { get; init; }
    public SlideShowCombTransitionPlan? CombPlan { get; init; }
    public SlideShowStripsTransitionPlan? StripsPlan { get; init; }
    public SlideShowCoverUncoverSplitVideoPlan? CoverUncoverSplitPlan { get; init; }
    public SlideShowPageCurlSingleVideoTransitionPlan? PageCurlSinglePlan { get; init; }
    public SlideShowPageCurlDoubleVideoTransitionPlan? PageCurlDoublePlan { get; init; }
    public SlideShowSweptMaskVideoTransitionPlan? SweptMaskPlan { get; init; }
    public SlideShowPolygonClipVideoTransitionPlan? PolygonClipPlan { get; init; }

    public static PresentationVideoTransitionFrame Create(SlideTransition transition, SlideShowTransitionPlaybackPlan playback) =>
        new(transition.Kind, 0, playback)
        {
            FadeThroughBlack = transition.FadeThroughBlack,
            SweptMaskPlan = transition.Kind is TransitionKind.Wind or TransitionKind.Warp or TransitionKind.Vortex
                ? SlideShowSweptMaskVideoTransitionPlan.FromPlayback(playback) : null,
            PolygonClipPlan = SlideShowPolygonClipVideoTransitionPlan.Supports(transition.Kind)
                ? SlideShowPolygonClipVideoTransitionPlan.FromPlayback(playback) : null,
            DissolvePlan = transition.Kind == TransitionKind.Dissolve ? SlideShowDissolveVideoTransitionPlan.FromPlayback(playback) : null,
            ZoomPlan = transition.Kind == TransitionKind.Zoom ? SlideShowZoomVideoTransitionPlan.FromPlayback(playback) : null,
            PanPlan = transition.Kind == TransitionKind.Pan ? SlideShowPanVideoTransitionPlan.FromPlayback(playback) : null,
            GalleryPlan = transition.Kind == TransitionKind.Gallery ? SlideShowGalleryVideoTransitionPlan.FromPlayback(playback) : null,
            RandomBarPlan = transition.Kind == TransitionKind.RandomBar
                ? SlideShowRandomBarVideoTransitionPlan.FromPlayback(playback) : null,
            WheelPlan = transition.Kind is TransitionKind.Wheel or TransitionKind.WheelReverse
                ? SlideShowWheelVideoTransitionPlan.FromPlayback(playback) : null,
            BlindsPlan = transition.Kind == TransitionKind.Blinds ? SlideShowBlindsVideoTransitionPlan.FromPlayback(playback) : null,
            CombPlan = transition.Kind == TransitionKind.Comb ? SlideShowCombTransitionPlan.FromPlayback(playback) : null,
            StripsPlan = transition.Kind == TransitionKind.Strips ? SlideShowStripsTransitionPlan.FromPlayback(playback) : null,
            CoverUncoverSplitPlan = transition.Kind is TransitionKind.Cover or TransitionKind.Uncover or TransitionKind.Split
                ? SlideShowCoverUncoverSplitVideoPlan.FromPlayback(transition.Kind, playback) : null,
            PageCurlSinglePlan = transition.Kind == TransitionKind.PageCurlSingle
                ? SlideShowPageCurlSingleVideoTransitionPlan.FromPlayback(playback) : null,
            PageCurlDoublePlan = transition.Kind == TransitionKind.PageCurlDouble
                ? SlideShowPageCurlDoubleVideoTransitionPlan.FromPlayback(playback) : null
        };

    public IReadOnlyList<SlideShowMaskPolygon> SampleOutgoingPage(double width, double height) => Kind switch
    {
        TransitionKind.PageCurlSingle => (PageCurlSinglePlan ?? throw new InvalidDataException("Missing PageCurlSingle plan."))
            .Sample(Progress, width, height),
        TransitionKind.PageCurlDouble => (PageCurlDoublePlan ?? throw new InvalidDataException("Missing PageCurlDouble plan."))
            .Sample(Progress, width, height),
        _ => throw new NotSupportedException($"Not a Page Curl transition: {Kind}.")
    };

    public IReadOnlyList<SlideShowMaskPolygon> SampleIncomingSweptMask(double width, double height) =>
        Kind is TransitionKind.Wind or TransitionKind.Warp or TransitionKind.Vortex
            ? (SweptMaskPlan ?? throw new InvalidDataException("Missing swept mask plan.")).Sample(Progress, width, height)
            : throw new NotSupportedException($"Not a swept mask transition: {Kind}.");

    public IReadOnlyList<SlideShowMaskPolygon> SampleIncomingPolygonClip(double width, double height) =>
        (PolygonClipPlan ?? throw new InvalidDataException("Missing polygon clip plan.")).Sample(Progress, width, height);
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
        var fillsSegment = transitionTicks == duration.Ticks;
        if (fillsSegment)
        {
            // Reserve a final incoming still even when the transition fills the segment.
            count = (int)Math.Min(count, duration.Ticks - 1);
            if (count < 1)
                return [new(TimeSpan.Zero, duration, null)];
        }
        var sampledTicks = fillsSegment
            ? duration.Ticks - Math.Max(1, duration.Ticks / (count + 1))
            : transitionTicks;
        var samples = new List<PresentationVideoTimelineSample>(count + 1);
        for (var i = 0; i < count; i++)
        {
            var start = sampledTicks / count * i + sampledTicks % count * i / count;
            var end = sampledTicks / count * (i + 1) + sampledTicks % count * (i + 1) / count;
            var progress = transition!.Kind == TransitionKind.Dissolve
                ? count == 1 ? 0.5 : start / (double)transitionTicks
                : transition.Kind is TransitionKind.PageCurlSingle or TransitionKind.PageCurlDouble && count > 2
                    ? i / (double)(count - 1) : (i + 0.5) / count;
            samples.Add(new(TimeSpan.FromTicks(start), TimeSpan.FromTicks(end - start), progress));
        }

        if (sampledTicks < duration.Ticks)
            samples.Add(new(TimeSpan.FromTicks(sampledTicks), TimeSpan.FromTicks(duration.Ticks - sampledTicks), null));
        return samples;
    }

    public static bool Supports(TransitionKind? kind) =>
        kind is TransitionKind.Fade or TransitionKind.Dissolve or TransitionKind.Wipe or TransitionKind.Push or TransitionKind.Fly
            or TransitionKind.Cover or TransitionKind.Uncover or TransitionKind.Split
            or TransitionKind.Comb or TransitionKind.Strips or TransitionKind.Blinds or TransitionKind.RandomBar
            or TransitionKind.Wheel or TransitionKind.WheelReverse or TransitionKind.Zoom or TransitionKind.Pan or TransitionKind.Gallery
            or TransitionKind.PageCurlSingle or TransitionKind.PageCurlDouble
            or TransitionKind.Wind or TransitionKind.Warp or TransitionKind.Vortex or TransitionKind.Morph
            || kind is { } value && SlideShowPolygonClipVideoTransitionPlan.Supports(value);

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
