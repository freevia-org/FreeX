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
    [InlineData("Calibri", 12, false, false)]
    [InlineData("Calibri", 24, true, false)]
    [InlineData("Calibri", 12, false, true)]
    [InlineData("Arial", 11, false, false)]
    [InlineData("Georgia", 18, false, true)]
    public Task PdfBodyOriginMatchesTheGlyphOriginSubmittedByTheLivePainter(
        string family, double size, bool bold, bool italic) => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with
        {
            FontFamily = family, FontSizePt = size, Bold = bold, Italic = italic,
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

    [Fact]
    public Task PdfFallbackGlyphsKeepTheirIndividualLiveOrigins() => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 12 };
        var (view, document) = View(format, "A漢B");
        view.BodyUsesShapedLiteralText((Paragraph)document.Blocks[0]).Should().BeFalse();
        var painted = PaintedGlyphs(view).Where(g => "A漢B".Contains(g.Text, StringComparison.Ordinal)).ToArray();
        painted.Should().HaveCount(3);
        var placed = view.GetPlacedForBlock(0).First(g => g.Ch == 'A');
        var pageTop = placed.Y - document.Page.MarginTopPt * DipPerPoint;
        var text = view.BuildPdfContent().Pages[0].Ops.OfType<PdfText>().ToArray();
        var wholeBaseline = view.Build("A漢B", format).Baseline;
        foreach (var glyph in painted)
            output.WriteLine($"fallback glyph={glyph.Text}; actual-family={glyph.Family}; " +
                $"individual-baseline={glyph.Origin.Y - placed.Y:R}; whole-baseline={wholeBaseline:R}");
        using var assertions = new FluentAssertions.Execution.AssertionScope();
        foreach (var glyph in painted)
        {
            var op = text.Should().ContainSingle(t => t.Text.Contains(glyph.Text, StringComparison.Ordinal)).Which;
            var expected = document.Page.HeightPt - (glyph.Origin.Y - pageTop) / DipPerPoint;
            op.Y.Should().BeApproximately(expected, 0.001,
                "fallback glyphs must not inherit another face's measured baseline");
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData(FreeW.Core.Model.VerticalAlign.Superscript, 0)]
    [InlineData(FreeW.Core.Model.VerticalAlign.Subscript, 0)]
    [InlineData(FreeW.Core.Model.VerticalAlign.Baseline, 3)]
    [InlineData(FreeW.Core.Model.VerticalAlign.Baseline, -3)]
    public Task PdfPreservesTheLiveOriginWithExistingRunPositioning(
        FreeW.Core.Model.VerticalAlign verticalAlign, double position) => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with
        { FontFamily = "Calibri", FontSizePt = 12, VerticalAlign = verticalAlign, PositionPt = position };
        var (view, document) = View(format);
        var placed = view.GetPlacedForBlock(0).Single(g => g.Ch == 'A');
        var glyph = PaintedGlyphs(view).Should().ContainSingle(g => g.Text == "A").Which;
        var pdf = view.BuildPdfContent().Pages[0].Ops.OfType<PdfText>().Should().ContainSingle().Which;
        var pageTop = placed.Y - document.Page.MarginTopPt * DipPerPoint;
        pdf.Y.Should().BeApproximately(document.Page.HeightPt - (glyph.Origin.Y - pageTop) / DipPerPoint, 0.001);
    }, CancellationToken.None);

    [Fact]
    public Task UniformLatinWholeRunBaselineMatchesEachPaintedCharacter() => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 12 };
        var (view, _) = View(format, "AvWi");
        var lineTop = view.GetPlacedForBlock(0).First(g => g.Ch == 'A').Y;
        var baseline = view.Build("AvWi", format).Baseline;
        var glyphs = PaintedGlyphs(view).Where(g => "AvWi".Contains(g.Text, StringComparison.Ordinal)).ToArray();
        glyphs.Should().HaveCount(4);
        foreach (var glyph in glyphs)
            glyph.Origin.Y.Should().BeApproximately(lineTop + baseline, 0.001);
    }, CancellationToken.None);

    [Fact]
    public Task MixedSizesAndPageTransformsKeepEachPaintedBodyOrigin() => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 12 };
        var (view, document) = View(format);
        ((Paragraph)document.Blocks[0]).Runs.Add(new Run("B", format with { FontSizePt = 28, Bold = true }));
        var second = new Paragraph
        {
            Formatting = ((Paragraph)document.Blocks[0]).Formatting with { PageBreakBefore = true },
        };
        second.Runs.Add(new Run("C", format with { Italic = true }));
        document.Blocks.Add(second);
        view.LoadDocument(document);
        view.Measure(new Size(816, 2400));
        view.Arrange(new Rect(0, 0, 816, 2400));
        var plan = DocumentViewLayoutPlanner.BuildSurfacePlan(document.Page, DocumentViewLayoutKind.PrintLayout, 816);
        var painted = PaintedGlyphs(view).Where(g => "ABC".Contains(g.Text, StringComparison.Ordinal)).ToArray();
        painted.Should().HaveCount(3);
        var pdf = view.BuildPdfContent();
        pdf.Pages.Should().HaveCount(2);
        foreach (var glyph in painted)
        {
            var page = glyph.Text == "C" ? 1 : 0;
            var op = pdf.Pages[page].Ops.OfType<PdfText>().Should().ContainSingle(t => t.Text == glyph.Text).Which;
            op.Y.Should().BeApproximately(document.Page.HeightPt
                - (glyph.Origin.Y - plan.RenderedPageTopDip(page)) / DipPerPoint, 0.001);
        }
    }, CancellationToken.None);

    [Fact]
    public Task DecoratedBodyTextKeepsTheLiveBaselineWithoutMovingItsBackground() => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with
        { FontFamily = "Calibri", FontSizePt = 12, Underline = true, HighlightColorHex = "#FFFF00" };
        var (view, document) = View(format);
        var painted = PaintedGlyphs(view).Should().ContainSingle(g => g.Text == "A").Which;
        var placed = view.GetPlacedForBlock(0).Single(g => g.Ch == 'A');
        var pageTop = placed.Y - document.Page.MarginTopPt * DipPerPoint;
        var page = view.BuildPdfContent().Pages[0];
        page.Ops.OfType<PdfText>().Should().ContainSingle().Which.Y.Should().BeApproximately(
            document.Page.HeightPt - (painted.Origin.Y - pageTop) / DipPerPoint, 0.001);
        var fill = page.Ops.OfType<PdfFillRect>().Should().ContainSingle(f => f.Color == new PdfColor(255, 255, 0)).Which;
        (document.Page.HeightPt - fill.Y - fill.Height).Should().BeApproximately(document.Page.MarginTopPt, 0.001);
        page.Ops.OfType<PdfLine>().Should().NotBeEmpty();
    }, CancellationToken.None);

    [Fact]
    public Task ShapedUnicodeTextRetainsItsSeparateEmissionPath() => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 12 };
        var (view, document) = View(format, "A\u0301B");
        view.BodyUsesShapedLiteralText((Paragraph)document.Blocks[0]).Should().BeTrue();
        var text = string.Concat(view.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().Select(t => t.Text));
        text.Should().Be("A\u0301B");
        string.Concat(PaintedGlyphs(view).Select(g => g.Text)).Should().Contain("A\u0301B");
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TableTextKeepsItsConventionWhileTopLevelListUsesItsOwnPaint(bool table) => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 12 };
        var (view, document) = View(format);
        if (table)
        {
            var value = Table.Create(1, 1);
            value.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("A", format));
            document.Blocks.Clear();
            document.Blocks.Add(value);
        }
        else
        {
            var paragraph = (Paragraph)document.Blocks[0];
            paragraph.Formatting = paragraph.Formatting with { ListKind = ListKind.Number };
        }
        view.LoadDocument(document);
        view.Measure(new Size(816, 1600));
        view.Arrange(new Rect(0, 0, 816, 1600));
        var placed = view.GetPlacedForBlock(0).Single(g => g.Ch == 'A');
        var plan = DocumentViewLayoutPlanner.BuildSurfacePlan(document.Page, DocumentViewLayoutKind.PrintLayout, 816);
        var text = view.BuildPdfContent().Pages[0].Ops.OfType<PdfText>().ToArray();
        var op = text.Should().ContainSingle(t => t.Text == "A").Which;
        if (table)
        {
            // Body-table text remains excluded from the measured scalar-body policy.
            op.Y.Should().BeApproximately(document.Page.HeightPt
                - (placed.Y - plan.PageTopDip(0)) / DipPerPoint - format.FontSizePt!.Value, 0.001);
        }
        else
        {
            var painted = PaintedGlyphs(view).ToArray();
            var body = painted.Should().ContainSingle(g => g.Text == "A").Which;
            var marker = painted.Should().ContainSingle(g => g.Text == "1.").Which;
            op.Y.Should().BeApproximately(document.Page.HeightPt
                - (body.Origin.Y - plan.RenderedPageTopDip(0)) / DipPerPoint, 0.001);
            text.Should().ContainSingle(t => t.Text == "1.").Which.Y.Should().BeApproximately(document.Page.HeightPt
                - (marker.Origin.Y - plan.RenderedPageTopDip(0)) / DipPerPoint, 0.001);
        }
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

    private static (DocumentView View, TextDocument Document) View(RunFormatting format, string text = "A")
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
        paragraph.Runs.Add(new Run(text, format));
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
