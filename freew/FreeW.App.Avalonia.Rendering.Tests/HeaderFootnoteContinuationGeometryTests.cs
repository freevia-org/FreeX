using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFootnoteContinuationGeometryTests
{
    private const double DipPerPoint = 4d / 3;
    private static readonly Color HeaderInk = Color.Parse("#943634");
    private static readonly Color BodyInk = Color.Parse("#235F91");
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("ordinary")]
    [InlineData("first-even")]
    [InlineData("section")]
    [InlineData("inline-table")]
    [InlineData("short-note")]
    [InlineData("no-header")]
    [InlineData("styled-note")]
    public Task ActualHeaderBodyAndNoteInkRemainSeparatedOnEveryPhysicalPage(string scenario) => Session.Dispatch(() =>
    {
        var source = Document(scenario);
        var paragraphs = Paragraphs(source).Distinct().Select(paragraph => new ParagraphSource(
            paragraph, paragraph.Formatting, paragraph.MarkFormatting,
            paragraph.Runs.Select(run => new RunSource(run, run.Text, run.Formatting, run.FieldKind)).ToArray())).ToArray();
        var roots = source.Sections.SelectMany(section => Stories(section.HeadersFooters)).Distinct()
            .Select(story => (Story: story, Roots: story.OrderedBlocks!.ToArray())).ToArray();
        var noteWords = source.Footnotes[1].PlainText.Split(' ');
        var font = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(source, false));

        using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(source);
        view.Measure(new Size(900, 16000)); view.Arrange(new Rect(0, 0, 900, 16000));
        var paint = Capture(view, source);
        paint.Pages.Should().HaveCount(view.PageCount);
        if (scenario != "short-note") paint.Pages.Should().HaveCountGreaterThan(1);
        // These are actual nonzero glyphs, not an empty/dummy-headless placement oracle.
        paint.Runs.Should().NotBeEmpty().And.OnlyContain(run => run.NonzeroGlyphs && run.Ink.Height > 0);
        paint.Runs.Where(run => run.Color == HeaderInk || run.Color == BodyInk)
            .Should().OnlyContain(run => run.FontHash == font);
        paint.Runs.Where(run => run.Color == Colors.Black).Should().OnlyContain(run =>
            run.Text == "1 " || Regex.IsMatch(run.Text, @"^N\d{4}\s*$"),
            "the fixture's black drawings must be actual note content/marker, not ruler or editor chrome");
        if (scenario == "styled-note")
        {
            var actualNoteText = paint.Runs.Where(run => run.Color == Colors.Black && run.Text.StartsWith('N')).ToArray();
            actualNoteText.Should().NotBeEmpty().And.OnlyContain(run => run.FontHash == font
                && Math.Abs(run.EmSizeDip / DipPerPoint - 16) < .0001,
                "the measured fragment must retain the authored note face and size on every physical page");
        }
        Words(string.Concat(paint.Runs.Where(run => run.Color == Colors.Black).Select(run => run.Text)), 'N')
            .Should().Equal(noteWords, "each source note word must be painted once in physical-page order");
        var continuationPages = paint.Pages.Where(page => PageRuns(paint, page).All(run => run.Color != BodyInk)).ToArray();
        if (scenario != "short-note") continuationPages.Should().NotBeEmpty("the fixture must exercise note-only physical pages");
        foreach (var paper in continuationPages)
            PageRuns(paint, paper).Should().Contain(run => run.Color == Colors.Black && run.Text.StartsWith('N'),
                "these fixtures contain no authored odd/even blank pages; inserted pages must carry actual note ink");
        if (scenario == "first-even")
        {
            HeaderText(paint, paint.Pages[0]).Should().Contain("HFIRST");
            HeaderText(paint, paint.Pages[1]).Should().Contain("HEVEN");
            paint.Pages.Should().HaveCountGreaterThan(2);
            HeaderText(paint, paint.Pages[2]).Should().Contain("HDEFAULT");
        }
        if (scenario == "section")
        {
            HeaderText(paint, paint.Pages[0]).Should().Contain("HSECTIONONE");
            HeaderText(paint, paint.Pages[^1]).Should().Contain("HSECTIONTWO");
            continuationPages.Should().OnlyContain(page => HeaderText(paint, page).Contains("HSECTIONONE", StringComparison.Ordinal),
                "the inserted continuation pages belong to the reference's section, before later body content");
        }

        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        var bytes = output.ToArray(); SaveEvidence(scenario + ".pdf", bytes);
        using var pdf = PdfDocument.Open(bytes);
        pdf.NumberOfPages.Should().Be(paint.Pages.Length);
        Words(string.Concat(Enumerable.Range(1, pdf.NumberOfPages)
            .SelectMany(page => pdf.GetPage(page).Letters).Select(letter => letter.Value)), 'N')
            .Should().Equal(noteWords, "normal Save must preserve the complete note exactly once");
        AssertSource();
        SaveEvidence(scenario + "-geometry.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            scenario, paint.Pages, paint.Runs,
            pdf = Enumerable.Range(1, pdf.NumberOfPages).Select(number => new
            {
                number, words = SavedWords(pdf.GetPage(number)).Select(word => new { word.Text, word.Top, word.Bottom }),
            }),
        }));
        AssertNoteBaselines(pdf, paint, source.Page.HeightPt);

        // Inspect every physical page, including pages without a body paragraph. No private status,
        // estimated line height, copied PDF coordinate, or expected page count decides separation.
        foreach (var paper in paint.Pages)
        {
            var runs = PageRuns(paint, paper).ToArray();
            var header = runs.Where(run => run.Color == HeaderInk).ToArray();
            var body = runs.Where(run => run.Color == BodyInk).ToArray();
            var note = runs.Where(run => run.Color == Colors.Black).ToArray();
            if (scenario == "no-header") header.Should().BeEmpty();
            else header.Should().NotBeEmpty();
            if (header.Length > 0)
            {
                var headerEnd = header.Max(run => run.Ink.Bottom);
                headerEnd.Should().BeGreaterThan(paper.Top + source.Page.MarginTopPt * DipPerPoint,
                    "this header must actually extend below the authored top margin");
                foreach (var run in body.Concat(note))
                    run.Ink.Top.Should().BeGreaterThanOrEqualTo(headerEnd - 0.02,
                        "both body and note-only pages must retain the actual header's clearance");
            }
            if (body.Length > 0 && note.Length > 0)
                body.Max(run => run.Ink.Bottom).Should().BeLessThanOrEqualTo(note.Min(run => run.Ink.Top) + 0.02);
            foreach (var run in note)
                run.Ink.Bottom.Should().BeLessThanOrEqualTo(paper.Bottom - source.Page.MarginBottomPt * DipPerPoint + 0.02);
        }
        for (var number = 1; number <= pdf.NumberOfPages; number++)
        {
            var words = SavedWords(pdf.GetPage(number));
            var header = words.Where(word => word.Text.StartsWith('H')).ToArray();
            var body = words.Where(word => word.Text.StartsWith('B')).ToArray();
            var note = words.Where(word => word.Text.StartsWith('N')).ToArray();
            if (header.Length > 0)
                foreach (var word in body.Concat(note))
                    word.Top.Should().BeLessThanOrEqualTo(header.Min(item => item.Bottom) + 0.02,
                        "normal saved PDF text must also stay below its own header");
            if (body.Length > 0 && note.Length > 0)
                note.Max(word => word.Top).Should().BeLessThanOrEqualTo(body.Min(word => word.Bottom) + 0.02);
            foreach (var word in note) word.Bottom.Should().BeGreaterThanOrEqualTo(source.Page.MarginBottomPt - 0.02);
        }
        var repeated = Capture(view, source);
        repeated.Should().BeEquivalentTo(paint, options => options.WithStrictOrdering(),
            "export and repeated paint must not shift pagination or consume note text");
        AssertSource();

        void AssertSource()
        {
            foreach (var item in paragraphs)
            {
                item.Paragraph.Formatting.Should().Be(item.Formatting);
                item.Paragraph.MarkFormatting.Should().Be(item.Mark);
                item.Paragraph.Runs.Should().Equal(item.Runs.Select(run => run.Run));
                foreach (var run in item.Runs)
                {
                    run.Run.Text.Should().Be(run.Text); run.Run.Formatting.Should().Be(run.Formatting);
                    run.Run.FieldKind.Should().Be(run.FieldKind);
                }
            }
            foreach (var item in roots) item.Story.OrderedBlocks.Should().Equal(item.Roots);
            source.Footnotes[1].PlainText.Split(' ').Should().Equal(noteWords);
            source.Page.MarginTopPt.Should().Be(72); source.Page.MarginBottomPt.Should().Be(72);
            source.Page.HeaderDistancePt.Should().Be(36);
        }
    }, CancellationToken.None);

    [Fact]
    public Task IntrinsicallyUnfitNoteRefusesPdfWithoutMutatingTheSourceOrTarget() => Session.Dispatch(() =>
    {
        var source = Document("short-note");
        var paragraph = source.Footnotes[1].Content[0];
        var run = paragraph.Runs[0];
        run.Formatting = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 300 };
        var formatting = run.Formatting;
        var text = run.Text;
        using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(source);
        view.Measure(new Size(900, 1600)); view.Arrange(new Rect(0, 0, 900, 1600));
        using var output = new MemoryStream();
        Action save = () => FreeWAvaloniaPdfExport.Save(view, output);
        save.Should().Throw<NotSupportedException>().WithMessage("*Footnote*cannot fit*");
        output.Length.Should().Be(0);
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
        run.Text.Should().Be(text); run.Formatting.Should().Be(formatting);
    }, CancellationToken.None);

    private static TextDocument Document(string scenario)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        document.Page.WidthPt = 612; document.Page.HeightPt = 400;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = 72;
        document.Page.MarginLeftPt = document.Page.MarginRightPt = 72;
        document.Page.HeaderDistancePt = 36;
        var first = Text("B0000", BodyInk);
        first.Runs.Add(Run.FootnoteReference(1, DocumentEmbeddedFontTests.Formatting() with { ColorHex = Hex(BodyInk) }));
        document.Blocks.Add(first);
        if (scenario != "no-header") document.Header = Header("HDEFAULT", 3, scenario == "inline-table");
        if (scenario == "first-even")
        {
            document.Page.DifferentFirstPage = true; document.Page.DifferentOddEvenPages = true;
            document.FinalSectionHeadersFooters.FirstHeader = Header("HFIRST", 4);
            document.FinalSectionHeadersFooters.EvenHeader = Header("HEVEN", 5);
        }
        if (scenario == "section")
        {
            first.SectionBreak = new Section(document.Page.Clone(), SectionBreakKind.NextPage)
            { HeadersFooters = new SectionHeadersFooters { Header = Header("HSECTIONONE", 4) } };
            document.Header = Header("HSECTIONTWO", 3);
            document.Blocks.Add(Text("B0001", BodyInk));
        }
        document.Footnotes.Add(1, new Footnote(1, string.Join(" ", Enumerable.Range(0, scenario == "short-note" ? 8 : scenario == "styled-note" ? 80 : 1000)
            .Select(index => $"N{index:0000}"))));
        if (scenario == "styled-note")
        {
            var note = document.Footnotes[1].Content[0];
            note.Runs[0].Formatting = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 16 };
            note.Formatting = ParagraphFormatting.Default with { LineRule = LineSpacingRule.Exact,
                LineHeightPt = 20, IndentLeftPt = 18, FirstLineIndentPt = -9, SpaceAfterPt = 3,
                SpaceAfterIsSet = true, Alignment = FreeW.Core.Model.TextAlignment.Justify };
        }
        return document;
    }

    private static HeaderFooter Header(string text, int lines, bool table = false)
    {
        var paragraph = Text(string.Join("\n", Enumerable.Range(0, lines).Select(index => text + index)), HeaderInk, 18);
        if (!table) return HeaderFooter.FromOrderedBlocks([paragraph]);
        var source = Table.Create(1, 1); source.AutoFit = AutoFitMode.Fixed; source.PreferredWidthPt = 300;
        source.Rows[0].Cells[0].Paragraphs.Clear(); source.Rows[0].Cells[0].Paragraphs.Add(paragraph);
        return HeaderFooter.FromOrderedBlocks([source]);
    }
    private static Paragraph Text(string text, Color color, double size = 12) => new()
    {
        Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0,
            SpaceBeforeIsSet = true, SpaceAfterIsSet = true, LineSpacing = 1, LineSpacingIsSet = true },
        Runs = { new Run(text, DocumentEmbeddedFontTests.Formatting() with { FontSizePt = size, ColorHex = Hex(color) }) },
    };
    private static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    private static IEnumerable<HeaderFooter> Stories(SectionHeadersFooters stories) =>
        new[] { stories.Header, stories.FirstHeader, stories.EvenHeader }.OfType<HeaderFooter>();
    private static IEnumerable<Paragraph> Paragraphs(TextDocument source) => source.Blocks.OfType<Paragraph>()
        .Concat(source.Footnotes.Values.SelectMany(note => note.Content))
        .Concat(source.Sections.SelectMany(section => Stories(section.HeadersFooters)).SelectMany(story => story.OrderedBlocks!)
            .SelectMany(block => block is Paragraph paragraph ? new[] { paragraph }
                : ((Table)block).Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs)));
    private static string[] Words(string text, char prefix) => Regex.Matches(text, prefix + @"\d{4}")
        .Select(match => match.Value).ToArray();
    private static string HeaderText(Paint paint, Rect paper) =>
        string.Concat(PageRuns(paint, paper).Where(run => run.Color == HeaderInk).Select(run => run.Text));
    private static IEnumerable<PaintedRun> PageRuns(Paint paint, Rect paper) =>
        paint.Runs.Where(run => run.Ink.Top >= paper.Top && run.Ink.Top < paper.Bottom);

    private static Paint Capture(DocumentView view, TextDocument source)
    {
        var captures = new Dictionary<GlyphRunDrawing, PaintedRun>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        // Copy values during the public Draw notification; shared H/F glyph storage is borrowed.
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush
                || string.IsNullOrWhiteSpace(glyph.Characters.Span.ToString())) return;
            // The public control also paints gray ruler labels. Only the fixture's explicit
            // body/header colors and the note emitter's black ink belong to document content.
            if (brush.Color != HeaderInk && brush.Color != BodyInk && brush.Color != Colors.Black) return;
            captures[node] = new(glyph.Characters.Span.ToString(), brush.Color, glyph.InkBounds,
                glyph.BaselineOrigin, glyph.FontRenderingEmSize,
                DocumentEmbeddedFontTests.FontHash(glyph.GlyphTypeface), glyph.GlyphInfos.All(info => info.GlyphIndex != 0));
        }))
        { using var context = drawing.Open(); view.Render(context); }
        var runs = new List<PaintedRun>(); var pages = new List<Rect>(); Visit(drawing, Matrix.Identity);
        return new(pages.OrderBy(rect => rect.Y).ToArray(), runs.ToArray());

        void Visit(DrawingGroup group, Matrix parent)
        {
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            foreach (var child in group.Children)
            {
                if (child is DrawingGroup nested) Visit(nested, transform);
                else if (child is GlyphRunDrawing glyph && captures.TryGetValue(glyph, out var run))
                    runs.Add(run with { Ink = run.Ink.TransformToAABB(transform), Baseline = run.Baseline.Transform(transform) });
                else if (child is GeometryDrawing { Brush: ISolidColorBrush { Color: var color }, Geometry: { } geometry }
                    && color == Colors.White)
                {
                    var bounds = geometry.Bounds.TransformToAABB(transform);
                    if (Math.Abs(bounds.Width - source.Page.WidthPt * DipPerPoint) < .001
                        && Math.Abs(bounds.Height - source.Page.HeightPt * DipPerPoint) < .001) pages.Add(bounds);
                }
            }
        }
    }
    private static SavedWord[] SavedWords(Page page)
    {
        var letters = page.Letters.ToArray();
        letters.Should().OnlyContain(letter => letter.Value.Length == 1, "this ASCII fixture must have one scalar per PDF letter");
        var text = string.Concat(letters.Select(letter => letter.Value));
        return Regex.Matches(text, @"H[A-Z]+\d|[BN]\d{4}").Select(match =>
        {
            var token = letters.Skip(match.Index).Take(match.Length).ToArray();
            return new SavedWord(match.Value, token.Max(letter => letter.GlyphRectangle.Top), token.Min(letter => letter.GlyphRectangle.Bottom));
        }).ToArray();
    }
    private static void AssertNoteBaselines(PdfDocument pdf, Paint paint, double pageHeightPt)
    {
        for (var index = 0; index < paint.Pages.Length; index++)
        {
            var paper = paint.Pages[index];
            var notes = PageRuns(paint, paper).Where(run => run.Color == Colors.Black).ToArray();
            var letters = pdf.GetPage(index + 1).Letters.Where(letter =>
            {
                var (red, green, blue) = letter.Color.ToRGBValues();
                return red == 0 && green == 0 && blue == 0 && !string.IsNullOrWhiteSpace(letter.Value);
            }).ToArray();
            var offset = 0;
            foreach (var note in notes)
            {
                var text = note.Text.Trim();
                var saved = letters.Skip(offset).Take(text.Length).ToArray();
                string.Concat(saved.Select(letter => letter.Value)).Should().Be(text,
                    "the actual painted note run, including its marker, must have its own saved glyphs");
                saved[0].StartBaseLine.X.Should().BeApproximately((note.Baseline.X - paper.X) / DipPerPoint, .02);
                var baseline = pageHeightPt - (note.Baseline.Y - paper.Y) / DipPerPoint;
                foreach (var letter in saved)
                {
                    letter.StartBaseLine.Y.Should().BeApproximately(baseline, .02,
                        "note text and the superscript marker must use their actual painted baseline, not the source em size");
                    // This fixture has no text-matrix scaling. FontSize is the raw Tf value;
                    // PdfPig's derived PointSize is a different measurement (5.25 for Tf5.247).
                    letter.FontSize.Should().BeApproximately(note.EmSizeDip / DipPerPoint, .0001);
                }
                offset += text.Length;
            }
            offset.Should().Be(letters.Length, "no saved black note glyph may escape its actual source-run comparison");
        }
    }
    private static void SaveEvidence(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEX_HEADER_FOOTNOTE_EVIDENCE") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
    }
    private sealed record Paint(Rect[] Pages, PaintedRun[] Runs);
    private sealed record PaintedRun(string Text, Color Color, Rect Ink, Point Baseline, double EmSizeDip,
        string FontHash, bool NonzeroGlyphs);
    private sealed record SavedWord(string Text, double Top, double Bottom);
    private sealed record RunSource(Run Run, string Text, RunFormatting Formatting, RunFieldKind FieldKind);
    private sealed record ParagraphSource(Paragraph Paragraph, ParagraphFormatting Formatting, RunFormatting? Mark, RunSource[] Runs);
}
