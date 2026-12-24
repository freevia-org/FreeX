using System.Globalization;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.Text;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

public sealed record PrintedRichCellTextSpan(
    string Text, double X, double Baseline, double Width, PageTextFont Font,
    bool Underline, bool Strikethrough)
{
    public int SourceOffset { get; init; }
    public bool DoubleUnderline { get; init; }
    public bool RightToLeft { get; init; }
    public bool DirectionResolved { get; init; }
}

public sealed record PrintedRichCellTextLayout(
    IReadOnlyList<PrintedRichCellTextSpan> Spans, LayoutRect? Clip)
{
    public PrintedCellTextRotation? Rotation { get; init; }
    public string SourceText { get; init; } = "";
}

/// <summary>Applies workbook rich-text formatting to the lines of a printed cell.</summary>
public static class PrintedRichCellTextPlanner
{
    private sealed record Piece(string Text, double Width, PageTextFont Font, ResolvedCellTextRun Run);
    private sealed record Line(int Start, int Length, double Baseline, double X, double Width);

    /// <summary>Uses the shared span layout for plain text whose expanded spaces cross bidi runs.</summary>
    public static IReadOnlyList<ResolvedCellTextRun>? CreateExpandedPlainRuns(
        string text, CellStyle style, bool rightToLeft, ITextMeasurer measurer, WorkbookTheme theme)
    {
        if (style.TextRotation != 0 ||
            style.HorizontalAlignment is not (HorizontalAlignment.Justify or HorizontalAlignment.Distributed) ||
            measurer is not IBidirectionalTextMeasurer bidi ||
            !text.Split(['\r', '\n']).Any(line =>
                bidi.GetBidiRuns(line, rightToLeft)?.Any(run => run.RightToLeft) == true))
            return null;

        return [new ResolvedCellTextRun(text, style.Bold, style.Italic,
            style.Underline && !style.AccountingUnderline, style.Strikethrough,
            style.ResolveEffectiveFontName(theme), style.FontSize, style.FontSize,
            style.ResolveFontColor(theme), CellTextRunVertAlign.None)
        { DoubleUnderline = style.DoubleUnderline && !style.AccountingUnderline }];
    }

