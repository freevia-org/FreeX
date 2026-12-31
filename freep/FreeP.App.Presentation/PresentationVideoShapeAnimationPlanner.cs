using FreeP.Core.Model;
using Free.Shared.Drawing;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace FreeP.App.Compositor;

/// <summary>One shape's state in slide coordinates (DIPs); scale and rotation are about the shape center.</summary>
public sealed record PresentationVideoShapeAnimationState(
    uint ShapeId, double Opacity, double TranslateXDip, double TranslateYDip, double ScaleX, double ScaleY)
{
    public double RotationDegrees { get; init; }
    public IReadOnlyList<PresentationVideoCharacterState> CharacterRanges { get; init; } = [];
    public IReadOnlyList<PresentationVideoParagraphRangeState> ParagraphRanges { get; init; } = [];
}

public sealed record PresentationVideoCharacterState(uint Start, uint End, double Opacity);

public sealed record PresentationVideoShapeAnimationDiagnostic(uint? ShapeId, string Reason);

/// <summary>
/// Bounded, renderer-neutral main-sequence plan. Times are relative to the start of the
/// slide's animation window, not the preceding slide transition. Click steps advance
/// automatically after all their entries finish. Interactive shape triggers are unsupported.
/// Sample offsets are point evaluations; the caller owns clip durations and transition overlap.
/// </summary>
public sealed class PresentationVideoShapeAnimationPlan
{
    internal sealed record Track(SlideShowShapeAnimationPlaybackPlan Playback, long StartMs, long EndMs);
    private readonly IReadOnlyList<Track> _tracks;
    private readonly double _width;
    private readonly double _height;

    internal PresentationVideoShapeAnimationPlan(
        int durationMs, double width, double height, IReadOnlyList<Track> tracks,
        IReadOnlyList<int> offsets, IReadOnlyList<PresentationVideoShapeAnimationDiagnostic> diagnostics)
    {
        DurationMs = durationMs;
        _width = width;
        _height = height;
        _tracks = tracks;
        SampleOffsetsMs = offsets;
        Diagnostics = diagnostics;
    }

    public int DurationMs { get; }
    public IReadOnlyList<int> SampleOffsetsMs { get; }
    public IReadOnlyList<PresentationVideoShapeAnimationDiagnostic> Diagnostics { get; }
    public bool CanRender => Diagnostics.Count == 0;

