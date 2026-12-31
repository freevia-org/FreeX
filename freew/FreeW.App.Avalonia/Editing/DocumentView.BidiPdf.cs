using System.Text;
using Avalonia;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private static double BidiPdfBaseline(double top, BidiLine line, RunFormatting format)
    {
        var baseline = top + line.Layout.TextLines[0].Baseline;
        var em = (format.FontSizePt ?? DefaultFontSizePt) * PxPerPoint;
        return format.VerticalAlign switch
        {
            VerticalAlign.Superscript => baseline - em * (1 - SuperSubScale) * 0.6,
            VerticalAlign.Subscript => baseline + em * (1 - SuperSubScale) * 0.4,
            _ => baseline
        };
    }

    private RunFormatting ResolvePdfBidiFormat(RunFormatting format, bool hyperlink, RevisionKind revision,
        string? revisionAuthor, bool hasFormatRevision, string? formatAuthor,
        IReadOnlyDictionary<string, string> colors)
    {
        if (hyperlink)
            format = format with
            {
                ColorHex = string.IsNullOrWhiteSpace(format.ColorHex) ? HyperlinkColorHex : format.ColorHex,
                Underline = true
            };
        var policy = CurrentReviewDisplayPolicy;
        var decision = policy.RevisionDecision(revision);
        if (decision.IsRevisionStylingApplied)
            return format with
            {
                ColorHex = ReviewRevisionColorPlanner.ResolveColorHex(colors, revisionAuthor),
                Underline = format.Underline || decision.IsInsertionDecorationApplied,
                Strikethrough = format.Strikethrough || decision.IsDeletionDecorationApplied
            };
        if (hasFormatRevision && policy.ShouldHighlightFormattingChanges && string.IsNullOrWhiteSpace(format.ColorHex))
            return format with { ColorHex = ReviewRevisionColorPlanner.ResolveColorHex(colors, formatAuthor) };
        return format;
    }

    private void AddPdfNestedBidiLines(Action<int, double, double, double, double, double, RunFormatting, string,
        IReadOnlyList<PdfGlyphPlacement>?, (double Top, double Bottom)?, LinkInfo?, CellTextDirection, Point?, Rect?, double> emit)
    {
        using var fonts = new PdfBidiFontResolver();
        var policy = CurrentReviewDisplayPolicy;
        var colors = ReviewRevisionColorPlanner.BuildAuthorColors(_doc);
        RunFormatting Format(Cell cell) => ResolvePdfBidiFormat(cell.Fmt, cell.Link is { HasTarget: true },
            cell.Revision, cell.RevisionAuthor, cell.FormatRevision is not null, cell.FormatRevision?.Author, colors);
        foreach (var visual in _nestedBidiVisuals)
        {
            var page = PageIndexFromPageSpaceY(visual.Y);
            if (page < 0)
                continue;
            var elements = visual.Line.Elements;
            for (var first = 0; first < elements.Length;)
            {
                var start = elements[first];
                var cell = visual.Cells[start.Start];
                if (!policy.IsRevisionTextVisible(cell.Revision))
                {
                    first++;
                    continue;
                }
                var format = Format(cell);
                var typeface = fonts.Resolve(format, visual.Text.Substring(start.Start, start.Length));
                var last = first + 1;
                while (last < elements.Length)
                {
                    var previous = elements[last - 1];
                    var next = elements[last];
                    var adjacent = start.Rtl
                        ? Math.Abs(next.X + next.Width - previous.X) < 0.75
                        : Math.Abs(previous.X + previous.Width - next.X) < 0.75;
                    var nextCell = visual.Cells[next.Start];
                    if (next.Start != previous.Start + previous.Length
                        || !policy.IsRevisionTextVisible(nextCell.Revision) || nextCell.Link != cell.Link
                        || next.Rtl != start.Rtl || !adjacent || Format(nextCell) != format
                        || !ReferenceEquals(fonts.Resolve(format, visual.Text.Substring(next.Start, next.Length)), typeface))
                        break;
                    last++;
                }

                var end = elements[last - 1].Start + elements[last - 1].Length;
                var text = visual.Text[start.Start..end];
                var left = elements.Skip(first).Take(last - first).Min(e => e.X);
                var right = elements.Skip(first).Take(last - first).Max(e => e.X + e.Width);
                var fontSize = Math.Max(1, format.FontSizePt ?? DefaultFontSizePt);
                var clusters = SkiaTextClusterShaper.ShapeDirectional(text, typeface, fontSize, start.Rtl);
                var naturalWidth = clusters.Sum(c => c.Width);
                var scale = naturalWidth > 0 ? (right - left) / PxPerPoint / naturalWidth : 1;
                var glyphs = new List<PdfGlyphPlacement>();
                var advance = 0d;
                foreach (var cluster in clusters)
                {
                    foreach (var glyph in cluster.Glyphs)
                        glyphs.Add(glyph with { X = advance / fontSize + glyph.X * scale, TextOffset = cluster.TextOffset });
                    advance += cluster.Width * scale;
                }
                emit(page, visual.X + left, visual.Y, right - left, visual.Height,
                    BidiPdfBaseline(visual.Y, visual.Line, format),
                    format with { FontFamily = typeface.FamilyName }, text,
                    glyphs.Count > 0 ? glyphs : null, visual.Clip, cell.Link, CellTextDirection.Horizontal, null, null, 1);
                first = last;
            }
        }
    }

    private void AddPdfBidiLines(Action<int, double, double, double, double, double, RunFormatting, string,
        IReadOnlyList<PdfGlyphPlacement>?, (double Top, double Bottom)?, LinkInfo?, CellTextDirection, Point?, Rect?, double> emit)
    {
        var policy = CurrentReviewDisplayPolicy;
        var colors = ReviewRevisionColorPlanner.BuildAuthorColors(_doc);
        using var fonts = new PdfBidiFontResolver();
        string ElementText(int index, BidiElement element)
        {
            var chars = new char[element.Length];
            for (var i = 0; i < chars.Length; i++) chars[i] = _placed[index + element.Start + i].Ch;
            return new string(chars);
        }
        RunFormatting PdfFormat(PlacedChar glyph) => ResolvePdfBidiFormat(glyph.Fmt, glyph.IsHyperlink,
            glyph.Revision, glyph.RevisionAuthor, glyph.HasFormatRevision, glyph.FormatRevisionAuthor, colors);
        for (var index = 0; index < _placed.Count; index++)
        {
            var anchor = _placed[index];
            if (anchor.BidiLayout is not { } line || line.Elements.Length == 0)
                continue;

            var page = PageIndexFromPageSpaceY(anchor.CellTextRotationCenter?.Y ?? anchor.Y);
            if (page < 0) continue;
            var origin = anchor.X + anchor.BidiOriginOffset;
            var elements = line.Elements;
            for (var first = 0; first < elements.Length;)
            {
                var start = elements[first];
                var placed = _placed[index + start.Start];
                if (!policy.RevisionDecision(placed.Revision).IsTextVisible)
                {
                    first++;
                    continue;
                }
                var format = PdfFormat(placed);
                var typeface = fonts.Resolve(format, ElementText(index, start));
                var last = first + 1;
                while (last < elements.Length)
                {
                    var previous = elements[last - 1];
                    var next = elements[last];
                    // Keep expanded spaces separate so PDF glyph scaling does not stretch words.
                    if (line.Tracking is not null && (_placed[index + previous.Start].Ch == ' '
                        || _placed[index + next.Start].Ch == ' '))
                        break;
                    var adjacent = start.Rtl
                        ? Math.Abs(next.X + next.Width - previous.X) < 0.75
                        : Math.Abs(previous.X + previous.Width - next.X) < 0.75;
                    var nextPlaced = _placed[index + next.Start];
                    if (next.Start != previous.Start + previous.Length
                        || !policy.RevisionDecision(nextPlaced.Revision).IsTextVisible
                        || next.Rtl != start.Rtl || next.Scale != start.Scale || !adjacent || PdfFormat(nextPlaced) != format
                        || nextPlaced.Link != placed.Link || nextPlaced.Revision != placed.Revision
                        || !ReferenceEquals(fonts.Resolve(format, ElementText(index, next)), typeface))
                        break;
                    last++;
                }

                var end = elements[last - 1].Start + elements[last - 1].Length;
                if (format.Hidden || !policy.RevisionDecision(placed.Revision).IsTextVisible)
                {
                    first = last;
                    continue;
                }
                var text = new StringBuilder();
                for (var i = start.Start; i < end; i++) text.Append(_placed[index + i].Ch);
                var left = elements.Skip(first).Take(last - first).Min(e => e.X);
                var right = elements.Skip(first).Take(last - first).Max(e => e.X + e.Width);
                var fontSize = Math.Max(1, format.FontSizePt ?? DefaultFontSizePt);
                var pdfFormat = format with { FontFamily = typeface.FamilyName };
                var clusters = SkiaTextClusterShaper.ShapeDirectional(text.ToString(), typeface, fontSize, start.Rtl);
                var naturalWidth = clusters.Sum(c => c.Width);
                var scale = naturalWidth > 0 ? (right - left) / PxPerPoint / naturalWidth / start.Scale : 1;
                var glyphs = new List<PdfGlyphPlacement>();
                var advance = 0d;
                foreach (var cluster in clusters)
                {
                    foreach (var glyph in cluster.Glyphs)
                        glyphs.Add(glyph with { X = advance / fontSize + glyph.X * scale, TextOffset = cluster.TextOffset });
                    advance += cluster.Width * scale;
                }
                emit(page, origin + left, anchor.Y, right - left, anchor.LineHeight,
                    BidiPdfBaseline(anchor.Y, line, pdfFormat), pdfFormat, text.ToString(),
                    glyphs.Count > 0 ? glyphs : null, placed.PaintClip, placed.Link,
                    placed.CellTextDirection, placed.CellTextRotationCenter, placed.CellTextClip, start.Scale);
                first = last;
            }
        }
    }
}
