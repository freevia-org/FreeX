using Avalonia;
using Avalonia.Headless;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderFooterFieldWrapTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private static readonly RunFormatting Format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11, ColorHex = "#7632A4" };

    [Theory]
    [InlineData(false, "", true)] [InlineData(false, "stale-cache", true)]
    [InlineData(true, "", true)] [InlineData(true, "stale-cache", true)]
    [InlineData(false, "", false)] [InlineData(false, "stale-cache", false)]
    [InlineData(true, "", false)] [InlineData(true, "stale-cache", false)]
    public Task TableFieldWrapPreservesCacheAndAtomicSourceCaret(bool footer, string cached, bool wrap) => Session.Dispatch(() =>
    {
        const string prefix = "Pages ";
        var field = Run.NumPagesField(cached, Format);
        var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 0 },
            Runs = { new Run(prefix, Format), field } };
        double Width(string text) => new global::Avalonia.Media.FormattedText(text,
            System.Globalization.CultureInfo.InvariantCulture, global::Avalonia.Media.FlowDirection.LeftToRight,
            new global::Avalonia.Media.Typeface(DocumentFontFamilyResolver.Resolve("Calibri")),
            11 * 4d / 3, global::Avalonia.Media.Brushes.Black).WidthIncludingTrailingWhitespace;
        // The no-wrap atomic-hit control keeps its end caret inside the cell clip. Existing
        // narrow no-wrap rendering controls cover clipping; the wrapped cases straddle the field.
        var authoredWidthDip = wrap ? (Width(prefix) + Width(prefix + "1")) / 2 : Width(prefix + "1 ");
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = authoredWidthDip * 3 / 4;
        table.ColumnWidthsPt.Add(table.PreferredWidthPt.Value);
        table.DefaultCellMargins = new(0, 0, 0, 0); table.Formatting = table.Formatting with { Borders = false };
        table.Rows[0].Cells[0].WrapText = wrap; table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
        var story = HeaderFooter.FromOrderedBlocks([table]);
        var document = TextDocument.CreateEmpty(); document.DefaultRun = Format;
        document.Page.WidthPt = 360; document.Page.HeightPt = 480;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = document.Page.MarginLeftPt = document.Page.MarginRightPt = 36;
        document.Page.HeaderDistancePt = document.Page.FooterDistancePt = 18;
        if (footer) document.Footer = story; else document.Header = story;
        var view = new DocumentView(); view.LoadDocument(document); view.Measure(new Size(1000, 2000)); view.Arrange(new Rect(0, 0, 1000, 2000));
        view.PlaceCaretInHeaderFooter(footer, 0, 0); var first = view.HfCaretRectForTest!.Value;
        view.PlaceCaretInHeaderFooter(footer, 0, prefix.Length); var before = view.HfCaretRectForTest!.Value;
        view.PlaceCaretInHeaderFooter(footer, 0, prefix.Length + cached.Length); var after = view.HfCaretRectForTest!.Value;
        if (wrap) before.Y.Should().BeGreaterThan(first.Y, "the evaluated field must occupy a later wrapped line");
        else before.Y.Should().BeApproximately(first.Y, .01, "an authored no-wrap cell retains one line");
        var x = cached.Length == 0 ? before.X + .1 : before.X + (after.X - before.X) * .9;
        view.HitTestHeaderFooterForTest(new Point(x, before.Y + before.Height / 2)).Should().BeTrue();
        view.HeaderFooterCaretInfo!.Value.Offset.Should().BeOneOf(prefix.Length, prefix.Length + cached.Length);
        if (cached.Length == 0) before.Should().Be(after, "an empty cache supplies only one source endpoint");
        var pdf = Flatten(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).OfType<PdfText>()
            .Where(text => text.Color == new PdfColor(118, 50, 164)).ToArray();
        string.Concat(pdf.Select(text => text.Text)).Should().Be(prefix + "1", "display must evaluate NUMPAGES, not rewrite or paint the stale cache");
        if (wrap) pdf.Select(text => text.Y).Distinct().Should().HaveCountGreaterThan(1);
        else pdf.Select(text => text.Y).Distinct().Should().ContainSingle();
        paragraph.PlainText.Should().Be(prefix + cached); field.Text.Should().Be(cached);
        paragraph.Runs[1].Should().BeSameAs(field); story.OrderedBlocks![0].Should().BeSameAs(table);
    }, CancellationToken.None);

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> ops)
    {
        foreach (var op in ops)
            if (op is PdfClipGroup clip) { foreach (var child in Flatten(clip.Ops)) yield return child; }
            else if (op is PdfOpacityGroup opacity) { foreach (var child in Flatten(opacity.Ops)) yield return child; }
            else yield return op;
    }
}
