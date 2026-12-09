using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyTableGlyphPdfSaveTests
{
    internal const double DipPerPoint = 4d / 3;
    internal static readonly Color TextColor = Color.Parse("#602B80");
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("e\u0301")]
    [InlineData("\u00e9")]
    public Task CellPainterPreservesTheIntactAuthoredCluster(string text) => Session.Dispatch(() =>
    {
        var (document, paragraph) = Document(text);
        var sourceRun = paragraph.Runs.Single();
        var sourceFormat = sourceRun.Formatting;
        var sourceFont = DocumentEmbeddedFontTests.FontBytes(document, false).ToArray();
        using var view = Layout(document);
        var painted = Capture(context => view.Render(context));
        var expected = Capture(context => context.DrawText(view.Build(text, sourceFormat), new Point()));
        expected.Text.Should().Be(text);
        expected.Runs.Should().OnlyContain(run => DocumentEmbeddedFontTests.Hash(run.FontBytes)
            == DocumentEmbeddedFontTests.Hash(sourceFont), "the source oracle must use the exact document font");
        expected.Runs.SelectMany(run => run.Glyphs).Should().NotBeEmpty()
            .And.OnlyContain(glyph => glyph.GlyphIndex != 0);
        var actualGlyphs = PhysicalGlyphs(painted);
        var expectedGlyphs = PhysicalGlyphs(expected);
        actualGlyphs.Should().NotBeEmpty();
        AssertSource(document, paragraph, sourceRun, sourceFormat, text, sourceFont);
        SaveEvidence(Name(text) + "-source.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            text,
            sourceFontSHA256 = DocumentEmbeddedFontTests.Hash(sourceFont),
            painted = actualGlyphs,
            intactAuthoredDraw = expectedGlyphs,
        }));

        // This assertion is independent of PDF export. Faithfully exporting the current painter
        // cannot establish that its scalar cell draws still represent the authored cluster.
        painted.Text.Should().Be(text);
        actualGlyphs.Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256))
            .Should().Equal(expectedGlyphs.Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256)),
                "the cell must paint the intact authored cluster through the same actual font");
        for (var index = 0; index < actualGlyphs.Length; index++)
        {
            var actual = actualGlyphs[index]; var expectedGlyph = expectedGlyphs[index];
            actual.EmSizeDip.Should().Be(expectedGlyph.EmSizeDip);
            (actual.XDip - actualGlyphs[0].XDip).Should().BeApproximately(
                expectedGlyph.XDip - expectedGlyphs[0].XDip, 0.001);
            (actual.YDip - actualGlyphs[0].YDip).Should().BeApproximately(
                expectedGlyph.YDip - expectedGlyphs[0].YDip, 0.001);
            actual.AdvanceDip.Should().BeApproximately(expectedGlyph.AdvanceDip, 0.001);
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData("AV")]
    [InlineData("To")]
    public Task CellPainterPreservesOmittedWordKerningPolicy(string text) => Session.Dispatch(() =>
    {
        var (document, paragraph) = Document(text, wordDefaultOff: true);
        var sourceRun = paragraph.Runs.Single(); var sourceFormat = sourceRun.Formatting;
        var sourceFont = DocumentEmbeddedFontTests.FontBytes(document, false).ToArray();
        using var view = Layout(document);
        var snapshot = Capture(context => view.Render(context));
        var painted = PhysicalGlyphs(snapshot);
        var reference = PhysicalGlyphs(TypedDefaultReference(snapshot, text));
        painted.Should().HaveCount(text.Length);
        painted.Should().OnlyContain(glyph => glyph.FontSHA256 == DocumentEmbeddedFontTests.Hash(sourceFont));
        reference.Should().OnlyContain(glyph => glyph.FontSHA256 == DocumentEmbeddedFontTests.Hash(sourceFont));
        AssertSource(document, paragraph, sourceRun, sourceFormat, text, sourceFont);
        SaveEvidence(Name(text) + "-default-off-source.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            text, sourceFontSHA256 = DocumentEmbeddedFontTests.Hash(sourceFont),
            policy = "kerning omitted through cascade => off; optional ligatures none; typed reference kern/liga/clig/hlig/dlig=0",
            painted, independentTypedReference = reference,
        }));
        AssertPhysicalEquivalent(painted, reference);
    }, CancellationToken.None);

    [Theory]
    [InlineData("e\u0301")]
    [InlineData("\u00e9")]
    public Task PublicPdfSavePreservesTheActualCellPainterIndependentlyOfSourceShaping(string text) => Session.Dispatch(() =>
    {
        var (document, paragraph) = Document(text);
        var sourceRun = paragraph.Runs.Single();
        var sourceFormat = sourceRun.Formatting;
        var sourceFont = DocumentEmbeddedFontTests.FontBytes(document, false).ToArray();
        using var view = Layout(document);
        var painted = Capture(context => view.Render(context));
        var actualGlyphs = PhysicalGlyphs(painted);
        actualGlyphs.Should().NotBeEmpty();
        painted.Paper.Should().NotBeNull();
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        var bytes = output.ToArray(); SaveEvidence(Name(text) + "-shipping.pdf", bytes);
        AssertSource(document, paragraph, sourceRun, sourceFormat, text, sourceFont);
        using var pdf = PdfDocument.Open(bytes);
        pdf.NumberOfPages.Should().Be(1);
        var page = pdf.GetPage(1);
        var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
        var savedOutlines = encoded.Select(item =>
        {
            item.Font.EmbeddedTrueTypeProgram.Should().NotBeNull("each used physical font needs its program for this font-bound fixture");
            return Outline(item.Font.EmbeddedTrueTypeProgram!, item.Gid);
        }).ToArray();
        SaveEvidence(Name(text) + "-transport.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            text, painted = actualGlyphs,
            paper = painted.Paper,
            encoded = encoded.Select(item => new
            {
                item.Font.BaseFont, item.Gid,
                programSHA256 = DocumentEmbeddedFontTests.Hash(item.Font.EmbeddedTrueTypeProgram!),
            }).ToArray(),
            savedOutlines,
            // Letter positions are diagnostic geometry, not an encoded-glyph count: PdfPig
            // can merge a combining sequence and conceal its secondary physical font.
            letters = page.Letters.Select(letter => new
                { letter.Value, letter.FontName, letter.StartBaseLine.X, letter.StartBaseLine.Y }).ToArray(),
        }));

        SelectableText(page).Should().Be(text, "Unicode preservation is separate from physical glyph fidelity");
        savedOutlines.Should().Equal(actualGlyphs.Select(glyph => glyph.OutlineSHA256),
            "Save must preserve the actual scalar painter even if that painter has a separate source-shaping defect");
        page.Letters.Should().NotBeEmpty();
        var firstLetter = page.Letters.First();
        var paper = painted.Paper!.Value;
        firstLetter.StartBaseLine.X.Should().BeApproximately((actualGlyphs[0].XDip - paper.X) / DipPerPoint, 0.02);
        firstLetter.StartBaseLine.Y.Should().BeApproximately(
            document.Page.HeightPt - (actualGlyphs[0].YDip - paper.Y) / DipPerPoint, 0.02);
    }, CancellationToken.None);

    [Theory]
    [InlineData("AV")]
    [InlineData("To")]
    public Task PublicPdfSavePreservesBothActualPairGlyphOrigins(string text) => Session.Dispatch(() =>
    {
        var (document, paragraph) = Document(text, wordDefaultOff: true);
        var sourceRun = paragraph.Runs.Single(); var sourceFormat = sourceRun.Formatting;
        var sourceFont = DocumentEmbeddedFontTests.FontBytes(document, false).ToArray();
        using var view = Layout(document);
        var painted = Capture(context => view.Render(context));
        var glyphs = PhysicalGlyphs(painted);
        glyphs.Should().HaveCount(2); painted.Paper.Should().NotBeNull();
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        var bytes = output.ToArray(); SaveEvidence(Name(text) + "-pair-shipping.pdf", bytes);
        AssertSource(document, paragraph, sourceRun, sourceFormat, text, sourceFont);
        using var pdf = PdfDocument.Open(bytes); pdf.NumberOfPages.Should().Be(1);
        var page = pdf.GetPage(1);
        var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
        encoded.Should().HaveCount(glyphs.Length);
        var savedOutlines = encoded.Select(item =>
        {
            item.Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
            return Outline(item.Font.EmbeddedTrueTypeProgram!, item.Gid);
        }).ToArray();
        var letters = page.Letters.ToArray();
        SaveEvidence(Name(text) + "-pair-transport.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            text, painted = glyphs, paper = painted.Paper,
            encoded = encoded.Select(item => new
            {
                item.Font.BaseFont, item.Gid,
                programSHA256 = DocumentEmbeddedFontTests.Hash(item.Font.EmbeddedTrueTypeProgram!),
            }).ToArray(),
            savedOutlines,
            letters = letters.Select(letter => new
                { letter.Value, letter.FontName, letter.StartBaseLine.X, letter.StartBaseLine.Y, letter.Width }).ToArray(),
        }));
        SelectableText(page).Should().Be(text);
        savedOutlines.Should().Equal(glyphs.Select(glyph => glyph.OutlineSHA256));
        // AV/To have two separately encoded ASCII glyphs, so Letter origins are usable here.
        // The encoded-resource oracle above remains the physical count/font/glyph authority.
        letters.Should().HaveCount(glyphs.Length);
        var paper = painted.Paper!.Value;
        for (var index = 0; index < glyphs.Length; index++)
        {
            letters[index].StartBaseLine.X.Should().BeApproximately((glyphs[index].XDip - paper.X) / DipPerPoint, 0.02);
            letters[index].StartBaseLine.Y.Should().BeApproximately(
                document.Page.HeightPt - (glyphs[index].YDip - paper.Y) / DipPerPoint, 0.02);
        }
        // Font-dictionary widths need not equal a kerned advance; compare real adjacent origins.
        (letters[1].StartBaseLine.X - letters[0].StartBaseLine.X).Should().BeApproximately(
            (glyphs[1].XDip - glyphs[0].XDip) / DipPerPoint, 0.02);
    }, CancellationToken.None);

    internal static (TextDocument Document, Paragraph Paragraph) Document(string text, bool bold = false, bool wordDefaultOff = false)
    {
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear();
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed;
        table.PreferredWidthPt = 180; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(180);
        var paragraph = table.Rows[0].Cells[0].Paragraphs.Single(); paragraph.Runs.Clear();
        var formatting = DocumentEmbeddedFontTests.Formatting(bold) with { ColorHex = "#602B80" };
        if (wordDefaultOff) formatting = formatting with { KerningMinSizePt = null, Ligatures = LigatureMode.NoneExplicit };
        paragraph.Runs.Add(new Run(text, formatting));
        source.Blocks.Add(table);
        var document = DocumentEmbeddedFontTests.Reopen(source);
        var cell = document.Blocks.OfType<Table>().Should().ContainSingle().Which.Rows[0].Cells[0];
        cell.Paragraphs.Should().ContainSingle().Which.PlainText.Should().Be(text);
        if (wordDefaultOff)
        {
            // DOCX writer omission of model zero is outside this cell-layout slice. Author and
            // verify omission instead; RunKerningPlanner defines omitted-through-cascade as off.
            var reopened = cell.Paragraphs.Single();
            var run = reopened.Runs.Should().ContainSingle().Which;
            run.Formatting.KerningMinSizePt.Should().BeNull();
            var resolved = DocumentRunFormattingResolver.Resolve(document, reopened, run);
            resolved.KerningMinSizePt.Should().BeNull("this fixture must not inherit a kerning threshold");
            resolved.Ligatures.Should().Be(LigatureMode.NoneExplicit);
        }
        return (document, cell.Paragraphs.Single());
    }

    internal static DocumentView Layout(TextDocument document)
    {
        var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(document);
        view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
        return view;
    }

    internal sealed record PaintedRun(string Text, GlyphInfo[] Glyphs, double EmSizeDip,
        Point Baseline, byte[] FontBytes, GlyphTypeface Typeface);
    internal sealed record PaintSnapshot(PaintedRun[] Runs, Rect? Paper)
    {
        public string Text => string.Concat(Runs.Select(run => run.Text));
    }
    internal sealed record PhysicalGlyph(string FontSHA256, string OutlineSHA256,
        double XDip, double YDip, double AdvanceDip, double EmSizeDip);

    internal static PaintSnapshot Capture(Action<DrawingContext> draw, Color? textColor = null,
        IReadOnlySet<Color>? sourceColors = null)
    {
        var owned = new Dictionary<GlyphRunDrawing, PaintedRun>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush) return;
            // Existing callers retain the exact single-color filter. A known fixture palette can
            // opt in without dropping differently colored source runs or admitting page chrome.
            if (!(sourceColors?.Contains(brush.Color) ?? (brush.Color == (textColor ?? TextColor)))) return;
            glyph.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            using (stream) using (var copy = new MemoryStream())
            {
                stream!.CopyTo(copy);
                owned[node] = new(glyph.Characters.Span.ToString(), glyph.GlyphInfos.ToArray(),
                    glyph.FontRenderingEmSize, glyph.BaselineOrigin, copy.ToArray(), glyph.GlyphTypeface);
            }
        }))
        {
            using var context = drawing.Open(); draw(context);
        }
        var nodes = Drawings(drawing, Matrix.Identity).ToArray();
        var runs = nodes.Where(node => node.Drawing is GlyphRunDrawing glyph && owned.ContainsKey(glyph))
            .Select(node =>
            {
                node.Transform.M11.Should().Be(1); node.Transform.M22.Should().Be(1);
                node.Transform.M12.Should().Be(0); node.Transform.M21.Should().Be(0);
                var snapshot = owned[(GlyphRunDrawing)node.Drawing];
                return snapshot with { Baseline = snapshot.Baseline.Transform(node.Transform) };
            }).ToArray();
        runs.Should().NotBeEmpty();
        var papers = nodes.Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush { Color: var color }, Geometry: { } } && color == Colors.White)
            .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
            .Where(rect => Math.Abs(rect.Width - 816) < 0.001 && Math.Abs(rect.Height - 1056) < 0.001).ToArray();
        papers.Length.Should().BeLessThanOrEqualTo(1);
        return new(runs, papers.Length == 0 ? null : papers[0]);
    }

    internal static PhysicalGlyph[] PhysicalGlyphs(PaintSnapshot snapshot) => snapshot.Runs.SelectMany(run =>
    {
        var advance = 0d;
        return run.Glyphs.Select(glyph =>
        {
            var physical = new PhysicalGlyph(DocumentEmbeddedFontTests.Hash(run.FontBytes),
                Outline(run.FontBytes, glyph.GlyphIndex), run.Baseline.X + advance + glyph.GlyphOffset.X,
                run.Baseline.Y + glyph.GlyphOffset.Y, glyph.GlyphAdvance, run.EmSizeDip);
            advance += glyph.GlyphAdvance;
            return physical;
        }).ToArray();
    }).ToArray();

    internal static PaintSnapshot TypedDefaultReference(PaintSnapshot observed, string text)
    {
        var first = observed.Runs.First();
        FontFeature[] features = [Feature("kern"), Feature("liga"), Feature("clig"), Feature("hlig"), Feature("dlig")];
        using var shaped = TextShaper.Current.ShapeText(text.AsMemory(), new TextShaperOptions(
            first.Typeface, first.EmSizeDip, 0, CultureInfo.CurrentCulture, 0, 0, features));
        return new([new(text, shaped.ToArray(), first.EmSizeDip, new Point(), first.FontBytes, first.Typeface)], null);

        static FontFeature Feature(string tag) => new() { Tag = tag, Value = 0, Start = 0, End = -1 };
    }

    internal static void AssertPhysicalEquivalent(PhysicalGlyph[] actual, PhysicalGlyph[] expected)
    {
        actual.Should().NotBeEmpty(); expected.Should().NotBeEmpty();
        actual.Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256)).Should()
            .Equal(expected.Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256)));
        for (var index = 0; index < actual.Length; index++)
        {
            actual[index].EmSizeDip.Should().Be(expected[index].EmSizeDip);
            actual[index].AdvanceDip.Should().BeApproximately(expected[index].AdvanceDip, 0.001);
            (actual[index].XDip - actual[0].XDip).Should().BeApproximately(expected[index].XDip - expected[0].XDip, 0.001);
            (actual[index].YDip - actual[0].YDip).Should().BeApproximately(expected[index].YDip - expected[0].YDip, 0.001);
        }
    }

    private static string Outline(byte[] bytes, ushort gid)
    {
        using var data = SKData.CreateCopy(bytes); using var face = SKTypeface.FromData(data);
        face.Should().NotBeNull(); using var font = new SKFont(face, 16);
        using var path = font.GetGlyphPath(gid);
        return path is null ? "no-outline" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToSvgPathData())));
    }

    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Drawings(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested)
                foreach (var item in Drawings(nested, transform)) yield return item;
            else yield return (child, transform);
    }

    private static string SelectableText(Page page)
    {
        var replacements = new Dictionary<Letter, string>(ReferenceEqualityComparer.Instance);
        foreach (var marked in Outermost(page.GetMarkedContents()))
        {
            var letters = marked.Letters.ToArray(); letters.Should().NotBeEmpty();
            for (var index = 0; index < letters.Length; index++) replacements[letters[index]] = index == 0 ? marked.ActualText! : "";
        }
        return string.Concat(page.Letters.Select(letter => replacements.GetValueOrDefault(letter, letter.Value)));
    }

    private static IEnumerable<MarkedContentElement> Outermost(IEnumerable<MarkedContentElement> elements)
    {
        foreach (var element in elements)
            if (element.ActualText is not null) yield return element;
            else foreach (var child in Outermost(element.Children)) yield return child;
    }

    private static void AssertSource(TextDocument document, Paragraph paragraph, Run run,
        RunFormatting formatting, string text, byte[] font)
    {
        paragraph.PlainText.Should().Be(text);
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
        run.Formatting.Should().BeSameAs(formatting);
        DocumentEmbeddedFontTests.FontBytes(document, false).Should().Equal(font);
    }

    private static string Name(string text) => text switch
    {
        "e\u0301" => "nfd",
        "\u00e9" => "nfc",
        _ => "text-" + Convert.ToHexStringLower(Encoding.UTF8.GetBytes(text)),
    };
    internal static void SaveEvidence(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEX_BODY_TABLE_GLYPH_EVIDENCE") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
    }
}
