using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public sealed record DrawingObjectCharacterDecoration(
    double X, double Y, double Width, double Height, RunDecorationVisualPlan Style);

public static class DrawingObjectCharacterDecorations
{
    public static IReadOnlyList<DrawingObjectCharacterDecoration> Build(
        IReadOnlyList<DrawingObjectTextGlyphPlan> glyphs, double width, double height)
    {
        var result = new List<DrawingObjectCharacterDecoration>();
        DrawingObjectCharacterDecoration? pending = null;
        var pendingLine = -1;
        var formatting = RunFormatting.Default;
        var style = RunDecorationVisualPlanner.Build(formatting, 96.0 / 72);
        foreach (var glyph in glyphs.OrderBy(g => g.LineIndex).ThenBy(g => g.X))
        {
            if (glyph.Formatting != formatting)
            {
                formatting = glyph.Formatting;
                style = RunDecorationVisualPlanner.Build(formatting, 96.0 / 72);
            }
            var left = Math.Max(0, glyph.X);
            var top = Math.Max(0, glyph.Y);
            var right = Math.Min(width, glyph.X + glyph.Width);
            var bottom = Math.Min(height, glyph.Y + glyph.Height);
            if (glyph.IsListMarker || (!style.HasBackground && !style.HasBorder) || right <= left || bottom <= top)
            {
                if (pending is not null) result.Add(pending);
                pending = null;
                continue;
            }

            if (pending is not null && pendingLine == glyph.LineIndex && pending.Style == style
                && Math.Abs(pending.Y - top) < 0.1 && Math.Abs(pending.Height - (bottom - top)) < 0.1
                && Math.Abs(pending.X + pending.Width - left) < 0.1)
                pending = pending with { Width = right - pending.X };
            else
            {
                if (pending is not null) result.Add(pending);
                pending = new(left, top, right - left, bottom - top, style);
                pendingLine = glyph.LineIndex;
            }
        }
        if (pending is not null) result.Add(pending);
        return result;
    }

    public static DrawingObjectParagraphDecoration ToDecoration(DrawingObjectCharacterDecoration p) =>
        new(p.X, p.Y, p.Width, p.Height, p.Style.BackgroundColorHex,
            p.Style.CharacterShadingPattern, p.Style.HasBorder ? p.Style.Border : null);
}
