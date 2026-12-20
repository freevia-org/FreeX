using System.Windows;
using System.Windows.Media;
using Free.Shared.Pdf.Wpf;

namespace FreeW.App.Host.Tests;

public sealed class WpfVisualTextOverlayClipTests
{
    [StaFact]
    public void VisualClipKeepsInsideAndCrossingRunsButDropsOutsideRuns()
    {
        var (run, ink) = CreateRun();
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
            dc.DrawGlyphRun(Brushes.Black, run);

        var root = new ContainerVisual();
        root.Children.Add(drawing);
        root.Clip = new RectangleGeometry(ClipInside(ink));
        Assert.Equal("A", Assert.Single(WpfVisualTextOverlayExtractor.Extract(root, 1)).Text);

        root.Clip = new RectangleGeometry(ClipAcross(ink));
        Assert.Equal("A", Assert.Single(WpfVisualTextOverlayExtractor.Extract(root, 1)).Text);

        root.Clip = new RectangleGeometry(ClipOutside(ink));
        Assert.Empty(WpfVisualTextOverlayExtractor.Extract(root, 1));
    }

    [StaFact]
    public void DrawingClipIsEvaluatedInTheTransformedCoordinateSpace()
    {
        var (run, ink) = CreateRun();
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(100, 50));
            dc.PushClip(new RectangleGeometry(ClipAcross(ink)));
            dc.DrawGlyphRun(Brushes.Black, run);
            dc.Pop();
            dc.Pop();
        }

        var overlay = Assert.Single(WpfVisualTextOverlayExtractor.Extract(drawing, 1));
        Assert.Equal("A", overlay.Text);
        Assert.Equal(run.BaselineOrigin.X + 100, overlay.X, 5);

        using (var dc = drawing.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(100, 50));
            dc.PushClip(new RectangleGeometry(ClipOutside(ink)));
            dc.DrawGlyphRun(Brushes.Black, run);
            dc.Pop();
            dc.Pop();
        }
        Assert.Empty(WpfVisualTextOverlayExtractor.Extract(drawing, 1));
    }

    private static (GlyphRun Run, Rect Ink) CreateRun()
    {
        Assert.True(new Typeface("Segoe UI").TryGetGlyphTypeface(out var face));
        var glyph = face.CharacterToGlyphMap['A'];
        var run = new GlyphRun(face, 0, false, 20, 1.0f, new[] { glyph },
            new Point(20, 40), new[] { face.AdvanceWidths[glyph] * 20 },
            null, new[] { 'A' }, null, null, null, null);
        var ink = run.ComputeInkBoundingBox();
        Assert.False(ink.IsEmpty);
        ink.Offset((Vector)run.BaselineOrigin);
        return (run, ink);
    }

    private static Rect ClipInside(Rect ink) => new(ink.X - 1, ink.Y - 1, ink.Width + 2, ink.Height + 2);
    private static Rect ClipAcross(Rect ink) => new(ink.X, ink.Y, ink.Width / 2, ink.Height);
    private static Rect ClipOutside(Rect ink) => new(ink.Right + 10, ink.Y, 10, ink.Height);
}
