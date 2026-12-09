using Avalonia;
using Avalonia.Media.TextFormatting;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Layout-only coordinates. Original pieces/text remain the model/editing authority.
    private sealed record BodyCasePlan(VisualCaseProjection<LiteralTextPiece> Projection, int[] VisualStops, bool HasSmallCaps);
    private readonly record struct BodyCaseLineBox(double NaturalHeight, double BaselineOffset);

    private BodyCasePlan? BuildBodyCasePlan(Paragraph paragraph, IReadOnlyList<LiteralTextPiece> pieces)
    {
        if (!pieces.Any(piece => piece.End > piece.Start && (piece.Formatting.AllCaps || piece.Formatting.SmallCaps))) return null;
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
                    new(format.FontSizePt ?? DefaultFontSizePt, !structural && format.AllCaps, !structural && format.SmallCaps,
                        format.LanguageTag ?? "en", pf.Rtl, format.Rtl)));
                start = end;
            }
        }
        // The extra profiles are admitted only by this BODY adapter and only for explicit raw
        // English AllCaps. Inherited/null-language Unicode and other shared consumers keep their
        // existing ASCII capability until separately qualified.
        var unicodeCasePieces = pieces.Where(piece => (piece.Formatting.AllCaps || piece.Formatting.SmallCaps)
            && HasNonAscii(text, piece.Start, piece.End)).ToArray();
        var policy = unicodeCasePieces.Length > 0 && unicodeCasePieces.All(piece => piece.Source.Formatting.AllCaps
            && !piece.Source.Formatting.SmallCaps
            && string.Equals(piece.Source.Formatting.LanguageTag, "en-US", StringComparison.OrdinalIgnoreCase))
            ? VisualCaseProjectionPolicy.EnUsBoundedAllCaps : VisualCaseProjectionPolicy.Ascii;
        var projection = VisualCaseProjectionPlanner.Build(text, tokens, policy);
        // Unknown Unicode/language/typography retains the existing complete paragraph path.
        // This consumes the shared bounded policy; it does not add a Unicode casing policy.
        if (!projection.IsFullySupported) return null;
        return new(projection, projection.Clusters.Select(cluster => cluster.VisualStart)
            .Append(projection.VisualText.Length).Distinct().Order().ToArray(),
            projection.Tokens.Any(token => token.Format.SmallCaps));

        static bool HasNonAscii(string source, int start, int end)
        {
            for (var index = start; index < end; index++) if (source[index] > '\u007f') return true;
            return false;
        }
    }

    private List<(int Start, int End, TextRunProperties Properties)> BodyCaseTextSpans(BodyCasePlan plan) =>
        plan.Projection.Spans.Select(span =>
        {
            var piece = plan.Projection.Tokens[span.SourceTokenIndex].SourceToken;
            var logical = BodyDisplayFormatting(piece.Formatting, piece.Link);
            var display = logical with { FontSizePt = span.VisualFontSizePoints };
            return (span.VisualStart, span.VisualStart + span.VisualLength, (TextRunProperties)BodyTextProperties(display, logical));
        }).ToList();

    private bool BodyCaseMarkHasSupportedTypography(Paragraph paragraph)
    {
        var mark = ResolveRunFmt(paragraph.MarkFormatting ?? RunFormatting.Default, paragraph, null);
        var size = mark.FontSizePt ?? DefaultFontSizePt;
        return double.IsFinite(size) && size > 0 && !IsTextHiddenInCurrentView(mark) && !mark.Rtl
            && mark.VerticalAlign == VerticalAlign.Baseline && RunBaselinePositionPlanner.ResolveOffsetDip(mark, PxPerPoint) == 0
            && RunCharacterSpacingPlanner.ResolveAdvanceDip(mark, PxPerPoint) == 0
            && mark.CharacterScalePercent is 0 or 100 && mark.SymbolFont is null && mark.CharacterBorder is null
            && !mark.DoubleStrikethrough && (mark.TextEffects is null || (mark.TextEffects with { ContextualAlternates = null }).IsEmpty);
    }

    private TextRunProperties BodyCaseDefaultProperties(BodyCasePlan plan, IReadOnlyList<LiteralTextPiece> pieces, int visualOffset)
    {
        var source = BodyVisualToSource(plan, visualOffset, MappingAffinity.Forward);
        var piece = BodyPieceAtOffset(pieces, source);
        return BodyTextProperties(BodyDisplayFormatting(piece.Formatting, piece.Link));
    }

    private BodyCaseLineBox BodyCasePhysicalLineBox(Paragraph paragraph, BodyCasePlan plan,
        IReadOnlyList<LiteralTextPiece> pieces, TextLine line)
    {
        // The pinned formatter seeds each line from its default strut, then combines
        // ascent/descent/line-gap component-wise. Preserve that physical metric rule.
        var properties = BodyCaseDefaultProperties(plan, pieces, line.FirstTextSourceIndex);
        var metrics = new TextMetrics(properties.Typeface.GlyphTypeface, properties.FontRenderingEmSize);
        var ascent = metrics.Ascent; var descent = metrics.Descent; var gap = metrics.LineGap;
        void Include(TextMetrics next)
        {
            ascent = Math.Min(ascent, next.Ascent); descent = Math.Max(descent, next.Descent); gap = Math.Max(gap, next.LineGap);
        }
        var first = BodyVisualToSource(plan, line.FirstTextSourceIndex, MappingAffinity.Backward);
        var visualEnd = Math.Min(plan.Projection.VisualText.Length, line.FirstTextSourceIndex + line.Length);
        var end = BodyVisualToSource(plan, visualEnd, MappingAffinity.Forward);
        foreach (var piece in pieces)
            if (piece.Start < end && piece.End > first)
            {
                var original = BodyTextProperties(BodyDisplayFormatting(piece.Formatting, piece.Link));
                Include(new TextMetrics(original.Typeface.GlyphTypeface, original.FontRenderingEmSize));
            }
        foreach (var run in line.TextRuns)
            if (run is ShapedTextRun shaped) Include(shaped.TextMetrics);
        // A trailing soft break ends the source storage before the separate terminal line.
        // Ordinary EOF has no marker; only that role or EOP owns the paragraph mark.
        if (visualEnd == plan.Projection.VisualText.Length
            && line.TextLineBreak?.TextEndOfLine is null or TextEndOfParagraph
            && paragraph.MarkFormatting is { } mark)
        {
            var original = BodyTextProperties(ResolveRunFmt(mark, paragraph, null));
            Include(new TextMetrics(original.Typeface.GlyphTypeface, original.FontRenderingEmSize));
        }
        return new(descent - ascent + gap, -ascent + gap / 2 - line.Baseline);
    }

    private static double BodyNaturalTextHeight(BodyTextLine item) => item.CaseBox?.NaturalHeight ?? item.Line.Height;
    private static double BodyTextBaseline(BodyTextLine item) => item.Line.Baseline + (item.CaseBox?.BaselineOffset ?? 0);
    private Point BodyGlyphOrigin(BodyTextLine item)
    {
        var origin = BodyTextOrigin(item);
        return new Point(origin.X, origin.Y + (item.CaseBox?.BaselineOffset ?? 0));
    }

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
            yield return item.CaseBox is null ? bounds.Rectangle.Translate(new Vector(origin.X, origin.Y))
                : new Rect(origin.X + bounds.Rectangle.X, origin.Y, bounds.Rectangle.Width, BodyNaturalTextHeight(item));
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
                origin.Y, 1.5, BodyNaturalTextHeight(item)));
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
        var rectangle = item.CaseBox is null ? fragment.Rectangle.Translate(new Vector(origin.X, origin.Y))
            : new Rect(origin.X + fragment.Rectangle.X, origin.Y, fragment.Rectangle.Width, BodyNaturalTextHeight(item));
        return (actualStart, actualEnd, rectangle);
    }
}
