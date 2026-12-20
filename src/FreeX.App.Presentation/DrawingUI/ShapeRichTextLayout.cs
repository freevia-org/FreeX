using System.Globalization;
using System.Text.RegularExpressions;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.DrawingUI;

public sealed record ShapeTextLayoutRun(string Text, PageTextFont Font, double Width, double BaselineShift,
    bool Underline, bool Visible)
{
    public bool DoubleUnderline { get; init; }
}

public sealed record ShapeTextLayoutLine(DrawingShapeTextHAlign Alignment, double Height, double Baseline,
    double Width, IReadOnlyList<ShapeTextLayoutRun> Runs)
{
    public bool RightToLeft { get; init; }
}

public readonly record struct ShapeVisualTextRun(ShapeTextLayoutRun Run, bool? RightToLeft);

/// <summary>Measures resolved shape text for positioned output, retaining formatting across line breaks.</summary>
public static class ShapeRichTextLayout
{
    private static readonly Regex Tokens = new(@"\r\n|[\r\n]|[^\S\r\n]+|[^\s]+", RegexOptions.Compiled);

    /// <summary>Splits styled runs at bidi boundaries and returns them in visual order.</summary>
    public static IReadOnlyList<ShapeVisualTextRun> VisualRuns(ShapeTextLayoutLine line, ITextMeasurer measurer)
    {
        var text = string.Concat(line.Runs.Select(run => run.Text));
        if (measurer is IBidirectionalTextMeasurer bidi &&
            bidi.GetBidiRuns(text, line.RightToLeft) is { Count: > 1 } directions)
        {
            var result = new List<ShapeVisualTextRun>();
            var covered = new bool[text.Length];
            foreach (var direction in directions)
            {
                if (direction.Start < 0 || direction.Length <= 0 || direction.Start > text.Length - direction.Length)
                    return Fallback();
                var pieces = new List<ShapeTextLayoutRun>();
                var offset = 0;
                foreach (var run in line.Runs)
                {
                    var start = Math.Max(offset, direction.Start);
                    var end = Math.Min(offset + run.Text.Length, direction.Start + direction.Length);
                    if (end > start)
                    {
                        for (var i = start; i < end; i++)
                        {
                            if (covered[i]) return Fallback();
                            covered[i] = true;
                        }
                        var part = run.Text.Substring(start - offset, end - start);
                        var width = Math.Max(0, measurer.Measure(part, run.Font.FontFamily, run.Font.FontSize,
                            run.Font.Bold, run.Font.Italic).Width);
                        pieces.Add(run with { Text = part, Width = width });
                    }
                    offset += run.Text.Length;
                }
                if (direction.RightToLeft) pieces.Reverse();
                result.AddRange(pieces.Select(piece => new ShapeVisualTextRun(piece, direction.RightToLeft)));
            }
            if (covered.All(value => value)) return result;
        }
        return Fallback();

        IReadOnlyList<ShapeVisualTextRun> Fallback()
        {
            var rtl = TextDirection.IsRightToLeftOnly(text);
            var ordered = rtl ? line.Runs.Reverse() : line.Runs;
            return ordered.Select(run => new ShapeVisualTextRun(run, rtl ? true : null)).ToArray();
        }
    }

    public static IReadOnlyList<ShapeTextLayoutLine> Layout(IReadOnlyList<ResolvedShapeTextParagraph> paragraphs,
        PageTextFont defaultFont, double textScale, double width, bool wrap, ITextMeasurer measurer)
    {
        var lines = new List<ShapeTextLayoutLine>();
        foreach (var paragraph in paragraphs)
        {
            var runs = new List<ShapeTextLayoutRun>();
            var lineWidth = 0d;
            var alignment = paragraph.Alignment ?? DrawingShapeTextHAlign.Left;

            void Flush()
            {
                var baseline = defaultFont.FontSize;
                var descent = defaultFont.FontSize * 0.2;
                foreach (var run in runs)
                {
                    baseline = Math.Max(baseline, run.Font.FontSize + run.BaselineShift);
                    var height = measurer.Measure("Ag", run.Font.FontFamily, run.Font.FontSize, run.Font.Bold, run.Font.Italic).Height;
                    if (!double.IsFinite(height) || height <= 0) height = run.Font.FontSize * 1.2;
                    descent = Math.Max(descent, height - run.Font.FontSize - run.BaselineShift);
                }
                lines.Add(new ShapeTextLayoutLine(alignment, baseline + descent, baseline, lineWidth, runs.ToArray())
                {
                    RightToLeft = paragraph.RightToLeft
                });
                runs.Clear();
                lineWidth = 0;
            }

            foreach (var inline in paragraph.Inlines)
            {
                if (inline.Kind == DrawingShapeTextInlineKind.Break) { Flush(); continue; }
                var style = inline.Style;
                var size = style.FontSizePoints is { } points && double.IsFinite(points) && points > 0
                    ? points * (96d / 72) * textScale : defaultFont.FontSize;
                var shift = (style.Baseline ?? 0) / 100000d * size;
                if (shift != 0) size *= 2d / 3;
                var color = style.Color is { } c ? new PresentationRgb(c.R, c.G, c.B) : defaultFont.Color;
                var font = new PageTextFont(style.FontFamily ?? defaultFont.FontFamily, size,
                    style.Bold ?? defaultFont.Bold, style.Italic ?? defaultFont.Italic, color);
                var visible = style.FillOverride?.Kind != DrawingShapeTextFillKind.NoFill;
                var underline = style.Underline is not null and not "none";
                var doubleUnderline = style.Underline == "dbl";

                double Measure(string value) => Math.Max(0, measurer.Measure(value, font.FontFamily, font.FontSize, font.Bold, font.Italic).Width);
                void Add(string value)
                {
                    var drawUnderline = underline && (style.Underline != "words" || !string.IsNullOrWhiteSpace(value));
                    if (runs.Count > 0 && runs[^1] is { } previous &&
                        previous.Font == font && previous.BaselineShift == shift &&
                        previous.Underline == drawUnderline && previous.DoubleUnderline == doubleUnderline && previous.Visible == visible)
                    {
                        var combined = previous.Text + value;
                        var combinedWidth = Measure(combined);
                        runs[^1] = previous with { Text = combined, Width = combinedWidth };
                        lineWidth += combinedWidth - previous.Width;
                        return;
                    }
                    var measured = Measure(value);
                    runs.Add(new ShapeTextLayoutRun(value, font, measured, shift, drawUnderline, visible) { DoubleUnderline = doubleUnderline });
                    lineWidth += measured;
                }

                foreach (Match match in Tokens.Matches(inline.Text))
                {
                    var token = match.Value;
                    if (token is "\r" or "\n" or "\r\n") { Flush(); continue; }
                    var tokenWidth = Measure(token);
                    if (wrap && width > 0 && lineWidth > 0 && lineWidth + tokenWidth > width)
                    {
                        Flush();
                        if (string.IsNullOrWhiteSpace(token)) continue;
                    }
                    if (wrap && width > 0 && tokenWidth > width)
                    {
                        var elements = StringInfo.GetTextElementEnumerator(token);
                        var part = "";
                        while (elements.MoveNext())
                        {
                            var element = elements.GetTextElement();
                            if (part.Length > 0 && Measure(part + element) > width)
                            {
                                Add(part);
                                Flush();
                                part = "";
                            }
                            part += element;
                        }
                        if (part.Length > 0) Add(part);
                    }
                    else Add(token);
                }
            }
            Flush();
        }
        return lines;
    }
}
