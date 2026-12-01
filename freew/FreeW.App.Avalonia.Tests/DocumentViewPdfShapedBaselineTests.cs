using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Xunit.Abstractions;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewPdfShapedBaselineTests(ITestOutputHelper output)
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private const double DipPerPoint = 4d / 3;
    private static readonly RunFormatting Format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 12 };

    [Theory]
    [InlineData("Calibri", 12, false, false)]
    [InlineData("Calibri", 24, true, false)]
    [InlineData("Arial", 11, false, true)]
    [InlineData("Georgia", 18, false, false)]
    public Task ShapedRunRetainsTheBaselineRecordedFromItsActualPainter(string family, double size, bool bold, bool italic) => Run(() =>
    {
        var format = Format with { FontFamily = family, FontSizePt = size, Bold = bold, Italic = italic };
        var (document, paragraph) = Document("A\u0301BC", format);
        var view = Layout(document);
        AssertShapedOrigins(view, document, paragraph);
        paragraph.Runs.Single().Formatting.Should().BeSameAs(format);
    });

    [Fact]
    public Task MixedSizesShareTheirRecordedTextLineBaselineRatherThanTheirOwnEmSizes() => Run(() =>
    {
        var (document, paragraph) = Document("A\u0301", Format with { FontSizePt = 26, Bold = true });
        paragraph.Runs.Add(new Run("BC", Format with { FontSizePt = 11, Italic = true }));
        var view = Layout(document);
        var paint = BodyPaint(view, paragraph).ToArray();
        paint.Should().HaveCountGreaterThan(1);
        foreach (var run in paint) run.Origin.Y.Should().BeApproximately(paint[0].Origin.Y, 0.001,
            "the live TextLine aligns accepted mixed-size runs at one common baseline");
        AssertShapedOrigins(view, document, paragraph);
    });

    [Fact]
    public Task MixedFallbackFacesRetainTheActualAlignedLineBaseline() => Run(() =>
    {
        var (document, paragraph) = Document("A\u0301漢😀B", Format);
        var view = Layout(document);
        AssertShapedOrigins(view, document, paragraph);
        foreach (var run in BodyPaint(view, paragraph))
            output.WriteLine($"painted={run.Text}; actual-family={run.Family}; glyphs={string.Join(",", run.Glyphs)}");
        paragraph.PlainText.Should().Be("A\u0301漢😀B");
        paragraph.Runs.Single().Formatting.Should().BeSameAs(Format);
        view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
            .Should().OnlyContain(text => text.FontFamily == "Calibri");
    });

    [Theory]
    [InlineData(0)]
    [InlineData(1.5)]
    [InlineData(-1.5)]
    public Task TrackedGraphemeSpansRetainTheirContainingPaintedRunBaseline(double tracking) => Run(() =>
    {
        var (document, paragraph) = Document("A\u0301漢B", Format with { CharacterSpacingPt = tracking });
        var view = Layout(document);
        AssertShapedOrigins(view, document, paragraph);
        paragraph.PlainText.Should().Be("A\u0301漢B");
        paragraph.Runs.Single().Formatting.CharacterSpacingPt.Should().Be(tracking);
    });

    [Fact]
    public Task WrappedShapedRunsKeepEachRecordedLineOrigin() => Run(() =>
    {
        var (document, paragraph) = Document("A\u0301B\u0301C\u0301D\u0301E\u0301F\u0301G\u0301H\u0301I\u0301J\u0301K\u0301L\u0301M\u0301N\u0301O\u0301P\u0301Q\u0301R\u0301S\u0301T\u0301U\u0301V\u0301W\u0301X\u0301Y\u0301Z\u0301", Format);
        document.Page.WidthPt = 180;
        document.Page.MarginLeftPt = document.Page.MarginRightPt = 36;
        var view = Layout(document);
        view.GetPlacedForBlock(0).Select(glyph => glyph.Y).Distinct().Should().HaveCountGreaterThan(1);
        AssertShapedOrigins(view, document, paragraph);
    });

    [Fact]
    public Task LaterPagesKeepTheirRecordedShapedOriginsWithoutThePageGap() => Run(() =>
    {
        var (document, first) = Document("A\u0301B", Format);
        var second = new Paragraph { Formatting = first.Formatting with { PageBreakBefore = true } };
        second.Runs.Add(new Run("Z\u0301漢", Format with { FontSizePt = 22 }));
        document.Blocks.Add(second);
        var view = Layout(document);
        view.PageCount.Should().Be(2);
        AssertShapedOrigins(view, document, first);
        AssertShapedOrigins(view, document, second);
    });

    [Fact]
    public Task ShapedListMarkerUsesItsIndependentWholeMarkerPaintBaseline() => Run(() =>
    {
        var (document, paragraph) = Document("漢A\u0301B", Format);
        paragraph.Formatting = paragraph.Formatting with { ListKind = ListKind.Number };
        var view = Layout(document);
        view.BodyUsesShapedLiteralText(paragraph).Should().BeTrue();
        var marker = Painted(view).Should().ContainSingle(run => run.Text == "1.").Which;
        var op = view.BuildPdfContent().Pages[0].Ops.OfType<PdfText>().Should().ContainSingle(text => text.Text == "1.").Which;
        var pageOrigin = view.RenderedPageOriginForTest(0);
        op.Y.Should().BeApproximately(document.Page.HeightPt - (marker.Origin.Y - pageOrigin.Y) / DipPerPoint, 0.001,
            "the marker is painted independently and must not inherit its body's fallback or line metrics");
        AssertShapedOrigins(view, document, paragraph);
    });

    [Fact]
    public Task ExportKeepsAuthoredFormattingPaintBoundsAndLinkBoundsUnchanged() => Run(() =>
    {
        var format = Format with { HighlightColorHex = "#FFFF00", Underline = true };
        var (document, paragraph) = Document("A\u0301BC", format);
        var source = paragraph.Runs.Single(); source.HyperlinkUrl = "https://example.invalid/shaped";
        var view = Layout(document);
        var before = Painted(view).ToArray(); var positions = view.GetPlacedForBlock(0).ToArray();
        AssertShapedOrigins(view, document, paragraph);
        var page = view.BuildPdfContent().Pages[0];
        var origin = view.RenderedPageOriginForTest(0);
        var expectedTop = (positions[0].Y - origin.Y) / DipPerPoint;
        var fill = page.Ops.OfType<PdfFillRect>().Should().ContainSingle(rect => rect.Color == new PdfColor(255, 255, 0)).Which;
        (document.Page.HeightPt - fill.Y - fill.Height).Should().BeApproximately(expectedTop, 0.001);
        page.LinkOverlays.Should().NotBeNull().And.ContainSingle(link => link.Uri == source.HyperlinkUrl)
            .Which.Y.Should().BeApproximately(expectedTop, 0.001);
        view.GetPlacedForBlock(0).Should().Equal(positions);
        Painted(view).Select(run => (run.Text, run.Origin, run.Width)).Should().Equal(before.Select(run => (run.Text, run.Origin, run.Width)));
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(source);
        source.Formatting.Should().BeSameAs(format); paragraph.PlainText.Should().Be("A\u0301BC");
    });

    [Theory]
    [InlineData(VerticalAlign.Superscript, 0)]
    [InlineData(VerticalAlign.Subscript, 0)]
    [InlineData(VerticalAlign.Baseline, 3)]
    [InlineData(VerticalAlign.Baseline, -3)]
    public Task ExistingAuthoredVerticalPositionsStayOnTheirScalarPath(VerticalAlign alignment, double position) => Run(() =>
    {
        var format = Format with { VerticalAlign = alignment, PositionPt = position };
        var (document, paragraph) = Document("A\u0301B", format);
        var view = Layout(document);
        view.BodyUsesShapedLiteralText(paragraph).Should().BeFalse();
        string.Concat(view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().Select(text => text.Text))
            .Should().Be(paragraph.PlainText);
        paragraph.Runs.Single().Formatting.Should().BeSameAs(format);
    });

    private void AssertShapedOrigins(DocumentView view, TextDocument document, Paragraph paragraph)
    {
        view.BodyUsesShapedLiteralText(paragraph).Should().BeTrue();
        var paint = BodyPaint(view, paragraph).ToArray(); paint.Should().NotBeEmpty();
        var emitted = view.BuildPdfContent().Pages.SelectMany((page, index) => page.Ops.OfType<PdfText>()
            .Where(text => paragraph.PlainText.Contains(text.Text, StringComparison.Ordinal))
            .Select(text => (Page: index, Text: text))).ToArray();
        emitted.Should().NotBeEmpty();
        using var assertions = new FluentAssertions.Execution.AssertionScope();
        foreach (var (page, op) in emitted)
        {
            var origin = view.RenderedPageOriginForTest(page);
            // A tracked PDF span can be one grapheme inside a larger painted run. Match its
            // source fragment and horizontal band, never infer its baseline from font size.
            var actual = paint.Should().ContainSingle(run => (run.Text.Contains(op.Text, StringComparison.Ordinal)
                    || op.Text.Contains(run.Text, StringComparison.Ordinal))
                && run.Origin.Y >= origin.Y && run.Origin.Y < origin.Y + document.Page.HeightPt * DipPerPoint
                && op.X >= (run.Origin.X - origin.X) / DipPerPoint - 0.001
                && op.X <= (run.Origin.X + run.Width - origin.X) / DipPerPoint + 0.001).Which;
            var expected = document.Page.HeightPt - (actual.Origin.Y - origin.Y) / DipPerPoint;
            output.WriteLine($"text={op.Text}; actual-family={actual.Family}; paint={actual.Origin}; pdf={op.Y:R}; expected={expected:R}");
            op.Y.Should().BeApproximately(expected, 0.001, "the PDF baseline must match the actual aligned TextLine painter");
        }
    }

    private static IEnumerable<PaintedRun> BodyPaint(DocumentView view, Paragraph paragraph) =>
        Painted(view).Where(run => run.Text.Length > 0 && paragraph.PlainText.Contains(run.Text, StringComparison.Ordinal));

    private sealed record PaintedRun(string Text, Point Origin, double Width, string Family, ushort[] Glyphs);

    private static IEnumerable<PaintedRun> Painted(DocumentView view)
    {
        var group = new DrawingGroup(); using (var context = group.Open()) view.Render(context);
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
                    glyph.Bounds.Width, glyph.GlyphTypeface.FamilyName, glyph.GlyphInfos.Select(info => info.GlyphIndex).ToArray());
    }

    private static (TextDocument Document, Paragraph Paragraph) Document(string text, RunFormatting format)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.DefaultRun = format;
        var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with
        { SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true } };
        paragraph.Runs.Add(new Run(text, format)); document.Blocks.Add(paragraph); return (document, paragraph);
    }

    private static DocumentView Layout(TextDocument document)
    {
        var view = new DocumentView(); view.LoadDocument(document);
        view.Measure(new Size(816, 4000)); view.Arrange(new Rect(0, 0, 816, 4000)); return view;
    }

    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
