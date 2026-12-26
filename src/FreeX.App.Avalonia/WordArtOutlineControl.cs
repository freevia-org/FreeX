using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace FreeX.App.Avalonia;

/// <summary>Draws shaped WordArt text with an optional glyph outline.</summary>
internal sealed class WordArtOutlineControl(
    string text,
    double fontSize,
    FontFamily fontFamily,
    FontWeight weight,
    FontStyle style,
    TextAlignment alignment,
    VerticalAlignment verticalAlignment,
    bool wrap,
    bool underline,
    IBrush? fill,
    IPen? outline) : Control
{
    internal IReadOnlyList<bool> ParagraphDirections { get; init; } = [];

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (string.IsNullOrEmpty(text) || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var formattedLines = new List<FormattedText>();
        for (var index = 0; index < lines.Length; index++)
        {
            var direction = index < ParagraphDirections.Count && ParagraphDirections[index]
                ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            var formatted = new FormattedText(lines[index], CultureInfo.CurrentCulture, direction,
                new Typeface(fontFamily, style, weight), fontSize, fill ?? Brushes.Black)
            {
                MaxTextWidth = Bounds.Width,
                TextAlignment = alignment,
            };
            if (!wrap)
            {
                formatted.MaxLineCount = 1;
                formatted.Trimming = TextTrimming.CharacterEllipsis;
            }
            if (underline)
                formatted.SetTextDecorations(TextDecorations.Underline);
            formattedLines.Add(formatted);
        }

        var height = formattedLines.Sum(line => line.Height);
        var top = verticalAlignment switch
        {
            VerticalAlignment.Top => 0,
            VerticalAlignment.Bottom => Math.Max(0, Bounds.Height - height),
            _ => Math.Max(0, (Bounds.Height - height) / 2),
        };
        using (context.PushClip(new Rect(Bounds.Size)))
        {
            foreach (var formatted in formattedLines)
            {
                if (formatted.BuildGeometry(new Point(0, top)) is { } geometry)
                {
                    if (fill is ILinearGradientBrush)
                    {
                        // Keep the gradient in the text box's coordinate space across
                        // paragraphs, including paragraphs with different directions.
                        using (context.PushGeometryClip(geometry))
                            context.DrawRectangle(fill, null, new Rect(Bounds.Size));
                        if (outline is not null)
                            context.DrawGeometry(null, outline, geometry);
                    }
                    else
                        context.DrawGeometry(fill, outline, geometry);
                }
                top += formatted.Height;
            }
        }
    }
}
