using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>Places shaped text elements along the authored WordArt baseline.</summary>
internal sealed class WordArtWarpControl(
    string text, string preset, double fontSize, FontFamily fontFamily, FontWeight weight, FontStyle style, bool underline,
    IBrush? fill, IPen? outline, IReadOnlyList<DrawingShapeAdjustValue>? adjustments) : Control
{
    internal static bool Supports(string? preset) => WordArtWarpPlanner.Supports(preset);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!Supports(preset) || string.IsNullOrEmpty(text) || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        using var clip = context.PushClip(new Rect(Bounds.Size));
        for (var index = 0; index < lines.Length; index++)
            if (lines[index].Length > 0)
                RenderLine(context, lines[index], index, lines.Length);
    }

    private void RenderLine(DrawingContext context, string lineText, int lineIndex, int lineCount)
    {
        var typeface = new Typeface(fontFamily, style, weight);
        var amplitude = WordArtWarpPlanner.Amplitude(Bounds.Width, Bounds.Height);
        var envelope = WordArtWarpPlanner.IsEnvelope(preset);
        var size = Math.Max(1, envelope ? fontSize : Math.Min(fontSize, (Bounds.Height - 2 * amplitude) * 0.90));
        FormattedText Format(string value) => new(value, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, typeface, size, fill ?? Brushes.Black);
        var full = Format(lineText);
        var baseline = (Bounds.Height + full.Baseline - (full.Height - full.Baseline)) / 2;
        var elements = StringInfo.GetTextElementEnumerator(lineText);
        var glyphs = new List<(string Text, FormattedText TextLayout)>();
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            var layout = Format(element);
            if (underline) layout.SetTextDecorations(TextDecorations.Underline);
            glyphs.Add((element, layout));
        }
        var naturalWidth = glyphs.Sum(glyph => glyph.TextLayout.WidthIncludingTrailingWhitespace);
        if (naturalWidth <= 0) return;
        var circular = WordArtWarpPlanner.IsCircular(preset)
            ? new WordArtCircularPath(preset, Bounds.Width, Bounds.Height, full.Height, adjustments) : null;
        var scaleX = (circular?.Length ?? Bounds.Width) / naturalWidth;
        var button = WordArtWarpPlanner.IsButton(preset)
            ? new WordArtButtonPaths(preset, Bounds.Width, Bounds.Height, adjustments) : null;
        var waveOffset = WordArtWarpPlanner.WaveHorizontalOffset(preset, adjustments);
        double previousWidth = 0;
        foreach (var (element, glyph) in glyphs)
        {
            var advance = glyph.WidthIncludingTrailingWhitespace;
            var center = (previousWidth + advance / 2) * scaleX;
            var t = Math.Clamp(center / Bounds.Width, 0, 1);
            double y, angle = 0, scaleY = 1, shear = 0;
            var x = center;
            var glyphScaleX = scaleX;
            if (button is not null)
            {
                var point = button.Map((previousWidth + advance / 2) / naturalWidth,
                    full.Baseline / Math.Max(1, full.Height), lineIndex, lineCount, naturalWidth, full.Height);
                x = point.X;
                y = point.Y;
                angle = point.Angle;
                glyphScaleX = point.ScaleX;
                scaleY = point.ScaleY;
                shear = point.Shear;
                if (Math.Abs(scaleY) < 0.000001 || glyphScaleX < 0.000001)
                {
                    previousWidth += advance;
                    continue;
                }
            }
            else if (circular is not null)
            {
                var point = circular.Baseline((previousWidth + advance / 2) / naturalWidth,
                    full.Baseline / Math.Max(1, full.Height));
                x = point.X;
                y = point.Y;
                angle = point.Angle;
                scaleY = point.Height / Math.Max(1, full.Height);
                if (scaleY <= 0.000001)
                {
                    previousWidth += advance;
                    continue;
                }
            }
            else if (envelope)
            {
                var (top, bottom) = WordArtWarpPlanner.LineEnvelope(preset, t, Bounds.Width, Bounds.Height, adjustments, lineIndex, lineCount);
                var height = (bottom - top) * Bounds.Height;
                if (height <= 0.000001)
                {
                    previousWidth += advance;
                    continue;
                }
                scaleY = height / Math.Max(1, full.Height);
                y = top * Bounds.Height + full.Baseline * scaleY;
                if (waveOffset != 0 && height > 0)
                {
                    var baselineFraction = full.Baseline / Math.Max(1, full.Height);
                    x = Bounds.Width * WordArtWarpPlanner.WaveBaselineX(t, waveOffset, baselineFraction);
                    glyphScaleX *= 1 - Math.Abs(waveOffset);
                    shear = waveOffset * Bounds.Width / height;
                }
                else if (preset is "textFadeUp" or "textFadeDown")
                {
                    var taper = WordArtWarpPlanner.VerticalFade(preset, t,
                        full.Baseline / Math.Max(1, full.Height), Bounds.Width, Bounds.Height, adjustments);
                    x = Bounds.Width * taper.X;
                    glyphScaleX *= taper.Scale;
                    shear = taper.Shear;
                }
            }
            else
            {
                var (offset, slope) = WordArtWarpPlanner.Curve(preset, t);
                y = baseline + amplitude * offset;
                angle = Math.Atan(amplitude * slope / Bounds.Width);
            }
            if (!string.IsNullOrWhiteSpace(element) && glyph.BuildGeometry(new Point(0, -glyph.Baseline)) is { } geometry)
            {
                var transform = Matrix.CreateTranslation(-glyph.WidthIncludingTrailingWhitespace / 2, 0)
                    * Matrix.CreateScale(glyphScaleX, scaleY)
                    * new Matrix(1, 0, shear, 1, 0, 0)
                    * Matrix.CreateRotation(angle)
                    * Matrix.CreateTranslation(x, y);
                using (context.PushTransform(transform))
                    context.DrawGeometry(fill, outline, geometry);
            }
            previousWidth += advance;
        }
    }

}
