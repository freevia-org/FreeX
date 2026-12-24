using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using FreeP.Core.Model;
using Free.Shared.Drawing;

namespace FreeP.App.Compositor;

public sealed record SlideShowBrushUnderlineLetter(uint Offset, int DelayMs, LayoutRect Bounds);
public sealed record SlideShowBrushUnderlineTiming(uint Start, IReadOnlyList<int> OffsetsMs, int DurationMs);
public sealed record SlideShowBrushUnderlineDiagnostic(uint ShapeId, string Reason);

/// <summary>Plans a bounded left-to-right native letter iterator without changing text layout.</summary>
public static class SlideShowBrushUnderlinePlanner
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";

    public static bool IsCandidate(SlideShape shape, ShapeAnimation animation)
    {
        if (animation.Preset != AnimationPreset.Underline || animation.Kind != AnimationKind.Emphasis ||
            animation.TriggerShapeId is not null || animation.AutoReverse || animation.RepeatIndefinitely ||
            animation.RepeatCount is not null || animation.BehaviorAutoReverse?.Any(flag => flag.Enabled) == true ||
            animation.Acceleration.GetValueOrDefault() != 0 || animation.Deceleration.GetValueOrDefault() != 0 ||
            animation.ParagraphRangeStart.HasValue || animation.HasUnsupportedTextTarget ||
            shape.Kind != SlideShapeKind.AutoShape || shape.IsHidden || shape.RotationDeg != 0 || shape.FlipH || shape.FlipV ||
            shape.Effects?.Scene3d is not null || shape.TextBody is not { ColumnCount: 1, VerticalType: TextVerticalType.Horizontal, WarpPreset: null } body ||
            body.Paragraphs.Count != 1 || body.DefaultParaRightToLeft == true ||
            body.Paragraphs[0].RightToLeft == true || body.Paragraphs[0].BulletKind != BulletKind.None ||
            body.Paragraphs[0].Runs.Any(r => r.RightToLeft == true || r.Math is not null || r.InlineImage is not null ||
                r.InlineOleObject is not null || r.InlineTable is not null || r.TextOutline is not null ||
                r.TextShadow is not null || r.TextReflection is not null || r.TextGlow is not null || r.TextSoftEdge is not null))
            return false;
        return TryInterval(animation.PreservedIterationXml, out _) && TryStyle(animation, out _);
    }

    public static bool TryPlanTiming(SlideShape shape, ShapeAnimation animation, out SlideShowBrushUnderlineTiming? timing)
    {
        timing = null;
        if (!IsCandidate(shape, animation) || !TryInterval(animation.PreservedIterationXml, out var percent) ||
            !TryStyle(animation, out var childDuration)) return false;
        string text = shape.PlainText;
        uint start = animation.CharacterRangeStart ?? 0;
        uint end = animation.CharacterRangeEnd ?? (text.Length == 0 ? 0 : (uint)(text.Length - 1));
        if (text.Length == 0 || !SlideShowCharacterRangeGeometry.IsValid(shape, start, end) || end - start >= 128 ||
            text.Any(c => c < ' ' || c > '~') || animation.DurationMs <= 0) return false;
        var offsets = new List<int>();
        for (uint i = start; i <= end; i++)
        {
            double delay = (i - start) * (double)animation.DurationMs * percent / 100000;
            if (delay + childDuration > int.MaxValue) return false;
            int offset = (int)Math.Round(delay, MidpointRounding.AwayFromZero);
            if ((long)offset + childDuration > int.MaxValue) return false;
            offsets.Add(offset);
        }
        timing = new(start, offsets, Math.Max(animation.DurationMs, offsets[^1] + childDuration));
        return true;
    }

    public static IReadOnlyList<SlideShowBrushUnderlineLetter>? Plan(SlideShape shape, ShapeAnimation animation,
        Func<SlideShape, uint, uint, IReadOnlyList<LayoutRect>?> measure)
    {
        ArgumentNullException.ThrowIfNull(measure);
        if (!TryPlanTiming(shape, animation, out var timing) || timing is null) return null;

        var result = new List<SlideShowBrushUnderlineLetter>();
        double? top = null, right = null, bottom = null;
        int lines = 0;
        for (int index = 0; index < timing.OffsetsMs.Count; index++)
        {
            uint i = timing.Start + (uint)index;
            var rects = measure(shape, i, i);
            if (rects is not { Count: 1 }) return null;
            var r = rects[0];
            if (!double.IsFinite(r.X) || !double.IsFinite(r.Y) || !double.IsFinite(r.Width) || !double.IsFinite(r.Height) ||
                r.Width <= 0 || r.Height <= 0) return null;
            bool newLine = !top.HasValue || Math.Abs(r.Y - top.Value) > 0.5;
            if (newLine)
            {
                // Only accept distinct downward lines; overlapping or reordered clips cannot be composited safely.
                if (++lines > 8 || (bottom.HasValue && r.Y < bottom.Value - 0.5)) return null;
                top = r.Y;
                right = null;
                bottom = r.Y + r.Height;
            }
            if (right.HasValue && r.X < right.Value - 0.5) return null;
            top = r.Y;
            right = r.X + r.Width;
            bottom = Math.Max(bottom!.Value, r.Y + r.Height);
            result.Add(new(i, timing.OffsetsMs[index], r));
        }
        return result;
    }

    private static bool TryStyle(ShapeAnimation animation, out int childDuration)
    {
        childDuration = 0;
        if (string.IsNullOrWhiteSpace(animation.PreservedFontStyleBehaviorXml)) return false;
        try
        {
            var root = XElement.Parse(animation.PreservedFontStyleBehaviorXml);
            var children = root.Elements().ToArray();
            if (root.Name != P + "childTnLst" || children.Length != 1 || children[0].Name != P + "set") return false;
            var set = children[0];
            var behavior = set.Element(P + "cBhvr");
            var names = behavior?.Element(P + "attrNameLst")?.Elements(P + "attrName").ToArray();
            var target = behavior?.Element(P + "tgtEl")?.Element(P + "spTgt");
            var time = behavior?.Element(P + "cTn");
            var to = set.Element(P + "to");
            var value = to?.Element(P + "strVal")?.Attribute("val")?.Value;
            return set.Elements().Count() == 2 && behavior is not null && behavior.Elements().Count() == 3 &&
                time is not null && !time.HasElements && (string?)time.Attribute("fill") == "hold" &&
                behavior.Element(P + "tgtEl")?.Elements().Count() == 1 && target is not null && !target.HasElements &&
                behavior.Element(P + "attrNameLst")?.Elements().Count() == 1 && to is not null && to.Elements().Count() == 1 &&
                to.Element(P + "strVal") is { HasElements: false } &&
                names is { Length: 1 } && names[0].Value == "style.textDecorationUnderline" &&
                (string?)target?.Attribute("spid") == animation.ShapeId.ToString(CultureInfo.InvariantCulture) &&
                (value == "true" || value == "false") &&
                int.TryParse((string?)behavior?.Element(P + "cTn")?.Attribute("dur"), NumberStyles.None,
                    CultureInfo.InvariantCulture, out childDuration) && childDuration > 0;
        }
        catch (XmlException) { return false; }
    }

    private static bool TryInterval(string? xml, out int percent)
    {
        percent = 0;
        if (string.IsNullOrWhiteSpace(xml)) return false;
        try
        {
            var root = XElement.Parse(xml);
            var children = root.Elements().ToArray();
            return root.Name == P + "iterate" && (string?)root.Attribute("type") == "lt" &&
                (string?)root.Attribute("backwards") is null or "0" or "false" &&
                children.Length == 1 && children[0].Name == P + "tmPct" && !children[0].HasElements &&
                int.TryParse((string?)children[0].Attribute("val"), NumberStyles.None, CultureInfo.InvariantCulture, out percent) &&
                percent is > 0 and <= 100000;
        }
        catch (XmlException) { return false; }
    }
}
