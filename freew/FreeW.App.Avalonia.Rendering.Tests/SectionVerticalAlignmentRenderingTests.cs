using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>
/// A section's ordinary body must use the same vertical alignment as a standalone page containing
/// that body. These are native/PDF consistency controls, not measured Word layout goldens.
/// </summary>
public sealed class SectionVerticalAlignmentRenderingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("Center,Bottom")]
    [InlineData("Center,Justified")]
    [InlineData("Justified,Bottom")]
    [InlineData("Center,Justified,Bottom,Justified")]
    [InlineData("Center,Top")]
    [InlineData("Justified,Top")]
    public Task NativeBodyUsesEachPhysicalPagesOwningSection(string modes) => Session.Dispatch(() =>
    {
        var alignments = Parse(modes);
        var document = Document(alignments);
        var source = Snapshot(document);
        using var view = Layout(document, alignments.Length);
        var actual = NativePoints(view, ExpectedTokens(alignments.Length));
        var surface = DocumentViewLayoutPlanner.BuildSurfacePlan(
            document.Page, DocumentViewLayoutKind.PrintLayout, 816);

        view.PageCount.Should().Be(alignments.Length, "each NextPage section occupies one real physical page");
        for (var page = 0; page < alignments.Length; page++)
        {
            var reference = NativeReference(page, alignments[page]);
            var physicalPageOffset = surface.PageTopDip(page) - surface.PageTopDip(0);
            for (var paragraph = 0; paragraph < 2; paragraph++)
            {
                var point = actual[page * 2 + paragraph];
                point.X.Should().BeApproximately(reference[paragraph].X, 0.01);
                (point.Y - physicalPageOffset).Should().BeApproximately(reference[paragraph].Y, 0.01,
                    $"physical page {page} must use its own {alignments[page]} section, independently of neighboring modes");
            }
        }
        Unchanged(document, source);
    }, CancellationToken.None);

    [Theory]
    [InlineData("Center,Bottom")]
    [InlineData("Center,Justified")]
    [InlineData("Justified,Bottom")]
    [InlineData("Center,Justified,Bottom,Justified")]
    [InlineData("Center,Top")]
    [InlineData("Justified,Top")]
    public Task PublicPdfUsesEachPhysicalPagesOwningSection(string modes) => Session.Dispatch(() =>
    {
        var alignments = Parse(modes);
        var document = Document(alignments);
        var source = Snapshot(document);
        using var view = Layout(document, alignments.Length);
        // A genuine native draw is required before transport assertions; no absent-backend skip.
        NativePoints(view, ExpectedTokens(alignments.Length)).Should().HaveCount(alignments.Length * 2);
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(output.ToArray());
        pdf.NumberOfPages.Should().Be(alignments.Length);

        for (var page = 0; page < alignments.Length; page++)
        {
            var actualPage = pdf.GetPage(page + 1);
            var expectedTokens = Tokens(page);
            string.Concat(actualPage.Letters.Select(letter => letter.Value)).Should().Be(string.Concat(expectedTokens),
                "the two unchanged paragraph tokens must remain on their authored physical section page");
            var actual = PdfPoints(actualPage, expectedTokens);
            var reference = PdfReference(page, alignments[page]);
            for (var paragraph = 0; paragraph < 2; paragraph++)
            {
                actual[paragraph].X.Should().BeApproximately(reference[paragraph].X, 0.02);
                actual[paragraph].Y.Should().BeApproximately(reference[paragraph].Y, 0.02,
                    $"public Save must use section {page}'s {alignments[page]} page geometry");
            }
        }
        Unchanged(document, source);
    }, CancellationToken.None);

    private static Point[] NativeReference(int section, PageVerticalAlignment alignment)
    {
        var topDocument = Document([PageVerticalAlignment.Top], section);
        using var topView = Layout(topDocument, 1);
        var top = NativePoints(topView, Tokens(section));
        var referenceDocument = Document([alignment], section);
        using var referenceView = Layout(referenceDocument, 1);
        referenceView.PageCount.Should().Be(1);
        var reference = NativePoints(referenceView, Tokens(section));
        // Pin the positive one-section capability rather than deriving expected movement from
        // the multi-section implementation's private offset/gap lists.
        if (alignment == PageVerticalAlignment.Justified)
        {
            reference[0].Y.Should().BeApproximately(top[0].Y, 0.01);
            reference[1].Y.Should().BeGreaterThan(top[1].Y + 100,
                "the actual single-section painter must distribute unused space between both paragraphs");
        }
        else if (alignment == PageVerticalAlignment.Top)
        {
            reference.Should().Equal(top, "Top must retain the actual unshifted one-section baselines");
        }
        else
        {
            var firstShift = reference[0].Y - top[0].Y;
            firstShift.Should().BeGreaterThan(100);
            (reference[1].Y - top[1].Y).Should().BeApproximately(firstShift, 0.01,
                "Center/Bottom translate the complete two-paragraph body without stretching its spacing");
        }
        return reference;
    }

    private static Point[] PdfReference(int section, PageVerticalAlignment alignment)
    {
        // Establish native capability independently before reading the standalone PDF oracle.
        NativeReference(section, alignment).Should().HaveCount(2);
        var document = Document([alignment], section);
        var source = Snapshot(document);
        using var view = Layout(document, 1);
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(output.ToArray());
        pdf.NumberOfPages.Should().Be(1);
        var page = pdf.GetPage(1);
        string.Concat(page.Letters.Select(letter => letter.Value)).Should().Be(string.Concat(Tokens(section)));
        var points = PdfPoints(page, Tokens(section));
        Unchanged(document, source);
        return points;
    }

    private static DocumentView Layout(TextDocument document, int pages)
    {
        var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        try
        {
            view.LoadDocument(document);
            view.Measure(new Size(816, pages * 1200));
            view.Arrange(new Rect(0, 0, 816, pages * 1200));
            return view;
        }
        catch { view.Dispose(); throw; }
    }

    private static Point[] NativePoints(DocumentView view, string[] tokens)
    {
        var painted = CapturePageRuns(view);
        string.Concat(painted.Select(run => run.Text)).Should().Be(string.Concat(tokens),
            "every source token must actually paint in source order");
        var characters = painted.SelectMany(run => run.Text.Select(character =>
            (Character: character, Position: run.Baseline))).ToArray();
        return LocateTokens(characters, tokens);
    }

    private static BodyTableGlyphPdfSaveTests.PaintedRun[] CapturePageRuns(DocumentView view)
    {
        var owned = new Dictionary<GlyphRunDrawing, BodyTableGlyphPdfSaveTests.PaintedRun>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush
                || brush.Color != BodyTableGlyphPdfSaveTests.TextColor) return;
            glyph.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            using (stream) using (var copy = new MemoryStream())
            {
                stream!.CopyTo(copy);
                owned[node] = new(glyph.Characters.Span.ToString(), glyph.GlyphInfos.ToArray(),
                    glyph.FontRenderingEmSize, glyph.BaselineOrigin, copy.ToArray(), glyph.GlyphTypeface);
            }
        }))
        {
            using var context = drawing.Open(); view.Render(context);
        }

        var nodes = Drawings(drawing, Matrix.Identity).ToArray();
        foreach (var node in nodes)
        {
            node.Transform.M11.Should().Be(1); node.Transform.M22.Should().Be(1);
            node.Transform.M12.Should().Be(0); node.Transform.M21.Should().Be(0);
        }
        var runs = nodes.Where(node => node.Drawing is GlyphRunDrawing glyph && owned.ContainsKey(glyph))
            .Select(node => owned[(GlyphRunDrawing)node.Drawing] with
                { Baseline = owned[(GlyphRunDrawing)node.Drawing].Baseline.Transform(node.Transform) }).ToArray();
        runs.Should().NotBeEmpty();
        var expectedFont = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(view.Document, false));
        runs.Should().OnlyContain(run => DocumentEmbeddedFontTests.Hash(run.FontBytes) == expectedFont,
            "all observed fixture glyphs must actually use the document's embedded regular Carlito program");

        var surface = DocumentViewLayoutPlanner.BuildSurfacePlan(view.Document.Page, DocumentViewLayoutKind.PrintLayout, 816);
        var papers = nodes.Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush { Color: var color }, Geometry: { } } && color == Colors.White)
            .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
            .Where(rect => Math.Abs(rect.Width - surface.PageWidthDip) < 0.001
                && Math.Abs(rect.Height - surface.PageHeightDip) < 0.001)
            .OrderBy(rect => rect.Top).ToArray();
        papers.Should().HaveCount(view.PageCount, "the recorder must observe every real physical paper, including standalone references");
        for (var page = 0; page < papers.Length; page++)
        {
            papers[page].Left.Should().BeApproximately(surface.PageLeftDip, 0.001);
            papers[page].Top.Should().BeApproximately(surface.PageTopDip(page), 0.001);
            papers[page].Width.Should().BeApproximately(surface.PageWidthDip, 0.001);
            papers[page].Height.Should().BeApproximately(surface.PageHeightDip, 0.001);
        }
        return runs;
    }

    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Drawings(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested)
                foreach (var item in Drawings(nested, transform)) yield return item;
            else yield return (child, transform);
    }

    private static Point[] PdfPoints(UglyToad.PdfPig.Content.Page page, string[] tokens)
    {
        var characters = page.Letters.SelectMany(letter => letter.Value.Select(character =>
            (Character: character, Position: new Point(letter.StartBaseLine.X, letter.StartBaseLine.Y)))).ToArray();
        return LocateTokens(characters, tokens);
    }

    private static Point[] LocateTokens((char Character, Point Position)[] characters, string[] tokens)
    {
        new string(characters.Select(item => item.Character).ToArray()).Should().Be(string.Concat(tokens));
        var result = new List<Point>();
        var offset = 0;
        foreach (var token in tokens)
        {
            var points = characters.Skip(offset).Take(token.Length).Select(item => item.Position).ToArray();
            points.Should().HaveCount(token.Length);
            points.Should().OnlyContain(point => Math.Abs(point.Y - points[0].Y) < 0.01,
                "these short ordinary fixture paragraphs must each occupy one actual painted line");
            result.Add(points[0]);
            offset += token.Length;
        }
        return result.ToArray();
    }

    private static TextDocument Document(PageVerticalAlignment[] alignments, int firstSection = 0)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        var page = document.Page;
        page.WidthPt = 612; page.HeightPt = 792;
        page.MarginLeftPt = page.MarginRightPt = page.MarginTopPt = page.MarginBottomPt = 72;
        page.ColumnCount = 1; page.ColumnSpacingPt = 0;
        page.VerticalAlignment = alignments[^1];
        for (var index = 0; index < alignments.Length; index++)
        {
            var section = firstSection + index;
            var tokens = Tokens(section);
            document.Blocks.Add(Paragraph(tokens[0], section));
            var last = Paragraph(tokens[1], section);
            if (index < alignments.Length - 1)
            {
                last.SectionBreak = new Section(new PageSettings
                {
                    WidthPt = 612, HeightPt = 792,
                    MarginLeftPt = 72, MarginRightPt = 72, MarginTopPt = 72, MarginBottomPt = 72,
                    ColumnCount = 1, ColumnSpacingPt = 0, VerticalAlignment = alignments[index]
                }, SectionBreakKind.NextPage);
            }
            document.Blocks.Add(last);
        }
        document.Sections.Should().HaveCount(alignments.Length);
        return document;
    }

    private static Paragraph Paragraph(string text, int section) => new()
    {
        Runs = { new Run(text, DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" }) },
        Formatting = ParagraphFormatting.Default with
        {
            LineRule = LineSpacingRule.Exact, LineHeightPt = 18, LineSpacingIsSet = true,
            SpaceBeforePt = 0, SpaceBeforeIsSet = true,
            SpaceAfterPt = 6 + section * 3, SpaceAfterIsSet = true,
            KeepWithNext = false, KeepLinesTogether = false
        }
    };

    private static string[] Tokens(int section) => [$"SECTION{section}FIRST", $"SECTION{section}LAST"];
    private static string[] ExpectedTokens(int sections) => Enumerable.Range(0, sections).SelectMany(Tokens).ToArray();
    private static PageVerticalAlignment[] Parse(string modes) => modes.Split(',').Select(value => Enum.Parse<PageVerticalAlignment>(value)).ToArray();
    private static byte[] Snapshot(TextDocument document) => JsonSerializer.SerializeToUtf8Bytes(document);
    private static void Unchanged(TextDocument document, byte[] source) =>
        Snapshot(document).SequenceEqual(source).Should().BeTrue("layout and public PDF Save must not author source or catalog changes");
}