    /// <summary>Includes initial visibility for shapes whose entrance has not started yet.</summary>
    public IReadOnlyList<PresentationVideoShapeAnimationState> SampleAt(int elapsedMs)
    {
        if (!CanRender)
            throw new InvalidOperationException("The animation plan contains unsupported behavior.");
        if (elapsedMs < 0 || elapsedMs > DurationMs)
            throw new ArgumentOutOfRangeException(nameof(elapsedMs));

        var result = new List<PresentationVideoShapeAnimationState>();
        foreach (var group in _tracks.GroupBy(track => track.Playback.Animation.ShapeId))
        {
            var scale = group.FirstOrDefault(track => track.Playback.EffectKind is
                SlideShowShapeAnimationEffectKind.Pulse or SlideShowShapeAnimationEffectKind.GrowShrink);
            if (scale is not null)
            {
                var frame = Sample(scale, elapsedMs);
                var visibilityTrack = group.Where(track => track.Playback.Animation.Kind is AnimationKind.Entrance or AnimationKind.Exit)
                    .OrderBy(track => track.StartMs).ToArray();
                var opacity = visibilityTrack.Length == 0 ? 1 : SampleVisibility(visibilityTrack, elapsedMs);
                result.Add(new(group.Key, opacity, 0, 0, frame.ScaleX, frame.ScaleY));
                continue;
            }
            var spin = group.FirstOrDefault(track => track.Playback.Animation.Kind == AnimationKind.Emphasis);
            double rotation = spin is null ? 0 : Sample(spin, elapsedMs).RotationDegrees;
            var paragraphs = group.Where(track => track.Playback.Animation.ParagraphRangeStart.HasValue)
                .GroupBy(track => (track.Playback.Animation.ParagraphRangeStart!.Value, track.Playback.Animation.ParagraphRangeEnd!.Value))
                .OrderBy(range => range.Key.Item1).ToArray();
            if (paragraphs.Length > 0)
            {
                result.Add(new(group.Key, 1, 0, 0, 1, 1)
                {
                    RotationDegrees = rotation,
                    ParagraphRanges = paragraphs.Select(range => new PresentationVideoParagraphRangeState(
                        range.Key.Item1, range.Key.Item2, SampleVisibility(range, elapsedMs))).ToArray()
                });
                continue;
            }
            var ranges = group.Where(track => track.Playback.Animation.HasCharacterRange)
                .GroupBy(track => (track.Playback.Animation.CharacterRangeStart!.Value, track.Playback.Animation.CharacterRangeEnd!.Value))
                .OrderBy(range => range.Key.Item1).ToArray();
            if (ranges.Length > 0)
            {
                result.Add(new(group.Key, 1, 0, 0, 1, 1)
                {
                    RotationDegrees = rotation,
                    CharacterRanges = ranges.Select(range => new PresentationVideoCharacterState(
                        range.Key.Item1, range.Key.Item2, SampleVisibility(range, elapsedMs))).ToArray()
                });
                continue;
            }
            var visibility = group.Where(track => track.Playback.Animation.Kind is not (AnimationKind.Motion or AnimationKind.Emphasis))
                .OrderBy(track => track.StartMs).ToArray();
            var motion = group.FirstOrDefault(track => track.Playback.Animation.Kind == AnimationKind.Motion);
            var visibleTrack = visibility.LastOrDefault(track => track.StartMs <= elapsedMs)
                ?? visibility.FirstOrDefault();
            var visual = visibleTrack is null ? null : Sample(visibleTrack, elapsedMs);
            var transform = motion is not null && elapsedMs >= motion.StartMs ? Sample(motion, elapsedMs) : visual;
            result.Add(new(group.Key, visual?.Opacity ?? 1,
                transform?.TranslateXDip ?? 0, transform?.TranslateYDip ?? 0,
                transform?.ScaleX ?? 1, transform?.ScaleY ?? 1) { RotationDegrees = rotation });
        }
        return result;
    }

    private double SampleVisibility(IEnumerable<Track> tracks, int elapsedMs)
    {
        var ordered = tracks.OrderBy(track => track.StartMs).ToArray();
        var track = ordered.LastOrDefault(track => track.StartMs <= elapsedMs) ?? ordered[0];
        return Sample(track, elapsedMs).Opacity;
    }

    private SlideShowShapeAnimationVisualFramePlan Sample(Track track, int elapsedMs)
    {
        // The slideshow evaluator takes an elapsed time relative to its click step.
        // Shift the track to zero while retaining a distinct before-start state.
        int local = elapsedMs < track.StartMs ? 0 : (int)Math.Min(int.MaxValue, elapsedMs - track.StartMs);
        var playback = track.Playback with { DelayMs = elapsedMs < track.StartMs ? 1 : 0 };
        return SlideShowPlaybackFramePlanner.PlanFrame(playback, local, _width, _height);
    }
}

public static class PresentationVideoShapeAnimationPlanner
{
    public const int MaxSamples = 120;
    private const int TargetIntervalMs = 125;

    /// <summary>
    /// Supports whole top-level shapes and nonoverlapping paragraph/character-range Appear/Fade
    /// entrances and exits. Whole shapes also support FlyIn, Zoom and one motion path.
    /// One whole-shape Spin can compose with visibility (including Zoom), translation or text fades.
    /// Whole-shape Pulse and Grow/Shrink use the shared slideshow scale trajectory and can
    /// compose with whole-shape Appear/Fade visibility tracks.
    /// Unsupported or ambiguous tracks invalidate the entire plan rather than silently
    /// exporting a static or partially animated slide.
    /// </summary>
    public static PresentationVideoShapeAnimationPlan Plan(
        Slide slide, int durationMs, double slideWidthDip, double slideHeightDip, int sampleBudget, Presentation? presentation = null)
    {
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationMs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleBudget);
        if (!double.IsFinite(slideWidthDip) || slideWidthDip <= 0 ||
            !double.IsFinite(slideHeightDip) || slideHeightDip <= 0)
            throw new ArgumentOutOfRangeException(nameof(slideWidthDip), "Slide dimensions must be finite and positive.");

