using Avalonia.Headless;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OrderedNoteTablePaginationPdfSaveTests
{
    private const int Id = 47;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, TableRowHeightRule.Exact)]
    [InlineData(false, TableRowHeightRule.AtLeast)]
    [InlineData(true, TableRowHeightRule.Exact)]
    [InlineData(true, TableRowHeightRule.AtLeast)]
    public Task LongNoteTableKeepsEveryRowColumnAndBorderInsideActualPdfPages(bool endnote, TableRowHeightRule rule) =>
        Session.Dispatch(() =>
        {
            var f = Create(endnote, rows: 12, rowHeightPt: 80, rule);
            var bodyHeight = f.Document.Page.HeightPt - f.Document.Page.MarginTopPt - f.Document.Page.MarginBottomPt;
            f.Table.Rows.Sum(row => row.HeightPt!.Value).Should().BeGreaterThan(bodyHeight,
                "the authored table must exceed even an otherwise empty physical page");
            f.Table.Formatting.RepeatHeaderRow.Should().BeFalse();
            f.Table.Rows.Should().OnlyContain(row => !row.IsRepeatingHeader && !row.AllowBreakAcrossPages
                && row.HeightRule == rule && row.HeightPt == 80);
            var assertSource = CaptureSource(f);
            using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
            using var output = new MemoryStream();
            try { FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia); }
            finally { assertSource(); }
            using var pdf = PdfDocument.Open(output.ToArray());
            pdf.NumberOfPages.Should().BeGreaterThan(1);
            var previousPage = 0; var previousY = 0d;
            var rowPages = new HashSet<int>();
            for (var index = 0; index < f.Table.Rows.Count; index++)
            {
                var left = Token(pdf, Left(index)); var right = Token(pdf, Right(index));
                left.Page.Should().Be(right.Page, "parallel cells of these small nonbreaking rows share one physical page");
                (right.Letters[0].StartBaseLine.X - left.Letters[0].StartBaseLine.X).Should().BeApproximately(100, .05);
                right.Letters[0].StartBaseLine.Y.Should().BeApproximately(left.Letters[0].StartBaseLine.Y, .05);
                left.Letters.Should().OnlyContain(letter => letter.Font.Name.Contains("Carlito", StringComparison.OrdinalIgnoreCase)
                    && letter.Font.IsBold == (index % 2 == 0) && Math.Abs(letter.PointSize - 12) < .001);
                right.Letters.Should().OnlyContain(letter => !letter.Font.IsBold && Math.Abs(letter.PointSize - 12) < .001);
                var y = left.Letters[0].StartBaseLine.Y;
                left.Page.Should().BeGreaterThanOrEqualTo(previousPage);
                if (left.Page == previousPage)
                    (previousY - y).Should().BeApproximately(80, .1,
                        "both exact and minimum rows are authored80pt and their short contents cannot require more");
                previousPage = left.Page; previousY = y; rowPages.Add(left.Page);
                foreach (var letter in left.Letters.Concat(right.Letters))
                {
                    letter.GlyphRectangle.Bottom.Should().BeGreaterThanOrEqualTo(f.Document.Page.MarginBottomPt - .02);
                    letter.GlyphRectangle.Top.Should().BeLessThanOrEqualTo(f.Document.Page.HeightPt - f.Document.Page.MarginTopPt + .02);
                }
            }
            rowPages.Count.Should().BeGreaterThan(1, "extra blank pages cannot substitute for continued table content");
            foreach (var page in rowPages) AssertBorderInkWithinPage(pdf.GetPage(page), f.Document);
            AssertProjectedPayload(pdf, f);
            assertSource();
        }, CancellationToken.None);

    [Fact]
    public Task NearFullPageRowKeepsItsWholeGeometryAtAnInitialOrContinuationBoundary() => Session.Dispatch(() =>
    {
        var f = Create(false, rows: 1, rowHeightPt: 240, TableRowHeightRule.Exact);
        f.Document.Page.HeightPt = 420;
        var fullCapacityPt = f.Document.Page.HeightPt - f.Document.Page.MarginTopPt - f.Document.Page.MarginBottomPt;
        // The current host offers75% on its initial band. This source row exceeds that band,
        // while fitting a full continuation; no native Word initial-band policy is asserted.
        f.Table.Rows[0].HeightPt.Should().BeGreaterThan(fullCapacityPt * .75);
        f.Table.Rows[0].HeightPt.Should().BeLessThan(fullCapacityPt - 12);
        var assertSource = CaptureSource(f);
        using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
        using var output = new MemoryStream();
        try { FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia); }
        finally { assertSource(); }
        using var pdf = PdfDocument.Open(output.ToArray());
        var left = Token(pdf, Left(0)); var right = Token(pdf, Right(0)); var body = Token(pdf, "BODYANCHOR");
        left.Page.Should().Be(right.Page); left.Page.Should().BeGreaterThanOrEqualTo(body.Page);
        (right.Letters[0].StartBaseLine.X - left.Letters[0].StartBaseLine.X).Should().BeApproximately(100, .05);
        var ink = AssertBorderInkWithinPage(pdf.GetPage(left.Page), f.Document);
        (ink.Top - ink.Bottom).Should().BeGreaterThanOrEqualTo(240);
        if (body.Page == left.Page)
            ink.Top.Should().BeLessThan(body.Letters.Min(letter => letter.GlyphRectangle.Bottom));
        AssertProjectedPayload(pdf, f); assertSource();
    }, CancellationToken.None);

    [Fact]
    public Task EndnoteTailPagesRetainMeasuredHeadersFootersAndCurrentPageCountFields() => Session.Dispatch(() =>
    {
        var f = Create(true, 12, 80, TableRowHeightRule.Exact);
        var headerFormat = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#943634" };
        var footerFormat = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#407849" };
        Paragraph Chrome(string text, RunFormatting format) => new()
        {
            Formatting = ParagraphFormatting.Default with { SpaceBeforeIsSet = true, SpaceAfterIsSet = true },
            Runs = { new Run(text, format) },
        };
        var header = new HeaderFooter();
        header.Paragraphs.AddRange([Chrome("HEADER_A", headerFormat), Chrome("HEADER_B", headerFormat), Chrome("HEADER_C", headerFormat)]);
        var footer = new HeaderFooter(); var pageLine = Chrome("PAGE", footerFormat);
        pageLine.Runs.AddRange([new Run("source-page-cache", footerFormat) { FieldKind = RunFieldKind.PageNumber },
            new Run("OF", footerFormat), new Run("source-total-cache", footerFormat) { FieldKind = RunFieldKind.NumPages }]);
        footer.Paragraphs.AddRange([pageLine, Chrome("FOOTER_B", footerFormat), Chrome("FOOTER_C", footerFormat)]);
        f.Document.Header = header; f.Document.Footer = footer;
        var chrome = header.Paragraphs.Concat(footer.Paragraphs).SelectMany(paragraph => paragraph.Runs)
            .Select(run => new { Run = run, run.Text, run.Formatting, run.FieldKind }).ToArray();
        var assertSource = CaptureSource(f);
        using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
        using var output = new MemoryStream();
        try { FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia); }
        finally
        {
            assertSource(); f.Document.Header.Should().BeSameAs(header); f.Document.Footer.Should().BeSameAs(footer);
            foreach (var run in chrome)
            { run.Run.Text.Should().Be(run.Text); run.Run.Formatting.Should().BeSameAs(run.Formatting); run.Run.FieldKind.Should().Be(run.FieldKind); }
        }
        using var pdf = PdfDocument.Open(output.ToArray());
        pdf.NumberOfPages.Should().BeGreaterThan(1); view.PageCount.Should().Be(pdf.NumberOfPages,
            "endnote pages must be real layout pages before Save, not extra PDF pages around desk coordinates");
        foreach (var number in Enumerable.Range(1, pdf.NumberOfPages))
        {
            var page = pdf.GetPage(number); var letters = page.Letters.ToArray();
            var compact = string.Concat(letters.Select(letter => letter.Value).SelectMany(text => text).Where(character => !char.IsWhiteSpace(character)));
            compact.Should().Contain($"PAGE{number}OF{pdf.NumberOfPages}").And.Contain("HEADER_C").And.Contain("FOOTER_C");
            var headerInk = letters.Where(letter => letter.Color?.ToRGBValues() is { } rgb
                && Math.Round(rgb.Item1 * 255) == 0x94 && Math.Round(rgb.Item2 * 255) == 0x36 && Math.Round(rgb.Item3 * 255) == 0x34).ToArray();
            var footerInk = letters.Where(letter => letter.Color?.ToRGBValues() is { } rgb
                && Math.Round(rgb.Item1 * 255) == 0x40 && Math.Round(rgb.Item2 * 255) == 0x78 && Math.Round(rgb.Item3 * 255) == 0x49).ToArray();
            headerInk.Should().NotBeEmpty(); footerInk.Should().NotBeEmpty();
            var headerBottom = headerInk.Min(letter => letter.GlyphRectangle.Bottom);
            var footerTop = footerInk.Max(letter => letter.GlyphRectangle.Top);
            headerBottom.Should().BeLessThan(f.Document.Page.HeightPt - f.Document.Page.MarginTopPt);
            footerTop.Should().BeGreaterThan(f.Document.Page.MarginBottomPt);
            if (string.Concat(letters.Select(letter => letter.Value)).Contains("ROW", StringComparison.Ordinal))
            {
                var ink = AssertBorderInkWithinPage(page, f.Document);
                ink.Top.Should().BeLessThanOrEqualTo(headerBottom + .02);
                ink.Bottom.Should().BeGreaterThanOrEqualTo(footerTop - .02);
            }
        }
        for (var row = 0; row < 12; row++) { Token(pdf, Left(row)); Token(pdf, Right(row)); }
        AssertProjectedPayload(pdf, f); assertSource();
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Table Table, Run Mark, Run Field, bool Endnote);

    private static Fixture Create(bool endnote, int rows, double rowHeightPt, TableRowHeightRule rule)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        document.Page.WidthPt = 612; document.Page.HeightPt = 792;
        document.Page.MarginTopPt = 72; document.Page.MarginBottomPt = 72;
        document.Page.MarginLeftPt = 72; document.Page.MarginRightPt = 72;
        var body = new Paragraph(); body.Runs.Add(new Run("BODYANCHOR ", document.DefaultRun));
        body.Runs.Add(endnote ? Run.EndnoteReference(Id) : Run.FootnoteReference(Id)); document.Blocks.Add(body);
        var numbering = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        numbering.StartAt = 23; numbering.NumberFormat = NoteNumberFormat.Decimal;
        var table = Table.Create(rows, 2); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 240;
        table.ColumnWidthsPt.AddRange([100, 140]); table.DefaultCellMargins = new TableCellMargins(3, 6, 3, 6);
        var edge = new CellBorderEdge(ColorHex: "#235F91", WidthPt: 1);
        for (var index = 0; index < rows; index++)
        {
            var row = table.Rows[index]; row.HeightPt = rowHeightPt; row.HeightRule = rule;
            row.AllowBreakAcrossPages = false; row.IsRepeatingHeader = false;
            foreach (var cell in row.Cells)
            {
                cell.Paragraphs.Clear(); var paragraph = new Paragraph
                { Formatting = ParagraphFormatting.Default with { SpaceBeforeIsSet = true, SpaceAfterIsSet = true } };
                paragraph.MarkFormatting = document.DefaultRun; cell.Paragraphs.Add(paragraph);
                cell.Borders = new CellBorders { Top = edge, Bottom = edge, Left = edge, Right = edge };
            }
            row.Cells[0].Paragraphs[0].Runs.Add(new Run(Left(index), DocumentEmbeddedFontTests.Formatting(index % 2 == 0)));
            row.Cells[1].Paragraphs[0].Runs.Add(new Run(Right(index), document.DefaultRun));
        }
        var marker = new Run(string.Empty, DocumentEmbeddedFontTests.Formatting(true) with
            { FontSizePt = 7, VerticalAlign = VerticalAlign.Baseline, ColorHex = "#602B80" })
            { NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote };
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(marker);
        var field = new Run("cached-source", document.DefaultRun)
            { FieldKind = RunFieldKind.PageNumber, FieldCodeVisible = true, FieldLocked = true };
        // Keep the field in its own paragraph so equal first-row baselines remain an independent oracle.
        table.Rows[^1].Cells[0].Paragraphs.Add(new Paragraph { Runs = { field }, MarkFormatting = document.DefaultRun });
        if (endnote) document.Endnotes[Id] = Endnote.FromOrderedBlocks(Id, [table]);
        else document.Footnotes[Id] = Footnote.FromOrderedBlocks(Id, [table]);
        return new(document, table, marker, field, endnote);
    }

    private static Action CaptureSource(Fixture f)
    {
        var owner = NoteStoryOwner.Capture(f.Document, Id, !f.Endnote);
        var body = f.Document.Blocks.ToArray(); var rows = f.Table.Rows.ToArray();
        var width = f.Document.Page.WidthPt; var height = f.Document.Page.HeightPt;
        var margins = f.Table.DefaultCellMargins;
        var rowStates = rows.Select(row => new { Row = row, row.HeightPt, row.HeightRule, row.AllowBreakAcrossPages,
            row.IsRepeatingHeader, Cells = row.Cells.Select(cell => new { Cell = cell, cell.Borders,
                Paragraphs = cell.Paragraphs.ToArray() }).ToArray() }).ToArray();
        var source = rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs).Select(paragraph => new
        {
            Paragraph = paragraph, paragraph.Formatting, paragraph.MarkFormatting,
            Runs = paragraph.Runs.Select(run => new { Run = run, run.Text, run.Formatting, run.StyleId,
                run.FieldKind, run.FieldCodeVisible, run.FieldLocked, run.NoteReferenceMark }).ToArray(),
        }).ToArray();
        var regular = DocumentEmbeddedFontTests.FontBytes(f.Document, false);
        var bold = DocumentEmbeddedFontTests.FontBytes(f.Document, true);
        var regularHash = DocumentEmbeddedFontTests.Hash(regular); var boldHash = DocumentEmbeddedFontTests.Hash(bold);
        return () =>
        {
            owner.Roots.Should().ContainSingle().Which.Should().BeSameAs(f.Table); f.Document.Blocks.Should().Equal(body);
            f.Document.Page.WidthPt.Should().Be(width); f.Document.Page.HeightPt.Should().Be(height);
            f.Document.Page.MarginTopPt.Should().Be(72); f.Document.Page.MarginBottomPt.Should().Be(72);
            f.Document.Page.MarginLeftPt.Should().Be(72); f.Document.Page.MarginRightPt.Should().Be(72);
            f.Table.Rows.Should().Equal(rows); f.Table.ColumnWidthsPt.Should().Equal(100, 140);
            f.Table.PreferredWidthPt.Should().Be(240); f.Table.AutoFit.Should().Be(AutoFitMode.Fixed);
            f.Table.DefaultCellMargins.Should().BeSameAs(margins);
            f.Table.Formatting.RepeatHeaderRow.Should().BeFalse();
            foreach (var row in rowStates)
            {
                row.Row.HeightPt.Should().Be(row.HeightPt); row.Row.HeightRule.Should().Be(row.HeightRule);
                row.Row.AllowBreakAcrossPages.Should().Be(row.AllowBreakAcrossPages);
                row.Row.IsRepeatingHeader.Should().Be(row.IsRepeatingHeader);
                row.Row.Cells.Should().Equal(row.Cells.Select(cell => cell.Cell));
                foreach (var cell in row.Cells)
                { cell.Cell.Borders.Should().BeSameAs(cell.Borders); cell.Cell.Paragraphs.Should().Equal(cell.Paragraphs); }
            }
            foreach (var paragraph in source)
            {
                paragraph.Paragraph.Formatting.Should().BeSameAs(paragraph.Formatting);
                paragraph.Paragraph.MarkFormatting.Should().BeSameAs(paragraph.MarkFormatting);
                paragraph.Paragraph.Runs.Should().Equal(paragraph.Runs.Select(run => run.Run));
                foreach (var run in paragraph.Runs)
                {
                    run.Run.Text.Should().Be(run.Text); run.Run.Formatting.Should().BeSameAs(run.Formatting);
                    run.Run.StyleId.Should().Be(run.StyleId); run.Run.FieldKind.Should().Be(run.FieldKind);
                    run.Run.FieldCodeVisible.Should().Be(run.FieldCodeVisible); run.Run.FieldLocked.Should().Be(run.FieldLocked);
                    run.Run.NoteReferenceMark.Should().Be(run.NoteReferenceMark);
                }
            }
            DocumentEmbeddedFontTests.Hash(regular).Should().Be(regularHash);
            DocumentEmbeddedFontTests.Hash(bold).Should().Be(boldHash);
            DocumentEmbeddedFontTests.FontBytes(f.Document, false).Should().BeSameAs(regular);
            DocumentEmbeddedFontTests.FontBytes(f.Document, true).Should().BeSameAs(bold);
        };
    }

    private static void AssertProjectedPayload(PdfDocument pdf, Fixture f)
    {
        var letters = Enumerable.Range(1, pdf.NumberOfPages).SelectMany(page => pdf.GetPage(page).Letters).ToArray();
        var text = string.Concat(letters.Select(letter => letter.Value));
        text.Should().NotContain("cached-source").And.Contain(Left(0) + "23");
        string.Concat(text.Where(character => !char.IsWhiteSpace(character))).Should().Contain("{PAGE}");
        var marker = letters.Where(letter => letter.Color?.ToRGBValues() is { } rgb
            && Math.Round(rgb.Item1 * 255) == 0x60 && Math.Round(rgb.Item2 * 255) == 0x2B
            && Math.Round(rgb.Item3 * 255) == 0x80).ToArray();
        string.Concat(marker.Select(letter => letter.Value)).Should().Be("23");
        marker.Should().OnlyContain(letter => letter.Font.IsBold && Math.Abs(letter.PointSize - 7) < .001);
        f.Mark.Text.Should().BeEmpty(); f.Field.Text.Should().Be("cached-source");
    }

    private static (double Top, double Bottom) AssertBorderInkWithinPage(Page page, TextDocument document)
    {
        var strokes = page.ExperimentalAccess.Paths.Where(path => path.IsStroked
            && path.StrokeColor?.ToRGBValues() is { } rgb && Math.Round(rgb.Item1 * 255) == 0x23
            && Math.Round(rgb.Item2 * 255) == 0x5F && Math.Round(rgb.Item3 * 255) == 0x91)
            .SelectMany(path => path.SelectMany(subpath => subpath.Commands.OfType<PdfSubpath.Line>())
                .Select(line => (Bottom: Math.Min(line.From.Y, line.To.Y) - (double)path.LineWidth / 2,
                    Top: Math.Max(line.From.Y, line.To.Y) + (double)path.LineWidth / 2))).ToArray();
        strokes.Should().NotBeEmpty("each page carrying row text must also paint actual table borders");
        var top = strokes.Max(stroke => stroke.Top); var bottom = strokes.Min(stroke => stroke.Bottom);
        top.Should().BeLessThanOrEqualTo(document.Page.HeightPt - document.Page.MarginTopPt + .02);
        bottom.Should().BeGreaterThanOrEqualTo(document.Page.MarginBottomPt - .02);
        return (top, bottom);
    }

    private static string Left(int row) => $"ROW{row:D2}LEFT";
    private static string Right(int row) => $"ROW{row:D2}RIGHT";

    private static (int Page, Letter[] Letters) Token(PdfDocument pdf, string token)
    {
        var found = new List<(int Page, Letter[] Letters)>();
        for (var page = 1; page <= pdf.NumberOfPages; page++)
        {
            var letters = pdf.GetPage(page).Letters.ToArray(); var text = string.Concat(letters.Select(letter => letter.Value));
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
        return found.Should().ContainSingle("each nonrepeating authored row token must survive exactly once").Which;
    }
}
