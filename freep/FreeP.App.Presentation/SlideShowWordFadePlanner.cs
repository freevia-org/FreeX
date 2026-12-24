using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowWordFadeWord(uint Start, uint End, int OffsetMs);
public sealed record SlideShowWordFadeTiming(IReadOnlyList<SlideShowWordFadeWord> Words, int DurationMs);

/// <summary>Plans a forward word iterator for a single, untransformed text Fade.</summary>
public static class SlideShowWordFadePlanner
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";

    public static bool IsWordFade(ShapeAnimation animation) =>
        animation.Preset == AnimationPreset.Fade && animation.PreservedIterationXml is not null;

    public static SlideShowWordFadeTiming? Plan(SlideShape shape, ShapeAnimation animation)
    {
        if (!IsWordFade(animation) || animation.Kind is not (AnimationKind.Entrance or AnimationKind.Exit) ||
            animation.HasCharacterRange || animation.ParagraphRangeStart.HasValue || animation.HasUnsupportedTextTarget ||
            animation.TriggerShapeId is not null || animation.AutoReverse || animation.RepeatIndefinitely ||
            animation.RepeatCount is not null || animation.BehaviorAutoReverse?.Any(f => f.Enabled) == true ||
            shape.Kind != SlideShapeKind.AutoShape || shape.IsHidden || shape.RotationDeg != 0 || shape.FlipH || shape.FlipV ||
            shape.TextBody is not { ColumnCount: 1, VerticalType: TextVerticalType.Horizontal, WarpPreset: null } body ||
            body.Paragraphs.Count != 1 || animation.DurationMs <= 0)
            return null;

        string text = shape.PlainText;
        // Keep UTF-16 offsets aligned with the host range measurers. Combining marks,
        // surrogate pairs and scripts requiring complex shaping use the whole-shape fallback.
        if (text.Length is 0 or > 512 || text.Any(c => !IsSimpleWordCharacter(c))) return null;
        int percent;
        try
        {
            var root = XElement.Parse(animation.PreservedIterationXml!);
            var children = root.Elements().ToArray();
            if (root.Name != P + "iterate" || (string?)root.Attribute("type") != "wd" ||
                (string?)root.Attribute("backwards") is not (null or "0" or "false") ||
                children.Length != 1 || children[0].Name != P + "tmPct" || children[0].HasElements ||
                !int.TryParse((string?)children[0].Attribute("val"), out percent) || percent is <= 0 or > 100000)
                return null;
        }
        catch (XmlException) { return null; }

        var matches = Regex.Matches(text, "[^ ]+");
        if (matches.Count is 0 or > 64) return null;
        var words = new List<SlideShowWordFadeWord>(matches.Count);
        foreach (Match match in matches)
        {
            double offset = words.Count * (double)animation.DurationMs * percent / 100000;
            if (offset + animation.DurationMs > int.MaxValue) return null;
            words.Add(new((uint)match.Index, (uint)(match.Index + match.Length - 1),
                (int)Math.Round(offset, MidpointRounding.AwayFromZero)));
        }
        return new(words, checked(words[^1].OffsetMs + animation.DurationMs));
    }

    private static bool IsSimpleWordCharacter(char c) =>
        c is >= ' ' and <= '~' || c is >= '\u00C0' and <= '\u024F' && char.IsLetter(c);
}
