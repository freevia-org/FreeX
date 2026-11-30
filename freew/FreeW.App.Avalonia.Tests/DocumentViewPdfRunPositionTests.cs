using Avalonia;
using Avalonia.Headless;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewPdfRunPositionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private const double DipPerPoint = 4.0 / 3;

    [Fact]
    public Task TextInSeparateColumnsKeepsBothHorizontalOrigins() => Session.Dispatch(() =>
    {
        var document = Document();
        document.Page.ColumnCount = 2;
        document.Page.ColumnSpacingPt = 36;
        document.Page.HeightPt = 360;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = 36;
        for (var index = 0; index < 40; index++)
            document.Blocks.Add(new Paragraph($"Anchor{index:D3}")
            {
                Formatting = ParagraphFormatting.Default with
                {
                    SpaceBeforePt = 0, SpaceBeforeIsSet = true,
                    SpaceAfterPt = 0, SpaceAfterIsSet = true,
                    LineRule = LineSpacingRule.Exact, LineHeightPt = 12,
                }
            });
        var view = Layout(document);
        var starts = Enumerable.Range(0, document.Blocks.Count)
            .Select(index => (Index: index, Glyph: view.GetPlacedForBlock(index).First())).ToArray();
        var left = starts[0];
        var right = starts.First(s => s.Glyph.X > left.Glyph.X + 100
            && Math.Abs(s.Glyph.Y - left.Glyph.Y) < 0.001);

        var text = view.BuildPdfContent().Pages[0].Ops.OfType<PdfText>().ToArray();
        AssertOrigin(text, ((Paragraph)document.Blocks[left.Index]).PlainText, left.Glyph.X, view, document);
        AssertOrigin(text, ((Paragraph)document.Blocks[right.Index]).PlainText, right.Glyph.X, view, document);
    }, CancellationToken.None);

    [Fact]
    public Task TextInSeparateTableCellsKeepsBothHorizontalOrigins() => Session.Dispatch(() =>
    {
        var document = Document();
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("Left"));
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("Right"));
        document.Blocks.Add(table);
        var view = Layout(document);
        var glyphs = view.GetPlacedForBlock(0);
        var left = glyphs.First(g => g.Ch == 'L');
        var right = glyphs.First(g => g.Ch == 'R');
        right.Y.Should().BeApproximately(left.Y, 0.001);
        right.X.Should().BeGreaterThan(left.X + 100);

        var text = view.BuildPdfContent().Pages[0].Ops.OfType<PdfText>().ToArray();
        AssertOrigin(text, "Left", left.X, view, document);
        AssertOrigin(text, "Right", right.X, view, document);
    }, CancellationToken.None);

    [Theory]
    [InlineData(0)]
    [InlineData(1.5)]
    [InlineData(-1.5)]
    public Task TextRetainsItsHorizontalOriginsWithAuthoredTracking(double spacingPt) => Session.Dispatch(() =>
    {
        var document = Document();
        document.DefaultRun = document.DefaultRun with { CharacterSpacingPt = spacingPt };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Alpha beta", document.DefaultRun));
        document.Blocks.Add(paragraph);
        var view = Layout(document);
        var text = view.BuildPdfContent().Pages[0].Ops.OfType<PdfText>().ToArray();
        string.Concat(text.Select(t => t.Text)).Should().Be("Alpha beta");
        if (spacingPt == 0)
        {
            text.Should().ContainSingle();
            AssertOrigin(text, "Alpha beta", view.GetPlacedForBlock(0).First().X, view, document);
        }
        else
        {
            var glyphs = view.GetPlacedForBlock(0);
            text.Should().HaveCount(glyphs.Count);
            for (var index = 0; index < glyphs.Count; index++)
            {
                text[index].Text.Should().Be(glyphs[index].Ch.ToString());
                text[index].X.Should().BeApproximately(document.Page.MarginLeftPt
                    + (glyphs[index].X - glyphs[0].X) / DipPerPoint, 0.001);
            }
        }
    }, CancellationToken.None);

    [Fact]
    public Task TabRetainsItsStopAndDecoratedSpanWithoutAPrintableTabGlyph() => Session.Dispatch(() =>
    {
        var document = Document();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("A\tB", document.DefaultRun with { HighlightColorHex = "#FFFF00" })
        {
            HyperlinkUrl = "https://example.invalid/target",
        });
        document.Blocks.Add(paragraph);
        var view = Layout(document);
        var glyphs = view.GetPlacedForBlock(0);
        var tab = glyphs.Single(g => g.Ch == '\t');
        var next = glyphs.Single(g => g.Ch == 'B');
        var origin = glyphs[0].X;
        var tabX = document.Page.MarginLeftPt + (tab.X - origin) / DipPerPoint;
        var stopX = document.Page.MarginLeftPt + (next.X - origin) / DipPerPoint;
        var pdf = view.BuildPdfContent();
        var page = pdf.Pages[0];
        var text = page.Ops.OfType<PdfText>().ToArray();

        string.Concat(text.Select(t => t.Text)).Should().Be("AB");
        text.Should().ContainSingle(t => t.Text == "B").Which.X.Should().BeApproximately(stopX, 0.001);
        page.Ops.OfType<PdfFillRect>().Should().Contain(fill => fill.Color == new PdfColor(255, 255, 0)
            && fill.X <= tabX + 0.001 && fill.X + fill.Width >= stopX - 0.001);
        page.LinkOverlays.Should().NotBeNull().And.Contain(link => link.Uri == "https://example.invalid/target"
            && link.X <= tabX + 0.001 && link.X + link.Width >= stopX - 0.001);
    }, CancellationToken.None);

    private static void AssertOrigin(PdfText[] text, string expected, double glyphX,
        DocumentView view, TextDocument document)
    {
        var op = text.Should().ContainSingle(t => t.Text == expected).Which;
        var expectedX = (glyphX - view.LayoutColumnBand(0).Left) / DipPerPoint + document.Page.MarginLeftPt;
        op.X.Should().BeApproximately(expectedX, 0.001,
            "export must retain the live glyph origin even when another region shares its baseline");
    }

    private static TextDocument Document()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.DefaultRun = document.DefaultRun with { FontFamily = "Arial", FontSizePt = 11 };
        return document;
    }

    private static DocumentView Layout(TextDocument document)
    {
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(816, 4000));
        return view;
    }
}
