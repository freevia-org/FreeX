using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using FreeW.App.Presentation.DocumentView;
using Xunit.Abstractions;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewPdfTableBaselineTests(ITestOutputHelper output)
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private const double DipPerPoint = 4d / 3;

    [Theory]
    [InlineData("Calibri", 12, false, false, VerticalAlign.Baseline, 0)]
    [InlineData("Calibri", 24, true, false, VerticalAlign.Baseline, 0)]
    [InlineData("Arial", 11, false, true, VerticalAlign.Baseline, 0)]
    [InlineData("Georgia", 18, false, false, VerticalAlign.Baseline, 0)]
    [InlineData("Calibri", 12, false, false, VerticalAlign.Superscript, 0)]
    [InlineData("Calibri", 12, false, false, VerticalAlign.Subscript, 0)]
    [InlineData("Calibri", 12, false, false, VerticalAlign.Baseline, 3)]
    [InlineData("Calibri", 12, false, false, VerticalAlign.Baseline, -3)]
    public Task CellGlyphUsesItsRecordedPaintBaseline(string family, double size, bool bold, bool italic,
        VerticalAlign align, double position) => Run(() =>
    {
        var format = RunFormatting.Default with { FontFamily = family, FontSizePt = size, Bold = bold,
            Italic = italic, VerticalAlign = align, PositionPt = position };
        var (document, table) = Document(format);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("A", format));
        var view = Layout(document);
        AssertTextOrigins(view, document, "A");
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Single().Formatting.Should().BeSameAs(format);
        view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
            .Should().ContainSingle(text => text.Text == "A").Which.FontFamily.Should().Be(family);
    });

    [Fact]
    public Task MixedFallbackCellAndItsMarkerKeepIndependentPaintBaselines() => Run(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 12 };
        var (document, table) = Document(format);
        var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
        paragraph.Formatting = paragraph.Formatting with { ListKind = ListKind.Number };
        paragraph.Runs.Add(new Run("A漢B", format));
        var view = Layout(document);
        AssertTextOrigins(view, document, "A漢B");
        AssertMarkers(view, document);
        paragraph.PlainText.Should().Be("A漢B");
        paragraph.Runs.Single().Formatting.Should().BeSameAs(format);
        view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
            .Should().OnlyContain(text => text.FontFamily == "Calibri");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WrappedAndLaterCellParagraphsRetainTheirOwnMeasuredOrigins(bool exactSpacing) => Run(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 12 };
        var (document, table) = Document(format);
        table.ColumnWidthsPt[0] = 60;
        table.Rows[0].HeightPt = 120;
        var cell = table.Rows[0].Cells[0];
        cell.VerticalAlignment = TableCellVerticalAlignment.Bottom;
        var first = cell.Paragraphs[0];
        first.Formatting = first.Formatting with { ListKind = ListKind.Number,
            LineRule = exactSpacing ? LineSpacingRule.Exact : LineSpacingRule.Multiple,
            LineHeightPt = exactSpacing ? 20 : 0 };
        first.Runs.Add(new Run("ABCDEFGHJKLMNOPQRSTUVWX", format));
        var second = new Paragraph { Formatting = first.Formatting };
        second.Runs.Add(new Run("yz", format with { FontSizePt = 18, Italic = true }));
        cell.Paragraphs.Add(second);
        var view = Layout(document);
        view.GetPlacedForBlock(0).Where(g => g.Ch != '\0').Select(g => g.Y).Distinct().Should().HaveCountGreaterThan(2);
        AssertTextOrigins(view, document, "ABCDEFGHJKLMNOPQRSTUVWXyz");
        AssertMarkers(view, document);
    });

    [Fact]
    public Task TableMarkersAndGlyphsUsePageLocalCoordinatesAfterPagination() => Run(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 12 };
        var (document, table) = Document(format);
        document.Page.HeightPt = 300;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = 36;
        for (var index = 0; index < 14; index++)
        {
            var row = index == 0 ? table.Rows[0] : new TableRow();
            if (index != 0) { var cell = new TableCell(); cell.Paragraphs.Add(new Paragraph()); row.Cells.Add(cell); table.Rows.Add(row); }
            row.HeightPt = 36;
            var paragraph = row.Cells[0].Paragraphs[0];
            paragraph.Formatting = paragraph.Formatting with { ListKind = ListKind.Number };
            paragraph.Runs.Add(new Run(((char)('A' + index)).ToString(), format));
        }
        var view = Layout(document);
        view.PageCount.Should().BeGreaterThan(1);
        AssertTextOrigins(view, document, "ABCDEFGHIJKLMN");
        AssertMarkers(view, document);
    });

    private void AssertTextOrigins(DocumentView view, TextDocument document, string characters)
    {
        var painted = Painted(view).Where(run => run.Text.Length == 1 && characters.Contains(run.Text, StringComparison.Ordinal)).ToArray();
        painted.Should().HaveCount(characters.Length);
        var pdf = view.BuildPdfContent();
        foreach (var glyph in painted)
        {
            var page = PageFor(view, document, glyph.Origin.Y);
            var origin = view.RenderedPageOriginForTest(page);
            var op = pdf.Pages[page].Ops.OfType<PdfText>()
                .Should().ContainSingle(text => text.Text.Contains(glyph.Text, StringComparison.Ordinal)).Which;
            var expected = document.Page.HeightPt - (glyph.Origin.Y - origin.Y) / DipPerPoint;
            output.WriteLine($"glyph={glyph.Text}; actual-family={glyph.Family}; paint={glyph.Origin}; pdf={op.Y:R}; expected={expected:R}");
            op.Y.Should().BeApproximately(expected, 0.001, "each cell glyph must retain its own recorded painter baseline");
        }
    }

    private static void AssertMarkers(DocumentView view, TextDocument document)
    {
        var painted = Painted(view).ToArray();
        var pdf = view.BuildPdfContent();
        foreach (var marker in view.RenderedMarkerPositionsForTest)
        {
            var glyph = painted.Should().ContainSingle(run => run.Text == marker.Text
                && Math.Abs(run.Origin.X - marker.X) < 0.001
                && run.Origin.Y >= marker.Y && run.Origin.Y < marker.Y + 100).Which;
            var page = PageFor(view, document, marker.Y);
            var origin = view.RenderedPageOriginForTest(page);
            var op = pdf.Pages[page].Ops.OfType<PdfText>().Should().ContainSingle(text => text.Text == marker.Text).Which;
            op.Y.Should().BeApproximately(document.Page.HeightPt - (glyph.Origin.Y - origin.Y) / DipPerPoint, 0.001,
                "a marker has its own whole-string paint baseline independently of its cell text");
        }
    }

    private static int PageFor(DocumentView view, TextDocument document, double y) =>
        Enumerable.Range(0, view.PageCount).Single(page => y >= view.RenderedPageOriginForTest(page).Y
            && y < view.RenderedPageOriginForTest(page).Y + document.Page.HeightPt * DipPerPoint);

    private static IEnumerable<(string Text, Point Origin, string Family)> Painted(DocumentView view)
    {
        var group = new DrawingGroup(); using (var context = group.Open()) view.Render(context);
        return Flatten(group, Matrix.Identity).ToArray();
    }

    private static IEnumerable<(string Text, Point Origin, string Family)> Flatten(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var drawing in group.Children)
            if (drawing is DrawingGroup nested)
                foreach (var run in Flatten(nested, transform)) yield return run;
            else if (drawing is GlyphRunDrawing { GlyphRun: { } glyph })
                yield return (glyph.Characters.Span.ToString(), glyph.BaselineOrigin.Transform(transform), glyph.GlyphTypeface.FamilyName);
    }

    private static (TextDocument Document, Table Table) Document(RunFormatting format)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.DefaultRun = format;
        var table = Table.Create(1, 1); table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(180); document.Blocks.Add(table);
        return (document, table);
    }

    private static DocumentView Layout(TextDocument document)
    {
        var view = new DocumentView(); view.LoadDocument(document);
        view.Measure(new Size(816, 6000)); view.Arrange(new Rect(0, 0, 816, 6000)); return view;
    }

    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
