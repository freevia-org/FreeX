using System.Security.Cryptography;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using DrawingGroup = global::Avalonia.Media.DrawingGroup;
using Geometry = global::Avalonia.Media.Geometry;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class PdfGlyphDrawingDecorationRecorderTests
{
    private const double DipPerPoint = 4d / 3d;
    private const string SourceText = "g e\u0301 fi";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActualUnderlineAndStrikeSegmentsKeepGlyphsFontClipAndOpacity(bool strike) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Reopen(DocumentEmbeddedFontTests.Document());
        using var view = Layout(document);
        var formatted = view.Build(SourceText, DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 18 });
        formatted.SetTextDecorations(strike ? TextDecorations.Strikethrough : TextDecorations.Underline);
        void Draw(DrawingContext context)
        {
            using var transform = context.PushTransform(Matrix.CreateTranslation(7, 11));
            using var clip = context.PushClip(new Rect(40, 50, 300, 100));
            using var opacity = context.PushOpacity(0.4);
            // FormattedText draws the normal native TextLayout/TextLine painter; the
            // decoration coordinates below come from that paint, never guessed font metrics.
            context.DrawText(formatted, new Point(60, 70));
        }
        var native = Record(Draw);
        var glyphs = Nodes(native, Matrix.Identity).Where(x => x.Drawing is GlyphRunDrawing).ToArray();
        var strokes = Nodes(native, Matrix.Identity).Where(x => x.Drawing is GeometryDrawing).ToArray();
        glyphs.Should().NotBeEmpty(); strokes.Should().NotBeEmpty();
        strokes.All(x => x.Drawing is GeometryDrawing { Geometry: LineGeometry, Pen: not null, Brush: null }).Should().BeTrue();
        var paper = Paper(view, document);
        using var legacy = view.AcquireEmbeddedFontExport();
        using var fonts = new DocumentView.ShapedPdfExportSource(legacy.Open);
        view.TryRecordPdfGlyphText(Draw, 0, document.Page.HeightPt, fonts, out var operations).Should().BeTrue();
        var flat = Flatten(operations).ToArray();
        var texts = flat.OfType<PdfText>().ToArray();
        var lines = flat.OfType<PdfLine>().ToArray();
        texts.Should().HaveCount(glyphs.Length); lines.Should().HaveCount(strokes.Length);
        string.Concat(texts.Select(x => x.Text)).Should().Be(SourceText);
        var fontHash = Convert.ToHexStringLower(SHA256.HashData(DocumentEmbeddedFontTests.FontBytes(document, false)));
        for (var index = 0; index < glyphs.Length; index++)
        {
            var glyph = ((GlyphRunDrawing)glyphs[index].Drawing).GlyphRun!;
            var baseline = glyph.BaselineOrigin.Transform(glyphs[index].Transform);
            texts[index].Shaping.Should().NotBeNull();
            texts[index].Shaping!.FontSha256.Should().Be(fontHash);
            texts[index].Shaping!.Glyphs.Should().Equal(glyph.GlyphInfos.Select(x => new PdfShapedGlyph(
                x.GlyphIndex, x.GlyphCluster - glyph.Metrics.FirstCluster, x.GlyphAdvance / glyph.FontRenderingEmSize,
                x.GlyphOffset.X / glyph.FontRenderingEmSize, -x.GlyphOffset.Y / glyph.FontRenderingEmSize)));
            texts[index].X.Should().BeApproximately((baseline.X - paper.X) / DipPerPoint, 0.000001);
            texts[index].Y.Should().BeApproximately(document.Page.HeightPt - (baseline.Y - paper.Y) / DipPerPoint, 0.000001);
            using var copiedFont = fonts.Open(texts[index].FontFamily, texts[index].Face);
            copiedFont.Should().NotBeNull();
            using var bytes = new MemoryStream(); copiedFont!.CopyTo(bytes);
            Convert.ToHexStringLower(SHA256.HashData(bytes.ToArray())).Should().Be(fontHash);
        }
        for (var index = 0; index < strokes.Length; index++)
        {
            var drawing = (GeometryDrawing)strokes[index].Drawing;
            var geometry = (LineGeometry)drawing.Geometry!;
            var transform = (geometry.Transform?.Value ?? Matrix.Identity) * strokes[index].Transform;
            var start = geometry.StartPoint.Transform(transform); var end = geometry.EndPoint.Transform(transform);
            var pen = drawing.Pen!; var color = ((ISolidColorBrush)pen.Brush!).Color;
            lines[index].X1.Should().BeApproximately((start.X - paper.X) / DipPerPoint, 0.000001);
            lines[index].Y1.Should().BeApproximately(document.Page.HeightPt - (start.Y - paper.Y) / DipPerPoint, 0.000001);
            lines[index].X2.Should().BeApproximately((end.X - paper.X) / DipPerPoint, 0.000001);
            lines[index].Y2.Should().BeApproximately(document.Page.HeightPt - (end.Y - paper.Y) / DipPerPoint, 0.000001);
            lines[index].LineWidth.Should().Be(pen.Thickness / DipPerPoint);
            lines[index].Color.Should().Be(new PdfColor(color.R, color.G, color.B));
        }
        flat.Select(x => x is PdfText ? "text" : "line").Should().Equal(
            Nodes(native, Matrix.Identity).Select(x => x.Drawing is GlyphRunDrawing ? "text" : "line"));
        var groups = Nested(operations).ToArray();
        groups.OfType<PdfOpacityGroup>().Should().ContainSingle().Which.Opacity.Should().Be(0.4);
        var clipOp = groups.OfType<PdfClipGroup>().Should().ContainSingle().Which;
        clipOp.X.Should().BeApproximately((47 - paper.X) / DipPerPoint, 0.000001);
        clipOp.Y.Should().BeApproximately(document.Page.HeightPt - (161 - paper.Y) / DipPerPoint, 0.000001);
        clipOp.Width.Should().Be(225); clipOp.Height.Should().Be(75);
        var pdf = SkiaPdfWriter.WriteToBytes(new PdfContentDocument([new(612, 792, operations)]), null, fonts.Open);
        pdf.Take(5).Should().Equal("%PDF-"u8.ToArray());
        fonts.Diagnostics.Should().BeEmpty();
    }, CancellationToken.None);

    [Fact]
    public Task FilledAndStrokedRectangleKeepsActualGeometryPaintOrderAndIndependentOpacity() => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document();
        using var view = Layout(document);
        var text = view.Build("e\u0301", DocumentEmbeddedFontTests.Formatting());
        var fill = new SolidColorBrush(Color.FromArgb(128, 10, 120, 40), 0.5);
        var stroke = new SolidColorBrush(Color.FromArgb(192, 20, 40, 120), 0.75);
        var pen = new Pen(stroke, 2);
        var rectangle = new RectangleGeometry(new Rect(30, 50, 120, 40)) { Transform = new TranslateTransform(3, 4) };
        void Draw(DrawingContext context)
        {
            using var transform = context.PushTransform(Matrix.CreateTranslation(7, 11));
            using var opacity = context.PushOpacity(0.6);
            context.DrawGeometry(fill, pen, rectangle);
            context.DrawText(text, new Point(60, 70));
        }
        var paper = Paper(view, document);
        using var legacy = view.AcquireEmbeddedFontExport();
        using var fonts = new DocumentView.ShapedPdfExportSource(legacy.Open);
        view.TryRecordPdfGlyphText(Draw, 0, document.Page.HeightPt, fonts, out var operations).Should().BeTrue();
        var flat = Flatten(operations).ToArray();
        flat[0].Should().BeOfType<PdfFillRect>(); flat[1].Should().BeOfType<PdfStrokeRect>();
        flat.Skip(2).Should().OnlyContain(x => x is PdfText);
        var filled = (PdfFillRect)flat[0]; var outlined = (PdfStrokeRect)flat[1];
        filled.X.Should().BeApproximately((40 - paper.X) / DipPerPoint, 0.000001);
        filled.Y.Should().BeApproximately(document.Page.HeightPt - (105 - paper.Y) / DipPerPoint, 0.000001);
        filled.Width.Should().Be(90); filled.Height.Should().Be(30);
        filled.Color.Should().Be(new PdfColor(10, 120, 40));
        outlined.X.Should().Be(filled.X); outlined.Y.Should().Be(filled.Y);
        outlined.Width.Should().Be(filled.Width); outlined.Height.Should().Be(filled.Height);
        outlined.LineWidth.Should().Be(1.5); outlined.Color.Should().Be(new PdfColor(20, 40, 120));
        Nested(operations).OfType<PdfOpacityGroup>().Select(x => x.Opacity).Should().BeEquivalentTo(
            new[] { 0.6, 0.5 * 128 / 255d, 0.75 * 192 / 255d });
        fill.Opacity.Should().Be(0.5); stroke.Opacity.Should().Be(0.75); pen.Thickness.Should().Be(2);
        rectangle.Rect.Should().Be(new Rect(30, 50, 120, 40));
        rectangle.Transform!.Value.Should().Be(Matrix.CreateTranslation(3, 4));
    }, CancellationToken.None);

    [Fact]
    public Task ZeroLengthFlatCapIsOmittedOnlyAfterItsGlyphAndPenRemainSupported() => Session.Dispatch(() =>
    {
        using var view = Layout(DocumentEmbeddedFontTests.Document());
        var text = view.Build("e\u0301", DocumentEmbeddedFontTests.Formatting());
        void Draw(DrawingContext context)
        {
            context.DrawText(text, new Point(60, 70));
            context.DrawLine(new Pen(Brushes.Black, 2), new Point(40, 40), new Point(40, 40));
        }
        Nodes(Record(Draw), Matrix.Identity).Any(x => x.Drawing is GeometryDrawing
            { Geometry: LineGeometry line } && line.StartPoint == line.EndPoint).Should().BeTrue();
        using var legacy = view.AcquireEmbeddedFontExport();
        using var fonts = new DocumentView.ShapedPdfExportSource(legacy.Open);
        view.TryRecordPdfGlyphText(Draw, 0, 792, fonts, out var operations).Should().BeTrue();
        Flatten(operations).OfType<PdfLine>().Should().BeEmpty();
        Flatten(operations).OfType<PdfText>().Should().NotBeEmpty().And.OnlyContain(x => x.Shaping != null);
    }, CancellationToken.None);

    [Theory]
    [InlineData("ellipse")]
    [InlineData("path")]
    [InlineData("gradient-fill")]
    [InlineData("gradient-pen")]
    [InlineData("dashed")]
    [InlineData("round-cap")]
    [InlineData("square-cap")]
    [InlineData("rounded-rectangle")]
    [InlineData("scaled-geometry")]
    [InlineData("round-join")]
    [InlineData("short-miter")]
    public Task UnsupportedGeometryOrPaintDeclinesTheWholeRecordedCallback(string scenario) => Session.Dispatch(() =>
    {
        using var view = Layout(DocumentEmbeddedFontTests.Document());
        var text = view.Build("e\u0301", DocumentEmbeddedFontTests.Formatting());
        var gradient = new LinearGradientBrush
        { GradientStops = [new global::Avalonia.Media.GradientStop(Colors.Red, 0), new global::Avalonia.Media.GradientStop(Colors.Blue, 1)] };
        void Draw(DrawingContext context)
        {
            // Successful primitives on both sides make this an atomicity test, not
            // an empty-output check or permission to silently discard unsupported ink.
            context.DrawText(text, new Point(60, 70));
            context.FillRectangle(Brushes.Green, new Rect(10, 10, 20, 20));
            switch (scenario)
            {
                case "ellipse": context.DrawGeometry(Brushes.Red, null, new EllipseGeometry(new Rect(10, 10, 30, 20))); break;
                case "path": context.DrawGeometry(null, new Pen(Brushes.Red), Geometry.Parse("M 10,10 L 40,30")); break;
                case "gradient-fill": context.DrawGeometry(gradient, null, new RectangleGeometry(new Rect(10, 10, 30, 20))); break;
                case "gradient-pen": context.DrawLine(new Pen(gradient, 2), new Point(10, 10), new Point(40, 30)); break;
                case "dashed": context.DrawLine(new Pen(Brushes.Red, 2, new DashStyle([2d, 1d], 0)), new Point(10, 10), new Point(40, 30)); break;
                case "round-cap": context.DrawLine(new Pen(Brushes.Red, 2, lineCap: PenLineCap.Round), new Point(10, 10), new Point(40, 30)); break;
                case "square-cap": context.DrawLine(new Pen(Brushes.Red, 2, lineCap: PenLineCap.Square), new Point(10, 10), new Point(40, 30)); break;
                case "rounded-rectangle": context.DrawGeometry(Brushes.Red, null, new RectangleGeometry(new Rect(10, 10, 30, 20), 2, 2)); break;
                case "scaled-geometry": context.DrawGeometry(Brushes.Red, null, new RectangleGeometry(new Rect(10, 10, 30, 20)) { Transform = new ScaleTransform(2, 1) }); break;
                case "round-join": context.DrawGeometry(null, new Pen(Brushes.Red, 2, lineJoin: PenLineJoin.Round), new RectangleGeometry(new Rect(10, 10, 30, 20))); break;
                case "short-miter": context.DrawGeometry(null, new Pen(Brushes.Red, 2, miterLimit: 1.1), new RectangleGeometry(new Rect(10, 10, 30, 20))); break;
                default: throw new ArgumentOutOfRangeException(nameof(scenario));
            }
            context.DrawText(text, new Point(60, 100));
        }
        Nodes(Record(Draw), Matrix.Identity).Count(x => x.Drawing is GeometryDrawing).Should().BeGreaterThanOrEqualTo(2,
            "both the supported prefix rectangle and the unsupported primitive must be recorded");
        using var legacy = view.AcquireEmbeddedFontExport();
        using var fonts = new DocumentView.ShapedPdfExportSource(legacy.Open);
        view.TryRecordPdfGlyphText(context =>
        {
            context.DrawText(text, new Point(60, 70));
            context.FillRectangle(Brushes.Green, new Rect(10, 10, 20, 20));
            context.DrawText(text, new Point(60, 100));
        }, 0, 792, fonts, out var supported).Should().BeTrue(
            "the same native glyphs and surrounding paints must be representable before testing the refusal");
        Flatten(supported).OfType<PdfFillRect>().Should().ContainSingle();
        fonts.Diagnostics.Should().BeEmpty();
        view.TryRecordPdfGlyphText(Draw, 0, 792, fonts, out var operations).Should().BeFalse();
        operations.Should().BeEmpty();
        fonts.Diagnostics.Should().Contain(message => message.Contains("text may look different"));
    }, CancellationToken.None);

    private static DocumentView Layout(TextDocument document)
    {
        var view = new DocumentView(); view.LoadDocument(document);
        view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
        return view;
    }

    private sealed record Node(Drawing Drawing, Matrix Transform);
    private static DrawingGroup Record(Action<DrawingContext> draw)
    {
        var group = new DrawingGroup(); using (var context = group.Open()) draw(context);
        return group;
    }

    private static IEnumerable<Node> Nodes(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var drawing in group.Children)
        {
            if (drawing is DrawingGroup nested)
            {
                foreach (var node in Nodes(nested, transform)) yield return node;
            }
            else yield return new(drawing, transform);
        }
    }

    private static Rect Paper(DocumentView view, TextDocument document) => Nodes(Record(view.Render), Matrix.Identity)
        .Where(x => x.Drawing is GeometryDrawing { Brush: ISolidColorBrush { Color: var color }, Geometry: not null } && color == Colors.White)
        .Select(x => ((GeometryDrawing)x.Drawing).Geometry!.Bounds.TransformToAABB(x.Transform))
        .Should().ContainSingle(rect => Math.Abs(rect.Width - document.Page.WidthPt * DipPerPoint) < 0.001
            && Math.Abs(rect.Height - document.Page.HeightPt * DipPerPoint) < 0.001).Which;

    private static IEnumerable<PdfDrawOp> Nested(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            yield return operation;
            var children = operation switch { PdfClipGroup clip => clip.Ops, PdfOpacityGroup opacity => opacity.Ops, _ => null };
            if (children is not null) foreach (var nested in Nested(children)) yield return nested;
        }
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations) =>
        Nested(operations).Where(x => x is not PdfClipGroup and not PdfOpacityGroup);
}