    public static PrintedRichCellTextLayout? Plan(
        string displayText, IReadOnlyList<ResolvedCellTextRun> runs, PrintedCellTextLayout layout,
        CellStyle style, bool rightToLeft, PresentationRgb? forcedColor, ITextMeasurer measurer,
        LayoutRect bounds, double inset, double iconGutter, ConditionalFormatStylePlan? conditionalStyle = null,
        double? unshrunkFontSize = null)
    {
        var formattedRuns = FormattedRichTextRuns.Resolve(displayText, style.NumberFormat, runs);
        if (formattedRuns is null)
            return null;

        runs = CellRichRunLayoutPlanner.ApplyCellScript(formattedRuns, style);

        if (CellTextOrientationLayoutPlanner.IsStackedTextRotation(style.TextRotation))
        {
            runs = CellRichRunLayoutPlanner.StackText(runs);
            displayText = string.Concat(runs.Select(r => r.Text));
        }

        var alignment = CellTextOrientationLayoutPlanner.ResolveEffectiveHorizontalAlignment(
            style.HorizontalAlignment, false, rightToLeft);
        var scale = layout.FontSize / Math.Max(1, style.FontSize);
        var justify = alignment == HorizontalAlignment.Justify;
        var distributed = alignment == HorizontalAlignment.Distributed && style.TextRotation == 0;
        var fitRichText = style.ShrinkToFit && !style.WrapText && !justify && !distributed && style.TextRotation == 0 &&
            alignment != HorizontalAlignment.Fill;
        if (fitRichText)
        {
            // The plain-text layout measures the base font. Rich runs can have different
            // sizes and faces, so fit their combined width using the original base size.
            var originalScale = (unshrunkFontSize ?? layout.FontSize) / Math.Max(1, style.FontSize);
            var width = 0.0;
            var lineWidth = 0.0;
            var previousWasCr = false;
            foreach (var run in runs)
            {
                var start = 0;
                for (var index = 0; index <= run.Text.Length; index++)
                {
                    if (index < run.Text.Length && run.Text[index] is not ('\r' or '\n'))
                        continue;
                    if (index > start)
                    {
                        lineWidth += measurer.Measure(run.Text[start..index], run.FontName,
                            run.RenderedFontSize * originalScale,
                            conditionalStyle?.BoldOverride ?? (run.Bold || conditionalStyle?.Bold == true),
                            conditionalStyle?.ItalicOverride ?? (run.Italic || conditionalStyle?.Italic == true)).Width;
                        previousWasCr = false;
                    }
                    if (index == run.Text.Length)
                        break;
                    var character = run.Text[index];
                    if (character != '\n' || !previousWasCr)
                    {
                        width = Math.Max(width, lineWidth);
                        lineWidth = 0;
                    }
                    previousWasCr = character == '\r';
                    start = index + 1;
                }
            }
            width = Math.Max(width, lineWidth);
            var indent = alignment is HorizontalAlignment.Center or HorizontalAlignment.Justify or HorizontalAlignment.Distributed
                ? 0 : style.IndentLevel * 8 * (72.0 / 96.0) * inset;
            var available = Math.Max(1, bounds.Width - 4 * inset - indent - iconGutter);
            scale = originalScale * (width > available ? available / width : 1);
        }

        List<Piece> Pieces(int start, int length)
        {
            var pieces = new List<Piece>();
            var runStart = 0;
            foreach (var run in runs)
            {
                var runEnd = runStart + run.Text.Length;
                var from = Math.Max(start, runStart);
                var to = Math.Min(start + length, runEnd);
                if (to > from)
                {
                    var text = run.Text.Substring(from - runStart, to - from);
                    var font = new PageTextFont(run.FontName, Math.Max(0.1, run.RenderedFontSize * scale),
                        conditionalStyle?.BoldOverride ?? (run.Bold || conditionalStyle?.Bold == true),
                        conditionalStyle?.ItalicOverride ?? (run.Italic || conditionalStyle?.Italic == true),
                        forcedColor ?? PresentationRgb.FromCellColor(run.FontColor));
                    var width = measurer.Measure(text, font.FontFamily, font.FontSize, font.Bold, font.Italic).Width;
                    pieces.Add(new(text, width, font, run));
                }
                runStart = runEnd;
                if (runStart >= start + length) break;
            }
            return pieces;
        }

        var lines = new List<Line>();
        LayoutRect? clip = layout.Clip;
        PrintedCellTextRotation? rotation = layout.Rotation;
        if (layout.Rotation is not null)
        {
            var indent = alignment is HorizontalAlignment.Center or HorizontalAlignment.Justify or HorizontalAlignment.Distributed
                ? 0 : style.IndentLevel * 8 * (72.0 / 96.0) * inset;
            var available = style.WrapText
                ? Math.Max(1, bounds.Width - 4 * inset - indent - iconGutter)
                : double.PositiveInfinity;
            var ranges = Wrap(displayText, available, (start, length) => Pieces(start, length).Sum(p => p.Width));
            var widths = ranges.Select(r => Pieces(r.Start, r.Length).Sum(p => p.Width)).ToArray();
            var sizes = ranges.Select(r => Math.Max(layout.FontSize,
                Pieces(r.Start, r.Length).Select(p => p.Font.FontSize).DefaultIfEmpty(0).Max())).ToArray();
            var heights = sizes.Select(s => s * PrintedCellTextLayoutPlanner.LineHeightRatio).ToArray();
            var maxWidth = widths.DefaultIfEmpty(0).Max();
            var orientation = CellTextOrientationLayoutPlanner.CalculateLayout(
                new CellTextLayoutRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height),
                maxWidth, heights.Sum(), style.HorizontalAlignment, style.VerticalAlignment,
                false, indent, style.TextRotation, rightToLeft);
            var origin = new LayoutPoint(orientation.TextPoint.X, orientation.TextPoint.Y);
            rotation = new PrintedCellTextRotation(origin, orientation.TransformAngle);
            var top = origin.Y;
            for (var i = 0; i < ranges.Count; i++)
            {
                var x = origin.X + (alignment switch
                {
                    HorizontalAlignment.Right => maxWidth - widths[i],
                    HorizontalAlignment.Center or HorizontalAlignment.Justify or HorizontalAlignment.Distributed =>
                        (maxWidth - widths[i]) / 2,
                    _ => 0
                });
                lines.Add(new(ranges[i].Start, ranges[i].Length,
                    top + sizes[i] * PrintedCellTextLayoutPlanner.AscentRatio, x, widths[i]));
                top += heights[i];
            }
            clip = bounds;
        }
        else if (style.HorizontalAlignment == HorizontalAlignment.Fill && layout.Lines.Count > 0)
        {
            var unitWidth = Pieces(0, displayText.Length).Sum(p => p.Width);
            var available = Math.Max(1, bounds.Width - 4 * inset);
            var repeats = unitWidth > 0 ? Math.Max(1, (int)Math.Floor(available / unitWidth)) : 1;
            var originalRuns = runs;
            runs = Enumerable.Repeat(originalRuns, repeats).SelectMany(r => r).ToArray();
            displayText = string.Concat(Enumerable.Repeat(displayText, repeats));
            lines.Add(new(0, displayText.Length, layout.Lines[0].Baseline, bounds.Left + 2 * inset, unitWidth * repeats));
            clip = bounds;
        }
        else if (layout.Rotation is null && (style.WrapText || justify || distributed || displayText.Contains('\n') || displayText.Contains('\r')))
        {
            var pad = 2 * inset;
            var indent = alignment is HorizontalAlignment.Center or HorizontalAlignment.Justify
                ? 0 : style.IndentLevel * 8 * (72.0 / 96.0) * inset;
            var available = style.WrapText || justify || distributed
                ? Math.Max(1, bounds.Width - 2 * pad - (distributed ? 2 * indent : indent) - iconGutter) : double.PositiveInfinity;
            var ranges = Wrap(displayText, available, (start, length) => Pieces(start, length).Sum(p => p.Width));
            var sizes = ranges.Select(r => Math.Max(fitRichText ? style.FontSize * scale : layout.FontSize,
                Pieces(r.Start, r.Length).Select(p => p.Font.FontSize).DefaultIfEmpty(0).Max())).ToArray();
            var heights = sizes.Select(s => s * PrintedCellTextLayoutPlanner.LineHeightRatio).ToArray();
            var totalHeight = heights.Sum();
            var lineGap = PrintedCellVerticalSpacing.Gap(style.VerticalAlignment, bounds.Height, totalHeight, ranges.Count, inset);
            var top = style.VerticalAlignment switch
            {
                VerticalAlignment.Top or VerticalAlignment.Justify => bounds.Top + inset,
                VerticalAlignment.Distributed when ranges.Count > 1 => bounds.Top + inset,
                VerticalAlignment.Center or VerticalAlignment.Distributed => bounds.Top + (bounds.Height - totalHeight) / 2,
                _ => bounds.Bottom - 3 * inset - totalHeight
            };
            for (var i = 0; i < ranges.Count; i++)
            {
                var range = ranges[i];
                var width = Pieces(range.Start, range.Length).Sum(p => p.Width);
                var expand = distributed && displayText.AsSpan(range.Start, range.Length).Trim(' ').Contains(' ') && width < available;
                var x = alignment switch
                {
                    HorizontalAlignment.Right => bounds.Right - pad - indent - width,
                    HorizontalAlignment.Center => bounds.Left + (bounds.Width - width) / 2,
                    HorizontalAlignment.Distributed when !expand =>
                        bounds.Left + (bounds.Width - width) / 2,
                    _ => bounds.Left + pad + indent + iconGutter
                };
                lines.Add(new(range.Start, range.Length, top + sizes[i] * PrintedCellTextLayoutPlanner.AscentRatio, x, width));
                top += heights[i] + lineGap;
            }
            clip = bounds;
        }
        else
        {
            var offset = 0;
            foreach (var line in layout.Lines)
            {
                var start = displayText.IndexOf(line.Text, offset, StringComparison.Ordinal);
                if (start < 0) return null;
                var width = Pieces(start, line.Text.Length).Sum(p => p.Width);
                var x = line.X + (alignment switch
                {
                    HorizontalAlignment.Right => line.Width - width,
                    HorizontalAlignment.Center or HorizontalAlignment.Distributed =>
                        (line.Width - width) / 2,
                    _ => 0
                });
                var baseline = line.Baseline;
                if (fitRichText)
                {
                    var size = runs.Max(run => run.RenderedFontSize * scale);
                    var height = size * PrintedCellTextLayoutPlanner.LineHeightRatio;
                    baseline = style.VerticalAlignment switch
                    {
                        VerticalAlignment.Top or VerticalAlignment.Justify =>
                            bounds.Top + inset + size * PrintedCellTextLayoutPlanner.AscentRatio,
                        VerticalAlignment.Center or VerticalAlignment.Distributed => bounds.Top + (bounds.Height - height) / 2 + size * PrintedCellTextLayoutPlanner.AscentRatio,
                        _ => bounds.Bottom - 3 * inset
                    };
                    clip = bounds;
                }
                lines.Add(new(start, line.Text.Length, baseline, x, width));
                offset = start + line.Text.Length;
            }
        }

