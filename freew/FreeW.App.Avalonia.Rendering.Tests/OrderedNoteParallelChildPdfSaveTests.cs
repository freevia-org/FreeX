using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OrderedNoteParallelChildPdfSaveTests
{
    private const int Id = 47;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task OwnPrefixesAndSwappedParallelChildrenReachNativePaintAndPublicSaveWithoutDuplicateConsumption(
        bool endnote, bool smallOnLeft) => Session.Dispatch(() =>
    {
        var f = Create(endnote, smallOnLeft);
        var assertSource = CaptureSource(f);
        using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
        using var output = new MemoryStream();
        string native;
        try
        {
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            native = NativeText(context => view.Render(context));
        }
        finally { assertSource(); }
        using var pdf = PdfDocument.Open(output.ToArray());
        pdf.NumberOfPages.Should().Be(view.PageCount);
        var tallPages = new HashSet<int>(); var smallPages = new HashSet<int>();
        var tallPrefix = Token(pdf, smallOnLeft ? "RPREFIX" : "LPREFIX");
        var smallPrefix = Token(pdf, smallOnLeft ? "LPREFIX" : "RPREFIX");
        var tallAfter = Token(pdf, smallOnLeft ? "RAFTER" : "LAFTER");
        var smallAfter = Token(pdf, smallOnLeft ? "LAFTER" : "RAFTER");
        var priorTall = tallPrefix; var priorSmall = smallPrefix;
        double? tallX = null; double? smallX = null;
        for (var index = 0; index < 90; index++)
        {
            var token = Tall(index); var current = Token(pdf, token); Once(native, token);
            tallPages.Add(current.Page); Before(priorTall, current); priorTall = current;
            tallX ??= current.Letters[0].StartBaseLine.X;
            current.Letters[0].StartBaseLine.X.Should().BeApproximately(tallX.Value, .05);
            AssertLetters(current.Letters, f.Document, index % 2 == 0);
        }
        for (var index = 0; index < 10; index++)
        {
            var token = Small(index); var current = Token(pdf, token); Once(native, token);
            smallPages.Add(current.Page); Before(priorSmall, current); priorSmall = current;
            smallX ??= current.Letters[0].StartBaseLine.X;
            current.Letters[0].StartBaseLine.X.Should().BeApproximately(smallX.Value, .05);
            AssertLetters(current.Letters, f.Document, false);
        }
        tallPages.Count.Should().BeGreaterThan(1, "the natural row is larger than a full page and must make real progress");
        tallPages.Min().Should().BeGreaterThan(tallPrefix.Page, "own preceding content cannot make the oversized child start mid-band");
        smallPages.Should().ContainSingle("this measured child must remain whole on one fresh physical band");
        Before(priorTall, tallAfter); Before(priorSmall, smallAfter);
        (smallOnLeft ? tallX!.Value - smallX!.Value : smallX!.Value - tallX!.Value)
            .Should().BeApproximately(120, .05, "swapping row policies must preserve the equal-width global columns");
        foreach (var token in new[] { "LPREFIX", "RPREFIX", "LAFTER", "RAFTER" }) Once(native, token);
        foreach (var page in tallPages.Union(smallPages))
        {
            var outerInk = AssertInk(pdf.GetPage(page), f.Document, (0x23, 0x5F, 0x91));
            AssertInk(pdf.GetPage(page), f.Document, (0x13, 0x94, 0x6A));
            var selected = Enumerable.Range(0, 90).Select(index => Token(pdf, Tall(index)))
                .Concat(Enumerable.Range(0, 10).Select(index => Token(pdf, Small(index))))
                .Where(token => token.Page == page).SelectMany(token => token.Letters).ToArray();
            selected.Should().OnlyContain(letter => letter.GlyphRectangle.Top <= outerInk.Top + .02
                && letter.GlyphRectangle.Bottom >= outerInk.Bottom - .02,
                "the selected glyphs must stay inside the actual physical table band");
        }
        var letters = Enumerable.Range(1, pdf.NumberOfPages).SelectMany(page => pdf.GetPage(page).Letters).ToArray();
        var text = string.Concat(letters.Select(letter => letter.Value));
        text.Should().NotContain("cached-source"); native.Should().NotContain("cached-source");
        Once(string.Concat(text.Where(character => !char.IsWhiteSpace(character))), "{PAGE}");
        Once(string.Concat(native.Where(character => !char.IsWhiteSpace(character))), "{PAGE}");
        var marker = letters.Where(letter => letter.Color?.ToRGBValues() is { } rgb
            && Math.Round(rgb.Item1 * 255) == 0x60 && Math.Round(rgb.Item2 * 255) == 0x2B && Math.Round(rgb.Item3 * 255) == 0x80).ToArray();
        string.Concat(marker.Select(letter => letter.Value)).Should().Be("23");
        marker.Should().OnlyContain(letter => letter.Font.IsBold && Math.Abs(letter.PointSize - 7) < .001);
        assertSource();
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Table Outer, Run Mark, Run Field, bool Endnote);
    private static string Tall(int index) => $"TALL{index:D3}";
    private static string Small(int index) => $"SMALL{index:D2}";
    private static Paragraph Text(string text, bool bold = false) => new()
    {
        Formatting = ParagraphFormatting.Default with
        { SpaceBeforePt = 0, SpaceAfterPt = 0, SpaceBeforeIsSet = true, SpaceAfterIsSet = true },
        MarkFormatting = DocumentEmbeddedFontTests.Formatting(bold),
        Runs = { new Run(text, DocumentEmbeddedFontTests.Formatting(bold)) }
    };
    private static void Setup(Table table, double[] widths, string color, double horizontalMargin)
    {
        table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = widths.Sum(); table.ColumnWidthsPt.AddRange(widths);
        table.DefaultCellMargins = new TableCellMargins(2, horizontalMargin, 2, horizontalMargin);
        var edge = new CellBorderEdge(ColorHex: color, WidthPt: 1);
        foreach (var cell in table.Rows.SelectMany(row => row.Cells))
            cell.Borders = new CellBorders { Top = edge, Bottom = edge, Left = edge, Right = edge };
    }
    private static Fixture Create(bool endnote, bool smallOnLeft)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        document.Page.WidthPt = 612; document.Page.HeightPt = 792;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = document.Page.MarginLeftPt = document.Page.MarginRightPt = 72;
        var body = Text("BODYANCHOR "); body.Runs.Add(endnote ? Run.EndnoteReference(Id) : Run.FootnoteReference(Id));
        document.Blocks.Add(body);
        var numbering = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        numbering.StartAt = 23; numbering.NumberFormat = NoteNumberFormat.Decimal;
        var outer = Table.Create(1, 2); Setup(outer, [120, 120], "#235F91", 4);
        var mark = new Run(string.Empty, DocumentEmbeddedFontTests.Formatting(true) with
            { FontSizePt = 7, VerticalAlign = VerticalAlign.Baseline, ColorHex = "#602B80" })
            { NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote };
        var field = new Run("cached-source", document.DefaultRun)
            { FieldKind = RunFieldKind.PageNumber, FieldCodeVisible = true, FieldLocked = true };
        for (var column = 0; column < 2; column++)
        {
            var cell = outer.Rows[0].Cells[column]; var small = (column == 0) == smallOnLeft;
            cell.Paragraphs.Clear(); cell.Paragraphs.Add(Text(column == 0 ? "LPREFIX" : "RPREFIX"));
            cell.Paragraphs.Add(Text(column == 0 ? "LAFTER" : "RAFTER"));
            if (column == 0) cell.Paragraphs[0].Runs.Add(mark);
            var child = Table.Create(1, 1); Setup(child, [112], "#13946A", 2);
            child.Rows[0].AllowBreakAcrossPages = false;
            var target = child.Rows[0].Cells[0]; target.Paragraphs.Clear();
            for (var index = 0; index < (small ? 10 : 90); index++) target.Paragraphs.Add(Text(small ? Small(index) : Tall(index), !small && index % 2 == 0));
            if (!small) { var paragraph = Text(string.Empty); paragraph.Runs.Add(field); target.Paragraphs.Add(paragraph); }
            cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1);
        }
        if (endnote) document.Endnotes[Id] = Endnote.FromOrderedBlocks(Id, [outer]);
        else document.Footnotes[Id] = Footnote.FromOrderedBlocks(Id, [outer]);
        return new(document, outer, mark, field, endnote);
    }

    private static Action CaptureSource(Fixture f)
    {
        var owner = NoteStoryOwner.Capture(f.Document, Id, !f.Endnote);
        var checks = new List<Action>(); var roots = owner.Roots.ToArray(); var body = f.Document.Blocks.ToArray();
        var defaultRun = f.Document.DefaultRun; var styles = f.Document.Styles.ToArray();
        var numbering = f.Endnote ? f.Document.EndnoteNumbering : f.Document.FootnoteNumbering;
        checks.Add(() =>
        {
            owner.Roots.Should().Equal(roots); f.Document.Blocks.Should().Equal(body);
            f.Document.DefaultRun.Should().BeSameAs(defaultRun); f.Document.Styles.ToArray().Should().Equal(styles);
            numbering.StartAt.Should().Be(23); numbering.NumberFormat.Should().Be(NoteNumberFormat.Decimal);
            f.Document.Page.WidthPt.Should().Be(612); f.Document.Page.HeightPt.Should().Be(792);
            f.Document.Page.MarginTopPt.Should().Be(72); f.Document.Page.MarginBottomPt.Should().Be(72);
            f.Document.Page.MarginLeftPt.Should().Be(72); f.Document.Page.MarginRightPt.Should().Be(72);
        });
        void Paragraph(Paragraph paragraph)
        {
            var format = paragraph.Formatting; var mark = paragraph.MarkFormatting; var runs = paragraph.Runs.ToArray();
            checks.Add(() => { paragraph.Formatting.Should().BeSameAs(format); paragraph.MarkFormatting.Should().BeSameAs(mark); paragraph.Runs.Should().Equal(runs); });
            foreach (var run in runs)
            {
                var text = run.Text; var formatting = run.Formatting; var kind = run.FieldKind; var locked = run.FieldLocked;
                var visible = run.FieldCodeVisible; var noteMark = run.NoteReferenceMark; var foot = run.FootnoteId; var end = run.EndnoteId;
                checks.Add(() => { run.Text.Should().Be(text); run.Formatting.Should().BeSameAs(formatting);
                    run.FieldKind.Should().Be(kind); run.FieldLocked.Should().Be(locked); run.FieldCodeVisible.Should().Be(visible);
                    run.NoteReferenceMark.Should().Be(noteMark); run.FootnoteId.Should().Be(foot); run.EndnoteId.Should().Be(end); });
            }
        }
        void Table(Table table)
        {
            var rows = table.Rows.ToArray(); var widths = table.ColumnWidthsPt.ToArray(); var margins = table.DefaultCellMargins;
            var preferred = table.PreferredWidthPt; var fit = table.AutoFit;
            checks.Add(() => { table.Rows.Should().Equal(rows); table.ColumnWidthsPt.Should().Equal(widths);
                table.DefaultCellMargins.Should().BeSameAs(margins); table.PreferredWidthPt.Should().Be(preferred); table.AutoFit.Should().Be(fit); });
            foreach (var row in rows)
            {
                var cells = row.Cells.ToArray(); var split = row.AllowBreakAcrossPages; var height = row.HeightPt; var rule = row.HeightRule;
                checks.Add(() => { row.Cells.Should().Equal(cells); row.AllowBreakAcrossPages.Should().Be(split);
                    row.HeightPt.Should().Be(height); row.HeightRule.Should().Be(rule); });
                foreach (var cell in cells)
                {
                    var paragraphs = cell.Paragraphs.ToArray(); var nested = cell.NestedTables.ToArray();
                    var offsets = cell.NestedTableParagraphOffsets.ToArray(); var borders = cell.Borders;
                    var canonical = owner.ContainerBlocks(owner.CellContainer(cell)).ToArray();
                    checks.Add(() => { cell.Paragraphs.Should().Equal(paragraphs); cell.NestedTables.Should().Equal(nested);
                        cell.NestedTableParagraphOffsets.Should().Equal(offsets); cell.Borders.Should().BeSameAs(borders);
                        owner.ContainerBlocks(owner.CellContainer(cell)).Should().Equal(canonical); });
                    foreach (var paragraph in paragraphs) Paragraph(paragraph);
                    foreach (var child in nested) Table(child);
                }
            }
        }
        foreach (var paragraph in body.OfType<Paragraph>()) Paragraph(paragraph); Table(f.Outer);
        foreach (var bold in new[] { false, true })
        {
            var bytes = DocumentEmbeddedFontTests.FontBytes(f.Document, bold); var hash = DocumentEmbeddedFontTests.Hash(bytes);
            checks.Add(() => { DocumentEmbeddedFontTests.FontBytes(f.Document, bold).Should().BeSameAs(bytes); DocumentEmbeddedFontTests.Hash(bytes).Should().Be(hash); });
        }
        return () => { foreach (var check in checks) check(); };
    }
    private static void Once(string text, string token) => (text.Split(token, StringSplitOptions.None).Length - 1).Should().Be(1, token);
    private static void Before((int Page, Letter[] Letters) first, (int Page, Letter[] Letters) second)
    {
        second.Page.Should().BeGreaterThanOrEqualTo(first.Page);
        if (first.Page == second.Page) first.Letters.Min(letter => letter.GlyphRectangle.Bottom)
            .Should().BeGreaterThan(second.Letters.Max(letter => letter.GlyphRectangle.Top), "successive source paragraphs must not overlap");
    }
    private static void AssertLetters(Letter[] letters, TextDocument document, bool bold) => letters.Should().OnlyContain(letter =>
        letter.GlyphRectangle.Bottom >= document.Page.MarginBottomPt - .02
        && letter.GlyphRectangle.Top <= document.Page.HeightPt - document.Page.MarginTopPt + .02
        && letter.GlyphRectangle.Left >= document.Page.MarginLeftPt - .02
        && letter.GlyphRectangle.Right <= document.Page.WidthPt - document.Page.MarginRightPt + .02
        && letter.Font.Name.Contains("Carlito", StringComparison.OrdinalIgnoreCase)
        && letter.Font.IsBold == bold && Math.Abs(letter.PointSize - 12) < .001);
    private static (double Top, double Bottom) AssertInk(Page page, TextDocument document, (int R, int G, int B) color)
    {
        var lines = page.ExperimentalAccess.Paths.Where(path => path.IsStroked && path.StrokeColor?.ToRGBValues() is { } rgb
            && Math.Round(rgb.Item1 * 255) == color.R && Math.Round(rgb.Item2 * 255) == color.G && Math.Round(rgb.Item3 * 255) == color.B)
            .SelectMany(path => path.SelectMany(subpath => subpath.Commands.OfType<PdfSubpath.Line>())
                .Select(line => (Bottom: Math.Min(line.From.Y, line.To.Y) - (double)path.LineWidth / 2,
                    Top: Math.Max(line.From.Y, line.To.Y) + (double)path.LineWidth / 2))).ToArray();
        lines.Should().NotBeEmpty("selected nested content must paint the real source table surfaces");
        lines.Min(line => line.Bottom).Should().BeGreaterThanOrEqualTo(document.Page.MarginBottomPt - .02);
        lines.Max(line => line.Top).Should().BeLessThanOrEqualTo(document.Page.HeightPt - document.Page.MarginTopPt + .02);
        return (lines.Max(line => line.Top), lines.Min(line => line.Bottom));
    }
    private static (int Page, Letter[] Letters) Token(PdfDocument pdf, string token)
    {
        var found = new List<(int Page, Letter[] Letters)>();
        for (var page = 1; page <= pdf.NumberOfPages; page++)
        {
            var letters = pdf.GetPage(page).Letters.ToArray(); var text = string.Concat(letters.Select(letter => letter.Value));
            for (var start = text.IndexOf(token, StringComparison.Ordinal); start >= 0; start = text.IndexOf(token, start + token.Length, StringComparison.Ordinal))
            {
                var offset = 0; var selected = new List<Letter>();
                foreach (var letter in letters)
                { if (offset < start + token.Length && offset + letter.Value.Length > start) selected.Add(letter); offset += letter.Value.Length; }
                found.Add((page, selected.ToArray()));
            }
        }
        return found.Should().ContainSingle("every nonrepeated source token must be consumed exactly once").Which;
    }
    private static string NativeText(Action<DrawingContext> render)
    {
        var captured = new Dictionary<GlyphRunDrawing, string>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
            { if (node.GlyphRun is { } run) captured[node] = run.Characters.Span.ToString(); }))
        { using var context = drawing.Open(); render(context); }
        IEnumerable<string> Text(Drawing node)
        {
            if (node is GlyphRunDrawing glyph && captured.TryGetValue(glyph, out var value)) yield return value;
            if (node is DrawingGroup group) foreach (var child in group.Children) foreach (var childText in Text(child)) yield return childText;
        }
        return string.Concat(Text(drawing));
    }
}
