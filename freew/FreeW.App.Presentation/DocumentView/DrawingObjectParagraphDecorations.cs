using Free.Shared.Drawing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public sealed record DrawingObjectParagraphDecoration(
    double X, double Y, double Width, double Height,
    string? ShadingHex, ShadingPattern ShadingPattern, ParagraphBorder? Border);

public readonly record struct DrawingObjectBorderSegment(
    double X1, double Y1, double X2, double Y2, double Width, BorderLineStyle Style, string ColorHex);

public static class DrawingObjectParagraphDecorations
{
    public static IReadOnlyList<DrawingObjectParagraphDecoration> Merge(
        IReadOnlyList<DrawingObjectParagraphDecoration> paragraphs)
    {
        var result = new List<DrawingObjectParagraphDecoration>();
        foreach (var p in paragraphs)
            if (!string.IsNullOrWhiteSpace(p.ShadingHex))
                result.Add(p with { Border = null });
        DrawingObjectParagraphDecoration? pending = null;
        foreach (var p in paragraphs)
        {
            if (p.Border is null)
            {
                if (pending is not null) result.Add(pending);
                pending = null;
            }
            else if (pending is not null && pending.Border == p.Border
                && Math.Abs(pending.X - p.X) < 0.01 && Math.Abs(pending.Width - p.Width) < 0.01)
                pending = pending with { Height = p.Y + p.Height - pending.Y };
            else
            {
                if (pending is not null) result.Add(pending);
                pending = p with { ShadingHex = null };
            }
        }
        if (pending is not null) result.Add(pending);
        return result;
    }

    public static DrawingObjectParagraphDecoration? ForParagraph(
        ParagraphFormatting format, double contentWidth, double left, double right, double y, double height)
    {
        if (height <= 0)
            return null;
        var x = Math.Max(0, DrawingObjectTextLayoutPlanner.TextInsetDip + left - 2);
        var end = Math.Min(contentWidth + DrawingObjectTextLayoutPlanner.TextInsetDip * 2,
            DrawingObjectTextLayoutPlanner.TextInsetDip + contentWidth - right + 2);
        return end > x ? new(x, y, end - x, height, format.ShadingColorHex, format.ShadingPattern, format.Border) : null;
    }

    public static IEnumerable<DrawingObjectBorderSegment> Segments(DrawingObjectParagraphDecoration p)
    {
        if (p.Border is not { } b) yield break;
        var width = Math.Max(0.5, b.WidthPt * 96 / 72) * (b.LineStyle == BorderLineStyle.Thick ? 2 : 1);
        var left = p.X;
        var top = p.Y;
        var right = p.X + p.Width;
        var bottom = p.Y + p.Height;
        var edges = new List<(double X1, double Y1, double X2, double Y2, bool Horizontal)>();
        if (b.Top && !b.BottomOnly) edges.Add((left, top, right, top, true));
        if (b.Bottom || b.BottomOnly) edges.Add((left, bottom, right, bottom, true));
        if (b.Left && !b.BottomOnly) edges.Add((left, top, left, bottom, false));
        if (b.Right && !b.BottomOnly) edges.Add((right, top, right, bottom, false));
        foreach (var e in edges)
        {
            if (b.LineStyle == BorderLineStyle.Wave)
            {
                var length = e.Horizontal ? e.X2 - e.X1 : e.Y2 - e.Y1;
                var steps = Math.Clamp((int)Math.Ceiling(length / Math.Max(2, width * 3)), 1, 4096);
                var x = e.X1;
                var y = e.Y1;
                for (var i = 1; i <= steps; i++)
                {
                    var shift = i == steps ? 0 : (i % 2 == 0 ? -width : width);
                    var nx = e.X1 + (e.X2 - e.X1) * i / steps + (e.Horizontal ? 0 : shift);
                    var ny = e.Y1 + (e.Y2 - e.Y1) * i / steps + (e.Horizontal ? shift : 0);
                    yield return new(x, y, nx, ny, width, BorderLineStyle.Single, b.ColorHex);
                    x = nx;
                    y = ny;
                }
            }
            else if (b.LineStyle == BorderLineStyle.Double)
            {
                var d = width;
                foreach (var shift in new[] { -d, d })
                    yield return new(e.X1 + (e.Horizontal ? 0 : shift), e.Y1 + (e.Horizontal ? shift : 0),
                        e.X2 + (e.Horizontal ? 0 : shift), e.Y2 + (e.Horizontal ? shift : 0),
                        Math.Max(0.5, width / 2), BorderLineStyle.Single, b.ColorHex);
            }
            else
                yield return new(e.X1, e.Y1, e.X2, e.Y2, width, b.LineStyle, b.ColorHex);
        }
    }

    public static DrawingMlPatternFillRecipe? ShadeRecipe(ShadingPattern pattern)
    {
        var count = pattern switch { ShadingPattern.Pct10 => 2, ShadingPattern.Pct25 => 4, ShadingPattern.Pct50 => 8, _ => 0 };
        if (count == 0) return null;
        int[,] order = { { 0, 8, 2, 10 }, { 12, 4, 14, 6 }, { 3, 11, 1, 9 }, { 15, 7, 13, 5 } };
        var parts = new List<DrawingMlPatternFillPrimitive>
        {
            new DrawingMlPatternFillRectangle(0, 0, 4, 4, DrawingMlPatternFillColorRole.Background)
        };
        for (var y = 0; y < 4; y++)
            for (var x = 0; x < 4; x++)
                if (order[y, x] < count)
                    parts.Add(new DrawingMlPatternFillRectangle(x, y, 1, 1, DrawingMlPatternFillColorRole.Foreground));
        return new(DrawingMlPatternFillFamily.Dot, 4, 4, parts);
    }
}
