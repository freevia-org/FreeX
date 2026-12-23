using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowMediaShapePlan(
    uint ShapeId,
    bool IsVideo,
    LayoutRect Bounds,
    bool HasSource,
    string SourceKind,
    string PlaybackCapabilityNote,
    bool ShowMediaControls,
    bool ShowWhenStopped);

public sealed record SlideShowMediaClickPlan(
    bool IsHandled,
    bool ShouldTogglePlayback,
    SlideShowMediaShapePlan? Media)
{
    public static SlideShowMediaClickPlan NotMedia { get; } = new(false, false, null);
}

public sealed record SlideShowMediaEntryItemPlan(
    SlideShape Shape,
    SlideShowMediaShapePlan Surface,
    PresentationMediaTranscriptTrackDescriptor? CaptionTrack)
{
    public uint ShapeId => Shape.Id;

    public MediaInfo Media => Shape.Media!;
    public SlideShowMediaCaptionSource? CaptionSource { get; init; }
}

// Shape IDs are local to a slide; retained audio keeps its original caption geometry.
public sealed record SlideShowMediaCaptionSource(
    Slide Slide,
    uint ShapeId,
    PresentationMediaTranscriptTrackDescriptor Track);

public sealed record SlideShowMediaSlideEntryPlan(
    IReadOnlyList<SlideShowMediaEntryItemPlan> Items)
{
    public IReadOnlyList<SlideShowMediaShapePlan> Active =>
        Items.Select(item => item.Surface).ToArray();

    public bool HasPlayableSource => Items.Any(item => item.Surface.HasSource);
}

public sealed record SlideShowMediaActiveSlotMonitorPlan(
    PresentationMediaTranscriptTrackDescriptor? CaptionTrack,
    SlideShowMediaPlaybackHandle? Playback);

public sealed record SlideShowMediaPlaybackProjectionPlan(
    PresentationMediaOverlayPlacement Placement,
    bool ShowVisual);

public sealed record SlideShowMediaCaptionProjectionPlan(
    PresentationMediaTranscriptCueDescriptor? Cue,
    PresentationMediaOverlayPlacement? Placement)
{
    public IReadOnlyList<SlideShowMediaCaptionViewPlan> Views { get; init; } = [];
}

public sealed record SlideShowMediaCaptionViewPlan(
    int CueIndex, PresentationMediaTranscriptCueDescriptor Cue, PresentationMediaOverlayPlacement Placement);

/// <summary>Per-playback display offsets, retained until a cue expires or playback seeks.</summary>
public sealed class SlideShowCaptionDisplayState
{
    private PresentationMediaTranscriptTrackDescriptor? _track;
    private TimeSpan? _position;
    private readonly Dictionary<int, (double X, double Y)> _offsets = new();

    public void Reset()
    {
        _track = null;
        _position = null;
        _offsets.Clear();
    }

    internal void Begin(PresentationMediaTranscriptTrackDescriptor? track, TimeSpan? position)
    {
        if (!ReferenceEquals(_track, track) || position is null || (_position is { } previous && position < previous))
            Reset();
        _track = track;
        _position = position;
    }

    internal bool TryRestore(int index, PresentationMediaOverlayPlacement proposed, LayoutRect viewport,
        out PresentationMediaOverlayPlacement restored)
    {
        restored = proposed;
        if (!_offsets.TryGetValue(index, out var offset))
            return false;
        var media = proposed.MediaBounds;
        var box = proposed.CaptionBounds;
        restored = proposed with
        {
            CaptionBounds = box with
            {
                X = Math.Clamp(box.X + offset.X * media.Width, viewport.X, Math.Max(viewport.X, viewport.X + viewport.Width - box.Width)),
                Y = Math.Clamp(box.Y + offset.Y * media.Height, viewport.Y, Math.Max(viewport.Y, viewport.Y + viewport.Height - box.Height))
            }
        };
        return true;
    }

