using System.Text.RegularExpressions;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowWordFadeWord(uint Start, uint End, int OffsetMs);
public sealed record SlideShowWordFadeTiming(IReadOnlyList<SlideShowWordFadeWord> Words, int DurationMs);

/// <summary>Plans measured word or simple letter iterators for a single text Fade.</summary>
public static class SlideShowWordFadePlanner
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";

    public static bool IsWordFade(ShapeAnimation animation) =>
        animation.Preset == AnimationPreset.Fade && animation.PreservedIterationXml is not null;

    public static SlideShowWordFadeTiming? Plan(SlideShape shape, ShapeAnimation animation)
    {
        if (!IsWordFade(animation) || animation.Kind is not (AnimationKind.Entrance or AnimationKind.Exit) ||
            animation.HasUnsupportedTextTarget ||
            animation.TriggerShapeId is not null || animation.AutoReverse || animation.RepeatIndefinitely ||
            animation.RepeatCount is not null || animation.BehaviorAutoReverse?.Any(f => f.Enabled) == true ||
            shape.Kind != SlideShapeKind.AutoShape || shape.IsHidden || shape.RotationDeg != 0 || shape.FlipH || shape.FlipV ||
            shape.TextBody is not { ColumnCount: 1, VerticalType: TextVerticalType.Horizontal, WarpPreset: null } body ||
            body.Paragraphs.Count is 0 or > 32 || body.Paragraphs.Any(p =>
                p.BulletKind != BulletKind.None || p.TabStops.Count != 0 || p.Runs.Count == 0 ||
                p.Runs.Any(r => r.BaselineOffset is not null || r.Text.Any(c => !IsSimpleWordCharacter(c)))) ||
            animation.DurationMs <= 0)
            return null;

        string text = shape.PlainText;
        // PlainText joins paragraphs with newlines; keep UTF-16 offsets aligned with host measurers.
        // Combining marks, surrogate pairs and complex scripts retain the whole-shape fallback.
        if (text.Length is 0 or > 512 || text.Any(c => c != '\n' && !IsSimpleWordCharacter(c))) return null;
        int percent = 0;
        uint? intervalMs = null;
        bool backwards;
        bool letters;
        try
        {
            var root = XElement.Parse(animation.PreservedIterationXml!);
            var children = root.Elements().ToArray();
            if (root.Name != P + "iterate" || (string?)root.Attribute("type") is not ("wd" or "lt") ||
                (string?)root.Attribute("backwards") is not (null or "0" or "false" or "1" or "true") ||
                children.Length != 1 || children[0].HasElements)
                return null;
            var value = (string?)children[0].Attribute("val");
            if (children[0].Name == P + "tmPct")
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out percent) || percent is <= 0 or > 100000)
                    return null;
            }
            else if (children[0].Name == P + "tmAbs")
            {
                if (!uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out uint milliseconds)) return null;
                intervalMs = milliseconds;
            }
            else return null;
            backwards = (string?)root.Attribute("backwards") is "1" or "true";
            letters = (string?)root.Attribute("type") == "lt";
        }
        catch (XmlException) { return null; }

        uint? rangeStart = animation.CharacterRangeStart, rangeEnd = animation.CharacterRangeEnd;
        bool paragraphs = animation.ParagraphRangeStart.HasValue;
        if (paragraphs && animation.HasCharacterRange ||
            !paragraphs && animation.ParagraphRangeEnd.HasValue) return null;
        if (animation.HasCharacterRange && (rangeStart is not uint start || rangeEnd is not uint end ||
            !SlideShowCharacterRangeGeometry.IsValid(shape, start, end))) return null;
        int firstOffset = animation.HasCharacterRange ? (int)rangeStart!.Value : 0;
        int lastOffset = animation.HasCharacterRange ? (int)rangeEnd!.Value : text.Length - 1;
        if (animation.ParagraphRangeStart is uint firstParagraph)
        {
            uint lastParagraph = animation.ParagraphRangeEnd ?? firstParagraph;
            if (firstParagraph > lastParagraph || lastParagraph >= body.Paragraphs.Count) return null;
            firstOffset = 0;
            for (int i = 0; i < firstParagraph; i++)
                firstOffset += body.Paragraphs[i].Runs.Sum(r => r.Text.Length) + 1;
            lastOffset = firstOffset - 1;
            for (int i = (int)firstParagraph; i <= lastParagraph; i++)
                lastOffset += body.Paragraphs[i].Runs.Sum(r => r.Text.Length) + 1;
            lastOffset--;
            if (firstOffset > lastOffset) return null;
        }
        int letterCount = 0;
        if (letters)
        {
            uint first = animation.ParagraphRangeStart ?? 0;
            uint last = animation.ParagraphRangeEnd ?? (paragraphs ? first : (uint)body.Paragraphs.Count - 1);
            if (animation.HasCharacterRange && body.Paragraphs.Count != 1 || body.DefaultParaRightToLeft == true)
                return null;
            for (int i = (int)first; i <= last; i++)
            {
                var paragraph = body.Paragraphs[i];
                if (paragraph.RightToLeft == true || paragraph.Runs.Count is 0 or > 16 ||
                    paragraph.Runs.Any(r => r.RightToLeft == true || r.Math is not null ||
                        r.InlineImage is not null || r.InlineOleObject is not null || r.InlineTable is not null)) return null;
                letterCount += paragraph.Runs.Sum(r => r.Text.Length);
            }
            if (animation.HasCharacterRange) letterCount = lastOffset - firstOffset + 1;
        }
        // The text guard admits only single UTF-16 code-unit Latin letters for letter iteration.
        var matches = Regex.Matches(text, letters ? "[A-Za-z\\u00C0-\\u024F]" : "[^ \\n]+").Cast<Match>().Where(match =>
        {
            int last = match.Index + match.Length - 1;
            return match.Index <= lastOffset && last >= firstOffset;
        }).ToArray();
        // Partial words cannot be animated without changing the authored target.
        if (matches.Length is 0 or > 64 || animation.HasCharacterRange && matches.Any(match =>
            match.Index < firstOffset || match.Index + match.Length - 1 > lastOffset)) return null;
        // Paragraph separators have no glyph or clock. Other non-ASCII-letter
        // content and overlapping native glyph rectangles retain fallback.
        if (letters && (matches.Length < 2 || matches.Length != letterCount)) return null;
        if (backwards) Array.Reverse(matches);
        var words = new List<SlideShowWordFadeWord>(matches.Length);
        foreach (Match match in matches)
        {
            double offset = intervalMs is uint ms ? words.Count * (double)ms :
                words.Count * (double)animation.DurationMs * percent / 100000;
            if (offset + animation.DurationMs > int.MaxValue) return null;
            words.Add(new((uint)match.Index, (uint)(match.Index + match.Length - 1),
                (int)Math.Round(offset, MidpointRounding.AwayFromZero)));
        }
        return new(words, checked(words[^1].OffsetMs + animation.DurationMs));
    }

    private static bool IsSimpleWordCharacter(char c) =>
        c is >= ' ' and <= '~' || c is >= '\u00C0' and <= '\u024F' && char.IsLetter(c);
}
