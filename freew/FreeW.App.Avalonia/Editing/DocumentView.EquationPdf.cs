using Avalonia;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // A math family name is not source ownership: ordinary authored text can use that family too.
    // Reuse the complete paragraph's display projection, retaining its original display offsets.
    private sealed class EquationPdfSources(DocumentView owner)
    {
        private readonly Dictionary<(Paragraph, int, bool), List<(int Start, int End)>> _ranges = [];

        internal bool Contains(PlacedChar glyph)
        {
            var paragraph = glyph.BodyTarget?.Source ?? glyph.NoteTarget?.Address.Paragraph
                ?? (glyph.IsCell ? owner.GetCellParagraph(glyph.Block, glyph.CellRow,
                    glyph.CellCol, glyph.CellParaIdx)
                    : glyph.Block >= 0 && glyph.Block < owner._doc.Blocks.Count
                        ? owner._doc.Blocks[glyph.Block] as Paragraph : null);
            if (paragraph is null)
            {
                if (glyph.EquationElement is not null)
                    throw new InvalidOperationException("The equation's source paragraph is no longer available.");
                return false;
            }
            var key = (paragraph, glyph.Block, glyph.IsCell);
            if (!_ranges.TryGetValue(key, out var ranges))
            {
                ranges = [];
                var offset = 0;
                for (var index = 0; index < paragraph.Runs.Count; index++)
                {
                    var run = paragraph.Runs[index];
                    var projection = owner.ResolveRunDisplayProjection(paragraph, run, index,
                        glyph.Block, glyph.IsCell);
                    var end = checked(offset + projection.DisplayText.Length);
                    if (run.Equation is not null) ranges.Add((offset, end));
                    offset = end;
                }
                _ranges.Add(key, ranges);
            }
            var local = glyph.IsCell ? glyph.CellParaOffset : glyph.Offset;
            var contained = ranges.Any(range => local >= range.Start && local < range.End);
            if (!contained && glyph.EquationElement is not null)
                throw new InvalidOperationException("The equation's display placement no longer matches its source.");
            return contained;
        }
    }

    private IReadOnlyList<PdfDrawOp> RecordEquationPdfGlyph(PlacedChar glyph, int placedIndex,
        int page, double pageHeightPt, ShapedPdfExportSource fonts, ReviewDisplayPolicy reviewPolicy,
        IReadOnlyDictionary<string, string> revisionColors)
    {
        if (IsTextHiddenInCurrentView(glyph.Fmt)) return [];
        var decision = reviewPolicy.RevisionDecision(glyph.Revision);
        var formatting = glyph.IsHyperlink ? glyph.Fmt with
        {
            ColorHex = string.IsNullOrWhiteSpace(glyph.Fmt.ColorHex) ? HyperlinkColorHex : glyph.Fmt.ColorHex,
            Underline = true,
        } : glyph.Fmt;
        var drawY = glyph.Y;
        if (glyph.Fmt.VerticalAlign == VerticalAlign.Superscript)
        {
            formatting = formatting with { FontSizePt = (formatting.FontSizePt ?? DefaultFontSizePt) * SuperSubScale };
            drawY += glyph.LineHeight * SuperYRaiseFraction;
        }
        else if (glyph.Fmt.VerticalAlign == VerticalAlign.Subscript)
        {
            formatting = formatting with { FontSizePt = (formatting.FontSizePt ?? DefaultFontSizePt) * SuperSubScale };
            drawY += glyph.LineHeight * SubYLowerFraction;
        }
        var revisionColor = ReviewRevisionColorPlanner.ResolveColorHex(revisionColors, glyph.RevisionAuthor);
        if (decision.IsRevisionStylingApplied) formatting = formatting with { ColorHex = revisionColor };
        var formatHighlighted = glyph.HasFormatRevision && reviewPolicy.ShouldHighlightFormattingChanges;
        var formatColor = ReviewRevisionColorPlanner.ResolveColorHex(revisionColors, glyph.FormatRevisionAuthor);
        if (formatHighlighted && string.IsNullOrWhiteSpace(formatting.ColorHex))
            formatting = formatting with { ColorHex = formatColor };
        var baselineOffset = RunBaselinePositionPlanner.ResolveOffsetDip(formatting, PxPerPoint);
        var positioned = Math.Abs(baselineOffset) < 0.001 ? glyph : glyph with { Y = glyph.Y + baselineOffset };
        var decoration = RunDecorationVisualPlanner.Build(glyph.Fmt, PxPerPoint);

        // Record the existing painter while its measured fonts/layout are alive. The same native
        // recursive math drawing supplies fractions, radicals, matrices and their vector strokes;
        // neither the U+FFFC layout stop nor a second approximation is a printable equation.
        if (!TryRecordPdfGlyphText(context =>
        {
            if (decoration.HasBackground)
                context.FillRectangle(BrushFor(decoration.BackgroundColorHex),
                    new Rect(glyph.X, glyph.Y, Math.Max(1, glyph.W), glyph.LineHeight));
            if (glyph.EquationElement is { } element)
            {
                DrawEquationVisualElement(context, element,
                    new Rect(glyph.X, glyph.Y, glyph.W, glyph.LineHeight), formatting);
                return;
            }
            context.DrawText(Build(glyph.Ch.ToString(), formatting, glyph.Fmt),
                new Point(glyph.X, drawY + baselineOffset));
            DrawCharacterBorder(context, placedIndex, glyph, decoration);
            if (formatting.Underline)
                DrawDecoration(context, positioned, positioned.Y + glyph.LineHeight * 0.82, formatting);
            DrawStrikethroughDecorations(context, positioned, formatting);
            DrawRevisionDecoration(context, positioned, decision, revisionColor);
            if (formatHighlighted) DrawFormatRevisionDecoration(context, positioned, formatColor);
        }, page, pageHeightPt, fonts, out var operations))
            throw new NotSupportedException("PDF export cannot preserve an equation's physical font or drawing operations.");
        return operations;
    }
}
