using Avalonia.Headless;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OrderedNoteStructuralContinuationPdfSaveTests
{
    private const int Id = 47;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NestedTableContinuesBetweenItsAuthoredCellParagraphsAndKeepsBothColumnGrids(bool endnote) => Session.Dispatch(() =>
    {
        var outer = Table.Create(1, 2); Setup(outer, [100, 140], "#235F91", 3, 6);
        var inner = Table.Create(12, 2); Setup(inner, [30, 50], "#13946A", 2, 2);
        var f = Create(endnote, outer);
        var left = outer.Rows[0].Cells[0]; var right = outer.Rows[0].Cells[1];
        left.Paragraphs.Clear(); left.Paragraphs.AddRange([Text("NESTBEFORE"), Text("NESTAFTER"), Text(string.Empty)]);
        left.Paragraphs[^1].Runs.Add(f.Field);
        left.NestedTables.Add(inner); left.NestedTableParagraphOffsets.Add(1);
        right.Paragraphs.Clear(); right.Paragraphs.AddRange([Text("PEERHEAD"), Text("PEERTAIL")]);
        right.Paragraphs[0].Runs.Add(f.Mark);
        for (var index = 0; index < inner.Rows.Count; index++)
        {
            var row = inner.Rows[index]; row.HeightPt = 80; row.HeightRule = TableRowHeightRule.AtLeast;
            row.Cells[0].Paragraphs[0].Runs.Add(new Run($"N{index:D2}L", DocumentEmbeddedFontTests.Formatting(index % 2 == 0)));
            row.Cells[1].Paragraphs[0].Runs.Add(new Run($"N{index:D2}R", DocumentEmbeddedFontTests.Formatting()));
        }
        Install(f);
        outer.Rows[0].HeightPt.Should().BeNull(); outer.Rows[0].AllowBreakAcrossPages.Should().BeTrue();
        inner.Rows.Sum(row => row.HeightPt!.Value).Should().BeGreaterThan(648);
        var owner = NoteStoryOwner.Capture(f.Document, Id, !endnote);
        owner.ContainerBlocks(owner.CellContainer(left)).Should().Equal(left.Paragraphs[0], inner, left.Paragraphs[1], left.Paragraphs[2]);
        var assertSource = CaptureSource(f);
        using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document); using var output = new MemoryStream();
        try { FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia); }
        finally { assertSource(); }
        using var pdf = PdfDocument.Open(output.ToArray());
        var before = Token(pdf, "NESTBEFORE"); var after = Token(pdf, "NESTAFTER"); var peer = Token(pdf, "PEERHEAD");
        before.Page.Should().Be(peer.Page); peer.Letters[0].StartBaseLine.Y.Should().BeApproximately(before.Letters[0].StartBaseLine.Y, .05);
        (peer.Letters[0].StartBaseLine.X - before.Letters[0].StartBaseLine.X).Should().BeApproximately(100, .05);
        Token(pdf, "PEERTAIL");
        var pages = new HashSet<int>();
        for (var index = 0; index < 12; index++)
        {
            var a = Token(pdf, $"N{index:D2}L"); var b = Token(pdf, $"N{index:D2}R");
            a.Page.Should().Be(b.Page); pages.Add(a.Page);
            (b.Letters[0].StartBaseLine.X - a.Letters[0].StartBaseLine.X).Should().BeApproximately(30, .05);
            b.Letters[0].StartBaseLine.Y.Should().BeApproximately(a.Letters[0].StartBaseLine.Y, .05);
            AssertLettersWithinPage(a.Letters.Concat(b.Letters), f.Document);
            a.Letters.Should().OnlyContain(letter => letter.Font.IsBold == (index % 2 == 0));
            Before(before, a); Before(b, after);
        }
        pages.Count.Should().BeGreaterThan(1); pdf.NumberOfPages.Should().Be(view.PageCount);
        foreach (var number in pages)
        {
            AssertInkWithinPage(pdf.GetPage(number), f.Document, (0x23, 0x5F, 0x91));
            AssertInkWithinPage(pdf.GetPage(number), f.Document, (0x13, 0x94, 0x6A));
        }
        AssertPayload(pdf, f); assertSource();
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task VerticalMergeGroupContinuesItsRestartCellAndKeepsBothSourceRows(bool endnote) => Session.Dispatch(() =>
    {
        var table = Table.Create(2, 2); Setup(table, [100, 140], "#235F91", 3, 6);
        var f = Create(endnote, table); var merged = table.Rows[0].Cells[0];
        merged.VerticalMerge = VerticalMergeState.Restart;
        table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
        table.Rows[1].Cells[0].Paragraphs[0].Runs.Clear();
        merged.Paragraphs.Clear();
        for (var index = 0; index < 80; index++) merged.Paragraphs.Add(Text($"MERGE{index:D3}", index % 2 == 0));
        merged.Paragraphs[0].Runs.Add(f.Mark); merged.Paragraphs.Add(Text(string.Empty)); merged.Paragraphs[^1].Runs.Add(f.Field);
        for (var row = 0; row < 2; row++)
        {
            var cell = table.Rows[row].Cells[1]; cell.Paragraphs.Clear();
            for (var index = 0; index < 40; index++) cell.Paragraphs.Add(Text((row == 0 ? "UP" : "DOWN") + $"{index:D3}"));
        }
        Install(f);
        table.Rows.Should().OnlyContain(row => row.HeightPt == null && row.HeightRule == TableRowHeightRule.Auto && row.AllowBreakAcrossPages);
        (80 * 12d).Should().BeGreaterThan(f.Document.Page.HeightPt - f.Document.Page.MarginTopPt - f.Document.Page.MarginBottomPt);
        table.Rows[1].Cells[0].Paragraphs.Should().ContainSingle().Which.Runs.Should().BeEmpty();
        var assertSource = CaptureSource(f);
        using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document); using var output = new MemoryStream();
        try { FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia); }
        finally { assertSource(); }
        using var pdf = PdfDocument.Open(output.ToArray());
        var first = Token(pdf, "MERGE000"); var top = Token(pdf, "UP000");
        first.Page.Should().Be(top.Page); top.Letters[0].StartBaseLine.Y.Should().BeApproximately(first.Letters[0].StartBaseLine.Y, .05);
        (top.Letters[0].StartBaseLine.X - first.Letters[0].StartBaseLine.X).Should().BeApproximately(100, .05);
        var pages = new HashSet<int>();
        for (var index = 0; index < 80; index++)
        {
            var token = Token(pdf, $"MERGE{index:D3}"); pages.Add(token.Page);
            token.Letters[0].StartBaseLine.X.Should().BeApproximately(first.Letters[0].StartBaseLine.X, .05);
            AssertLettersWithinPage(token.Letters, f.Document);
            token.Letters.Should().OnlyContain(letter => letter.Font.IsBold == (index % 2 == 0));
        }
        for (var index = 0; index < 40; index++)
        {
            var a = Token(pdf, $"UP{index:D3}"); var b = Token(pdf, $"DOWN{index:D3}");
            (a.Letters[0].StartBaseLine.X - first.Letters[0].StartBaseLine.X).Should().BeApproximately(100, .05);
            b.Letters[0].StartBaseLine.X.Should().BeApproximately(a.Letters[0].StartBaseLine.X, .05);
            AssertLettersWithinPage(a.Letters.Concat(b.Letters), f.Document);
        }
        Before(Token(pdf, "UP039"), Token(pdf, "DOWN000"));
        pages.Count.Should().BeGreaterThan(1); pdf.NumberOfPages.Should().Be(view.PageCount);
        foreach (var number in pages) AssertInkWithinPage(pdf.GetPage(number), f.Document, (0x23, 0x5F, 0x91));
        AssertPayload(pdf, f); assertSource();
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Table Table, Run Mark, Run Field, bool Endnote);
    private static Paragraph Text(string text, bool bold = false) => new()
    { Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0, SpaceBeforeIsSet = true, SpaceAfterIsSet = true },
        MarkFormatting = DocumentEmbeddedFontTests.Formatting(), Runs = { new Run(text, DocumentEmbeddedFontTests.Formatting(bold)) } };
    private static void Setup(Table table, double[] widths, string color, double verticalMargin, double horizontalMargin)
    {
        table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = widths.Sum(); table.ColumnWidthsPt.AddRange(widths);
        table.DefaultCellMargins = new TableCellMargins(verticalMargin, horizontalMargin, verticalMargin, horizontalMargin);
        var edge = new CellBorderEdge(ColorHex: color, WidthPt: 1);
        foreach (var row in table.Rows)
        {
            row.AllowBreakAcrossPages = true;
            foreach (var cell in row.Cells)
            { cell.Paragraphs.Clear(); cell.Paragraphs.Add(Text(string.Empty)); cell.Borders = new CellBorders { Top = edge, Bottom = edge, Left = edge, Right = edge }; }
        }
    }
    private static Fixture Create(bool endnote, Table table)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        document.Page.WidthPt = 612; document.Page.HeightPt = 792;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = document.Page.MarginLeftPt = document.Page.MarginRightPt = 72;
        var body = Text("BODYANCHOR "); body.Runs.Add(endnote ? Run.EndnoteReference(Id) : Run.FootnoteReference(Id)); document.Blocks.Add(body);
        var numbering = endnote ? document.EndnoteNumbering : document.FootnoteNumbering; numbering.StartAt = 23; numbering.NumberFormat = NoteNumberFormat.Decimal;
        var marker = new Run(string.Empty, DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 7, VerticalAlign = VerticalAlign.Baseline, ColorHex = "#602B80" })
            { NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote };
        var field = new Run("cached-source", document.DefaultRun) { FieldKind = RunFieldKind.PageNumber, FieldCodeVisible = true, FieldLocked = true };
        return new(document, table, marker, field, endnote);
    }
    private static void Install(Fixture f)
    { if (f.Endnote) f.Document.Endnotes[Id] = Endnote.FromOrderedBlocks(Id, [f.Table]); else f.Document.Footnotes[Id] = Footnote.FromOrderedBlocks(Id, [f.Table]); }

    private static Action CaptureSource(Fixture f)
    {
        var owner = NoteStoryOwner.Capture(f.Document, Id, !f.Endnote);
        IEnumerable<Block> Walk(Block root)
        {
            yield return root;
            if (root is Table table)
                foreach (var cell in table.Rows.SelectMany(row => row.Cells))
                    foreach (var child in owner.ContainerBlocks(owner.CellContainer(cell)))
                        foreach (var block in Walk(child)) yield return block;
        }
        var graph = Walk(f.Table).ToArray(); var tables = graph.OfType<Table>().Select(table => new
        { Table = table, Rows = table.Rows.ToArray(), Grid = table.ColumnWidthsPt.ToArray(), table.DefaultCellMargins, table.Formatting, table.PreferredWidthPt, table.AutoFit }).ToArray();
        var rows = tables.SelectMany(table => table.Rows).Select(row => new { Row = row, Cells = row.Cells.ToArray(), row.HeightPt, row.HeightRule, row.AllowBreakAcrossPages }).ToArray();
        var cells = rows.SelectMany(row => row.Cells).Select(cell => new { Cell = cell, Paragraphs = cell.Paragraphs.ToArray(), Nested = cell.NestedTables.ToArray(), Offsets = cell.NestedTableParagraphOffsets.ToArray(), cell.VerticalMerge, cell.Borders }).ToArray();
        var paragraphs = graph.OfType<Paragraph>().Concat(f.Document.Blocks.OfType<Paragraph>()).Select(paragraph => new
        { Paragraph = paragraph, paragraph.Formatting, paragraph.MarkFormatting, Runs = paragraph.Runs.Select(run => new { Run = run, run.Text, run.Formatting, run.FieldKind, run.FieldCodeVisible, run.FieldLocked, run.NoteReferenceMark, run.FootnoteId, run.EndnoteId }).ToArray() }).ToArray();
        var fonts = new[] { false, true }.Select(bold => new { Bold = bold, Bytes = DocumentEmbeddedFontTests.FontBytes(f.Document, bold), Hash = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(f.Document, bold)) }).ToArray();
        return () =>
        {
            owner.Roots.Should().ContainSingle().Which.Should().BeSameAs(f.Table); Walk(f.Table).Should().Equal(graph);
            foreach (var table in tables)
            { table.Table.Rows.Should().Equal(table.Rows); table.Table.ColumnWidthsPt.Should().Equal(table.Grid); table.Table.DefaultCellMargins.Should().BeSameAs(table.DefaultCellMargins);
                table.Table.Formatting.Should().BeSameAs(table.Formatting); table.Table.PreferredWidthPt.Should().Be(table.PreferredWidthPt); table.Table.AutoFit.Should().Be(table.AutoFit); }
            foreach (var row in rows)
            { row.Row.Cells.Should().Equal(row.Cells); row.Row.HeightPt.Should().Be(row.HeightPt); row.Row.HeightRule.Should().Be(row.HeightRule); row.Row.AllowBreakAcrossPages.Should().Be(row.AllowBreakAcrossPages); }
            foreach (var cell in cells)
            { cell.Cell.Paragraphs.Should().Equal(cell.Paragraphs); cell.Cell.NestedTables.Should().Equal(cell.Nested); cell.Cell.NestedTableParagraphOffsets.Should().Equal(cell.Offsets);
                cell.Cell.VerticalMerge.Should().Be(cell.VerticalMerge); cell.Cell.Borders.Should().BeSameAs(cell.Borders); }
            foreach (var paragraph in paragraphs)
            {
                paragraph.Paragraph.Formatting.Should().BeSameAs(paragraph.Formatting); paragraph.Paragraph.MarkFormatting.Should().BeSameAs(paragraph.MarkFormatting); paragraph.Paragraph.Runs.Should().Equal(paragraph.Runs.Select(run => run.Run));
                foreach (var run in paragraph.Runs)
                { run.Run.Text.Should().Be(run.Text); run.Run.Formatting.Should().BeSameAs(run.Formatting); run.Run.FieldKind.Should().Be(run.FieldKind); run.Run.FieldCodeVisible.Should().Be(run.FieldCodeVisible);
                    run.Run.FieldLocked.Should().Be(run.FieldLocked); run.Run.NoteReferenceMark.Should().Be(run.NoteReferenceMark); run.Run.FootnoteId.Should().Be(run.FootnoteId); run.Run.EndnoteId.Should().Be(run.EndnoteId); }
            }
            foreach (var font in fonts) { DocumentEmbeddedFontTests.FontBytes(f.Document, font.Bold).Should().BeSameAs(font.Bytes); DocumentEmbeddedFontTests.Hash(font.Bytes).Should().Be(font.Hash); }
        };
    }
    private static void Before((int Page, Letter[] Letters) first, (int Page, Letter[] Letters) second)
    { second.Page.Should().BeGreaterThanOrEqualTo(first.Page); if (first.Page == second.Page) first.Letters[0].StartBaseLine.Y.Should().BeGreaterThan(second.Letters[0].StartBaseLine.Y); }
    private static void AssertLettersWithinPage(IEnumerable<Letter> letters, TextDocument document) =>
        letters.Should().OnlyContain(letter => letter.GlyphRectangle.Bottom >= document.Page.MarginBottomPt - .02 && letter.GlyphRectangle.Top <= document.Page.HeightPt - document.Page.MarginTopPt + .02);
    private static void AssertPayload(PdfDocument pdf, Fixture f)
    {
        var letters = Enumerable.Range(1, pdf.NumberOfPages).SelectMany(page => pdf.GetPage(page).Letters).ToArray(); var text = string.Concat(letters.Select(letter => letter.Value));
        text.Should().NotContain("cached-source"); (string.Concat(text.Where(character => !char.IsWhiteSpace(character))).Split("{PAGE}", StringSplitOptions.None).Length - 1).Should().Be(1);
        var marker = letters.Where(letter => letter.Color?.ToRGBValues() is { } rgb && Math.Round(rgb.Item1 * 255) == 0x60 && Math.Round(rgb.Item2 * 255) == 0x2B && Math.Round(rgb.Item3 * 255) == 0x80).ToArray();
        string.Concat(marker.Select(letter => letter.Value)).Should().Be("23"); marker.Should().OnlyContain(letter => Math.Abs(letter.PointSize - 7) < .001 && letter.Font.IsBold);
    }
    private static void AssertInkWithinPage(Page page, TextDocument document, (int R, int G, int B) color)
    {
        var ink = page.ExperimentalAccess.Paths.Where(path => path.IsStroked && path.StrokeColor?.ToRGBValues() is { } rgb
            && Math.Round(rgb.Item1 * 255) == color.R && Math.Round(rgb.Item2 * 255) == color.G && Math.Round(rgb.Item3 * 255) == color.B)
            .SelectMany(path => path.SelectMany(subpath => subpath.Commands.OfType<PdfSubpath.Line>()).Select(line =>
                (Bottom: Math.Min(line.From.Y, line.To.Y) - (double)path.LineWidth / 2, Top: Math.Max(line.From.Y, line.To.Y) + (double)path.LineWidth / 2))).ToArray();
        ink.Should().NotBeEmpty(); ink.Min(line => line.Bottom).Should().BeGreaterThanOrEqualTo(document.Page.MarginBottomPt - .02);
        ink.Max(line => line.Top).Should().BeLessThanOrEqualTo(document.Page.HeightPt - document.Page.MarginTopPt + .02);
    }

    private static (int Page, Letter[] Letters) Token(PdfDocument pdf, string token, int? onlyPage = null)
    {
        var found = new List<(int Page, Letter[] Letters)>();
        for (var page = 1; page <= pdf.NumberOfPages; page++)
        {
            if (onlyPage is { } selectedPage && page != selectedPage) continue;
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
