using Avalonia;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Xunit;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTextEffectsTests
{
    [Fact]
    public async Task RadialFillAndGradientOutline_ArePreservedInPdf()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var stops = new[] { new TextGradientStop(0, TextEffectColor.FromRgb("FF0000")),
                new TextGradientStop(100000, TextEffectColor.FromRgb("0000FF")) };
            var fill = TextFillEffect.LinearGradient(0, stops) with { GradientKind = TextGradientKind.Circle };
            var effects = ((RunTextEffects?)null).WithFill(fill).WithOutline(new TextOutlineEffect
            {
                WidthEmu = TextEffectUnits.PointsToEmu(1),
                Fill = TextFillEffect.LinearGradient(45, stops)
            });
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Gradient") { Formatting = RunFormatting.Default with { TextEffects = effects } });
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1056));
            var text = view.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().Single(t => t.Text == "Gradient");
            Assert.NotNull(text.FillRadialGradient);
            Assert.Null(text.FillGradient);
            Assert.NotNull(text.StrokeGradient);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task BidiTextEffects_PaintShapedRunsWithoutReplacingPlainText()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("plain "));
            paragraph.Runs.Add(new Run("\u05d0\u05d1\u05d2")
            {
                Formatting = RunFormatting.Default with
                {
                    TextEffects = ((RunTextEffects?)null).WithFill(TextFillEffect.LinearGradient(0,
                        new TextGradientStop(0, TextEffectColor.FromRgb("FF0000")),
                        new TextGradientStop(100000, TextEffectColor.FromRgb("0000FF"))))
                }
            });
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
                view.Render(context);

            static IEnumerable<Drawing> Descendants(Drawing item)
            {
                yield return item;
                if (item is DrawingGroup group)
                foreach (var child in group.Children)
                    foreach (var nested in Descendants(child))
                        yield return nested;
            }
            var drawings = Descendants(drawing).ToArray();
            Assert.True(drawings.OfType<GeometryDrawing>().Any(d => d.Brush is LinearGradientBrush),
                string.Join(", ", drawings.GroupBy(d => d.GetType().Name).Select(g => $"{g.Key}: {g.Count()}")));
            Assert.Contains(drawings.OfType<GlyphRunDrawing>(), d => d.GlyphRun is not null);
        });
        Assert.True(ran, "The headless drawing backend must be available.");
    }

    [Fact]
    public async Task TextEffects_PaintGlyphGeometryAndExportTheSameEffects()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var effects = ((RunTextEffects?)null)
                .WithFill(TextFillEffect.LinearGradient(0,
                    new TextGradientStop(0, TextEffectColor.FromRgb("FF0000")),
                    new TextGradientStop(100000, TextEffectColor.FromRgb("0000FF"))))
                .WithOutline(new TextOutlineEffect
                {
                    WidthEmu = TextEffectUnits.PointsToEmu(1.5),
                    Fill = TextFillEffect.Solid(TextEffectColor.FromRgb("00AA00")),
                    Dash = "dashDot", Cap = "rnd", Join = TextOutlineJoin.Bevel
                })
                .WithGlow(new TextGlowEffect(TextEffectUnits.PointsToEmu(3), TextEffectColor.FromRgb("FFCC00")))
                .WithShadow(new TextShadowEffect
                {
                    DistanceEmu = TextEffectUnits.PointsToEmu(4),
                    DirectionAngle = TextEffectUnits.DegreesToAngle(90),
                    ScaleX = 80000, ScaleY = 120000, SkewX = TextEffectUnits.DegreesToAngle(10), Alignment = "br",
                    Color = TextEffectColor.FromRgb("222222", 30)
                })
                .WithReflection(new TextReflectionEffect { StartOpacity = 50000, EndOpacity = 10000,
                    ScaleX = 80000, ScaleY = -90000, SkewX = TextEffectUnits.DegreesToAngle(10), Alignment = "br",
                    DistanceEmu = TextEffectUnits.PointsToEmu(3), DirectionAngle = TextEffectUnits.DegreesToAngle(0),
                    FadeDirectionAngle = TextEffectUnits.DegreesToAngle(45) });

            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Effect text")
            {
                Formatting = RunFormatting.Default with { FontSizePt = 24, TextEffects = effects }
            });
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));

            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
                view.Render(context);
            static IEnumerable<GeometryDrawing> Geometries(Drawing item)
            {
                if (item is GeometryDrawing geometry)
                    yield return geometry;
                if (item is DrawingGroup group)
                    foreach (var child in group.Children)
                        foreach (var nested in Geometries(child))
                            yield return nested;
            }
            var geometries = Geometries(drawing).ToArray();
            Assert.Contains(geometries, item => item.Brush is LinearGradientBrush);
            Assert.Contains(geometries, item => item.Pen is not null);

            var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).ToArray();
            Assert.Contains(ops, op => op is PdfEffectGroup { Kind: PdfEffectKind.Shadow });
            var shadow = Assert.Single(ops.OfType<PdfEffectGroup>(), op => op.Kind == PdfEffectKind.Shadow);
            Assert.Equal(new PdfShadowTransform(0.8, 1.2, 10, 0, 1, 1), shadow.Parameters.ShadowTransform);
            Assert.Contains(ops, op => op is PdfEffectGroup { Kind: PdfEffectKind.Glow });
            Assert.Contains(ops, op => op is PdfEffectGroup { Kind: PdfEffectKind.Reflection });
            var reflection = Assert.Single(ops.OfType<PdfEffectGroup>(), op => op.Kind == PdfEffectKind.Reflection);
            Assert.Equal(new PdfShadowTransform(0.8, -0.9, 10, 0, 1, 1), reflection.Parameters.ReflectionPlacement!.Transform);
            Assert.Equal(45, reflection.Parameters.ReflectionFadeDirectionDegrees);
            var text = Assert.Single(ops.OfType<PdfText>(), op => op.Text == "Effect text");
            Assert.NotNull(text.FillGradient);
            Assert.NotNull(text.StrokeColor);
            Assert.True(text.StrokeWidth > 0);
            Assert.Equal(PdfStrokeCap.Round, text.StrokeCap);
            Assert.Equal(PdfStrokeJoin.Bevel, text.StrokeJoin);
            Assert.Equal(new[] { 4 * text.StrokeWidth, 3 * text.StrokeWidth, text.StrokeWidth, 3 * text.StrokeWidth },
                text.StrokeDash!.Segments);
        });
        Assert.True(ran, "The headless drawing backend must be available.");
    }
}
