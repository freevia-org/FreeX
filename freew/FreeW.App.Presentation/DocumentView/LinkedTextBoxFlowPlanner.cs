using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public sealed record DrawingObjectTextLineBounds(int Index, double Top, double Height);

public sealed record LinkedTextBoxFramePlan(
    int FrameIndex, IReadOnlyList<double> HeightsDip, int OwnerBlockIndex, int OwnerRunIndex);

/// <summary>
/// Flows a single story through equal-width horizontal floating frames. Layout is measured once
/// at the common width; complete lines retain source paragraph/run offsets for caret and edit routing.
/// </summary>
public static class LinkedTextBoxFlowPlanner
{
    public static DrawingObjectTextPlan? BuildTextPlan(Shape shape, TextDocument? document)
    {
        var chain = document is null ? null : LinkedTextBoxStory.Resolve(document, shape);
        if (chain is null)
            return shape.HasText ? DrawingObjectTextLayoutPlanner.BuildTextPlan(shape) : null;

        var index = Enumerable.Range(0, chain.Count).First(i => ReferenceEquals(chain[i].Shape, shape));
        var owner = chain[0];
        return DrawingObjectTextLayoutPlanner.BuildTextPlan(owner.Shape) with
        {
            LinkedFrame = new(index, chain.Select(f => f.Shape.HeightPt * (96.0 / 72)).ToArray(),
                owner.BlockIndex, owner.RunIndex)
        };
    }

    public static DrawingObjectTextLayoutPlan Layout(
        DrawingObjectTextPlan story, LinkedTextBoxFramePlan frame, double width, double height,
        Func<string, RunFormatting, double> measure, Func<RunFormatting, double> lineHeight, double defaultFontSizePt)
    {
        var full = DrawingObjectTextLayoutPlanner.LayoutPlan(story, width, 1_000_000_000,
            measure, lineHeight, defaultFontSizePt);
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
                if (line.Top + line.Height - top > available + 0.001) break;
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
                Decorations = decorations
            };
        }
        return new(width, height, [], []);
    }
}
