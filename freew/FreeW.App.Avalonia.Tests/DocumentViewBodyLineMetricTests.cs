using System.Globalization;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewBodyLineMetricTests
{
    private const double DipPerPoint = 4d / 3;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ExplicitMultipleUsesLiveNaturalHeightForScalarAndShapedLines(bool shaped) => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11 };
        var text = shaped ? "Age\u0301" : "Age";
        var paragraph = Paragraph(text + "\n" + text + "\n" + text, format);
        var source = paragraph.Runs[0];
        var view = View(Document(format, paragraph));
        var ys = new[] { 0, text.Length + 1, 2 * (text.Length + 1) }.Select(offset => Y(view, 0, offset)).ToArray();
        var expected = Natural(format) * 1.15;
        (ys[1] - ys[0]).Should().BeApproximately(expected, 0.01);
        (ys[2] - ys[1]).Should().BeApproximately(expected, 0.01);
        view.BodyUsesShapedLiteralText(paragraph).Should().Be(shaped);
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(source);
        paragraph.PlainText.Should().Be(text + "\n" + text + "\n" + text);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, "keep-next-first-line")]
    [InlineData(true, "keep-next-first-line")]
    [InlineData(false, "keep-next-whole")]
    [InlineData(true, "keep-next-whole")]
    [InlineData(false, "keep-lines")]
    [InlineData(true, "keep-lines")]
    [InlineData(false, "widow")]
    [InlineData(true, "widow")]
    public Task ReservationUsesTheSameNaturalAdvancesAsEmission(bool shaped, string kind) => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11 };
        var text = shaped ? "Age\u0301" : "Age";
        var expected = Natural(format) * 1.15;
        var fitLines = kind is "keep-next-whole" or "keep-lines" ? 3 : 2;
        var leading = (600 - 2 * 72) * DipPerPoint - fitLines * expected - 0.25 * DipPerPoint;
        var filler = Paragraph(string.Join("\n", Enumerable.Repeat("filler", 16)), format);
        filler.Formatting = filler.Formatting with { LineRule = LineSpacingRule.Exact, LineHeightPt = leading / 16 / DipPerPoint };
        var heading = Paragraph(text, format);
        var count = kind == "widow" ? 4 : kind == "keep-next-whole" ? 2 : kind == "keep-lines" ? 3 : 1;
        var body = Paragraph(string.Join("\n", Enumerable.Repeat(text, count)), format);
        if (kind.StartsWith("keep-next")) heading.Formatting = heading.Formatting with { KeepWithNext = true };
        if (kind is "keep-next-whole" or "keep-lines") body.Formatting = body.Formatting with { KeepLinesTogether = true };
        if (kind == "widow") body.Formatting = body.Formatting with { WidowControl = true, WidowControlIsSet = true };
        var document = kind.StartsWith("keep-next") ? Document(format, filler, heading, body) : Document(format, filler, body);
        document.Page.HeightPt = 600;
        var view = View(document);
        var origin = Y(view, 0, 0);
        var first = Y(view, 1, 0);
        view.CaretPageIndex.Should().Be(0, "the independent measured line/group fits with a quarter point of slack");
        first.Should().BeApproximately(origin + leading, 0.01);
        Y(view, document.Blocks.Count - 1, body.PlainText.LastIndexOf(text, StringComparison.Ordinal));
        view.CaretPageIndex.Should().Be(kind == "widow" ? 1 : 0);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InteriorAndTrailingEmptyLinesInheritTheAdmittedParagraphStrut(bool shaped) => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11 };
        var text = shaped ? "Age\u0301" : "Age";
        var paragraph = Paragraph(text + "\n\n" + text + "\n", format);
        var view = View(Document(format, paragraph));
        var ys = new[] { 0, text.Length + 1, text.Length + 2, 2 * text.Length + 3 }
            .Select(offset => Y(view, 0, offset)).ToArray();
        foreach (var advance in ys.Zip(ys.Skip(1), (first, next) => next - first))
            advance.Should().BeApproximately(Natural(format) * 1.15, 0.01);
        paragraph.PlainText.Should().Be(text + "\n\n" + text + "\n");
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, "drawing")]
    [InlineData(true, "drawing")]
    [InlineData(false, "table")]
    [InlineData(true, "table")]
    [InlineData(false, "frame")]
    [InlineData(true, "frame")]
    [InlineData(false, "nested-table")]
    [InlineData(true, "nested-table")]
    [InlineData(false, "header-only")]
    [InlineData(true, "header-only")]
    public Task SourceExclusionsKeepAStableLegacyDecisionBeforeTheLaterFloatIsEmitted(bool shaped, string kind) => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11 };
        var text = shaped ? "Age\u0301" : "Age";
        var paragraph = Paragraph(text + "\n" + text, format);
        var legacyParagraph = Paragraph(paragraph.PlainText, format);
        legacyParagraph.MarkFormatting = format; // An explicitly protected compatibility context.
        var legacyView = View(Document(format, legacyParagraph));
        var legacy = Y(legacyView, 0, text.Length + 1) - Y(legacyView, 0, 0);
        var document = Document(format, paragraph);
        AddExclusionSource(document, kind);

        var view = View(document);
        var actual = Y(view, 0, text.Length + 1) - Y(view, 0, 0);

        actual.Should().BeApproximately(kind == "header-only" ? Natural(format) * 1.15 : legacy, 0.01);
        paragraph.PlainText.Should().Be(text + "\n" + text);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ExternalSourceMutationResetsTheCapabilitySnapshotOnRelayout(bool shaped) => Session.Dispatch(() =>
    {
        var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11 };
        var text = shaped ? "Age\u0301" : "Age";
        var paragraph = Paragraph(text + "\n" + text, format);
        var document = Document(format, paragraph);
        var view = View(document);
        double Advance() => Y(view, 0, text.Length + 1) - Y(view, 0, 0);
        var natural = Advance();
        natural.Should().BeApproximately(Natural(format) * 1.15, 0.01);
        AddExclusionSource(document, "frame");
        view.InvalidateAfterExternalMutation(); view.Measure(new Size(1000, 4000)); view.Arrange(new Rect(0, 0, 1000, 4000));
        var protectedAdvance = Advance();
        protectedAdvance.Should().BeGreaterThan(natural);
        document.Blocks.RemoveAt(document.Blocks.Count - 1);
        view.InvalidateAfterExternalMutation(); view.Measure(new Size(1000, 4000)); view.Arrange(new Rect(0, 0, 1000, 4000));
        Advance().Should().BeApproximately(natural, 0.01);
    }, CancellationToken.None);

    private static void AddExclusionSource(TextDocument document, string kind)
    {
        if (kind == "drawing")
        {
            var shape = new Shape(ShapeKind.Rectangle, 24, 24, "#334455")
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square }
            };
            document.Blocks.Add(new Paragraph { Runs = { Run.FromShape(shape) } });
        }
        else if (kind == "frame")
            document.Blocks.Add(new Paragraph("framed") { Frame = new ParagraphFrame { Signature = "h=240;w=480;wrap=around" } });
        else
        {
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("table"));
            if (kind == "nested-table")
            {
                var nested = Table.Create(1, 1); nested.TextWrapping = true;
                table.Rows[0].Cells[0].NestedTables.Add(nested);
            }
            else table.TextWrapping = true;
            if (kind == "header-only")
            {
                var header = new HeaderFooter { Table = table };
                header.Paragraphs.Add(table.Rows[0].Cells[0].Paragraphs[0]);
                document.FinalSectionHeadersFooters.Header = header;
            }
            else document.Blocks.Add(table);
        }
    }

    private static double Natural(RunFormatting format)
    {
        var typeface = new Typeface(DocumentFontFamilyResolver.Resolve(format.FontFamily));
        return new FormattedText("Age", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, format.FontSizePt!.Value * DipPerPoint, Brushes.Black).Height;
    }

    private static Paragraph Paragraph(string text, RunFormatting formatting) => new()
    {
        Formatting = ParagraphFormatting.Default with
        {
            LineRule = LineSpacingRule.Multiple, LineSpacing = 1.15, LineSpacingIsSet = true,
            SpaceBeforePt = 0, SpaceAfterPt = 0, WidowControl = false, WidowControlIsSet = true
        },
        Runs = { new Run(text, formatting) }
    };

    private static TextDocument Document(RunFormatting formatting, params Paragraph[] paragraphs)
    {
        var document = new TextDocument { DefaultRun = formatting };
        document.Page.WidthPt = 612; document.Page.HeightPt = 792;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = document.Page.MarginLeftPt = document.Page.MarginRightPt = 72;
        document.Blocks.AddRange(paragraphs);
        return document;
    }

    private static DocumentView View(TextDocument document)
    {
        var view = new DocumentView();
        view.LoadDocument(document); view.Measure(new Size(1000, 4000)); view.Arrange(new Rect(0, 0, 1000, 4000));
        return view;
    }

    private static double Y(DocumentView view, int block, int offset)
    {
        view.MoveCaretToBlockForTest(block, offset);
        return view.CaretTop;
    }
}