        var spans = new List<PrintedRichCellTextSpan>();
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var x = line.X;
            var sourceOffset = line.Start;
            var extraSpace = 0d;
            if (distributed && layout.Rotation is null && displayText.AsSpan(line.Start, line.Length).Trim(' ').Contains(' '))
            {
                var spaces = displayText.AsSpan(line.Start, line.Length).Count(' ');
                var indent = style.IndentLevel * 8 * (72.0 / 96.0) * inset;
                if (spaces > 0)
                    extraSpace = Math.Max(0, bounds.Width - 4 * inset - 2 * indent - iconGutter - line.Width) / spaces;
            }
            if (justify && layout.Rotation is null && lineIndex + 1 < lines.Count)
            {
                var end = line.Start + line.Length;
                var next = lines[lineIndex + 1].Start;
                var spaces = displayText.AsSpan(line.Start, line.Length).Count(' ');
                if (next >= end && spaces > 0 && !displayText.AsSpan(end, next - end).ContainsAny('\r', '\n'))
                    extraSpace = Math.Max(0, bounds.Width - 4 * inset - iconGutter - line.Width) / spaces;
            }
            var linePieces = new List<Piece>();
            if (extraSpace > 0)
            {
                var position = line.Start;
                var end = line.Start + line.Length;
                while (position < end)
                {
                    var space = displayText.IndexOf(' ', position, end - position);
                    var stop = space < 0 ? end : space + 1;
                    var pieces = Pieces(position, stop - position);
                    if (space >= 0 && pieces.Count > 0)
                        pieces[^1] = pieces[^1] with { Width = pieces[^1].Width + extraSpace };
                    linePieces.AddRange(pieces);
                    position = stop;
                }
            }
            else
                linePieces.AddRange(Pieces(line.Start, line.Length));
            // Resolve direction before placing styled spans, including justified lines.
            // Separate spaces when expanding them so their extra width follows visual order.
            if (measurer is IBidirectionalTextMeasurer bidi &&
                bidi.GetBidiRuns(displayText.Substring(line.Start, line.Length), rightToLeft) is { } visualRuns &&
                (visualRuns.Count > 1 || (extraSpace > 0 && visualRuns.Count == 1 && visualRuns[0].RightToLeft)))
            {
                List<Piece> VisualPieces(int start, int length)
                {
                    if (extraSpace <= 0) return Pieces(start, length);
                    var result = new List<Piece>();
                    var end = start + length;
                    for (var position = start; position < end;)
                    {
                        var space = displayText.IndexOf(' ', position, end - position);
                        var stop = space < 0 ? end : space;
                        if (stop > position) result.AddRange(Pieces(position, stop - position));
                        if (space < 0) break;
                        result.AddRange(Pieces(space, 1).Select(piece => piece with { Width = piece.Width + extraSpace }));
                        position = space + 1;
                    }
                    return result;
                }
                var positioned = new List<PrintedRichCellTextSpan>();
                var cursor = line.X;
                foreach (var visual in visualRuns)
                {
                    if (visual.Start < 0 || visual.Length <= 0 || visual.Start > line.Length - visual.Length)
                    {
                        positioned.Clear();
                        break;
                    }
                    var offset = line.Start + visual.Start;
                    var pieces = VisualPieces(offset, visual.Length);
                    var indexed = new List<(Piece Piece, int Offset)>();
                    foreach (var piece in pieces)
                    {
                        indexed.Add((piece, offset));
                        offset += piece.Text.Length;
                    }
                    if (visual.RightToLeft) indexed.Reverse();
                    foreach (var (piece, source) in indexed)
                    {
                        var shift = piece.Run.VertAlign switch
                        {
                            CellTextRunVertAlign.Superscript => -piece.Run.BaseFontSize * scale * 0.33,
                            CellTextRunVertAlign.Subscript => piece.Run.BaseFontSize * scale * 0.14,
                            _ => 0
                        };
                        positioned.Add(new(piece.Text, cursor, line.Baseline + shift, piece.Width, piece.Font,
                            conditionalStyle?.UnderlineOverride ?? (piece.Run.Underline || conditionalStyle?.Underline == true),
                            conditionalStyle?.StrikethroughOverride ?? piece.Run.Strikethrough)
                        {
                            SourceOffset = source,
                            DoubleUnderline = conditionalStyle?.UnderlineOverride != false && piece.Run.DoubleUnderline,
                            RightToLeft = visual.RightToLeft,
                            DirectionResolved = true
                        });
                        cursor += piece.Width;
                    }
                }
                if (positioned.Sum(span => span.Text.Length) == line.Length)
                {
                    spans.AddRange(positioned.OrderBy(span => span.SourceOffset));
                    continue;
                }
            }
            // Keep spans in logical order for selection and search while positioning
            // RTL-only styled pieces from the right edge of the line.
            var rtl = TextDirection.IsRightToLeftOnly(displayText.Substring(line.Start, line.Length));
            if (rtl) x += linePieces.Sum(piece => piece.Width);
            foreach (var piece in linePieces)
            {
                if (rtl) x -= piece.Width;
                var shift = piece.Run.VertAlign switch
                {
                    CellTextRunVertAlign.Superscript => -piece.Run.BaseFontSize * scale * 0.33,
                    CellTextRunVertAlign.Subscript => piece.Run.BaseFontSize * scale * 0.14,
                    _ => 0
                };
                spans.Add(new(piece.Text, x, line.Baseline + shift, piece.Width, piece.Font,
                    conditionalStyle?.UnderlineOverride ?? (piece.Run.Underline || conditionalStyle?.Underline == true),
                    conditionalStyle?.StrikethroughOverride ?? piece.Run.Strikethrough)
                {
                    SourceOffset = sourceOffset,
                    DoubleUnderline = conditionalStyle?.UnderlineOverride != false && piece.Run.DoubleUnderline,
                    RightToLeft = rtl
                });
                sourceOffset += piece.Text.Length;
                if (!rtl) x += piece.Width;
            }
        }
        return spans.Count == 0 ? null : new(spans, clip) { Rotation = rotation, SourceText = displayText };
    }

    private static List<(int Start, int Length)> Wrap(string text, double width, Func<int, int, double> measure)
    {
        var lines = new List<(int, int)>();
        var start = 0;
        while (start < text.Length)
        {
            var hardEnd = start;
            while (hardEnd < text.Length && text[hardEnd] is not ('\r' or '\n')) hardEnd++;
            if (start == hardEnd)
                lines.Add((start, 0));
            while (start < hardEnd)
            {
                var elements = StringInfo.ParseCombiningCharacters(text[start..hardEnd]);
                var low = 1;
                var high = elements.Length;
                while (low < high)
                {
                    var middle = (low + high + 1) / 2;
                    var length = middle == elements.Length ? hardEnd - start : elements[middle];
                    if (measure(start, length) <= width) low = middle;
                    else high = middle - 1;
                }
                var end = low == elements.Length ? hardEnd : start + elements[low];
                if (end < hardEnd)
                {
                    var breakAt = end;
                    while (breakAt > start && !char.IsWhiteSpace(text[breakAt])) breakAt--;
                    if (breakAt > start) end = breakAt;
                }
                lines.Add((start, end - start));
                start = end;
                while (start < hardEnd && text[start] == ' ') start++;
            }
            if (start < text.Length && text[start] == '\r') start++;
            if (start < text.Length && text[start] == '\n') start++;
        }
        return lines;
    }
}
