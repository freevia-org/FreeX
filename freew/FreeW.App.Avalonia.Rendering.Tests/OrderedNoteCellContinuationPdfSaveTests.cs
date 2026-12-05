using Avalonia.Headless;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OrderedNoteCellContinuationPdfSaveTests
{
    private const int Id = 47;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NaturalHeightSplittableRowContinuesUnequalCellTextWithoutRepeatingSource(bool endnote) => Session.Dispatch(() =>
    {
        var f = Create(endnote, rows: 1);
        var row = f.Table.Rows[0]; row.AllowBreakAcrossPages = true;
        for (var index = 0; index < 90; index++) row.Cells[0].Paragraphs.Add(Text(f.Document, Left(index), index % 2 == 0));
        for (var index = 0; index < 65; index++) row.Cells[1].Paragraphs.Add(Text(f.Document, Right(index), false));
        row.Cells[0].Paragraphs.Add(new Paragraph { Formatting = ZeroSpacing(), MarkFormatting = f.Document.DefaultRun,
            Runs = { f.Field } });
        Install(f);
        row.HeightPt.Should().BeNull(); row.HeightRule.Should().Be(TableRowHeightRule.Auto);
        row.AllowBreakAcrossPages.Should().BeTrue();
        row.Cells[0].Paragraphs.Should().HaveCount(92); row.Cells[1].Paragraphs.Should().HaveCount(66);
        // Ninety separate12pt paragraph struts exceed a648pt Letter text area even before line leading.
        (90d * 12).Should().BeGreaterThan(f.Document.Page.HeightPt - f.Document.Page.MarginTopPt - f.Document.Page.MarginBottomPt);
        var assertSource = CaptureSource(f);
        using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
        using var output = new MemoryStream();
        try { FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia); }
        finally { assertSource(); }
        using var pdf = PdfDocument.Open(output.ToArray());
        pdf.NumberOfPages.Should().BeGreaterThan(1); view.PageCount.Should().Be(pdf.NumberOfPages);
        var leftPages = new HashSet<int>(); var rightPages = new HashSet<int>();
        double? leftX = null; var priorPage = 0; var priorY = double.PositiveInfinity;
        for (var index = 0; index < 90; index++)
        {
            var left = Token(pdf, Left(index)); leftPages.Add(left.Page);
            leftX ??= left.Letters[0].StartBaseLine.X;
            left.Letters[0].StartBaseLine.X.Should().BeApproximately(leftX.Value, .05);
            left.Page.Should().BeGreaterThanOrEqualTo(priorPage);
            if (left.Page == priorPage) left.Letters[0].StartBaseLine.Y.Should().BeLessThan(priorY);
            priorPage = left.Page; priorY = left.Letters[0].StartBaseLine.Y;
            AssertLettersWithinPage(left.Letters, f.Document);
            left.Letters.Should().OnlyContain(letter => letter.Font.Name.Contains("Carlito", StringComparison.OrdinalIgnoreCase)
                && letter.Font.IsBold == (index % 2 == 0) && Math.Abs(letter.PointSize - 12) < .001);
            if (index >= 65) continue;
            var right = Token(pdf, Right(index)); rightPages.Add(right.Page);
            left.Page.Should().Be(right.Page, "parallel cell cursors advance on the same physical fragment");
            (right.Letters[0].StartBaseLine.X - left.Letters[0].StartBaseLine.X).Should().BeApproximately(100, .05);
            right.Letters[0].StartBaseLine.Y.Should().BeApproximately(left.Letters[0].StartBaseLine.Y, .05);
            AssertLettersWithinPage(right.Letters, f.Document);
            right.Letters.Should().OnlyContain(letter => !letter.Font.IsBold && Math.Abs(letter.PointSize - 12) < .001);
        }
        leftPages.Count.Should().BeGreaterThan(1); rightPages.Count.Should().BeGreaterThan(1);
        foreach (var page in leftPages.Union(rightPages)) AssertBorderInkWithinPage(pdf.GetPage(page), f.Document);
        AssertPayload(pdf, f); assertSource();
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AuthoredHeaderRowRepeatsOnEveryContentContinuationWithoutDuplicatingBodyRows(bool endnote) => Session.Dispatch(() =>
    {
        var f = Create(endnote, rows: 13);
        f.Table.Rows[0].IsRepeatingHeader = true;
        f.Table.Rows[0].HeightPt = 24; f.Table.Rows[0].HeightRule = TableRowHeightRule.AtLeast;
        f.Table.Rows[0].Cells[0].Paragraphs[0].Runs[0].Text = "REPEATLEFT";
        f.Table.Rows[0].Cells[1].Paragraphs[0].Runs[0].Text = "REPEATRIGHT";
        // The reference mark belongs to the first authored body row, never to the repeated header.
        f.Table.Rows[0].Cells[0].Paragraphs[0].Runs.Remove(f.Mark);
        f.Table.Rows[1].Cells[0].Paragraphs[0].Runs.Add(f.Mark);
        for (var index = 1; index < 13; index++)
        {
            var row = f.Table.Rows[index]; row.HeightPt = 80; row.HeightRule = TableRowHeightRule.AtLeast;
            row.AllowBreakAcrossPages = true;
            row.Cells[0].Paragraphs[0].Runs[0].Text = $"BODYLEFT{index:D2}";
            row.Cells[1].Paragraphs[0].Runs[0].Text = $"BODYRIGHT{index:D2}";
        }
        f.Table.Rows[^1].Cells[0].Paragraphs.Add(new Paragraph { Formatting = ZeroSpacing(),
            MarkFormatting = f.Document.DefaultRun, Runs = { f.Field } });
        Install(f);
        f.Table.Rows.Count(row => row.IsRepeatingHeader).Should().Be(1);
        f.Table.Rows.Skip(1).Sum(row => row.HeightPt!.Value).Should().BeGreaterThan(648);
        var assertSource = CaptureSource(f);
        using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
        using var output = new MemoryStream();
        try { FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia); }
        finally { assertSource(); }
        using var pdf = PdfDocument.Open(output.ToArray());
        var contentPages = new HashSet<int>();
        for (var index = 1; index < 13; index++)
        {
            var left = Token(pdf, $"BODYLEFT{index:D2}"); var right = Token(pdf, $"BODYRIGHT{index:D2}");
            left.Page.Should().Be(right.Page); contentPages.Add(left.Page);
            (right.Letters[0].StartBaseLine.X - left.Letters[0].StartBaseLine.X).Should().BeApproximately(100, .05);
            AssertLettersWithinPage(left.Letters.Concat(right.Letters), f.Document);
        }
        contentPages.Count.Should().BeGreaterThan(1);
        foreach (var number in contentPages)
        {
            var page = pdf.GetPage(number); var leftHeader = Token(pdf, "REPEATLEFT", number);
            var rightHeader = Token(pdf, "REPEATRIGHT", number);
            (rightHeader.Letters[0].StartBaseLine.X - leftHeader.Letters[0].StartBaseLine.X).Should().BeApproximately(100, .05);
            AssertLettersWithinPage(leftHeader.Letters.Concat(rightHeader.Letters), f.Document);
            var headerBottom = leftHeader.Letters.Concat(rightHeader.Letters).Min(letter => letter.GlyphRectangle.Bottom);
            var firstBody = Enumerable.Range(1, 12).Select(index => Token(pdf, $"BODYLEFT{index:D2}"))
                .Where(token => token.Page == number).Max(token => token.Letters.Max(letter => letter.GlyphRectangle.Top));
            headerBottom.Should().BeGreaterThan(firstBody);
            AssertBorderInkWithinPage(page, f.Document);
        }
        AssertPayload(pdf, f); assertSource();
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Table Table, Run Mark, Run Field, bool Endnote);
    private static ParagraphFormatting ZeroSpacing() => ParagraphFormatting.Default with
        { SpaceBeforeIsSet = true, SpaceAfterIsSet = true };
    private static Paragraph Text(TextDocument document, string text, bool bold) => new()
    { Formatting = ZeroSpacing(), MarkFormatting = document.DefaultRun,
        Runs = { new Run(text, DocumentEmbeddedFontTests.Formatting(bold)) } };

    private static Fixture Create(bool endnote, int rows)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        document.Page.WidthPt = 612; document.Page.HeightPt = 792;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = document.Page.MarginLeftPt = document.Page.MarginRightPt = 72;
        var body = Text(document, "BODYANCHOR ", false);
        body.Runs.Add(endnote ? Run.EndnoteReference(Id) : Run.FootnoteReference(Id)); document.Blocks.Add(body);
        var numbering = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        numbering.StartAt = 23; numbering.NumberFormat = NoteNumberFormat.Decimal;
        var table = Table.Create(rows, 2); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 240;
        table.ColumnWidthsPt.AddRange([100, 140]); table.DefaultCellMargins = new TableCellMargins(3, 6, 3, 6);
        var edge = new CellBorderEdge(ColorHex: "#235F91", WidthPt: 1);
        foreach (var row in table.Rows)
            foreach (var cell in row.Cells)
            {
                cell.Paragraphs.Clear(); cell.Paragraphs.Add(Text(document, cell == row.Cells[0] ? "LEADLEFT" : "LEADRIGHT", false));
                cell.Borders = new CellBorders { Top = edge, Bottom = edge, Left = edge, Right = edge };
            }
        var mark = new Run(string.Empty, DocumentEmbeddedFontTests.Formatting(true) with
            { FontSizePt = 7, VerticalAlign = VerticalAlign.Baseline, ColorHex = "#602B80" })
            { NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote };
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(mark);
        var field = new Run("cached-source", document.DefaultRun)
            { FieldKind = RunFieldKind.PageNumber, FieldCodeVisible = true, FieldLocked = true };
        return new(document, table, mark, field, endnote);
    }

    private static void Install(Fixture f)
    {
        if (f.Endnote) f.Document.Endnotes[Id] = Endnote.FromOrderedBlocks(Id, [f.Table]);
        else f.Document.Footnotes[Id] = Footnote.FromOrderedBlocks(Id, [f.Table]);
    }

    private static Action CaptureSource(Fixture f)
    {
        var owner = NoteStoryOwner.Capture(f.Document, Id, !f.Endnote); var rows = f.Table.Rows.ToArray();
        var body = f.Document.Blocks.ToArray(); var margins = f.Table.DefaultCellMargins;
        var rowStates = rows.Select(row => new { Row = row, row.HeightPt, row.HeightRule, row.AllowBreakAcrossPages,
            row.IsRepeatingHeader, Cells = row.Cells.ToArray() }).ToArray();
        var cellStates = rows.SelectMany(row => row.Cells).Select(cell => new
            { Cell = cell, cell.Borders, Paragraphs = cell.Paragraphs.ToArray() }).ToArray();
        var paragraphs = cellStates.SelectMany(cell => cell.Paragraphs).Select(paragraph => new
        { Paragraph = paragraph, paragraph.Formatting, paragraph.MarkFormatting,
            Runs = paragraph.Runs.Select(run => new { Run = run, run.Text, run.Formatting, run.StyleId,
                run.NoteReferenceMark, run.FieldKind, run.FieldCodeVisible, run.FieldLocked }).ToArray() }).ToArray();
        var regular = DocumentEmbeddedFontTests.FontBytes(f.Document, false); var bold = DocumentEmbeddedFontTests.FontBytes(f.Document, true);
        var regularHash = DocumentEmbeddedFontTests.Hash(regular); var boldHash = DocumentEmbeddedFontTests.Hash(bold);
        return () =>
        {
            owner.Roots.Should().ContainSingle().Which.Should().BeSameAs(f.Table); f.Document.Blocks.Should().Equal(body);
            f.Table.Rows.Should().Equal(rows); f.Table.ColumnWidthsPt.Should().Equal(100, 140);
            f.Table.DefaultCellMargins.Should().BeSameAs(margins); f.Table.PreferredWidthPt.Should().Be(240);
            f.Table.AutoFit.Should().Be(AutoFitMode.Fixed); f.Table.Formatting.RepeatHeaderRow.Should().BeFalse();
            f.Document.Page.WidthPt.Should().Be(612); f.Document.Page.HeightPt.Should().Be(792);
            f.Document.Page.MarginTopPt.Should().Be(72); f.Document.Page.MarginBottomPt.Should().Be(72);
            f.Document.Page.MarginLeftPt.Should().Be(72); f.Document.Page.MarginRightPt.Should().Be(72);
            var numbering = f.Endnote ? f.Document.EndnoteNumbering : f.Document.FootnoteNumbering;
            numbering.StartAt.Should().Be(23); numbering.NumberFormat.Should().Be(NoteNumberFormat.Decimal);
            foreach (var row in rowStates)
            { row.Row.HeightPt.Should().Be(row.HeightPt); row.Row.HeightRule.Should().Be(row.HeightRule);
                row.Row.AllowBreakAcrossPages.Should().Be(row.AllowBreakAcrossPages); row.Row.IsRepeatingHeader.Should().Be(row.IsRepeatingHeader);
                row.Row.Cells.Should().Equal(row.Cells); }
            foreach (var cell in cellStates)
            { cell.Cell.Borders.Should().BeSameAs(cell.Borders); cell.Cell.Paragraphs.Should().Equal(cell.Paragraphs); }
            foreach (var paragraph in paragraphs)
            {
                paragraph.Paragraph.Formatting.Should().BeSameAs(paragraph.Formatting);
                paragraph.Paragraph.MarkFormatting.Should().BeSameAs(paragraph.MarkFormatting);
                paragraph.Paragraph.Runs.Should().Equal(paragraph.Runs.Select(run => run.Run));
                foreach (var run in paragraph.Runs)
                { run.Run.Text.Should().Be(run.Text); run.Run.Formatting.Should().BeSameAs(run.Formatting);
                    run.Run.StyleId.Should().Be(run.StyleId); run.Run.NoteReferenceMark.Should().Be(run.NoteReferenceMark);
                    run.Run.FieldKind.Should().Be(run.FieldKind); run.Run.FieldCodeVisible.Should().Be(run.FieldCodeVisible); run.Run.FieldLocked.Should().Be(run.FieldLocked); }
            }
            DocumentEmbeddedFontTests.FontBytes(f.Document, false).Should().BeSameAs(regular);
            DocumentEmbeddedFontTests.FontBytes(f.Document, true).Should().BeSameAs(bold);
            DocumentEmbeddedFontTests.Hash(regular).Should().Be(regularHash); DocumentEmbeddedFontTests.Hash(bold).Should().Be(boldHash);
        };
    }

    private static void AssertPayload(PdfDocument pdf, Fixture f)
    {
        var letters = Enumerable.Range(1, pdf.NumberOfPages).SelectMany(page => pdf.GetPage(page).Letters).ToArray();
        var text = string.Concat(letters.Select(letter => letter.Value));
        text.Should().NotContain("cached-source");
        var compact = string.Concat(text.Where(character => !char.IsWhiteSpace(character)));
        (compact.Split("{PAGE}", StringSplitOptions.None).Length - 1).Should().Be(1,
            "the authored field belongs to one source cell, not to every continuation");
        var marker = letters.Where(letter => letter.Color?.ToRGBValues() is { } rgb
            && Math.Round(rgb.Item1 * 255) == 0x60 && Math.Round(rgb.Item2 * 255) == 0x2B && Math.Round(rgb.Item3 * 255) == 0x80).ToArray();
        string.Concat(marker.Select(letter => letter.Value)).Should().Be("23");
        marker.Should().OnlyContain(letter => letter.Font.IsBold && Math.Abs(letter.PointSize - 7) < .001);
        f.Mark.Text.Should().BeEmpty(); f.Field.Text.Should().Be("cached-source");
    }

    private static void AssertLettersWithinPage(IEnumerable<Letter> letters, TextDocument document) =>
        letters.Should().OnlyContain(letter => letter.GlyphRectangle.Bottom >= document.Page.MarginBottomPt - .02
            && letter.GlyphRectangle.Top <= document.Page.HeightPt - document.Page.MarginTopPt + .02);

    private static string Left(int index) => $"LEFTLINE{index:D3}";
    private static string Right(int index) => $"RIGHTLINE{index:D3}";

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