    internal void Complete(IEnumerable<(int Index, PresentationMediaOverlayPlacement Proposed,
        PresentationMediaOverlayPlacement Resolved)> placements)
    {
        _offsets.Clear();
        foreach (var (index, proposed, resolved) in placements)
        {
            var media = proposed.MediaBounds;
            _offsets[index] = ((resolved.CaptionBounds.X - proposed.CaptionBounds.X) / Math.Max(1, media.Width),
                (resolved.CaptionBounds.Y - proposed.CaptionBounds.Y) / Math.Max(1, media.Height));
        }
    }
}

public readonly record struct SlideShowMediaTrimWindow(
    TimeSpan Start,
    TimeSpan End)
{
    public bool IsTrimmed => Start > TimeSpan.Zero || End < TimeSpan.MaxValue;
}

public enum SlideShowMediaEndAction
{
    Stop,
    Rewind,
    Loop,
}

/// <summary>
/// Shared slideshow media hit-testing and source policy. WPF and Avalonia keep
/// native playback optional, but they must agree on hit rectangles and consume
/// media clicks before the normal slideshow advance route.
/// </summary>
public static class SlideShowMediaInteractionPlanner
{
    public const string PlaybackBackendCapabilityNote =
        "LibVLC cross-platform audio/video playback is available when the native runtime is present; poster rendering and media click routing remain available as fallback.";

    public static IReadOnlyList<SlideShowMediaShapePlan> BuildSlidePlan(
        Slide slide,
        double slideDipW,
        double slideDipH,
        double canvasW,
        double canvasH,
        bool showMediaControls = true,
        bool showNarration = true)
    {
        ArgumentNullException.ThrowIfNull(slide);

        return EnumerateEligibleShapes(slide, showNarration)
            .Select(shape => BuildShapePlan(shape, slideDipW, slideDipH, canvasW, canvasH, showMediaControls))
            .ToArray();
    }

    public static SlideShowMediaSlideEntryPlan PlanSlideEntry(
        Slide slide,
        double slideDipW,
        double slideDipH,
        double canvasW,
        double canvasH,
        IReadOnlyList<PresentationMediaTranscriptTrackDescriptor>? captionTracks = null,
        uint? preferredCaptionShapeId = null,
        int? preferredCaptionTrackIndex = null,
        int? captionSlideIndex = null,
        int? preferredCaptionSlideIndex = null,
        bool showMediaControls = true,
        bool showNarration = true)
    {
        ArgumentNullException.ThrowIfNull(slide);

        var items = EnumerateEligibleShapes(slide, showNarration)
            .Select(shape =>
            {
                var track = SelectCaptionTrack(
                    captionTracks,
                    shape.Id,
                    preferredCaptionShapeId,
                    preferredCaptionTrackIndex,
                    captionSlideIndex,
                    preferredCaptionSlideIndex);
                return new SlideShowMediaEntryItemPlan(
                    shape,
                    BuildShapePlan(shape, slideDipW, slideDipH, canvasW, canvasH, showMediaControls),
                    track)
                {
                    CaptionSource = track is not null
                        ? new SlideShowMediaCaptionSource(slide, shape.Id, track)
                        : null
                };
            })
            .ToArray();
        return new SlideShowMediaSlideEntryPlan(items);
    }

    public static bool ShouldRunPeriodicUpdates(
        IEnumerable<SlideShowMediaActiveSlotMonitorPlan> slots,
        SlideShowMediaPlaybackSession playbackSession)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(playbackSession);

