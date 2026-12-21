using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record NativeShapeParagraph(TextLayout Layout, double X, double Y, TrackedShapeLine? Tracking = null)
    {
        public void Draw(DrawingContext context, Point origin)
        {
            if (Tracking is { } tracked) tracked.Draw(context, origin);
            else Layout.Draw(context, origin);
        }
    }

    private bool TryBuildNativeShapeText(
        DrawingObjectTextPlan plan, double width, double height,
        out IReadOnlyList<NativeShapeParagraph> paragraphs, out DrawingObjectTextLayoutPlan geometry)
    {
        paragraphs = [];
        geometry = null!;
        // Simple Latin text retains the existing shared layout. Complex scripts need the
        // platform shaper to see the entire paragraph, including adjacent formatting runs.
        if (!plan.Text.Any(NeedsContextualShape) && !plan.Paragraphs.Any(p => p.Rtl))
            return false;

        var source = plan.Paragraphs.Count > 0
            ? plan.Paragraphs
            : [new DrawingObjectTextParagraphPlan(FreeW.Core.Model.TextAlignment.Left,
                [new DrawingObjectTextRunPlan(plan.Text, RunFormatting.Default, 0, 0)])];
        var layouts = new List<NativeShapeParagraph>();
        var glyphs = new List<DrawingObjectTextGlyphPlan>();
        var carets = new List<DrawingObjectTextCaretStopPlan>();
        var decorations = new List<DrawingObjectParagraphDecoration>();
        var inset = DrawingObjectTextLayoutPlanner.TextInsetDip;
        var contentWidth = Math.Max(1, width - inset * 2);
        var y = 0d;
        var lineIndex = 0;
        for (var paragraphIndex = 0; paragraphIndex < source.Count; paragraphIndex++)
        {
            var paragraph = source[paragraphIndex];
            if (paragraph.Runs.Count == 0)
                paragraph = paragraph with
                {
                    Runs = [new DrawingObjectTextRunPlan(string.Empty, RunFormatting.Default, paragraphIndex, 0)]
                };
            var text = string.Concat(paragraph.Runs.Select(run => run.Text));
            var starts = new int[paragraph.Runs.Count];
            for (var i = 1; i < starts.Length; i++)
                starts[i] = starts[i - 1] + paragraph.Runs[i - 1].Text.Length;

            int RunAt(int offset, bool end)
            {
                for (var i = 0; i < starts.Length - 1; i++)
                    if (offset < starts[i + 1] || (end && offset == starts[i + 1]))
                        return i;
                return starts.Length - 1;
            }

            var display = new System.Text.StringBuilder(text.Length);
            var displayRuns = new List<(int Start, int Length, RunFormatting Formatting)>();
            for (var offset = 0; offset < text.Length;)
            {
                var element = StringInfo.GetNextTextElement(text, offset);
                var f = paragraph.Runs[RunAt(offset, false)].Formatting;
                var resolved = DrawingObjectTextTypography.Resolve(element, f, DefaultFontSizePt);
                display.Append(resolved.Text);
                if (displayRuns.Count > 0 && displayRuns[^1].Formatting == resolved.Formatting)
                {
                    var previous = displayRuns[^1];
                    displayRuns[^1] = (previous.Start, previous.Length + element.Length, previous.Formatting);
                }
                else
                    displayRuns.Add((offset, element.Length, resolved.Formatting));
                offset += element.Length;
            }
            var displayText = display.ToString();
            var trackingValues = paragraph.Runs.Select(r => RunCharacterSpacingPlanner.ResolveAdvanceDip(r.Formatting))
                .Distinct().ToArray();
            var nativeTracking = trackingValues.Length == 1 ? trackingValues[0] : 0;
            var mixedTracking = trackingValues.Length > 1;

            static Typeface Face(RunFormatting f) => new(
                f.FontFamily is { Length: > 0 } family ? new FontFamily(family) : FontFamily.Default,
                f.Italic ? FontStyle.Italic : FontStyle.Normal,
                f.Bold ? FontWeight.Bold : FontWeight.Normal);
            var format = paragraph.Runs[0].Formatting;
            var marker = paragraph.ListMarkerText;
            var markerWidth = marker is { Length: > 0 }
                ? Math.Max(1, Build(marker, format).WidthIncludingTrailingWhitespace) : 0;
            var indent = markerWidth > 0
                ? DrawingObjectParagraphGeometry.ListIndent(paragraph.Formatting, paragraph.ListLevel, markerWidth) : 0;
            var rtl = paragraph.Rtl || text.FirstOrDefault(c => char.IsLetter(c)) is >= '\u0590' and <= '\u08ff'
                or >= '\ufb1d' and <= '\ufdff' or >= '\ufe70' and <= '\ufeff';
            var (left, rightInset) = DrawingObjectParagraphGeometry.Insets(
                paragraph.Formatting, indent, rtl, firstLine: false);
            var gap = DrawingObjectParagraphGeometry.GapBefore(
                paragraphIndex > 0 ? source[paragraphIndex - 1] : null, paragraph);
            y += gap;
            var paragraphTop = inset + y;
            var alignment = paragraph.Alignment switch
            {
                FreeW.Core.Model.TextAlignment.Center => global::Avalonia.Media.TextAlignment.Center,
                FreeW.Core.Model.TextAlignment.Right => global::Avalonia.Media.TextAlignment.Right,
                FreeW.Core.Model.TextAlignment.Justify => global::Avalonia.Media.TextAlignment.Justify,
                FreeW.Core.Model.TextAlignment.Left when paragraph.Rtl && !paragraph.AlignmentIsSet
                    => global::Avalonia.Media.TextAlignment.Right,
                _ => global::Avalonia.Media.TextAlignment.Left
            };
            var flow = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            var naturalHeight = paragraph.Runs.Max(r => Build("Ag", r.Formatting).Height);
            var lineHeight = paragraph.Formatting.LineSpacingIsSet
                || paragraph.Formatting.LineRule != LineSpacingRule.Multiple
                || paragraph.Formatting.LineSpacing != 1.15
                ? DrawingObjectParagraphGeometry.LineHeight(paragraph.Formatting, naturalHeight) : double.NaN;
            var firstLine = true;
            for (var segmentStart = 0; ;)
            {
                var (segmentLeft, segmentRight) = segmentStart == 0
                    ? DrawingObjectParagraphGeometry.Insets(paragraph.Formatting, indent, rtl, firstLine: true)
                    : (left, rightInset);
                var segmentWidth = Math.Max(1, contentWidth - segmentLeft - segmentRight);
                var splitFirst = mixedTracking || segmentStart == 0 && (segmentLeft != left || segmentRight != rightInset);
                var spans = new List<ValueSpan<TextRunProperties>>();
                foreach (var run in displayRuns)
                {
                    var f = run.Formatting;
                    var start = Math.Max(segmentStart, run.Start);
                    var end = run.Start + run.Length;
                    if (end > start && f != format)
                        spans.Add(new ValueSpan<TextRunProperties>(start - segmentStart, end - start,
                            new GenericTextRunProperties(Face(f), FontSizePx(f), foregroundBrush: BrushFor(f.ColorHex))));
                }
                TextLayout CreateLayout(double maxWidth) => new(displayText[segmentStart..], Face(format), FontSizePx(format), BrushFor(format.ColorHex),
                    mixedTracking ? global::Avalonia.Media.TextAlignment.Left : alignment, TextWrapping.Wrap, TextTrimming.None, null, flow,
                    maxWidth: maxWidth, lineHeight: lineHeight, letterSpacing: nativeTracking,
                    maxLines: splitFirst ? 1 : 0, textStyleOverrides: spans);
                TrackedShapeLine? tracked = null;
                TextLayout layout;
                if (mixedTracking)
                    (layout, tracked) = FitTrackedShapeLine(CreateLayout, segmentWidth, segmentStart,
                        displayRuns, text.Length - segmentStart, alignment == global::Avalonia.Media.TextAlignment.Justify);
                else
                    layout = CreateLayout(segmentWidth);
                var textX = inset + segmentLeft;
                if (tracked is not null)
                    textX += alignment switch
                    {
                        global::Avalonia.Media.TextAlignment.Center => Math.Max(0, (segmentWidth - tracked.Width) / 2),
                        global::Avalonia.Media.TextAlignment.Right => Math.Max(0, segmentWidth - tracked.Width),
                        _ => 0
                    };
                layouts.Add(new NativeShapeParagraph(layout, textX, inset + y, tracked));
                foreach (var line in layout.TextLines)
                {
                    var lineStart = segmentStart + line.FirstTextSourceIndex;
                    var lineEnd = Math.Min(text.Length, lineStart + line.Length);
                    var lineY = inset + y;
                    if (firstLine && markerWidth > 0 && y < height)
                    {
                        var bounds = lineEnd > lineStart ? line.GetTextBounds(lineStart - segmentStart, lineEnd - lineStart) : [];
                        var markerLeft = tracked is not null ? 0 : bounds.Count > 0 ? bounds.Min(b => b.Rectangle.Left) : 0;
                        var right = tracked is not null ? tracked.Width : bounds.Count > 0 ? bounds.Max(b => b.Rectangle.Right)
                            : rtl ? segmentWidth : 0;
                        glyphs.Add(new(marker![0], paragraph.Runs[0].ParagraphIndex, -1, 0,
                                lineIndex, (rtl ? textX + right : textX + markerLeft)
                                    + DrawingObjectParagraphGeometry.MarkerOffset(paragraph.Formatting, markerWidth, rtl),
                            lineY, markerWidth, line.Height, format)
                            { Text = marker, IsListMarker = true });
                    }
                    firstLine = false;
                    if (lineStart == lineEnd && y < height)
                    {
                        var run = paragraph.Runs[RunAt(lineStart, false)];
                        carets.Add(new(run.ParagraphIndex, run.RunIndex, lineStart - starts[RunAt(lineStart, false)],
                            lineIndex, textX, lineY, line.Height));
                    }
                    for (var offset = lineStart; offset < lineEnd && y < height;)
                    {
                        var element = StringInfo.GetNextTextElement(text, offset);
                        var length = Math.Min(element.Length, lineEnd - offset);
                        var bounds = line.GetTextBounds(offset - segmentStart, length);
                        if (bounds.Count > 0 && element[0] is not ('\r' or '\n'))
                        {
                            var box = bounds[0].Rectangle;
                            for (var b = 1; b < bounds.Count; b++)
                                box = box.Union(bounds[b].Rectangle);
                            if (tracked is not null)
                                box = tracked.MapBounds(box, offset);
                            var rtlElement = bounds[0].FlowDirection == FlowDirection.RightToLeft;
                            var index = RunAt(offset, false);
                            var run = paragraph.Runs[index];
                            var resolved = DrawingObjectTextTypography.Resolve(element, run.Formatting, DefaultFontSizePt);
                            glyphs.Add(new(element[0], run.ParagraphIndex, run.RunIndex, offset - starts[index],
                                lineIndex, textX + box.X, lineY, box.Width, line.Height, resolved.Formatting)
                                { Text = resolved.Text, RightToLeft = rtlElement,
                                    NativeTrackingDip = mixedTracking
                                        ? RunCharacterSpacingPlanner.ResolveAdvanceDip(run.Formatting) : nativeTracking });
                            carets.Add(new(run.ParagraphIndex, run.RunIndex, offset - starts[index], lineIndex,
                                textX + (rtlElement ? box.Right : box.Left), lineY, line.Height));
                            var endIndex = RunAt(offset + length, true);
                            var endRun = paragraph.Runs[endIndex];
                            carets.Add(new(endRun.ParagraphIndex, endRun.RunIndex, offset + length - starts[endIndex],
                                lineIndex, textX + (rtlElement ? box.Left : box.Right), lineY, line.Height));
                        }
                        offset += length;
                    }
                    y += line.Height;
                    lineIndex++;
                }
                var consumed = layout.TextLines.Sum(line => line.Length);
                if (!splitFirst || consumed <= 0 || segmentStart + consumed >= text.Length)
                    break;
                segmentStart += consumed;
            }
            var decorationHeight = Math.Min(inset + y, height) - paragraphTop;
            if (DrawingObjectParagraphDecorations.ForParagraph(paragraph.Formatting, contentWidth,
                    left, rightInset, paragraphTop, decorationHeight) is { } decoration)
                decorations.Add(decoration);
        }
        paragraphs = layouts;
        geometry = new DrawingObjectTextLayoutPlan(width, height, glyphs, carets)
        { Decorations = DrawingObjectParagraphDecorations.Merge(decorations) };
        return true;
    }

    private static bool NeedsContextualShape(char c) =>
        c is >= '\u0590' and <= '\u109f' or >= '\u1780' and <= '\u17ff'
            or >= '\u1a00' and <= '\u1cff' or >= '\ua800' and <= '\uaaff'
            or >= '\ufb1d' and <= '\ufdff' or >= '\ufe70' and <= '\ufeff';
}
