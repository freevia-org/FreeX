using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class EquationPdfGeometryAdmissionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task GeometryOnlyIsAnExplicitOptInAndStillRequiresVisibleInk() => Session.Dispatch(() =>
    {
        using var view = BodyTableGlyphPdfSaveTests.Layout(DocumentEmbeddedFontTests.Document());
        using var legacy = view.AcquireEmbeddedFontExport();
        using var fonts = new DocumentView.ShapedPdfExportSource(legacy.Open);
        void Draw(DrawingContext context) => context.DrawLine(new Pen(Brushes.Black, 2), new Point(40, 50), new Point(80, 50));
        view.TryRecordPdfGlyphText(Draw, 0, 792, fonts, out var old).Should().BeFalse();
        old.Should().BeEmpty();
        view.TryRecordPdfGlyphText(Draw, 0, 792, fonts, out var admitted, allowGeometryOnly: true).Should().BeTrue();
        Flatten(admitted).OfType<PdfLine>().Should().ContainSingle().Which.LineWidth.Should().Be(1.5);
    }, CancellationToken.None);

    [Theory]
    [InlineData("empty")]
    [InlineData("zero-length")]
    [InlineData("transparent")]
    [InlineData("zero-opacity")]
    [InlineData("empty-clip")]
    [InlineData("excluded-clip")]
    [InlineData("stroke-interior-only")]
    public Task GeometryOnlyDoesNotMistakeNoVisiblePaintForSuccessfulMath(string scenario) => Session.Dispatch(() =>
    {
        using var view = BodyTableGlyphPdfSaveTests.Layout(DocumentEmbeddedFontTests.Document());
        using var legacy = view.AcquireEmbeddedFontExport();
        using var fonts = new DocumentView.ShapedPdfExportSource(legacy.Open);
        void Draw(DrawingContext context)
        {
            switch (scenario)
            {
                case "empty": break;
                case "zero-length": context.DrawLine(new Pen(Brushes.Black, 2), new Point(40, 50), new Point(40, 50)); break;
                case "transparent": context.DrawLine(new Pen(Brushes.Transparent, 2), new Point(40, 50), new Point(80, 50)); break;
                case "zero-opacity":
                    using (context.PushOpacity(0)) context.DrawLine(new Pen(Brushes.Black, 2), new Point(40, 50), new Point(80, 50)); break;
                case "empty-clip":
                    using (context.PushClip(new Rect(40, 40, 0, 0))) context.DrawLine(new Pen(Brushes.Black, 2), new Point(40, 50), new Point(80, 50)); break;
                case "excluded-clip":
                    using (context.PushClip(new Rect(200, 200, 20, 20))) context.DrawLine(new Pen(Brushes.Black, 2), new Point(40, 50), new Point(80, 50)); break;
                case "stroke-interior-only":
                    using (context.PushClip(new Rect(45, 45, 10, 10))) context.DrawRectangle(null, new Pen(Brushes.Black, 2), new Rect(30, 30, 60, 60)); break;
                default: throw new ArgumentOutOfRangeException(nameof(scenario));
            }
        }
        view.TryRecordPdfGlyphText(Draw, 0, 792, fonts, out var operations, allowGeometryOnly: true).Should().BeFalse();
        operations.Should().BeEmpty();
    }, CancellationToken.None);

    [Fact]
    public Task AClipIntersectingTheActualStrokeKeepsItsVisibleVectorPaint() => Session.Dispatch(() =>
    {
        using var view = BodyTableGlyphPdfSaveTests.Layout(DocumentEmbeddedFontTests.Document());
        using var legacy = view.AcquireEmbeddedFontExport();
        using var fonts = new DocumentView.ShapedPdfExportSource(legacy.Open);
        void Draw(DrawingContext context)
        {
            using var clip = context.PushClip(new Rect(50, 45, 10, 10));
            context.DrawLine(new Pen(Brushes.Black, 2), new Point(40, 50), new Point(80, 50));
        }
        view.TryRecordPdfGlyphText(Draw, 0, 792, fonts, out var operations, allowGeometryOnly: true).Should().BeTrue();
        operations.Should().ContainSingle().Which.Should().BeOfType<PdfClipGroup>();
        Flatten(operations).OfType<PdfLine>().Should().ContainSingle();
    }, CancellationToken.None);

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            var children = operation switch { PdfClipGroup clip => clip.Ops, PdfOpacityGroup opacity => opacity.Ops, _ => null };
            if (children is null) yield return operation;
            else foreach (var child in Flatten(children)) yield return child;
        }
    }
}
