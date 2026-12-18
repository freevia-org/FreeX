using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace FreeX.App.Avalonia;

/// <summary>Draws the shaped text once, with a stroke around each glyph.</summary>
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
    IPen outline) : Control
{
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (string.IsNullOrEmpty(text) || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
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

        var top = verticalAlignment switch
        {
            VerticalAlignment.Top => 0,
            VerticalAlignment.Bottom => Math.Max(0, Bounds.Height - formatted.Height),
            _ => Math.Max(0, (Bounds.Height - formatted.Height) / 2),
        };
        if (formatted.BuildGeometry(new Point(0, top)) is { } geometry)
        {
            using (context.PushClip(new Rect(Bounds.Size)))
                context.DrawGeometry(fill, outline, geometry);
        }
    }
}
