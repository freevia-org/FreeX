using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Xunit.Abstractions;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewPdfBodyBaselineTests(ITestOutputHelper output)
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private const double DipPerPoint = 4d / 3;

    [Theory]
    [InlineData(12, false, false)]
    [InlineData(24, true, false)]
    [InlineData(12, false, true)]
    public Task PdfBodyOriginMatchesTheGlyphOriginSubmittedByTheLivePainter(
        double size, bool bold, bool italic) => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with
        {
            FontFamily = "Calibri", FontSizePt = size, Bold = bold, Italic = italic,
        };
        var (view, document) = View(format);
        var painted = PaintedGlyphs(view).Should().ContainSingle(g => g.Text == "A").Which;
        var placed = view.GetPlacedForBlock(0).Single(g => g.Ch == 'A');
        var text = view.BuildPdfContent().Pages.Should().ContainSingle().Which.Ops.OfType<PdfText>()
            .Should().ContainSingle(t => t.Text == "A").Which;

        // This first line has no before spacing or prior content. Derive its page transform from
        // the placed line and authored page margin, not an assumed font-size-to-baseline ratio.
        var pageTop = placed.Y - document.Page.MarginTopPt * DipPerPoint;
        var expectedPdfY = document.Page.HeightPt - (painted.Origin.Y - pageTop) / DipPerPoint;
        painted.Origin.X.Should().BeApproximately(placed.X, 0.001);
        text.FontSize.Should().Be(size);
        output.WriteLine($"actual-family={painted.Family}; size={size}; live-origin={painted.Origin}; " +
            $"line-top={placed.Y}; pdf-y={text.Y:R}; expected-pdf-y={expectedPdfY:R}");
        text.Y.Should().BeApproximately(expectedPdfY, 0.001,
            "the PDF must use the live renderer's actual glyph baseline, including its font metrics");
    }, CancellationToken.None);

    [Theory]
    [InlineData(12, false)]
    [InlineData(28, true)]
    public Task RecordedBodyGlyphOriginAgreesWithPublicFormattedTextBaseline(double size, bool underline) =>
        Session.Dispatch(() =>
        {
            var format = RunFormatting.Default with
            {
                FontFamily = "Calibri", FontSizePt = size, Underline = underline,
            };
            var (view, _) = View(format);
            var painted = PaintedGlyphs(view).Should().ContainSingle(g => g.Text == "A").Which;
            var placed = view.GetPlacedForBlock(0).Single(g => g.Ch == 'A');
            var metrics = view.Build("A", format);

            painted.Origin.X.Should().BeApproximately(placed.X, 0.001);
            painted.Origin.Y.Should().BeApproximately(placed.Y + metrics.Baseline, 0.001,
                "the recorded drawing must include all group transforms and the font's real baseline");
            metrics.Baseline.Should().BeGreaterThan(0);
        }, CancellationToken.None);

    private static (DocumentView View, TextDocument Document) View(RunFormatting format)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Page.MarginTopPt = 36;
        document.DefaultRun = format;
        var paragraph = new Paragraph
        {
            Formatting = ParagraphFormatting.Default with
            {
                SpaceBeforePt = 0, SpaceBeforeIsSet = true,
                SpaceAfterPt = 0, SpaceAfterIsSet = true,
            },
        };
        paragraph.Runs.Add(new Run("A", format));
        document.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(816, 1600));
        view.Arrange(new Rect(0, 0, 816, 1600));
        return (view, document);
    }

    private static IEnumerable<(string Text, Point Origin, string Family)> PaintedGlyphs(DocumentView view)
    {
        var group = new DrawingGroup();
        using (var context = group.Open()) view.Render(context);
        return Flatten(group, Matrix.Identity).ToArray();
    }

    private static IEnumerable<(string Text, Point Origin, string Family)> Flatten(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var drawing in group.Children)
        {
            if (drawing is DrawingGroup nested)
            {
                foreach (var glyph in Flatten(nested, transform)) yield return glyph;
            }
            else if (drawing is GlyphRunDrawing { GlyphRun: { } run })
            {
                yield return (run.Characters.Span.ToString(), run.BaselineOrigin.Transform(transform),
                    run.GlyphTypeface.FamilyName);
            }
        }
    }
}
