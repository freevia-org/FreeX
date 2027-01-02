using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public sealed record DrawingObjectTextLineBounds(int Index, double Top, double Height);

public sealed record LinkedTextBoxFramePlan(
    int FrameIndex, IReadOnlyList<double> HeightsDip, int OwnerBlockIndex, int OwnerRunIndex)
{
    public IReadOnlyList<double> WidthsDip { get; init; } = [];
}

/// <summary>
/// Flows a single story through floating frames. Complete lines retain source
/// paragraph/run offsets for caret and edit routing.
/// </summary>
public static class LinkedTextBoxFlowPlanner
{
    public static DrawingObjectTextPlan? BuildTextPlan(Shape shape, TextDocument? document,
        ReviewDisplayPolicy? review = null)
    {
        var chain = document is null ? null : LinkedTextBoxStory.Resolve(document, shape);
        var source = chain is null ? shape : chain[0].Shape;
        var colors = review is { ShouldMarkAllMarkupChangedLines: true } && document is not null
            && source.TextParagraphs.Any(p => p.Runs.Any(r => r.Revision != RevisionKind.None))
            ? ReviewRevisionColorPlanner.BuildAuthorColors(document) : null;
        if (chain is null)
            return shape.HasText ? DrawingObjectTextLayoutPlanner.BuildTextPlan(shape, review, colors, document) : null;

        var index = Enumerable.Range(0, chain.Count).First(i => ReferenceEquals(chain[i].Shape, shape));
        var owner = chain[0];
        static bool Rotated(Shape frame) => frame.TextDirection is ShapeTextDirection.Rotate90 or ShapeTextDirection.Rotate270;
        return DrawingObjectTextLayoutPlanner.BuildTextPlan(owner.Shape, review, colors, document) with
        {
            Direction = shape.TextDirection,
            LinkedFrame = new(index, chain.Select(f => (Rotated(f.Shape) ? f.Shape.WidthPt : f.Shape.HeightPt) * (96.0 / 72)).ToArray(),
                owner.BlockIndex, owner.RunIndex)
            {
                WidthsDip = chain.Select(f => (Rotated(f.Shape) ? f.Shape.HeightPt : f.Shape.WidthPt) * (96.0 / 72)).ToArray()
            }
        };
    }

    public static DrawingObjectTextLayoutPlan Layout(
        DrawingObjectTextPlan story, LinkedTextBoxFramePlan frame, double width, double height,
        Func<string, RunFormatting, double> measure, Func<RunFormatting, double> lineHeight, double defaultFontSizePt)
    {
        if (frame.WidthsDip.Count == frame.HeightsDip.Count
            && frame.WidthsDip.Any(w => Math.Abs(w - width) > 0.001))
            return LayoutVariableWidths(story, frame, width, height, measure, lineHeight, defaultFontSizePt);

        var full = DrawingObjectTextLayoutPlanner.LayoutPlan(story, width, 1_000_000_000,
            measure, lineHeight, defaultFontSizePt);
        var leading = TrailingLeading(full, defaultFontSizePt);
        var inset = DrawingObjectTextLayoutPlanner.TextInsetDip;
        var cursor = 0;
        for (var index = 0; index < frame.HeightsDip.Count; index++)
        {
            var start = cursor;
            var available = Math.Max(0, (index == frame.FrameIndex ? height : frame.HeightsDip[index]) - 2 * inset);
            var top = cursor < full.Lines.Count ? full.Lines[cursor].Top : 0;
            while (cursor < full.Lines.Count)
            {
                var line = full.Lines[cursor];
                if (line.Top + line.Height - top - leading.GetValueOrDefault(line.Index) > available + 0.001) break;
                cursor++;
            }
            if (index != frame.FrameIndex) continue;
            var lines = full.Lines.Skip(start).Take(cursor - start).ToArray();
            var ids = lines.Select(l => l.Index).ToHashSet();
            var dy = inset - top;
            var bottom = lines.Length == 0 ? inset : lines[^1].Top + lines[^1].Height;
            var decorations = full.Decorations
                .Where(d => d.Y < bottom && d.Y + d.Height > top)
                .Select(d => d with
                {
                    Y = Math.Max(d.Y, top) + dy,
                    Height = Math.Min(d.Y + d.Height, bottom) - Math.Max(d.Y, top)
                }).ToArray();
            return new(width, height,
                full.Glyphs.Where(g => ids.Contains(g.LineIndex)).Select(g => g with { Y = g.Y + dy }).ToArray(),
                full.CaretStops.Where(c => ids.Contains(c.LineIndex)).Select(c => c with { Y = c.Y + dy }).ToArray())
            {
                Lines = lines.Select(l => l with { Top = l.Top + dy }).ToArray(),
                Decorations = decorations,
                TabDecorations = ClipTabDecorations(full.TabDecorations, ids, top, bottom, dy)
            };
        }
        return new(width, height, [], []);
    }

