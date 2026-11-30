using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Xunit.Abstractions;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class ListMarkerPaintOriginTests(ITestOutputHelper output)
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private const double DipPerPoint = 4d / 3;

    [Theory]
    [InlineData("Body")]
    [InlineData("漢Body")]
    public Task DecimalMarkerPdfOriginMatchesItsOwnPaintedGlyphOrigin(string body) => Session.Dispatch(() =>
    {
        var (view, document) = View(body);
        var marker = Paint(view).Should().ContainSingle(run => run.Text == "1.").Which;
        marker.GlyphIndices.Should().OnlyContain(index => index != 0,
            "the ASCII marker recording must contain actual glyphs, not missing-character placeholders");
        var plan = DocumentViewLayoutPlanner.BuildSurfacePlan(document.Page, DocumentViewLayoutKind.PrintLayout, 816);
        var pdf = view.BuildPdfContent().Pages.Should().ContainSingle().Which.Ops.OfType<PdfText>()
            .Should().ContainSingle(text => text.Text == "1.").Which;
        var expectedY = document.Page.HeightPt - (marker.Origin.Y - plan.RenderedPageTopDip(0)) / DipPerPoint;
        output.WriteLine($"marker actual-family={marker.Family}; glyphs={string.Join(',', marker.GlyphIndices)}; " +
            $"painted-origin={marker.Origin}; expected-pdf-y={expectedY:R}; actual-pdf-y={pdf.Y:R}");
        // The marker is painted as its own FormattedText. Its origin must not be inferred from
        // the adjacent body's face, size, fallback or baseline, even if they happen to agree.
        pdf.Y.Should().BeApproximately(expectedY, 0.001);
        var textOps = view.BuildPdfContent().Pages[0].Ops.OfType<PdfText>().ToArray();
        foreach (var glyph in Paint(view).Where(run => run.Text.Length > 0
            && body.Contains(run.Text, StringComparison.Ordinal)))
        {
            var bodyOp = textOps.Should().ContainSingle(op => op.Text.Contains(glyph.Text, StringComparison.Ordinal)).Which;
            bodyOp.Y.Should().BeApproximately(document.Page.HeightPt
                - (glyph.Origin.Y - plan.RenderedPageTopDip(0)) / DipPerPoint, 0.001,
                "each body glyph has its own live origin, independently of its marker");
        }
    }, CancellationToken.None);

    [Fact]
    public Task DecimalMarkerKeepsItsPaintedHorizontalOriginAndStaysOutsideModelText() => Session.Dispatch(() =>
    {
        var (view, document) = View("Body");
        var paragraph = (Paragraph)document.Blocks[0];
        var sourceRun = paragraph.Runs.Single();
        var marker = Paint(view).Should().ContainSingle(run => run.Text == "1.").Which;
        var plan = DocumentViewLayoutPlanner.BuildSurfacePlan(document.Page, DocumentViewLayoutKind.PrintLayout, 816);
        var text = view.BuildPdfContent().Pages[0].Ops.OfType<PdfText>().ToArray();
        var exported = text.Should().ContainSingle(run => run.Text == "1.").Which;
        exported.X.Should().BeApproximately((marker.Origin.X - plan.RenderedPageLeftDip(0)) / DipPerPoint, 0.001);
        string.Concat(text.Where(run => run.Text != "1.").Select(run => run.Text)).Should().Be("Body");
        paragraph.PlainText.Should().Be("Body");
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun);
    }, CancellationToken.None);

    private static (DocumentView View, TextDocument Document) View(string body)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Page.MarginTopPt = 36;
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 12 };
        document.DefaultRun = format;
        var paragraph = new Paragraph
        {
            Formatting = ParagraphFormatting.Default with
            {
                ListKind = ListKind.Number,
                SpaceBeforePt = 0, SpaceBeforeIsSet = true,
                SpaceAfterPt = 0, SpaceAfterIsSet = true,
            },
        };
        paragraph.Runs.Add(new Run(body, format));
        document.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(816, 1600));
        view.Arrange(new Rect(0, 0, 816, 1600));
        return (view, document);
    }

    private static IEnumerable<PaintedRun> Paint(DocumentView view)
    {
        var group = new DrawingGroup();
        using (var context = group.Open()) view.Render(context);
        return Flatten(group, Matrix.Identity).ToArray();
    }

    private static IEnumerable<PaintedRun> Flatten(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var drawing in group.Children)
            if (drawing is DrawingGroup nested)
                foreach (var run in Flatten(nested, transform)) yield return run;
            else if (drawing is GlyphRunDrawing { GlyphRun: { } glyph })
                yield return new(glyph.Characters.Span.ToString(), glyph.BaselineOrigin.Transform(transform),
                    glyph.GlyphTypeface.FamilyName, glyph.GlyphInfos.Select(info => (int)info.GlyphIndex).ToArray());
    }

    private sealed record PaintedRun(string Text, Point Origin, string Family, int[] GlyphIndices);
}