        var diagnostics = new List<PresentationVideoShapeAnimationDiagnostic>();
        var tracks = new List<PresentationVideoShapeAnimationPlan.Track>();
        var shapes = slide.Shapes.GroupBy(shape => shape.Id).ToDictionary(group => group.Key, group => group.ToArray());
        var textOps = presentation is not null && slide.Animations.Any(a => a.HasCharacterRange || a.ParagraphRangeStart.HasValue || a.ParagraphRangeEnd.HasValue)
            ? SlideCompositor.Compose(presentation, slide, includeBackground: false, includeTemplateShapes: false)
                .OfType<DrawOp.Shape>().Where(op => op.ShapeId != 0).GroupBy(op => op.ShapeId)
                .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single())
            : null;
        foreach (var animation in slide.Animations)
        {
            string? reason = animation.TriggerShapeId is not null ? "Interactive shape triggers require an input policy."
                : animation.HasUnsupportedTextTarget ||
                  animation.ParagraphRangeStart.HasValue != animation.ParagraphRangeEnd.HasValue
                    ? "Malformed text target is not supported."
                : animation.RawPresetClass is not null ? "Unmodeled authored preset."
                : animation.PreservedIterationXml is not null ||
                  (animation.BehaviorAutoReverse is { } flags &&
                   flags.Any(flag => flag.Enabled) && flags.Any(flag => !flag.Enabled))
                    ? "Text iteration or mixed behavior timing is not supported."
                : animation.ShapeId == 0 || !shapes.TryGetValue(animation.ShapeId, out var matches) || matches.Length != 1
                    ? "Target must be a unique top-level shape."
                : animation.ParagraphRangeStart is uint paragraphStart &&
                    (!IsValidParagraphTarget(matches![0], paragraphStart, animation.ParagraphRangeEnd!.Value, textOps))
                    ? "Paragraph target or text layout is invalid or unsupported."
                : animation.ParagraphRangeStart.HasValue &&
                    (animation.Kind is not (AnimationKind.Entrance or AnimationKind.Exit) ||
                     animation.Preset is not (AnimationPreset.Appear or AnimationPreset.Fade))
                    ? "Only paragraph-range Appear and Fade entrances/exits are supported."
                : animation.HasCharacterRange && (matches![0].Kind != SlideShapeKind.AutoShape ||
                    matches[0].IsHidden || matches[0].RotationDeg != 0 || matches[0].FlipH || matches[0].FlipV ||
                    !Scene3dProjectionPlanner.Plan(new(0, 0, 1, 1), matches[0].Effects?.Scene3d?.CameraPreset).IsIdentity ||
                    matches[0].TextBody is not { ColumnCount: 1, VerticalType: TextVerticalType.Horizontal, WarpPreset: null } ||
                    (textOps is not null && (!textOps.TryGetValue(animation.ShapeId, out var op) ||
                        !SlideShowCharacterRangeGeometry.CanMeasure(op, matches[0]) ||
                        !op.Text!.Paragraphs.All(p => TextLayoutPlanner.PlanParagraphRenderRoute(p, op.Text) == TextParagraphRenderRoute.Plain))) ||
                    !IsValidCharacterTarget(matches[0], animation.CharacterRangeStart!.Value, animation.CharacterRangeEnd!.Value))
                    ? "Character target or text layout is invalid or unsupported."
                : animation.HasCharacterRange && (animation.Kind is not (AnimationKind.Entrance or AnimationKind.Exit) ||
                    animation.Preset is not (AnimationPreset.Appear or AnimationPreset.Fade))
                    ? "Only character-range Appear and Fade entrances/exits are supported."
                : matches![0] is { } target &&
                  (target.IsHidden || target.Kind is not (SlideShapeKind.AutoShape or SlideShapeKind.Connector
                      or SlideShapeKind.Picture or SlideShapeKind.Table or SlideShapeKind.Chart))
                    ? "Hidden, grouped or composite targets cannot be sampled as a single draw operation."
                : animation.Kind == AnimationKind.Motion
                    ? !IsValidPath(animation.Motion) ? "Motion path is missing or unsupported." : null
                : animation.Kind == AnimationKind.Emphasis && animation.Preset == AnimationPreset.Spin
                    ? !IsRepresentableSpin(animation) ? "Native Spin rotation or timing cannot be represented by its preset option." : null
                : animation.Kind == AnimationKind.Emphasis && animation.Preset == AnimationPreset.Pulse
                    ? animation.ParagraphRangeStart.HasValue || animation.HasCharacterRange
                        ? "Text-range Pulse is not supported." : null
                : animation.Kind == AnimationKind.Emphasis && animation.Preset is AnimationPreset.Grow or AnimationPreset.Shrink
                    ? animation.ParagraphRangeStart.HasValue || animation.HasCharacterRange ||
                      SlideShowPlaybackPlanner.PlanShapeAnimation(animation, 0).EffectKind != SlideShowShapeAnimationEffectKind.GrowShrink
                        ? "Text-targeted Grow/Shrink is not supported." : null
                : animation.Kind is not (AnimationKind.Entrance or AnimationKind.Exit)
                    ? "Only entrance, exit, motion and standalone Spin are supported."
                : animation.Preset is not (AnimationPreset.Appear or AnimationPreset.Fade or AnimationPreset.FlyIn or AnimationPreset.Zoom)
                    ? "Effect is not supported by video sampling." : null;
            if (reason is not null)
                diagnostics.Add(new(animation.ShapeId, reason));
        }
        if (diagnostics.Count != 0)
            return Finish([]);

        long stepStart = 0;
        var steps = SlideShowController.BuildSteps(slide);
        for (int i = 0; i < steps.Count; i++)
        {
            long stepEnd = stepStart;
            bool indefinite = false;
            foreach (var playback in SlideShowPlaybackPlanner.PlanAnimationStep(steps[i]))
            {
                if (playback.DelayMs == int.MaxValue)
                {
                    diagnostics.Add(new(playback.Animation.ShapeId, "Animation never auto-starts after an indefinite predecessor."));
                    continue;
                }
                long start = stepStart + playback.DelayMs;
                bool repeatsIndefinitely = playback.DurationMs > 0 && playback.RepeatIndefinitely;
                long end = repeatsIndefinitely ? long.MaxValue :
                    start + SlideShowRepeatTiming.DurationMs(playback.DurationMs, playback.RepeatCount);
                tracks.Add(new(playback, start, end));
                indefinite |= repeatsIndefinitely;
                stepEnd = Math.Max(stepEnd, end);
            }
            if (indefinite && i + 1 < steps.Count)
            {
                diagnostics.Add(new(null, "A click step after indefinite playback has no automatic start time."));
                break;
            }
            stepStart = stepEnd;
        }

        foreach (var group in tracks.GroupBy(track => track.Playback.Animation.ShapeId))
        {
            if (group.Any(track => track.Playback.EffectKind is
                SlideShowShapeAnimationEffectKind.Pulse or SlideShowShapeAnimationEffectKind.GrowShrink))
            {
                var scales = group.Where(track => track.Playback.EffectKind is
                    SlideShowShapeAnimationEffectKind.Pulse or SlideShowShapeAnimationEffectKind.GrowShrink).ToArray();
                var scaleVisibility = group.Except(scales).ToArray();
                if (scales.Length != 1 || scaleVisibility.Any(track =>
                        track.Playback.Animation.Kind is not (AnimationKind.Entrance or AnimationKind.Exit) ||
                        track.Playback.Animation.Preset is not (AnimationPreset.Appear or AnimationPreset.Fade) ||
                        track.Playback.Animation.HasCharacterRange || track.Playback.Animation.ParagraphRangeStart.HasValue) ||
                    !ValidVisibility(scaleVisibility))
                    diagnostics.Add(new(group.Key, "Scale emphasis can only compose with unambiguous whole-shape Appear/Fade tracks."));
                continue;
            }
            int spins = group.Count(track => track.Playback.Animation.Kind == AnimationKind.Emphasis);
            if (spins > 1)
            {
                diagnostics.Add(new(group.Key, "Multiple Spins cannot be composed by the video sampler."));
                continue;
            }
            var paragraphs = group.Where(track => track.Playback.Animation.ParagraphRangeStart.HasValue)
                .GroupBy(track => (Start: track.Playback.Animation.ParagraphRangeStart!.Value, End: track.Playback.Animation.ParagraphRangeEnd!.Value))
                .OrderBy(range => range.Key.Start).ToArray();
            if (paragraphs.Length > 0)
            {
                if (group.Any(track => !track.Playback.Animation.ParagraphRangeStart.HasValue &&
                        track.Playback.Animation.Kind != AnimationKind.Emphasis) ||
                    paragraphs.Where((range, i) => i > 0 && range.Key.Start <= paragraphs[i - 1].Key.End).Any() ||
                    paragraphs.Any(range => !ValidVisibility(range)))
                    diagnostics.Add(new(group.Key, "Conflicting paragraph-range tracks cannot be composed by the video sampler."));
                continue;
            }
            var ranges = group.Where(track => track.Playback.Animation.HasCharacterRange)
                .GroupBy(track => (Start: track.Playback.Animation.CharacterRangeStart!.Value, End: track.Playback.Animation.CharacterRangeEnd!.Value))
                .OrderBy(range => range.Key.Start).ToArray();
            if (ranges.Length > 0)
            {
                if (group.Any(track => !track.Playback.Animation.HasCharacterRange && track.Playback.Animation.Kind != AnimationKind.Emphasis) ||
                    ranges.Where((range, i) => i > 0 && range.Key.Start <= ranges[i - 1].Key.End).Any() ||
                    ranges.Any(range => !ValidVisibility(range)))
                    diagnostics.Add(new(group.Key, "Conflicting character-range tracks cannot be composed by the video sampler."));
                continue;
            }
            var visibility = group.Where(track => track.Playback.Animation.Kind is not (AnimationKind.Motion or AnimationKind.Emphasis))
                .OrderBy(track => track.StartMs).ToArray();
            var motions = group.Where(track => track.Playback.Animation.Kind == AnimationKind.Motion).ToArray();
            if (motions.Length > 1 || visibility.Length > 2 ||
                visibility.Count(track => track.Playback.Animation.Kind == AnimationKind.Entrance) > 1 ||
                visibility.Count(track => track.Playback.Animation.Kind == AnimationKind.Exit) > 1 ||
                (visibility.Length == 2 && (visibility[0].Playback.Animation.Kind != AnimationKind.Entrance ||
                    visibility[0].EndMs > visibility[1].StartMs)) ||
                (motions.Length > 0 && visibility.Any(track =>
                    track.Playback.Animation.Preset is AnimationPreset.FlyIn or AnimationPreset.Zoom)))
                diagnostics.Add(new(group.Key, "Conflicting shape tracks cannot be composed by the video sampler."));
        }
        if (diagnostics.Count != 0)
            return Finish([]);

        // Preserve each pass's start, midpoint and end before adding regular samples.
        // This also prevents an even number of reversed passes aliasing to a still.
        int last = durationMs - 1;
        int limit = Math.Min(sampleBudget, MaxSamples);
        var required = new SortedSet<int> { 0 };
        long horizon = 0;
        foreach (var track in tracks.Where(track => track.StartMs <= last))
        {
            long end = Math.Min(last, track.EndMs);
            long start = track.StartMs;
            while (start < end && required.Count <= limit)
            {
                long passEnd = Math.Min(end, start + track.Playback.DurationMs);
                required.Add((int)start);
                required.Add((int)passEnd);
                if (track.Playback.EffectKind == SlideShowShapeAnimationEffectKind.Spin &&
                    !AddSpinCheckpoints(track, start, passEnd, required, limit))
                {
                    diagnostics.Add(new(track.Playback.Animation.ShapeId,
                        "Spin cannot be sampled at the available time resolution or sample budget."));
                    return Finish([]);
                }
                if (track.Playback.EffectKind == SlideShowShapeAnimationEffectKind.Spin &&
                    !track.Playback.AutoReverse && passEnd < track.EndMs &&
                    passEnd == start + track.Playback.DurationMs)
                    required.Add((int)passEnd - 1);
                if (track.Playback.EffectKind == SlideShowShapeAnimationEffectKind.Appear)
                    required.Add((int)start + 1);
                else
                    required.Add((int)(start + (passEnd - start) / 2));
                start = passEnd;
            }
            required.Add((int)track.StartMs);
            required.Add((int)end);
            horizon = Math.Max(horizon, end);
            if (required.Count > limit)
                break;
        }
        if (required.Count > limit)
        {
            diagnostics.Add(new(null, $"Animation requires at least {required.Count} samples; budget is {limit}."));
            return Finish([]);
        }
        int desired = (int)Math.Min(limit, 1 + (horizon + TargetIntervalMs - 1) / TargetIntervalMs);
        for (int i = 1; i < desired && required.Count < limit; i++)
            required.Add((int)(horizon * i / desired));
        return Finish(required.ToArray());

        PresentationVideoShapeAnimationPlan Finish(IReadOnlyList<int> offsets) =>
            new(durationMs, slideWidthDip, slideHeightDip, tracks, offsets, diagnostics);
    }

    private static bool IsRepresentableSpin(ShapeAnimation animation)
    {
        if (animation.PreservedSpinRotationXml is null) return true;
        try
        {
            XNamespace p = "http://schemas.openxmlformats.org/presentationml/2006/main";
            var root = XElement.Parse(animation.PreservedSpinRotationXml);
            var rotations = root.Elements().ToArray();
            if (root.Name != p + "childTnLst" || rotations.Length != 1 || rotations[0].Name != p + "animRot")
                return false;
            var rotation = rotations[0];
            var targets = rotation.Descendants(p + "spTgt").ToArray();
            if (rotation.Attribute("from") is not null || rotation.Attribute("to") is not null ||
                rotation.Elements().Count() != 1 || rotation.Element(p + "cBhvr") is not { } behavior ||
                targets.Length != 1 || behavior.Element(p + "tgtEl")?.Element(p + "spTgt") != targets[0] ||
                targets[0].HasElements || !string.IsNullOrWhiteSpace(targets[0].Value) ||
                targets[0].Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "spid") ||
                targets[0].Attribute("spid")?.Value != animation.ShapeId.ToString(CultureInfo.InvariantCulture) ||
                !int.TryParse(rotation.Attribute("by")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int by))
                return false;
            var timings = behavior.Elements(p + "cTn").ToArray();
            if (timings.Length != 1) return false;
            var timing = timings[0];
            int nativeDuration = animation.PreservedSpinDurationMs ?? animation.DurationMs;
            if (animation.DurationMs < SlideShowPlaybackPlanner.MinShapeAnimationDurationMs ||
                !int.TryParse(timing.Attribute("dur")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int duration) ||
                duration != nativeDuration ||
                timing.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "id" && a.Name != "dur" &&
                    a.Name != "fill" && a.Name != "autoRev") ||
                (timing.Attribute("fill") is { } fill && fill.Value != "hold") ||
                (timing.Attribute("autoRev") is { } reverse &&
                    (reverse.Value is not ("0" or "1" or "false" or "true") ||
                     (reverse.Value is "1" or "true") != animation.AutoReverse)) ||
                timing.Elements().Any(e => e.Name != p + "stCondLst" ||
                    e.Elements().Any(c => c.Name != p + "cond" || c.HasElements ||
                        c.Attributes().Any(a => a.Name != "delay") || c.Attribute("delay")?.Value != "0")))
                return false;
            double degrees = SlideShowPlaybackPlanner.PlanShapeAnimation(animation, 0).RotationDegrees;
            return by == degrees * 60000;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static bool AddSpinCheckpoints(PresentationVideoShapeAnimationPlan.Track track,
        long start, long end, SortedSet<int> offsets, int limit)
    {
        // Bound angular travel, not just endpoint pixels: two turns can otherwise alias to a still.
        var playback = track.Playback;
        long passIndex = (start - track.StartMs) / playback.DurationMs;
        bool reverse = playback.AutoReverse && passIndex % 2 != 0;
        double Angle(long time)
        {
            double progress = (time - start) / (double)playback.DurationMs;
            if (reverse) progress = 1 - progress;
            return playback.RotationDegrees * SlideShowPlaybackPlanner.ApplyTimingEasing(
                progress, playback.Acceleration, playback.Deceleration);
        }
        var intervals = new Stack<(long Start, long End)>();
        intervals.Push((start, end));
        while (intervals.TryPop(out var interval))
        {
            if (Math.Abs(Angle(interval.End) - Angle(interval.Start)) <= 90 + 1e-8) continue;
            long middle = interval.Start + (interval.End - interval.Start) / 2;
            if (middle == interval.Start || (!offsets.Contains((int)middle) && offsets.Count >= limit)) return false;
            offsets.Add((int)middle);
            intervals.Push((interval.Start, middle));
            intervals.Push((middle, interval.End));
        }
        return true;
    }
    private static bool ValidVisibility(IEnumerable<PresentationVideoShapeAnimationPlan.Track> tracks)
    {
        var ordered = tracks.OrderBy(track => track.StartMs).ToArray();
        return ordered.Length <= 2 &&
            (ordered.Length < 2 || (ordered[0].Playback.Animation.Kind == AnimationKind.Entrance &&
                ordered[1].Playback.Animation.Kind == AnimationKind.Exit && ordered[0].EndMs <= ordered[1].StartMs));
    }

    private static bool IsValidCharacterTarget(SlideShape shape, uint start, uint end) =>
        SlideShowCharacterRangeGeometry.IsValid(shape, start, end) &&
        shape.PlainText.AsSpan((int)start, (int)(end - start + 1)).ContainsAnyExcept('\n');

    private static bool IsValidParagraphTarget(SlideShape shape, uint start, uint end, Dictionary<uint, DrawOp.Shape>? textOps)
    {
        try
        {
            PresentationVideoParagraphLayerPlanner.PlanOpacities(shape, [new(start, end, 1)]);
            return textOps is null || (textOps.TryGetValue(shape.Id, out var op) &&
                IsSupportedParagraphTransform(shape, op) &&
                op.Text is { ColumnCount: 1, VerticalType: TextVerticalType.Horizontal, WarpPreset: null } text &&
                text.Paragraphs.Count == shape.TextBody!.Paragraphs.Count &&
                text.Paragraphs.All(p => TextLayoutPlanner.PlanParagraphRenderRoute(p, text) == TextParagraphRenderRoute.Plain));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool IsSupportedParagraphTransform(SlideShape shape, DrawOp.Shape op)
    {
        // Paragraph opacity is applied in text-layout coordinates before the normal
        // shape transform. No axis-aligned clipping or rotated bounding box is needed.
        var bounds = op.BoundsDip;
        return double.IsFinite(shape.RotationDeg) && op.RotationDeg == shape.RotationDeg &&
            !op.FlipH && !op.FlipV && string.IsNullOrEmpty(op.Effects?.Scene3dCameraPreset) &&
            double.IsFinite(bounds.X) && double.IsFinite(bounds.Y) &&
            double.IsFinite(bounds.Width) && bounds.Width > 0 &&
            double.IsFinite(bounds.Height) && bounds.Height > 0;
    }

    private static bool IsValidPath(MotionPath? path) =>
        path is not null && string.Equals(path.Origin, "parent", StringComparison.OrdinalIgnoreCase) &&
        path.Segments.Count >= 2 && path.Segments[0].Kind == MotionPathSegmentKind.Move &&
        path.Segments.Any(segment => segment.Kind is MotionPathSegmentKind.Line or MotionPathSegmentKind.Cubic) &&
        path.Segments.All(segment => double.IsFinite(segment.X) && double.IsFinite(segment.Y) &&
            double.IsFinite(segment.X1) && double.IsFinite(segment.Y1) &&
            double.IsFinite(segment.X2) && double.IsFinite(segment.Y2));
}
