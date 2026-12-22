using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FreeW.App.Presentation.Backstage;

namespace FreeW.App.Avalonia.Backstage;

/// <summary>Draws the shared page-one template plan at the tile's current size.</summary>
internal sealed class TemplateThumbnail(
    IReadOnlyList<TemplateThumbnailMark> marks, IBrush heading, IBrush muted, IBrush accent) : Control
{
    internal IReadOnlyList<TemplateThumbnailMark> Marks => marks;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        using var clip = context.PushClip(new Rect(Bounds.Size));
        foreach (var mark in marks)
        {
            var x = mark.X * width;
            var y = mark.Y * height;
            var w = Math.Max(1, mark.Width * width);
            var h = Math.Max(1, mark.Height * height);
            var rect = new Rect(x, y, w, h);
            if (mark.Kind == TemplateThumbnailMarkKind.Table)
            {
                using var opacity = context.PushOpacity(0.7);
                var outline = new Pen(muted, 0.75);
                var grid = new Pen(muted, 0.5);
                context.DrawRectangle(null, outline, rect);
                for (var row = 1; row < mark.Rows; row++)
                    context.DrawLine(grid, new Point(x, y + h * row / mark.Rows),
                        new Point(x + w, y + h * row / mark.Rows));
                for (var column = 1; column < mark.Columns; column++)
                    context.DrawLine(grid, new Point(x + w * column / mark.Columns, y),
                        new Point(x + w * column / mark.Columns, y + h));
                continue;
            }

            var brush = mark.Kind switch
            {
                TemplateThumbnailMarkKind.Heading or TemplateThumbnailMarkKind.Rule => accent,
                TemplateThumbnailMarkKind.Title => heading,
                _ => muted,
            };
            using var markOpacity = context.PushOpacity(mark.Kind switch
            {
                TemplateThumbnailMarkKind.Text => 0.45,
                TemplateThumbnailMarkKind.Title => 0.8,
                _ => 0.85,
            });
            context.DrawRectangle(brush, null, rect);
        }
    }
}
