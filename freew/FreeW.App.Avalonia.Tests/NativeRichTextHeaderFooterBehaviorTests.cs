using System.IO;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.IO;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class NativeRichTextHeaderFooterBehaviorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private const double DipPerPoint = 4d / 3;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ActualImportPaintsTheFixedGridBetweenItsRootParagraphsAndExportsTheirPaintedOrigins(bool strictControl) =>
        Session.Dispatch(() =>
        {
            using var input = Fixture();
            var document = strictControl
                ? DocxFileAdapter.Docx(HeaderFooterImportMode.StrictOrdered).Load(input)
                : DocxFileAdapter.Docx().Load(input);
            var story = document.Sections[0].HeadersFooters.Header!;
            story.HasOrderedBlocks.Should().BeTrue();
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 14000));
            view.Arrange(new Rect(0, 0, 816, 14000));
            var items = view.HeaderFooterItemsFull;
            var left = items.Where(item => item.Text == "S0Left").OrderBy(item => item.Y).First();
            var page = PageFor(view, document, left.Y);
            var origin = view.RenderedPageOriginForTest(page);
            bool OnPage(double y) => y >= origin.Y && y < origin.Y + document.Page.HeightPt * DipPerPoint;
            var right = items.Single(item => item.Text == "S0Right" && OnPage(item.Y));
            var lead = items.Single(item => item.Text == "S0Lead" && OnPage(item.Y));
            var tail = items.Single(item => item.Text == "S0Tail" && OnPage(item.Y));
            right.Y.Should().BeApproximately(left.Y, 0.001);
            (right.X - left.X).Should().BeApproximately(180 * DipPerPoint, 0.01);
            lead.Y.Should().BeLessThan(left.Y);
            tail.Y.Should().BeGreaterThan(left.Y);

            var painted = Painted(view).ToArray();
            var content = view.BuildPdfContent();
            foreach (var label in new[] { "S0Lead", "S0Left", "S0Right", "S0Tail" })
            {
                var glyph = painted.Where(run => run.Text == label && OnPage(run.Origin.Y)).Should().ContainSingle().Which;
                var text = FlattenPdf(content.Pages[page].Ops).OfType<PdfText>()
                    .Should().ContainSingle(op => op.Text == label).Which;
                text.X.Should().BeApproximately((glyph.Origin.X - origin.X) / DipPerPoint, 0.01);
                text.Y.Should().BeApproximately(document.Page.HeightPt - (glyph.Origin.Y - origin.Y) / DipPerPoint, 0.01);
            }

            using var saved = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, saved).Backend.Should().Be(PdfExportBackend.Skia);
            saved.Length.Should().BeGreaterThan(100);
            story.OrderedBlocks!.Should().HaveCount(3);
            story.EnsureValidStructure();
        }, CancellationToken.None);

    private static int PageFor(DocumentView view, TextDocument document, double y) =>
        Enumerable.Range(0, view.PageCount).Single(page => y >= view.RenderedPageOriginForTest(page).Y
            && y < view.RenderedPageOriginForTest(page).Y + document.Page.HeightPt * DipPerPoint);

    private static IEnumerable<PdfDrawOp> FlattenPdf(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var op in operations)
            if (op is PdfClipGroup clip)
                foreach (var child in FlattenPdf(clip.Ops)) yield return child;
            else if (op is PdfOpacityGroup opacity)
                foreach (var child in FlattenPdf(opacity.Ops)) yield return child;
            else yield return op;
    }

    private static IEnumerable<(string Text, Point Origin)> Painted(DocumentView view)
    {
        var group = new DrawingGroup();
        using (var context = group.Open()) view.Render(context);
        return Flatten(group, Matrix.Identity).ToArray();
    }

    private static IEnumerable<(string Text, Point Origin)> Flatten(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var drawing in group.Children)
            if (drawing is DrawingGroup nested)
                foreach (var run in Flatten(nested, transform)) yield return run;
            else if (drawing is GlyphRunDrawing { GlyphRun: { } glyph })
                yield return (glyph.Characters.Span.ToString(), glyph.BaselineOrigin.Transform(transform));
    }

    private static Stream Fixture() => File.OpenRead(TestWorkspaceFileLocator.Find("freew", "FreeW.Core.IO.Tests",
        "Fixtures", "NativeHeaderFooterSdt", "unbound-richtext-six-slots.docx"));
}
