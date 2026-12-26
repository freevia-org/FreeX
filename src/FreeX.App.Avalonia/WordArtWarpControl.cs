using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>Places shaped text elements along the authored WordArt baseline.</summary>
internal sealed class WordArtWarpControl(
    string text, string preset, double fontSize, FontFamily fontFamily, FontWeight weight, FontStyle style, bool underline,
    IBrush? fill, IPen? outline, IReadOnlyList<DrawingShapeAdjustValue>? adjustments) : Control
{
    internal IReadOnlyList<bool> ParagraphDirections { get; init; } = [];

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
        var direction = lineIndex < ParagraphDirections.Count && ParagraphDirections[lineIndex]
            ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        FormattedText Format(string value) => new(value, CultureInfo.CurrentCulture,
            direction, typeface, size, fill ?? Brushes.Black);
        var full = Format(lineText);
        var baseline = (Bounds.Height + full.Baseline - (full.Height - full.Baseline)) / 2;
        // Shape the complete line before warping. Splitting Unicode text elements
        // before shaping loses kerning, ligatures and joining forms.
        using var layout = new TextLayout(lineText, typeface, size, fill ?? Brushes.Black,
            flowDirection: direction);
        var glyphs = new List<(Geometry? Geometry, double Advance)>();
        foreach (var run in layout.TextLines.SelectMany(line => line.TextRuns).OfType<ShapedTextRun>())
        {
            var shaped = run.GlyphRun;
            var infos = shaped.GlyphInfos;
            for (var start = 0; start < infos.Count;)
            {
                var end = start + 1;
                while (end < infos.Count && infos[end].GlyphCluster == infos[start].GlyphCluster)
                    end++;

                var cluster = new GlyphInfo[end - start];
                double advance = 0;
                for (var i = start; i < end; i++)
                {
                    var info = infos[i];
                    cluster[i - start] = new GlyphInfo(info.GlyphIndex, 0, info.GlyphAdvance, info.GlyphOffset);
                    advance += info.GlyphAdvance;
                }
                using var glyphRun = new GlyphRun(shaped.GlyphTypeface, size, " ".AsMemory(), cluster, new Point(0, 0));
                glyphs.Add((glyphRun.BuildGeometry(), advance));
                start = end;
            }
        }
        var naturalWidth = glyphs.Sum(glyph => glyph.Advance);
        if (naturalWidth <= 0) return;
        var circular = WordArtWarpPlanner.IsCircular(preset)
            ? new WordArtCircularPath(preset, Bounds.Width, Bounds.Height, full.Height, adjustments, lineCount) : null;
        var scaleX = (circular?.Length ?? Bounds.Width) / naturalWidth;
        var button = WordArtWarpPlanner.IsButton(preset)
            ? new WordArtButtonPaths(preset, Bounds.Width, Bounds.Height, adjustments) : null;
        var waveOffset = WordArtWarpPlanner.WaveHorizontalOffset(preset, adjustments);
        double previousWidth = 0;
        foreach (var (geometry, advance) in glyphs)
        {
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
                    full.Baseline / Math.Max(1, full.Height), lineIndex);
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
            if (geometry is not null || underline)
            {
                var transform = Matrix.CreateTranslation(-advance / 2, 0)
                    * Matrix.CreateScale(glyphScaleX, scaleY)
                    * new Matrix(1, 0, shear, 1, 0, 0)
                    * Matrix.CreateRotation(angle)
                    * Matrix.CreateTranslation(x, y);
                if (fill is ILinearGradientBrush)
                {
                    if (geometry is not null)
                        DrawGradientGeometry(context, geometry, transform, fill);
                    if (underline && advance > 0)
                        DrawGradientGeometry(context, new RectangleGeometry(
                            new Rect(0, size * 0.08, advance, Math.Max(1, size * 0.05))), transform, fill);
                    using (context.PushTransform(transform))
                        if (geometry is not null && outline is not null)
                            context.DrawGeometry(null, outline, geometry);
                }
                else using (context.PushTransform(transform))
                {
                    if (geometry is not null)
                        context.DrawGeometry(fill, outline, geometry);
                    if (underline && advance > 0)
                        context.DrawRectangle(fill, null, new Rect(0, size * 0.08, advance, Math.Max(1, size * 0.05)));
                }
            }
            previousWidth += advance;
        }
    }

    private void DrawGradientGeometry(DrawingContext context, Geometry geometry, Matrix transform, IBrush brush)
    {
        // The gradient belongs to the WordArt box. Transform only the glyph clip,
        // so each shaped cluster samples the same gradient.
        var transformed = new GeometryGroup { Transform = new MatrixTransform(transform) };
        transformed.Children.Add(geometry);
        using (context.PushGeometryClip(transformed))
            context.DrawRectangle(brush, null, new Rect(Bounds.Size));
    }

}