    private readonly record struct SourcePosition(int Paragraph, int Run, int Offset);

    private static IReadOnlyList<DrawingObjectTabDecoration> ClipTabDecorations(
        IReadOnlyList<DrawingObjectTabDecoration> decorations, HashSet<int> lineIds,
        double top, double bottom, double dy) => decorations
        .Where(d => lineIds.Contains(d.LineIndex) && d.Y1 <= bottom && d.Y2 >= top)
        .Select(d => d with { Y1 = Math.Max(top, d.Y1) + dy, Y2 = Math.Min(bottom, d.Y2) + dy })
        .ToArray();

    private static Dictionary<int, double> TrailingLeading(DrawingObjectTextLayoutPlan layout, double defaultFontSizePt)
    {
        // A final line's descender must fit, but its trailing line leading need not.
        // Bound the allowance so explicit large line spacing cannot pull a line
        // whose ink is outside the frame into the preceding frame.
        var emByLine = layout.Glyphs.GroupBy(g => g.LineIndex).ToDictionary(
            group => group.Key, group => group.Max(g => (g.Formatting.FontSizePt ?? defaultFontSizePt) * 96 / 72));
        return layout.Lines.Where(line => emByLine.ContainsKey(line.Index)).ToDictionary(line => line.Index,
            line => Math.Min(line.Height * 0.15, Math.Max(0, line.Height - emByLine[line.Index]) / 2));
    }

