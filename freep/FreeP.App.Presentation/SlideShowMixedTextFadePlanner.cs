using FreeP.Core.Model;
using Free.Shared.Drawing;

namespace FreeP.App.Compositor;

/// <summary>Normalizes plain paragraph and character fades for measured overlays.</summary>
public static class SlideShowMixedTextFadePlanner
{
    public static IReadOnlyDictionary<ShapeAnimation, (uint Start, uint End)>? Plan(
        SlideShape shape, IReadOnlyList<ShapeAnimation> characters, IReadOnlyList<ShapeAnimation> paragraphs,
        IReadOnlyList<ShapeAnimation>? authoredOrder = null)
    {
        bool paragraphPair = characters.Count == 0 && paragraphs.Count == 2;
        if ((!paragraphPair && characters.Count == 0) || paragraphs.Count == 0 || characters.Count + paragraphs.Count > 64 ||
            shape.Kind != SlideShapeKind.AutoShape || shape.IsHidden || shape.RotationDeg != 0 || shape.FlipH || shape.FlipV ||
            shape.TextBody is not { ColumnCount: 1, VerticalType: TextVerticalType.Horizontal, WarpPreset: null } body ||
            body.DefaultParaRightToLeft == true || body.Paragraphs.Count is 0 or > 128 ||
            body.Paragraphs.Any(p => p.RightToLeft == true || p.BulletKind != BulletKind.None || p.TabStops.Count != 0 ||
                p.Runs.Any(r => r.RightToLeft == true || r.Math is not null || r.InlineImage is not null ||
                    r.InlineOleObject is not null || r.InlineTable is not null || r.BaselineOffset is not null ||
                    r.Text.Any(c => c < ' ' || c > '~')))) return null;

        var text = shape.PlainText;
        if (text.Length is 0 or > 4096) return null;
        var starts = new int[body.Paragraphs.Count];
        var ends = new int[body.Paragraphs.Count];
        int offset = 0;
        for (int i = 0; i < starts.Length; i++)
        {
            starts[i] = offset;
            int length = body.Paragraphs[i].Runs.Sum(r => r.Text.Length);
            ends[i] = offset + length - 1;
            offset += length + 1;
        }

        var result = new Dictionary<ShapeAnimation, (uint Start, uint End)>();
        foreach (var animation in characters.Concat(paragraphs))
        {
            if (animation.Preset != AnimationPreset.Fade || animation.Kind is not (AnimationKind.Entrance or AnimationKind.Exit) ||
                animation.HasUnsupportedTextTarget || animation.TriggerShapeId is not null || animation.PreservedIterationXml is not null)
                return null;
            uint start, end;
            if (animation.ParagraphRangeStart is uint first)
            {
                uint last = animation.ParagraphRangeEnd ?? first;
                if (animation.HasCharacterRange || first > last || last >= starts.Length ||
                    ends[first] < starts[first] || ends[last] < starts[last]) return null;
                start = (uint)starts[first];
                end = (uint)ends[last];
            }
            else if (animation.CharacterRangeStart is uint cs && animation.CharacterRangeEnd is uint ce)
            {
                start = cs;
                end = ce;
            }
            else return null;
            if (!SlideShowCharacterRangeGeometry.IsValid(shape, start, end) || !result.TryAdd(animation, (start, end))) return null;
        }
        var ordered = result.Values.OrderBy(r => r.Start).ToArray();
        // Identical paragraph targets share one overlay. Restrict this to an
        // independently click-gated entrance followed by an exit.
        if (paragraphPair)
        {
            if (ordered[0] != ordered[1] || authoredOrder is not { Count: 2 } ||
                authoredOrder.Distinct().Count() != 2 || !authoredOrder.All(result.ContainsKey) ||
                authoredOrder[0].Kind != AnimationKind.Entrance || authoredOrder[1].Kind != AnimationKind.Exit ||
                authoredOrder.Any(a => a.Trigger != AnimationTrigger.OnClick || a.AutoReverse ||
                    a.BehaviorAutoReverse is not null || a.RepeatIndefinitely || (a.RepeatCount is not null and not 1)))
                return null;
            return result;
        }
        for (int i = 1; i < ordered.Length; i++)
        {
            if (ordered[i].Start > ordered[i - 1].End) continue;
            // A later exit can target a child of an earlier entrance group.
            // The reverse cannot use the same hierarchy: a hidden parent would
            // prevent a subsequent child entrance from becoming visible.
            if (ordered.Length == 2 && characters.Count == 1 && paragraphs.Count == 1 &&
                authoredOrder is { Count: 2 } && authoredOrder.Distinct().Count() == 2 &&
                authoredOrder.All(result.ContainsKey) && authoredOrder[0].Kind == AnimationKind.Entrance &&
                authoredOrder[1].Kind == AnimationKind.Exit &&
                authoredOrder.All(a => a.Trigger == AnimationTrigger.OnClick && !a.AutoReverse &&
                    a.BehaviorAutoReverse is null && !a.RepeatIndefinitely && (a.RepeatCount is null or 1)))
            {
                var outer = result[authoredOrder[0]];
                var inner = result[authoredOrder[1]];
                if (outer.Start <= inner.Start && inner.End <= outer.End && outer != inner)
                    return result;
            }
            // For two sequential fades in the same direction, the intersection is
            // already at the requested endpoint. Animate only the second target's
            // new text, provided it is a single contiguous range.
            if (ordered.Length == 2 && characters.Count == 1 && paragraphs.Count == 1 &&
                authoredOrder is { Count: 2 } && authoredOrder.Distinct().Count() == 2 &&
                authoredOrder.All(result.ContainsKey) && authoredOrder[0].Kind == authoredOrder[1].Kind &&
                authoredOrder.All(a => a.Trigger == AnimationTrigger.OnClick && !a.AutoReverse &&
                    a.BehaviorAutoReverse is null && !a.RepeatIndefinitely && (a.RepeatCount is null or 1)))
            {
                var first = result[authoredOrder[0]];
                var second = result[authoredOrder[1]];
                if (first.Start < second.Start && second.Start <= first.End && first.End < second.End)
                    second.Start = first.End + 1;
                else if (second.Start < first.Start && first.Start <= second.End && second.End < first.End)
                    second.End = first.Start - 1;
                else
                    return null;
                // Paragraph separators have no glyphs to animate.
                while (text[(int)second.Start] == '\n')
                {
                    if (second.Start == second.End) return null;
                    second.Start++;
                }
                while (text[(int)second.End] == '\n')
                {
                    if (second.Start == second.End) return null;
                    second.End--;
                }
                if (second.Start > second.End || !SlideShowCharacterRangeGeometry.IsValid(shape, second.Start, second.End)) return null;
                result[authoredOrder[1]] = second;
                return result;
            }
            // An identical paragraph/character target can reuse one overlay when
            // opposite fades are independently click-gated. Partial overlaps and
            // concurrent effects still require independent compositing.
            var pair = characters.Concat(paragraphs).ToArray();
            if (ordered.Length != 2 || ordered[0] != ordered[1] || characters.Count != 1 || paragraphs.Count != 1 ||
                pair.Any(a => a.Trigger != AnimationTrigger.OnClick) || pair[0].Kind == pair[1].Kind) return null;
        }
        return result;
    }
}
