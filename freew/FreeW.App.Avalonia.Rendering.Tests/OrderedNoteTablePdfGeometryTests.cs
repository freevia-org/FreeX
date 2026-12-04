using Avalonia.Headless;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OrderedNoteTablePdfGeometryTests
{
    private const int Id = 47;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PublicSavePlacesTwoNoteCellsSideBySideWithinTheirAuthoredGrid(bool endnote) =>
        Session.Dispatch(() =>
        {
            var document = Document(endnote);
            var table = Table(90, 150);
            table.Rows[0].Cells[0].Paragraphs.Add(P("LEFTCELLTAG"));
            table.Rows[0].Cells[1].Paragraphs.Add(P("RIGHTCELLTAG"));
            Block[] roots = [P("ROOTBEFORE"), table, P("ROOTAFTER")];
            Install(document, endnote, roots);
            var assertSource = CaptureSource(document, endnote, roots);

            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            using var pdf = PdfDocument.Open(output.ToArray());
            assertSource();
            var before = Token(pdf, "ROOTBEFORE");
            var left = Token(pdf, "LEFTCELLTAG");
            var right = Token(pdf, "RIGHTCELLTAG");
            var after = Token(pdf, "ROOTAFTER");

            left.Page.Should().Be(right.Page);
            before.Page.Should().Be(left.Page); after.Page.Should().Be(left.Page);
            // These are authored grid dimensions, not a Word pixel oracle. A flattened paragraph
            // sequence cannot satisfy either the horizontal separation or the shared row baseline.
            (right.Letters[0].StartBaseLine.X - left.Letters[0].StartBaseLine.X)
                .Should().BeApproximately(90, .05);
            right.Letters[0].StartBaseLine.Y.Should().BeApproximately(left.Letters[0].StartBaseLine.Y, .05);
            before.Letters.Min(letter => letter.GlyphRectangle.Bottom)
                .Should().BeGreaterThan(left.Letters.Max(letter => letter.GlyphRectangle.Top));
            after.Letters.Max(letter => letter.GlyphRectangle.Top)
                .Should().BeLessThan(Math.Min(left.Letters.Min(letter => letter.GlyphRectangle.Bottom),
                    right.Letters.Min(letter => letter.GlyphRectangle.Bottom)));
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PublicSaveKeepsCellRunFontsFieldProjectionAndAuthoredNoteMarkWithoutChangingSource(bool endnote) =>
        Session.Dispatch(() =>
        {
            var document = Document(endnote);
            var table = Table(260, 100);
            var paragraph = P(string.Empty); paragraph.Runs.Clear();
            var regular = DocumentEmbeddedFontTests.Formatting();
            var bold = DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 18 };
            var markerFormat = DocumentEmbeddedFontTests.Formatting(true) with
                { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Baseline };
            var marker = new Run(string.Empty, markerFormat)
                { NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote };
            var field = new Run("cached-source", regular)
                { FieldKind = RunFieldKind.PageNumber, FieldLocked = true, FieldCodeVisible = true };
            paragraph.Runs.AddRange([new Run("REGULAR ", regular), new Run("BOLD ", bold),
                new Run("PRE", regular), marker, new Run("POST ", regular), field]);
            var empty = P(string.Empty); empty.Runs.Clear();
            empty.MarkFormatting = regular with { FontSizePt = 20, Italic = true };
            table.Rows[0].Cells[0].Paragraphs.AddRange([paragraph, empty]);
            table.Rows[0].Cells[1].Paragraphs.Add(P("RIGHTPAYLOAD"));
            Block[] roots = [table];
            Install(document, endnote, roots);
            var assertSource = CaptureSource(document, endnote, roots);
            var regularHash = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false));
            var boldHash = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, true));

            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            using var fonts = view.AcquireEmbeddedFontExport();
            using var shapedFonts = new DocumentView.ShapedPdfExportSource(fonts.Open);
            var planned = view.BuildPdfContentForSave(shapedFonts);
            var operations = planned.Pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfText>().ToArray();
            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            using var pdf = PdfDocument.Open(output.ToArray());
            assertSource();

            field.Text.Should().Be("cached-source"); field.FieldKind.Should().Be(RunFieldKind.PageNumber);
            field.FieldCodeVisible.Should().BeTrue(); field.FieldLocked.Should().BeTrue();
            marker.Text.Should().BeEmpty(); marker.Formatting.Should().BeSameAs(markerFormat);
            paragraph.Runs.Should().ContainSingle(run => run.NoteReferenceMark != null).Which.Should().BeSameAs(marker);
            var savedText = string.Concat(Enumerable.Range(1, pdf.NumberOfPages)
                .SelectMany(page => pdf.GetPage(page).Letters).Select(letter => letter.Value));
            savedText.Should().Contain("PRE23POST").And.NotContain("cached-source");
            string.Concat(savedText.Where(character => !char.IsWhiteSpace(character))).Should().Contain("{PAGE}");
            savedText.Split("23", StringSplitOptions.None).Should().HaveCount(3,
                "the body reference and the authored cell mark must not gain a synthesized third label");

            var regularToken = Token(pdf, "REGULAR"); var boldToken = Token(pdf, "BOLD");
            regularToken.Letters.Should().OnlyContain(letter => !letter.Font.IsBold
                && letter.Font.Name.Contains("Carlito", StringComparison.OrdinalIgnoreCase)
                && Math.Abs(letter.PointSize - 12) < .001);
            boldToken.Letters.Should().OnlyContain(letter => letter.Font.IsBold
                && letter.Font.Name.Contains("Carlito", StringComparison.OrdinalIgnoreCase)
                && Math.Abs(letter.PointSize - 18) < .001);
            operations.Where(text => text.Text.Contains("REGULAR", StringComparison.Ordinal)).Should().NotBeEmpty()
                .And.OnlyContain(text => text.Shaping != null && text.Shaping.FontSha256 == regularHash);
            operations.Where(text => text.Text.Contains("BOLD", StringComparison.Ordinal)).Should().NotBeEmpty()
                .And.OnlyContain(text => text.Shaping != null && text.Shaping.FontSha256 == boldHash);
            var markerLetters = Enumerable.Range(1, pdf.NumberOfPages).SelectMany(page => pdf.GetPage(page).Letters)
                .Where(letter => letter.Color?.ToRGBValues() is { } rgb && Math.Round(rgb.Item1 * 255) == 0x60
                    && Math.Round(rgb.Item2 * 255) == 0x2B && Math.Round(rgb.Item3 * 255) == 0x80).ToArray();
            string.Concat(markerLetters.Select(letter => letter.Value)).Should().Be("23");
            markerLetters.Should().OnlyContain(letter => letter.Font.IsBold && Math.Abs(letter.PointSize - 7) < .001);
        }, CancellationToken.None);

    [Fact]
    public Task EmptyCellMarkStrutAndThickBorderInkFitTheReservedFootnoteBand() => Session.Dispatch(() =>
    {
        var document = Document(false);
        document.Footer = new HeaderFooter(); document.Footer.Paragraphs.Add(P("FOOTERTAG"));
        var table = Table(90, 150);
        var blank = P(string.Empty); blank.Runs.Clear();
        var mark = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 36 };
        blank.MarkFormatting = mark;
        table.Rows[0].Cells[0].Paragraphs.Add(blank);
        table.Rows[0].Cells[1].Paragraphs.Add(P("STRUTCELL"));
        var edge = new CellBorderEdge(ColorHex: "#235F91", WidthPt: 6);
        foreach (var cell in table.Rows[0].Cells)
            cell.Borders = new CellBorders { Top = edge, Bottom = edge, Left = edge, Right = edge };
        Block[] roots = [table, P("AFTERSTRUT")]; Install(document, false, roots);
        var assertSource = CaptureSource(document, false, roots);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        var actualMarkHeightPt = view.Build("Ag", mark).Height / (4d / 3);
        actualMarkHeightPt.Should().BeGreaterThan(30, "this is a real large document-font strut");
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(output.ToArray()); assertSource();
        var body = Token(pdf, "BODYANCHOR"); var after = Token(pdf, "AFTERSTRUT");
        var cellText = Token(pdf, "STRUTCELL"); var footer = Token(pdf, "FOOTERTAG");
        body.Page.Should().Be(cellText.Page); after.Page.Should().Be(cellText.Page); footer.Page.Should().Be(cellText.Page);
        var strokes = pdf.GetPage(cellText.Page).ExperimentalAccess.Paths.Where(path => path.IsStroked
            && path.StrokeColor?.ToRGBValues() is { } rgb && Math.Round(rgb.Item1 * 255) == 0x23
            && Math.Round(rgb.Item2 * 255) == 0x5F && Math.Round(rgb.Item3 * 255) == 0x91)
            .SelectMany(path => path.SelectMany(subpath => subpath.Commands.OfType<PdfSubpath.Line>())
                .Select(line => (Bottom: Math.Min(line.From.Y, line.To.Y) - (double)path.LineWidth / 2,
                    Top: Math.Max(line.From.Y, line.To.Y) + (double)path.LineWidth / 2))).ToArray();
        strokes.Should().NotBeEmpty("actual saved non-text border ink must be measured and painted");
        var top = strokes.Max(stroke => stroke.Top); var bottom = strokes.Min(stroke => stroke.Bottom);
        (top - bottom).Should().BeGreaterThanOrEqualTo(actualMarkHeightPt,
            "the empty large-mark cell participates even though its parallel cell has only small text");
        top.Should().BeLessThan(body.Letters.Min(letter => letter.GlyphRectangle.Bottom));
        bottom.Should().BeGreaterThanOrEqualTo(document.Page.MarginBottomPt - .02);
        after.Letters.Max(letter => letter.GlyphRectangle.Top).Should().BeLessThanOrEqualTo(bottom + .02);
        after.Letters.Min(letter => letter.GlyphRectangle.Bottom)
            .Should().BeGreaterThan(footer.Letters.Max(letter => letter.GlyphRectangle.Top));
    }, CancellationToken.None);

    private static TextDocument Document(bool endnote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        var body = P("BODYANCHOR "); body.Runs.Add(endnote ? Run.EndnoteReference(Id) : Run.FootnoteReference(Id));
        document.Blocks.Add(body);
        var numbering = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        numbering.StartAt = 23; numbering.NumberFormat = NoteNumberFormat.Decimal;
        return document;
    }

    private static Table Table(double leftWidth, double rightWidth)
    {
        var table = FreeW.Core.Model.Table.Create(1, 2); table.AutoFit = AutoFitMode.Fixed;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.AddRange([leftWidth, rightWidth]);
        table.PreferredWidthPt = leftWidth + rightWidth;
        table.DefaultCellMargins = new TableCellMargins(3, 6, 3, 6);
        foreach (var cell in table.Rows[0].Cells) cell.Paragraphs.Clear();
        return table;
    }

    private static Paragraph P(string text) => new()
    {
        Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceBeforeIsSet = true,
            SpaceAfterPt = 0, SpaceAfterIsSet = true },
        Runs = { new Run(text, DocumentEmbeddedFontTests.Formatting()) },
    };

    private static void Install(TextDocument document, bool endnote, Block[] roots)
    {
        if (endnote) document.Endnotes[Id] = Endnote.FromOrderedBlocks(Id, roots);
        else document.Footnotes[Id] = Footnote.FromOrderedBlocks(Id, roots);
    }

    private static Action CaptureSource(TextDocument document, bool endnote, Block[] roots)
    {
        var owner = NoteStoryOwner.Capture(document, Id, !endnote);
        var body = document.Blocks.ToArray();
        var paragraphs = TextDocumentStoryTraversal.EnumerateBlockParagraphs(roots,
            TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs
            | TextDocumentStoryTraversalOptions.IncludeNestedTables).ToArray();
        var source = paragraphs.Select(paragraph => new
        {
            Paragraph = paragraph, paragraph.Formatting, paragraph.MarkFormatting, paragraph.StyleId,
            Runs = paragraph.Runs.Select(run => new { Run = run, run.Text, run.Formatting, run.StyleId,
                run.FieldKind, run.FieldCodeVisible, run.FieldLocked, run.ComplexField, run.NoteReferenceMark,
                run.Control, run.FootnoteId, run.EndnoteId }).ToArray(),
        }).ToArray();
        var table = roots.OfType<Table>().Single(); var row = table.Rows.Single(); var cells = row.Cells.ToArray();
        var columns = table.ColumnWidthsPt.ToArray(); var margins = table.DefaultCellMargins;
        var regular = DocumentEmbeddedFontTests.FontBytes(document, false);
        var bold = DocumentEmbeddedFontTests.FontBytes(document, true);
        var regularHash = DocumentEmbeddedFontTests.Hash(regular); var boldHash = DocumentEmbeddedFontTests.Hash(bold);
        return () =>
        {
            owner.Roots.Should().Equal(roots); document.Blocks.Should().Equal(body);
            table.Rows.Should().ContainSingle().Which.Should().BeSameAs(row); row.Cells.Should().Equal(cells);
            table.ColumnWidthsPt.Should().Equal(columns); table.DefaultCellMargins.Should().BeSameAs(margins);
            foreach (var item in source)
            {
                item.Paragraph.Formatting.Should().BeSameAs(item.Formatting);
                item.Paragraph.MarkFormatting.Should().BeSameAs(item.MarkFormatting);
                item.Paragraph.StyleId.Should().Be(item.StyleId);
                item.Paragraph.Runs.Should().Equal(item.Runs.Select(run => run.Run));
                foreach (var run in item.Runs)
                {
                    run.Run.Text.Should().Be(run.Text); run.Run.Formatting.Should().BeSameAs(run.Formatting);
                    run.Run.StyleId.Should().Be(run.StyleId); run.Run.FieldKind.Should().Be(run.FieldKind);
                    run.Run.FieldCodeVisible.Should().Be(run.FieldCodeVisible); run.Run.FieldLocked.Should().Be(run.FieldLocked);
                    run.Run.ComplexField.Should().BeSameAs(run.ComplexField); run.Run.Control.Should().BeSameAs(run.Control);
                    run.Run.NoteReferenceMark.Should().Be(run.NoteReferenceMark);
                    run.Run.FootnoteId.Should().Be(run.FootnoteId); run.Run.EndnoteId.Should().Be(run.EndnoteId);
                }
            }
            DocumentEmbeddedFontTests.FontBytes(document, false).Should().BeSameAs(regular);
            DocumentEmbeddedFontTests.FontBytes(document, true).Should().BeSameAs(bold);
            DocumentEmbeddedFontTests.Hash(regular).Should().Be(regularHash);
            DocumentEmbeddedFontTests.Hash(bold).Should().Be(boldHash);
        };
    }

    private static (int Page, Letter[] Letters) Token(PdfDocument document, string token)
    {
        var found = new List<(int Page, Letter[] Letters)>();
        for (var page = 1; page <= document.NumberOfPages; page++)
        {
            var letters = document.GetPage(page).Letters.ToArray();
            var text = string.Concat(letters.Select(letter => letter.Value));
            for (var start = text.IndexOf(token, StringComparison.Ordinal); start >= 0;
                start = text.IndexOf(token, start + token.Length, StringComparison.Ordinal))
            {
                var offset = 0; var selected = new List<Letter>();
                foreach (var letter in letters)
                {
                    if (offset < start + token.Length && offset + letter.Value.Length > start) selected.Add(letter);
                    offset += letter.Value.Length;
                }
                found.Add((page, selected.ToArray()));
            }
        }
        return found.Should().ContainSingle("the saved PDF must contain the authored token exactly once").Which;
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            var children = operation switch
            {
                PdfClipGroup clip => clip.Ops, PdfOpacityGroup opacity => opacity.Ops,
                PdfRotationGroup rotation => rotation.Ops, _ => null,
            };
            if (children is null) yield return operation;
            else foreach (var child in Flatten(children)) yield return child;
        }
    }
}