    private static DrawingObjectTextLayoutPlan LayoutVariableWidths(
        DrawingObjectTextPlan story, LinkedTextBoxFramePlan frame, double width, double height,
        Func<string, RunFormatting, double> measure, Func<RunFormatting, double> lineHeight,
        double defaultFontSizePt)
    {
        if (story.Paragraphs.Count == 0)
            story = story with
            {
                Paragraphs = [new DrawingObjectTextParagraphPlan(TextAlignment.Left,
                    [new DrawingObjectTextRunPlan(story.Text, RunFormatting.Default, 0, 0)])]
            };
        var cursor = new SourcePosition(0, 0, 0);
        var inset = DrawingObjectTextLayoutPlanner.TextInsetDip;
        for (var index = 0; index <= frame.FrameIndex && cursor.Paragraph < story.Paragraphs.Count; index++)
        {
            var paragraphs = new List<DrawingObjectTextParagraphPlan>();
            var sources = new Dictionary<(int Paragraph, int Run), SourcePosition>();
            for (var p = cursor.Paragraph; p < story.Paragraphs.Count; p++)
            {
                var paragraph = story.Paragraphs[p];
                var firstRun = p == cursor.Paragraph ? cursor.Run : 0;
                var offset = p == cursor.Paragraph ? cursor.Offset : 0;
                var runs = new List<DrawingObjectTextRunPlan>();
                for (var r = firstRun; r < paragraph.Runs.Count; r++)
                {
                    var run = paragraph.Runs[r];
                    var start = r == firstRun ? Math.Min(offset, run.Text.Length) : 0;
                    sources[(paragraphs.Count, runs.Count)] = new(p, r, start);
                    runs.Add(run with { Text = run.Text[start..], ParagraphIndex = paragraphs.Count, RunIndex = runs.Count });
                }
                var continued = p == cursor.Paragraph && (firstRun > 0 || offset > 0);
                if (continued)
                {
                    var format = paragraph.Formatting with
                    {
                        FirstLineIndentPt = 0, FirstLineIndentIsSet = true,
                        SpaceBeforePt = 0, SpaceBeforeIsSet = true
                    };
                    if (paragraph.ListMarkerText is { Length: > 0 } marker)
                    {
                        var markerFormat = paragraph.Runs.FirstOrDefault()?.Formatting ?? RunFormatting.Default;
                        var indent = DrawingObjectParagraphGeometry.ListIndent(paragraph.Formatting, paragraph.ListLevel,
                            Math.Max(1, measure(marker, markerFormat))) * 72 / 96;
                        format = paragraph.Rtl
                            ? format with { IndentRightPt = format.IndentRightIsSet ? format.IndentRightPt : indent, IndentRightIsSet = true }
                            : format with { IndentLeftPt = format.IndentLeftIsSet ? format.IndentLeftPt : indent, IndentLeftIsSet = true };
                    }
                    paragraph = paragraph with { ListMarkerText = null, Formatting = format };
                }
                paragraphs.Add(paragraph with { Runs = runs });
            }

            var frameWidth = index == frame.FrameIndex ? width : frame.WidthsDip[index];
            var frameHeight = index == frame.FrameIndex ? height : frame.HeightsDip[index];
            var full = DrawingObjectTextLayoutPlanner.LayoutPlan(story with { Paragraphs = paragraphs, LinkedFrame = null },
                frameWidth, 1_000_000_000, measure, lineHeight, defaultFontSizePt);
            var leading = TrailingLeading(full, defaultFontSizePt);
            var accepted = full.Lines.TakeWhile(line =>
                line.Top + line.Height - leading.GetValueOrDefault(line.Index) <= frameHeight - inset + 0.001).ToArray();
            var lineIds = accepted.Select(line => line.Index).ToHashSet();
            SourcePosition Map(int p, int r, int offset)
            {
                if (sources.TryGetValue((p, r), out var source))
                    return source with { Offset = source.Offset + offset };
                return new(cursor.Paragraph + p, 0, offset);
            }

            if (index == frame.FrameIndex)
            {
                var glyphs = full.Glyphs.Where(g => lineIds.Contains(g.LineIndex)).Select(g =>
                {
                    var source = g.IsListMarker ? new SourcePosition(cursor.Paragraph + g.ParagraphIndex, -1, 0)
                        : Map(g.ParagraphIndex, g.RunIndex, g.Offset);
                    return g with { ParagraphIndex = source.Paragraph, RunIndex = source.Run, Offset = source.Offset };
                }).ToArray();
                var carets = full.CaretStops.Where(c => lineIds.Contains(c.LineIndex)).Select(c =>
                {
                    var source = Map(c.ParagraphIndex, c.RunIndex, c.Offset);
                    return c with { ParagraphIndex = source.Paragraph, RunIndex = source.Run, Offset = source.Offset };
                }).ToArray();
                var bottom = accepted.Length == 0 ? inset : accepted[^1].Top + accepted[^1].Height;
                var decorations = full.Decorations.Where(d => d.Y < bottom && d.Y + d.Height > inset)
                    .Select(d => d with { Height = Math.Min(d.Y + d.Height, bottom) - d.Y }).ToArray();
                return new(width, height, glyphs, carets)
                {
                    Lines = accepted,
                    Decorations = decorations,
                    TabDecorations = ClipTabDecorations(full.TabDecorations, lineIds, inset, bottom, 0)
                };
            }

            var nextLine = full.Lines.FirstOrDefault(line => !lineIds.Contains(line.Index));
            if (nextLine is null) break;
            var nextCaret = full.CaretStops.FirstOrDefault(c => c.LineIndex == nextLine.Index);
            if (nextCaret is null) break;
            cursor = Map(nextCaret.ParagraphIndex, nextCaret.RunIndex, nextCaret.Offset);
        }
        return new(width, height, [], []);
    }
}