        return slots.Any(slot =>
            slot.CaptionTrack is not null
            || slot.Playback is { } playback
            && playbackSession.RequiresPeriodicUpdate(playback));
    }

    public static SlideShowMediaPlaybackProjectionPlan PlanPlaybackProjection(
        LayoutRect authoredBounds,
        PresentationMediaTranscriptTrackDescriptor? captionTrack,
        TimeSpan playbackPosition,
        double canvasWidth,
        double canvasHeight,
        SlideShowMediaPlaybackSnapshot playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        return new(
            PresentationMediaTranscriptPlanner.PlanOverlayPlacement(
                new PresentationMediaOverlayPlacementRequest(
                    authoredBounds,
                    canvasWidth,
                    canvasHeight,
                    playback.UseFullScreen,
                    PresentationMediaTranscriptPlanner.FindActiveCue(captionTrack, playbackPosition),
                    captionTrack?.Regions)),
            playback.ShowVisual);
    }

    public static SlideShowMediaCaptionProjectionPlan PlanCaptionProjection(
        Slide? activeSlide,
        uint shapeId,
        PresentationMediaTranscriptTrackDescriptor? captionTrack,
        TimeSpan? playbackPosition,
        bool useFullScreen,
        double slideWidthDip,
        double slideHeightDip,
        double canvasWidth,
        double canvasHeight,
        SlideShowCaptionDisplayState? displayState = null,
        IReadOnlyList<LayoutRect>? occupiedCaptionBounds = null)
    {
        displayState?.Begin(captionTrack, playbackPosition);
        var active = playbackPosition is { } position
            ? PresentationMediaTranscriptPlanner.FindActiveCues(captionTrack, position)
            : [];
        var cue = active.Count > 0 ? active[0].Cue : null;
        if (activeSlide is null
            || SlideShapeTraversal.FindById(activeSlide, shapeId) is not { Media: not null } shape)
        {
            displayState?.Reset();
            return new(cue, null);
        }

        var bounds = ComputeMediaBounds(
            shape,
            slideWidthDip,
            slideHeightDip,
            canvasWidth,
            canvasHeight);
        var placement = PresentationMediaTranscriptPlanner.PlanOverlayPlacement(
                new PresentationMediaOverlayPlacementRequest(
                    bounds,
                    canvasWidth,
                    canvasHeight,
                    useFullScreen,
                    cue,
                    captionTrack?.Regions));
        var proposedViews = active.Select(item => (item.Index, item.Cue,
            Placement: PresentationMediaTranscriptPlanner.PlanOverlayPlacement(
                new PresentationMediaOverlayPlacementRequest(bounds, canvasWidth, canvasHeight,
                    useFullScreen, item.Cue, captionTrack?.Regions)))).ToArray();
        var views = new Dictionary<int, SlideShowMediaCaptionViewPlan>();
        var viewport = occupiedCaptionBounds is { Count: > 0 }
            ? new LayoutRect(0, 0, Math.Max(1, canvasWidth), Math.Max(1, canvasHeight))
            : placement.MediaBounds;
        var placements = new List<(int Index, PresentationMediaOverlayPlacement Proposed, PresentationMediaOverlayPlacement Resolved)>();
        // Reserve retained positions before placing newly active cues.
        foreach (var item in proposedViews.OrderByDescending(item => displayState is not null &&
                     displayState.TryRestore(item.Index, item.Placement, viewport, out _)))
        {
            var proposed = item.Placement;
            var restored = proposed;
            displayState?.TryRestore(item.Index, proposed, viewport, out restored);
            var localBounds = views.Values.Select(view => view.Placement.CaptionBounds).ToArray();
            var vertical = item.Cue.WritingMode != PresentationMediaTranscriptCueWritingMode.Horizontal;
            var resolved = AvoidCaptionCollisions(restored, localBounds, proposed.MediaBounds, vertical);
            if (occupiedCaptionBounds?.Any(box => CaptionBoundsIntersect(resolved.CaptionBounds, box)) == true)
                resolved = AvoidCaptionCollisions(resolved, occupiedCaptionBounds.Concat(localBounds), viewport, vertical);
            views.Add(item.Index, new(item.Index, item.Cue, resolved));
            placements.Add((item.Index, proposed, resolved));
        }
        displayState?.Complete(placements);
        return new(cue, placement) { Views = proposedViews.Select(item => views[item.Index]).ToArray() };
    }

    // Keep the authored anchor unless it collides. Search along the block axis, preferring
    // the leading direction for horizontal cues. This is a bounded approximation of WebVTT layout.
    private static PresentationMediaOverlayPlacement AvoidCaptionCollisions(
        PresentationMediaOverlayPlacement placement, IEnumerable<LayoutRect> occupied, LayoutRect viewport, bool vertical)
    {
        var boxes = occupied.ToArray();
        var original = placement.CaptionBounds;
        if (!boxes.Any(box => CaptionBoundsIntersect(original, box)))
            return placement;

        var candidates = boxes.SelectMany(box => vertical
            ? new[] { box.X - original.Width, box.X + box.Width }
            : new[] { box.Y - original.Height, box.Y + box.Height })
            .Distinct()
            .OrderBy(value => Math.Abs(value - (vertical ? original.X : original.Y)))
            .ThenBy(value => value);
        foreach (var value in candidates)
        {
            var moved = vertical ? original with { X = value } : original with { Y = value };
            if (moved.X < viewport.X || moved.Y < viewport.Y || moved.X + moved.Width > viewport.X + viewport.Width ||
                moved.Y + moved.Height > viewport.Y + viewport.Height || boxes.Any(box => CaptionBoundsIntersect(moved, box)))
                continue;
            return placement with { CaptionBounds = moved };
        }
        return placement;
    }

    private static bool CaptionBoundsIntersect(LayoutRect a, LayoutRect b) =>
        a.X < b.X + b.Width && a.X + a.Width > b.X && a.Y < b.Y + b.Height && a.Y + a.Height > b.Y;

    public static SlideShowMediaClickPlan PlanClick(
        Slide slide,
        double slideDipW,
        double slideDipH,
        double canvasW,
        double canvasH,
        double canvasX,
        double canvasY,
        bool showMediaControls = true,
        bool showNarration = true,
        Func<uint, SlideShowPointerState>? visibility = null)
    {
        var scale = canvasW > 0 && canvasH > 0 && slideDipW > 0 && slideDipH > 0
            ? Math.Min(canvasW / slideDipW, canvasH / slideDipH) : 1.0;
        var point = new SlideShowPoint((canvasX - (canvasW - slideDipW * scale) / 2) / scale,
            (canvasY - (canvasH - slideDipH * scale) / 2) / scale);
        var hit = SlideShowPointerShapeHitTest.HitTest(slide, point, visibility);
        if (hit is null || hit.HasUncertainVisibility || hit.Shape.Kind != SlideShapeKind.Media ||
            hit.Path.Any(shape => shape.Hyperlink is not null) ||
            SlideShowTriggerHitTestPlanner.HitTest(slide, point, visibility) is not null)
            return SlideShowMediaClickPlan.NotMedia;

        var media = BuildSlidePlan(slide, slideDipW, slideDipH, canvasW, canvasH, showMediaControls, showNarration)
            .FirstOrDefault(item => item.ShapeId == hit.Shape.Id);
        return media is null ? SlideShowMediaClickPlan.NotMedia :
            new SlideShowMediaClickPlan(true, true, media with
            { Bounds = ComputeMediaBounds(hit.Shape, slideDipW, slideDipH, canvasW, canvasH) });
    }

    public static LayoutRect ComputeMediaBounds(
        SlideShape shape,
        double slideDipW,
        double slideDipH,
        double canvasW,
        double canvasH)
    {
        ArgumentNullException.ThrowIfNull(shape);

        var scale = canvasW > 0 && canvasH > 0 && slideDipW > 0 && slideDipH > 0
            ? Math.Min(canvasW / slideDipW, canvasH / slideDipH)
            : 1.0;
        var offsetX = (canvasW - slideDipW * scale) / 2;
        var offsetY = (canvasH - slideDipH * scale) / 2;

        var shapeX = shape.OffsetXEmu / 9525.0;
        var shapeY = shape.OffsetYEmu / 9525.0;
        var shapeW = shape.ExtentCxEmu / 9525.0;
        var shapeH = shape.ExtentCyEmu / 9525.0;

        return new LayoutRect(
            offsetX + shapeX * scale,
            offsetY + shapeY * scale,
            shapeW * scale,
            shapeH * scale);
    }

    /// <summary>
    /// Keeps the host-independent media volume contract in the shared 0-100 range.
    /// Native WPF and LibVLC adapters consume different representations of this value.
    /// </summary>
    public static int NormalizeVolumePercent(int volume) => Math.Clamp(volume, 0, 100);

    /// <summary>
    /// Resolves PowerPoint's trim-from-start/trim-from-end values against the
    /// duration reported by the active playback engine. Unknown durations keep
    /// the start trim (which can be applied before playback) and leave the end
    /// open until the engine reports a duration.
    /// </summary>
    public static SlideShowMediaTrimWindow ResolveTrimWindow(
        MediaInfo media,
        TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(media);

        var start = PositiveMilliseconds(media.TrimStartMilliseconds);
        if (duration <= TimeSpan.Zero)
            return new SlideShowMediaTrimWindow(start, TimeSpan.MaxValue);

        if (start > duration)
            start = duration;

        var endTrim = PositiveMilliseconds(media.TrimEndMilliseconds);
        var end = duration - endTrim;
        if (end < start)
            end = start;

        return new SlideShowMediaTrimWindow(start, end);
    }

    public static bool IsAtOrPastTrimEnd(
        MediaInfo media,
        TimeSpan position,
        TimeSpan duration)
    {
        var window = ResolveTrimWindow(media, duration);
        return window.End != TimeSpan.MaxValue && position >= window.End;
    }

    public static TimeSpan ClampToTrimStart(MediaInfo media, TimeSpan position)
    {
        ArgumentNullException.ThrowIfNull(media);
        var start = PositiveMilliseconds(media.TrimStartMilliseconds);
        return position < start ? start : position;
    }

    public static SlideShowMediaEndAction ResolveEndAction(MediaInfo media)
    {
        ArgumentNullException.ThrowIfNull(media);
        return media.Loop
            ? SlideShowMediaEndAction.Loop
            : media.RewindAfterPlaying
                ? SlideShowMediaEndAction.Rewind
                : SlideShowMediaEndAction.Stop;
    }

    /// <summary>
    /// Resolves a named media bookmark to a seek position while respecting the
    /// active trim window. Bookmark names are user-facing labels, so lookup is
    /// trimmed and case-insensitive; duplicate names resolve to the first entry.
    /// </summary>
    public static bool TryResolveMediaBookmarkPosition(
        MediaInfo media,
        string bookmarkName,
        TimeSpan duration,
        out TimeSpan position)
    {
        ArgumentNullException.ThrowIfNull(media);
        position = TimeSpan.Zero;
        var normalizedName = bookmarkName?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedName))
            return false;

        var bookmark = media.Bookmarks.FirstOrDefault(candidate =>
            string.Equals(candidate.Name?.Trim(), normalizedName, StringComparison.OrdinalIgnoreCase));
        if (bookmark is null || !double.IsFinite(bookmark.TimeMilliseconds) || bookmark.TimeMilliseconds < 0)
            return false;

        position = TimeSpan.FromMilliseconds(
            Math.Min(bookmark.TimeMilliseconds, TimeSpan.MaxValue.TotalMilliseconds));
        var window = ResolveTrimWindow(media, duration);
        if (position < window.Start)
            position = window.Start;
        else if (window.End != TimeSpan.MaxValue && position > window.End)
            position = window.End;
        return true;
    }

    /// <summary>
    /// Computes the current playback volume after applying authored fade-in and
    /// fade-out durations. The returned value remains in the shared 0-100 range.
    /// </summary>
    public static int ComputeEffectiveVolumePercent(
        MediaInfo media,
        int baseVolumePercent,
        TimeSpan position,
        TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(media);

        var baseVolume = NormalizeVolumePercent(baseVolumePercent);
        var fadeIn = PositiveMilliseconds(media.FadeInMilliseconds);
        var fadeOut = PositiveMilliseconds(media.FadeOutMilliseconds);
        if (fadeIn == TimeSpan.Zero && fadeOut == TimeSpan.Zero)
            return baseVolume;

        var window = ResolveTrimWindow(media, duration);
        var factor = 1d;
        if (fadeIn > TimeSpan.Zero)
        {
            var elapsed = position - window.Start;
            factor = Math.Min(factor, elapsed <= TimeSpan.Zero
                ? 0d
                : Math.Clamp(elapsed.TotalMilliseconds / fadeIn.TotalMilliseconds, 0d, 1d));
        }

        if (fadeOut > TimeSpan.Zero && window.End != TimeSpan.MaxValue)
        {
            var remaining = window.End - position;
            factor = Math.Min(factor, remaining <= TimeSpan.Zero
                ? 0d
                : Math.Clamp(remaining.TotalMilliseconds / fadeOut.TotalMilliseconds, 0d, 1d));
        }

        return (int)Math.Round(baseVolume * factor, MidpointRounding.AwayFromZero);
    }

    private static TimeSpan PositiveMilliseconds(double value) =>
        value > 0 && double.IsFinite(value)
            ? TimeSpan.FromMilliseconds(Math.Min(value, TimeSpan.MaxValue.TotalMilliseconds))
            : TimeSpan.Zero;

    private static SlideShowMediaShapePlan BuildShapePlan(
        SlideShape shape,
        double slideDipW,
        double slideDipH,
        double canvasW,
        double canvasH,
        bool showMediaControls)
    {
        var media = shape.Media!;
        var hasEmbeddedSource = media.Bytes is { Length: > 0 };
        var hasLinkedSource = Uri.TryCreate(media.LinkUrl, UriKind.Absolute, out var link) &&
            link.Scheme is "http" or "https";

        return new SlideShowMediaShapePlan(
            shape.Id,
            media.IsVideo,
            ComputeMediaBounds(shape, slideDipW, slideDipH, canvasW, canvasH),
            hasEmbeddedSource || hasLinkedSource,
            hasEmbeddedSource ? "embedded" : hasLinkedSource ? "http-link" : "missing",
            PlaybackBackendCapabilityNote,
            showMediaControls,
            media.ShowWhenStopped);
    }

    private static PresentationMediaTranscriptTrackDescriptor? SelectCaptionTrack(
        IReadOnlyList<PresentationMediaTranscriptTrackDescriptor>? captionTracks,
        uint shapeId,
        uint? preferredCaptionShapeId,
        int? preferredCaptionTrackIndex,
        int? captionSlideIndex,
        int? preferredCaptionSlideIndex) =>
        captionSlideIndex is int currentSlideIndex
            ? PresentationMediaTranscriptPlanner.SelectPlaybackTrack(
                captionTracks,
                currentSlideIndex,
                shapeId,
                preferredCaptionSlideIndex,
                preferredCaptionShapeId == shapeId ? preferredCaptionTrackIndex : null)
            : PresentationMediaTranscriptPlanner.SelectPlaybackTrack(
                captionTracks,
                shapeId,
                preferredCaptionShapeId == shapeId ? preferredCaptionTrackIndex : null);

    private static IEnumerable<SlideShape> EnumerateEligibleShapes(
        Slide slide,
        bool showNarration) =>
        SlideShapeTraversal.EnumerateDepthFirst(slide).Where(shape =>
            shape.Kind == SlideShapeKind.Media
            && shape.Media is not null
            && (showNarration || shape.Media.IsVideo));
}
