using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public enum SlideShowPointerVisibility { Visible, Hidden, Unknown }

/// <summary>Tracks played steps for pointer routing, independently of native storyboard lifetimes.</summary>
public sealed class SlideShowPointerVisibilityTimeline
{
    private readonly List<(Slide Slide, ShapeAnimation Animation, DateTimeOffset Start)> _events = [];

    public void Clear() => _events.Clear();

    public void Start(Slide slide, AnimationStep step, DateTimeOffset now)
    {
        foreach (var entry in step.Entries)
        {
            if (entry.StartDelayMs == int.MaxValue) continue;
            _events.Add((slide, entry.Animation, now.AddMilliseconds(Math.Max(0, entry.StartDelayMs))));
        }
    }

    public SlideShowPointerVisibility Resolve(Slide slide, uint shapeId, DateTimeOffset now, bool enabled = true)
    {
        if (!enabled) return SlideShowPointerVisibility.Visible;
        var first = slide.Animations.FirstOrDefault(a => a.ShapeId == shapeId && a.TriggerShapeId is null &&
            !a.HasCharacterRange && !a.ParagraphRangeStart.HasValue && a.Kind is AnimationKind.Entrance or AnimationKind.Exit);
        var state = first?.Kind == AnimationKind.Entrance ? SlideShowPointerVisibility.Hidden : SlideShowPointerVisibility.Visible;
        foreach (var item in _events.Where(e => ReferenceEquals(e.Slide, slide) && e.Animation.ShapeId == shapeId && e.Start <= now)
                     .OrderBy(e => e.Start))
        {
            var a = item.Animation;
            if (a.HasCharacterRange || a.ParagraphRangeStart.HasValue || a.HasUnsupportedTextTarget) continue;
            if (a.Kind == AnimationKind.Motion || (a.Kind == AnimationKind.Emphasis && a.Preset is
                    AnimationPreset.Grow or AnimationPreset.Shrink or AnimationPreset.Spin or AnimationPreset.Pulse or
                    AnimationPreset.Teeter or AnimationPreset.Wave or AnimationPreset.GrowWithColor))
            {
                // Native motion transforms are not exposed here. Bound the fallback to the active pass;
                // after it, use authored bounds rather than permanently disabling interaction.
                var elapsed = (now - item.Start).TotalMilliseconds;
                if (elapsed < Math.Min(5000, SlideShowRepeatTiming.DurationMs(a.DurationMs, a.RepeatCount)))
                    state = SlideShowPointerVisibility.Unknown;
                continue;
            }
            if (a.Kind is not (AnimationKind.Entrance or AnimationKind.Exit)) continue;
            double elapsedMs = (now - item.Start).TotalMilliseconds;
            int duration = SlideShowRepeatTiming.DurationMs(a.DurationMs, a.RepeatCount);
            if (a.RepeatIndefinitely || elapsedMs < duration)
            {
                state = SlideShowPointerVisibility.Unknown;
                continue;
            }
            double end = SlideShowRepeatTiming.EndProgress(a.RepeatCount, a.AutoReverse);
            state = end is > 0 and < 1 ? SlideShowPointerVisibility.Unknown :
                (a.Kind == AnimationKind.Entrance) == (end == 1)
                    ? SlideShowPointerVisibility.Visible : SlideShowPointerVisibility.Hidden;
        }
        return state;
    }
}
