using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public enum SlideShowPointerVisibility { Visible, Hidden, Unknown }

public readonly record struct SlideShowPointerState(
    SlideShowPointerVisibility Visibility, double OffsetXEmu = 0, double OffsetYEmu = 0)
{
    public static implicit operator SlideShowPointerState(SlideShowPointerVisibility visibility) => new(visibility);
}

/// <summary>Tracks played steps for pointer routing, independently of native storyboard lifetimes.</summary>
public sealed class SlideShowPointerVisibilityTimeline
{
    private readonly List<(Slide Slide, ShapeAnimation Animation, DateTimeOffset Start,
        SlideShowShapeAnimationPlaybackPlan? Motion)> _events = [];

    public void Clear() => _events.Clear();

    public void Start(Slide slide, AnimationStep step, DateTimeOffset now)
    {
        foreach (var entry in step.Entries)
        {
            if (entry.StartDelayMs == int.MaxValue) continue;
            var motion = entry.Animation.Kind == AnimationKind.Motion
                ? SlideShowPlaybackPlanner.PlanShapeAnimation(entry.Animation, 0) : null;
            _events.Add((slide, entry.Animation, now.AddMilliseconds(Math.Max(0, entry.StartDelayMs)), motion));
        }
    }

    public SlideShowPointerVisibility Resolve(Slide slide, uint shapeId, DateTimeOffset now, bool enabled = true) =>
        ResolvePointer(slide, shapeId, now, 0, 0, enabled).Visibility;

    public SlideShowPointerState ResolvePointer(Slide slide, uint shapeId, DateTimeOffset now,
        double slideWidthEmu, double slideHeightEmu, bool enabled = true)
    {
        if (!enabled) return SlideShowPointerVisibility.Visible;
        // The renderer suppresses the base shape if any whole-shape entrance or motion
        // exists, regardless of earlier exit effects in the authored sequence.
        var initiallyHidden = slide.Animations.Any(a => a.ShapeId == shapeId && a.TriggerShapeId is null &&
            !a.HasUnsupportedTextTarget && !a.HasCharacterRange && !a.ParagraphRangeStart.HasValue &&
            a.Kind is AnimationKind.Entrance or AnimationKind.Motion);
        SlideShowPointerState state = initiallyHidden
            ? SlideShowPointerVisibility.Hidden : SlideShowPointerVisibility.Visible;
        foreach (var item in _events.Where(e => ReferenceEquals(e.Slide, slide) && e.Animation.ShapeId == shapeId && e.Start <= now)
                     .OrderBy(e => e.Start))
        {
            var a = item.Animation;
            if (a.HasCharacterRange || a.ParagraphRangeStart.HasValue || a.HasUnsupportedTextTarget) continue;
            if (item.Motion is { } motion)
            {
                var elapsed = (int)Math.Clamp((now - item.Start).TotalMilliseconds, 0, int.MaxValue);
                var frame = SlideShowPlaybackFramePlanner.PlanFrame(motion, elapsed, 0, 0);
                state = new(SlideShowPointerVisibility.Visible,
                    frame.TranslateXFactor * slideWidthEmu, frame.TranslateYFactor * slideHeightEmu);
                continue;
            }
            if (a.Kind == AnimationKind.Emphasis && a.Preset is
                    AnimationPreset.Grow or AnimationPreset.Shrink or AnimationPreset.Spin or AnimationPreset.Pulse or
                    AnimationPreset.Teeter or AnimationPreset.Wave or AnimationPreset.GrowWithColor)
            {
                var elapsed = (now - item.Start).TotalMilliseconds;
                if (a.RepeatIndefinitely || elapsed < SlideShowRepeatTiming.DurationMs(a.DurationMs, a.RepeatCount))
                    state = state with { Visibility = SlideShowPointerVisibility.Unknown };
                continue;
            }
            if (a.Kind is not (AnimationKind.Entrance or AnimationKind.Exit)) continue;
            double elapsedMs = (now - item.Start).TotalMilliseconds;
            int duration = SlideShowRepeatTiming.DurationMs(a.DurationMs, a.RepeatCount);
            if (a.RepeatIndefinitely || elapsedMs < duration)
            {
                state = state with { Visibility = SlideShowPointerVisibility.Unknown };
                continue;
            }
            double end = SlideShowRepeatTiming.EndProgress(a.RepeatCount, a.AutoReverse);
            state = state with { Visibility = end is > 0 and < 1 ? SlideShowPointerVisibility.Unknown :
                (a.Kind == AnimationKind.Entrance) == (end == 1)
                    ? SlideShowPointerVisibility.Visible : SlideShowPointerVisibility.Hidden };
        }
        return state;
    }
}
