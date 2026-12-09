using Avalonia;
using Avalonia.Media.TextFormatting;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Layout-only coordinates. Original pieces/text remain the model/editing authority.
    private sealed record BodyCasePlan(VisualCaseProjection<LiteralTextPiece> Projection, int[] VisualStops);

    private BodyCasePlan? BuildBodyCasePlan(Paragraph paragraph, IReadOnlyList<LiteralTextPiece> pieces)
    {
        if (!pieces.Any(piece => piece.End > piece.Start && piece.Formatting.AllCaps)
            || pieces.Any(piece => piece.End > piece.Start && piece.Formatting.SmallCaps)) return null;
        var text = paragraph.PlainText;
        var tokens = new List<VisualCaseToken<LiteralTextPiece>>();
        var pf = ResolveParagraphFmt(paragraph);
        foreach (var piece in pieces)
        {
            var start = piece.Start;
            while (start < piece.End)
            {
                var structural = IsBodySoftLineBreak(text[start]);
                var end = start + 1;
                while (end < piece.End && IsBodySoftLineBreak(text[end]) == structural) end++;
                var format = piece.Formatting;
                // Unlabelled BODY text follows the application English proofing default.
                tokens.Add(new(piece, start, end - start, VisualCaseSourceMap.Identity(start, end - start),
                    new(format.FontSizePt ?? DefaultFontSizePt, !structural && format.AllCaps, false,
                        format.LanguageTag ?? "en", pf.Rtl, format.Rtl)));
                start = end;
            }
        }
        var projection = VisualCaseProjectionPlanner.Build(text, tokens);
        // Unknown Unicode/language/typography retains the existing complete paragraph path.
        // This consumes the shared bounded policy; it does not add a Unicode casing policy.
        if (!projection.IsFullySupported) return null;
        return new(projection, projection.Clusters.Select(cluster => cluster.VisualStart)
            .Append(projection.VisualText.Length).Distinct().Order().ToArray());
    }

    private List<(int Start, int End, TextRunProperties Properties)> BodyCaseTextSpans(BodyCasePlan plan) =>
        plan.Projection.Spans.Select(span =>
        {
            var piece = plan.Projection.Tokens[span.SourceTokenIndex].SourceToken;
            var formatting = BodyDisplayFormatting(piece.Formatting, piece.Link) with { FontSizePt = span.VisualFontSizePoints };
            return (span.VisualStart, span.VisualStart + span.VisualLength, (TextRunProperties)BodyTextProperties(formatting));
        }).ToList();

    private static string BodyVisualText(BodyTextLine item) => item.CasePlan?.Projection.VisualText ?? item.Text;
    private static int[] BodyVisualStops(BodyTextLine item) => item.CasePlan?.VisualStops ?? item.Boundaries;
    private static int BodyVisualEnd(BodyTextLine item) => Math.Min(BodyVisualText(item).Length,
        item.Line.FirstTextSourceIndex + item.Line.Length);
    private static int BodyVisualToSource(BodyCasePlan? plan, int offset, MappingAffinity affinity) =>
        plan?.Projection.MapVisualToSemantic(offset, affinity) ?? offset;
    private static int BodySourceToVisual(BodyCasePlan? plan, int offset, MappingAffinity affinity) =>
        plan?.Projection.MapSemanticToVisual(offset, affinity) ?? offset;
    private static int BodySourceLineStart(BodyTextLine item) =>
        BodyVisualToSource(item.CasePlan, item.Line.FirstTextSourceIndex, MappingAffinity.Backward);
    private static int BodySourceLineEnd(BodyTextLine item) =>
        BodyVisualToSource(item.CasePlan, BodyVisualEnd(item), MappingAffinity.Forward);

    private static double BodySourceDistance(BodyTextLine item, int offset, MappingAffinity affinity = MappingAffinity.Forward)
    {
        var visual = Math.Clamp(BodySourceToVisual(item.CasePlan, offset, affinity),
            item.Line.FirstTextSourceIndex, BodyVisualEnd(item));
        return BodyInsertionDistance(item.Line, BodyVisualStops(item), visual);
    }

    private IEnumerable<Rect> BodySourceBounds(BodyTextLine item, int start, int end)
    {
        start = Math.Max(start, BodySourceLineStart(item));
        end = Math.Min(end, BodySourceLineEnd(item));
        if (end <= start) yield break;
        var first = Math.Max(item.Line.FirstTextSourceIndex, BodySourceToVisual(item.CasePlan, start, MappingAffinity.Backward));
        var last = Math.Min(BodyVisualEnd(item), BodySourceToVisual(item.CasePlan, end, MappingAffinity.Forward));
        if (last <= first) yield break;
        var origin = BodyTextOrigin(item);
        foreach (var bounds in item.Line.GetTextBounds(first, last - first))
            yield return bounds.Rectangle.Translate(new Vector(origin.X, origin.Y));
    }

    private static int BodySourceHit(BodyTextLine item, double distance)
    {
        var hit = item.Line.GetCharacterHitFromDistance(distance);
        if (item.CasePlan is null) return hit.FirstCharacterIndex + hit.TrailingLength;
        var visual = Math.Clamp(hit.FirstCharacterIndex + hit.TrailingLength,
            item.Line.FirstTextSourceIndex, BodyVisualEnd(item));
        return BodyVisualToSource(item.CasePlan, visual,
            hit.TrailingLength > 0 ? MappingAffinity.Forward : MappingAffinity.Backward);
    }

    private (int Start, int End, Rect Rectangle)? BodySourceGeometry(BodyTextLine item, int start, int length)
    {
        var first = BodySourceLineStart(item); var end = BodySourceLineEnd(item);
        if (start < first || start >= end && !(length == 0 && start == end)) return null;
        var origin = BodyTextOrigin(item);
        if (length == 0)
        {
            var visual = Math.Clamp(BodySourceToVisual(item.CasePlan, start, MappingAffinity.Forward),
                item.Line.FirstTextSourceIndex, BodyVisualEnd(item));
            return (start, start, new Rect(origin.X + item.Line.GetDistanceFromCharacterHit(new(visual, 0)),
                origin.Y, 1.5, item.Line.Height));
        }
        var visualStart = Math.Max(item.Line.FirstTextSourceIndex, BodySourceToVisual(item.CasePlan, start, MappingAffinity.Backward));
        var visualEnd = Math.Min(BodyVisualEnd(item), BodySourceToVisual(item.CasePlan, Math.Min(start + length, end), MappingAffinity.Forward));
        if (visualEnd <= visualStart) return null;
        var bounds = item.Line.GetTextBounds(visualStart, visualEnd - visualStart);
        if (bounds.Count == 0 || bounds[0].TextRunBounds.Count == 0) return null;
        var fragment = bounds[0];
        var actualStart = BodyVisualToSource(item.CasePlan,
            fragment.TextRunBounds.Min(value => value.TextSourceCharacterIndex), MappingAffinity.Backward);
        var actualEnd = BodyVisualToSource(item.CasePlan,
            fragment.TextRunBounds.Max(value => value.TextSourceCharacterIndex + value.Length), MappingAffinity.Forward);
        if (actualStart < 0 || actualEnd <= actualStart || actualEnd > item.Text.Length) return null;
        return (actualStart, actualEnd, fragment.Rectangle.Translate(new Vector(origin.X, origin.Y)));
    }
}
