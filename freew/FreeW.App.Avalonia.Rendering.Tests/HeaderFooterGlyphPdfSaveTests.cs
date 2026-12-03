using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.IO;
using FreeW.App.Presentation.DocumentView;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf;
using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterGlyphPdfSaveTests
{
    private const double DipPerPoint = 4d / 3;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task HeaderTablePublicSavePreservesPaintedCombiningGlyphAndOriginalUnicode() => Session.Dispatch(() =>
    {
        const string text = "e\u0301";
        var source = DocumentEmbeddedFontTests.Document();
        source.Blocks.Clear();
        source.Blocks.Add(new Paragraph());
        var table = Table.Create(1, 1);
        table.AutoFit = AutoFitMode.Fixed;
        table.PreferredWidthPt = 120;
        var paragraph = table.Rows[0].Cells[0].Paragraphs.Single();
        paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run(text, DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" }));
        source.Header = HeaderFooter.FromOrderedBlocks([table]);
        var document = DocumentEmbeddedFontTests.Reopen(source);
        document.Header.Should().NotBeNull();
        var story = document.Header!;
        story.Table.Should().NotBeNull();
        var importedTable = story.Table!;
        var importedParagraph = importedTable.Rows[0].Cells[0].Paragraphs.Should().ContainSingle().Which;
        importedParagraph.PlainText.Should().Be(text);
        var originalFont = DocumentEmbeddedFontTests.FontBytes(document, false).ToArray();
        var originalRun = importedParagraph.Runs.Should().ContainSingle().Which;
        var originalWrapper = originalRun.Control;

        using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(document);
        view.HeaderFooterUsesSharedLiteralLayout(importedParagraph).Should().BeTrue();
        view.Measure(new Size(816, 1200));
        view.Arrange(new Rect(0, 0, 816, 1200));
        var drawing = new DrawingGroup();
        using (var context = drawing.Open()) view.Render(context);
        var nodes = Drawings(drawing, Matrix.Identity).ToArray();
        var paper = nodes.Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush { Color: var color }, Geometry: { } } && color == Colors.White)
            .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
            .Should().ContainSingle(rectangle =>
                Math.Abs(rectangle.Width - document.Page.WidthPt * DipPerPoint) < 0.001
                && Math.Abs(rectangle.Height - document.Page.HeightPt * DipPerPoint) < 0.001).Which;
        var painted = nodes.Where(node => node.Drawing is GlyphRunDrawing { GlyphRun: { } glyph }
            && glyph.Characters.Span.ToString() == text).Should().ContainSingle().Which;
        var run = ((GlyphRunDrawing)painted.Drawing).GlyphRun!;
        var infos = run.GlyphInfos.ToArray();
        var emSizeDip = run.FontRenderingEmSize;
        var selectedHash = DocumentEmbeddedFontTests.FontHash(run.GlyphTypeface);
        selectedHash.Should().Be(DocumentEmbeddedFontTests.Hash(originalFont));
        infos.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.GlyphIndex != 0);
        infos.Select(glyph => glyph.GlyphCluster).Distinct().Should().ContainSingle();
        var paintedBaseline = run.BaselineOrigin.Transform(painted.Transform);
        SavePaintedEvidence(drawing);
        SaveEvidence("painted-glyphs.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            text, selectedHash, emSizeDip,
            baseline = new { paintedBaseline.X, paintedBaseline.Y },
            paperOrigin = new { paper.X, paper.Y },
            glyphs = infos.Select(glyph => new { glyph.GlyphIndex, glyph.GlyphCluster, glyph.GlyphAdvance, glyph.GlyphOffset }).ToArray(),
        }));

        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        var bytes = output.ToArray();
        SaveEvidence("header-table-shipping.pdf", bytes);
        using var pdf = PdfDocument.Open(bytes);
        pdf.NumberOfPages.Should().Be(1);
        var page = pdf.GetPage(1);
        SelectableText(page).Should().Be(text);
        importedParagraph.PlainText.Should().Be(text);
        importedParagraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(originalRun);
        originalRun.Control.Should().BeSameAs(originalWrapper);
        DocumentEmbeddedFontTests.FontBytes(document, false).Should().Equal(originalFont);

        // The Letter projection can hide a combining mark's secondary font. Its first baseline
        // remains useful for an origin check; physical identity comes from actual encoded CIDs.
        var firstLetter = page.Letters.Should().NotBeEmpty().And.Subject.First();
        firstLetter.StartBaseLine.X.Should().BeApproximately((paintedBaseline.X - paper.X) / DipPerPoint, 0.02);
        firstLetter.StartBaseLine.Y.Should().BeApproximately(
            document.Page.HeightPt - (paintedBaseline.Y - paper.Y) / DipPerPoint, 0.02);
        var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(item => item.EmbeddedProgramGids.Select(gid => (item.Font, Gid: gid))).ToArray();
        encoded.Should().NotBeEmpty();
        using var sourceData = SKData.CreateCopy(originalFont);
        using var sourceFace = SKTypeface.FromData(sourceData);
        using var sourceFont = new SKFont(sourceFace, (float)emSizeDip);
        var expectedOutlines = infos.Select(glyph => Outline(sourceFont, glyph.GlyphIndex)).ToArray();
        var actualOutlines = encoded.Select(item =>
        {
            item.Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
            using var data = SKData.CreateCopy(item.Font.EmbeddedTrueTypeProgram!);
            using var face = SKTypeface.FromData(data);
            using var font = new SKFont(face, (float)emSizeDip);
            return Outline(font, item.Gid);
        }).ToArray();
        SaveEvidence("saved-glyphs.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            expectedOutlines, actualOutlines,
            encoded = encoded.Select(item => new { item.Font.ResourceName, item.Font.BaseFont, item.Gid }).ToArray(),
        }));
        actualOutlines.Should().Equal(expectedOutlines,
            "every actually shown saved glyph must be the same source-font outline painted by the shipping header table");
    }, CancellationToken.None);

    [Theory]
    [InlineData("ordinary", false, false)]
    [InlineData("ordinary", true, true)]
    [InlineData("wrapped-table", false, true)]
    [InlineData("wrapped-table", true, false)]
    [InlineData("softbreak-control", false, false)]
    [InlineData("softbreak-control", true, true)]
    [InlineData("table-softbreak-control", false, true)]
    [InlineData("table-softbreak-control", true, false)]
    [InlineData("legacy-control", false, true)]
    [InlineData("legacy-control", true, false)]
    [InlineData("case", false, false)]
    [InlineData("case", true, true)]
    [InlineData("case-control", false, true)]
    [InlineData("case-control", true, false)]
    [InlineData("small-caps", false, false)]
    [InlineData("small-caps", true, true)]
    [InlineData("field", false, true)]
    [InlineData("field", true, false)]
    [InlineData("inherited", false, false)]
    [InlineData("six-slots", false, true)]
    public Task PublicSavePreservesAdmittedStoryPaintAndSourceOwnership(string scenario, bool footer, bool selection) => Session.Dispatch(() =>
    {
        var source = DocumentEmbeddedFontTests.Document();
        source.Blocks.Clear();
        source.Blocks.Add(new Paragraph());
        var format = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" };
        var paragraph = new Paragraph
        {
            Formatting = ParagraphFormatting.Default with
            { Alignment = FreeW.Core.Model.TextAlignment.Right, LineRule = LineSpacingRule.Exact, LineHeightPt = 24, SpaceAfterPt = 0 },
        };
        paragraph.Runs.Add(new Run(scenario is "case" or "case-control" or "small-caps" ? "office" : "e\u0301", format));
        if (scenario is "softbreak-control" or "table-softbreak-control") paragraph.Runs[0].Text = "e\u0301\ne\u0301";
        if (scenario is "softbreak-control" or "table-softbreak-control" or "legacy-control" or "case-control")
            paragraph.Runs[0].Control = new ContentControl(ContentControlKind.PlainText, Tag: "shipping-text");
        if (scenario is "case" or "case-control" or "small-caps")
            paragraph.Runs[0].Formatting = format with
            { AllCaps = scenario != "small-caps", SmallCaps = scenario == "small-caps", LanguageTag = "en-US" };
        if (scenario == "field")
        {
            paragraph.Runs[0].Text = "cached-source";
            paragraph.Runs[0].FieldKind = RunFieldKind.PageNumber;
        }
        HeaderFooter story;
        if (scenario is "wrapped-table" or "field" or "table-softbreak-control")
        {
            var table = Table.Create(1, 1);
            table.AutoFit = AutoFitMode.Fixed;
            table.PreferredWidthPt = 100;
            table.DefaultCellMargins = new(3, 5, 3, 5);
            table.Rows[0].HeightPt = 76;
            table.Rows[0].HeightRule = TableRowHeightRule.Exact;
            table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            if (scenario == "wrapped-table")
            {
                paragraph.Runs[0].Text = "e\u0301 alpha beta ";
                paragraph.Runs.Add(new Run("e\u0301 gamma delta", format with { Bold = true, FontSizePt = 18 }));
            }
            story = HeaderFooter.FromOrderedBlocks([table]);
        }
        else story = HeaderFooter.FromOrderedBlocks([paragraph]);
        if (scenario == "inherited")
        {
            source.Blocks.Clear();
            source.Blocks.Add(new Paragraph
            {
                SectionBreak = new Section(new PageSettings(), SectionBreakKind.NextPage)
                { HeadersFooters = new SectionHeadersFooters { Header = story } },
            });
            source.Blocks.Add(new Paragraph());
        }
        else if (scenario == "six-slots")
        {
            source.Page.DifferentFirstPage = true;
            source.Page.DifferentOddEvenPages = true;
            var slots = source.FinalSectionHeadersFooters;
            slots.Header = Story("default-header"); slots.Footer = Story("default-footer");
            slots.FirstHeader = Story("first-header"); slots.FirstFooter = Story("first-footer");
            slots.EvenHeader = Story("even-header"); slots.EvenFooter = Story("even-footer");
            source.Blocks.Add(new Paragraph { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
            source.Blocks.Add(new Paragraph { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
        }
        else if (footer) source.Footer = story;
        else source.Header = story;
        var reopened = DocumentEmbeddedFontTests.Reopen(source);
        if (scenario == "case")
        {
            var reopenedParagraph = (footer ? reopened.Footer : reopened.Header)!.Paragraphs.Single();
            var resolved = DocumentRunFormattingResolver.Resolve(reopened, reopenedParagraph, reopenedParagraph.Runs.Single());
            using var docx = new MemoryStream(); DocxWriter.Write(source, docx); docx.Position = 0;
            using var archive = new ZipArchive(docx, ZipArchiveMode.Read);
            using var part = archive.Entries.Single(entry => entry.FullName.StartsWith(footer ? "word/footer" : "word/header", StringComparison.Ordinal)
                && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).Open();
            XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var xml = XDocument.Load(part);
            SaveEvidence($"case-import-admission-{footer}.json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                sourceAllCaps = paragraph.Runs[0].Formatting.AllCaps,
                writtenCaps = xml.Descendants(word + "caps").Select(element => (string?)element.Attribute(word + "val") ?? "on").ToArray(),
                reopenedAllCaps = reopenedParagraph.Runs[0].Formatting.AllCaps,
                resolved, features = RunOpenTypeFeaturePlanner.Build(resolved),
            }));
        }
        // Explicit en-US is part of the existing bounded case-projection admission policy.
        var document = reopened;
        var ownerStories = document.Sections.SelectMany(section => Stories(section.HeadersFooters)).Distinct().ToArray();
        var originals = ownerStories.SelectMany(item => item.Paragraphs).SelectMany(item => item.Runs)
            .Select(run => (Run: run, run.Text, run.Control, run.FieldKind, run.Formatting)).ToArray();
        originals.Should().NotBeEmpty();
        if (scenario == "inherited") document.FinalSectionHeadersFooters.Header.Should().BeNull();
        using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(document);
        view.Measure(new Size(816, 4000)); view.Arrange(new Rect(0, 0, 816, 4000));
        var drawing = new DrawingGroup();
        var snapshots = new Dictionary<GlyphRunDrawing, PaintedText>(ReferenceEqualityComparer.Instance);
        // DrawingGroup keeps borrowed GlyphRun references. Shared H/F layouts are disposed by
        // Render itself, so capture primitives at the public property notification during Draw.
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush
                || brush.Color != Color.Parse("#602B80")) return;
            glyph.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            using (stream)
            using (var copy = new MemoryStream())
            {
                stream!.CopyTo(copy);
                snapshots[node] = new(glyph.Characters.Span.ToString(), glyph.GlyphInfos.ToArray(),
                    glyph.FontRenderingEmSize, glyph.BaselineOrigin, copy.ToArray());
            }
        }))
        {
            using var context = drawing.Open(); view.Render(context);
        }
        var nodes = Drawings(drawing, Matrix.Identity).ToArray();
        var papers = nodes.Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush { Color: var color }, Geometry: { } } && color == Colors.White)
            .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
            .Where(rect => Math.Abs(rect.Width - document.Page.WidthPt * DipPerPoint) < 0.001
                && Math.Abs(rect.Height - document.Page.HeightPt * DipPerPoint) < 0.001).ToArray();
        var painted = nodes.Where(node => node.Drawing is GlyphRunDrawing glyph && snapshots.ContainsKey(glyph))
            .Select(node =>
            {
                var snapshot = snapshots[(GlyphRunDrawing)node.Drawing];
                return snapshot with { Baseline = snapshot.Baseline.Transform(node.Transform) };
            }).ToArray();
        painted.Should().NotBeEmpty();
        if (scenario == "wrapped-table")
        {
            painted.Select(item => item.Baseline.Y).Distinct().Count().Should().BeGreaterThan(1);
            painted.Should().Contain(item => item.Glyphs.Min(glyph => glyph.GlyphCluster) > 0);
            painted.Select(item => item.EmSizeDip).Distinct().Should().HaveCount(2);
        }
        if (scenario == "field") string.Concat(painted.Select(item => item.Text)).Should().Be("1");
        if (scenario is "case" or "case-control" or "small-caps")
        {
            string.Concat(painted.Select(item => item.Text)).Should().Be("OFFICE");
            if (scenario == "small-caps") painted.Should().OnlyContain(item => item.EmSizeDip < 16);
        }
        if (scenario == "inherited") papers.Should().HaveCount(2);
        if (scenario == "six-slots")
        {
            papers.Should().HaveCount(3);
            string.Concat(painted.Select(item => item.Text)).Should().Contain("first-header").And.Contain("first-footer")
                .And.Contain("even-header").And.Contain("even-footer").And.Contain("default-header").And.Contain("default-footer");
        }
        var ordinary = view.BuildPdfContent().Pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfText>().ToArray();
        using var fonts = view.AcquireEmbeddedFontExport();
        using var measuredFonts = new DocumentView.ShapedPdfExportSource(fonts.Open);
        var measured = view.BuildPdfContentForSave(measuredFonts);
        var spans = measured.Pages.SelectMany((page, index) => Flatten(page.Ops).OfType<PdfText>()
            .Where(text => text.Shaping is not null).Select(text => (Page: index, Text: text))).ToArray();
        spans.Should().HaveCount(painted.Length);
        for (var index = 0; index < spans.Length; index++)
        {
            var paint = painted[index]; var span = spans[index];
            span.Text.Text.Should().Be(paint.Text);
            span.Text.FontSize.Should().BeApproximately(paint.EmSizeDip / DipPerPoint, 0.00001);
            span.Text.Shaping!.Glyphs.Select(glyph => glyph.GlyphId).Should().Equal(paint.Glyphs.Select(glyph => glyph.GlyphIndex));
            span.Text.X.Should().BeApproximately((paint.Baseline.X - papers[span.Page].X) / DipPerPoint, 0.001);
            span.Text.Y.Should().BeApproximately(document.Page.HeightPt - (paint.Baseline.Y - papers[span.Page].Y) / DipPerPoint, 0.001);
        }
        var priorDiagnostics = view.EmbeddedFontDiagnostics.ToArray();
        using var output = new MemoryStream();
        var report = selection ? FreeWAvaloniaPdfExport.Save(view, output, new PrintSelection())
            : FreeWAvaloniaPdfExport.Save(view, output);
        report.FontDiagnostics.Should().BeEquivalentTo(priorDiagnostics);
        SaveEvidence($"diagnostics-{scenario}-{footer}-{selection}.json", JsonSerializer.SerializeToUtf8Bytes(new
        { priorDiagnostics, report.FontDiagnostics }));
        var bytes = output.ToArray(); SaveEvidence($"matrix-{scenario}-{footer}-{selection}.pdf", bytes);
        using var pdf = PdfDocument.Open(bytes);
        string.Concat(Enumerable.Range(1, pdf.NumberOfPages).Select(number => SelectableText(pdf.GetPage(number))))
            .Should().Be(string.Concat(painted.Select(item => item.Text)));
        var encoded = Enumerable.Range(1, pdf.NumberOfPages).SelectMany(number => GeneratedPdfGlyphUse.Read(pdf, number))
            .SelectMany(item => item.EmbeddedProgramGids.Select(gid => (item.Font, Gid: gid))).ToArray();
        var actual = encoded.Select(item =>
        {
            using var data = SKData.CreateCopy(item.Font.EmbeddedTrueTypeProgram!); using var face = SKTypeface.FromData(data);
            // Subsets preserve source design units; use a fixed em in both comparisons below.
            using var font = new SKFont(face, 16); return Outline(font, item.Gid);
        }).ToArray();
        var expectedFixedEm = painted.SelectMany(item => item.Glyphs.Select(glyph =>
        {
            using var data = SKData.CreateCopy(item.FontBytes); using var face = SKTypeface.FromData(data);
            using var font = new SKFont(face, 16); return Outline(font, glyph.GlyphIndex);
        })).ToArray();
        actual.Should().Equal(expectedFixedEm);
        view.BuildPdfContent().Pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfText>().Should().Equal(ordinary);
        ordinary.Should().OnlyContain(text => text.Shaping == null);
        foreach (var original in originals)
        {
            original.Run.Text.Should().Be(original.Text); original.Run.Control.Should().BeSameAs(original.Control);
            original.Run.FieldKind.Should().Be(original.FieldKind); original.Run.Formatting.Should().Be(original.Formatting);
        }
        if (scenario == "inherited") document.FinalSectionHeadersFooters.Header.Should().BeNull();
        HeaderFooter Story(string label)
        {
            var paragraph = new Paragraph(); paragraph.Runs.Add(new Run(label + " e\u0301", format));
            return HeaderFooter.FromOrderedBlocks([paragraph]);
        }
    }, CancellationToken.None);

    [Fact]
    public Task NormalDrawingRecorderPreservesNestedTranslationClipAndOpacity() => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Reopen(DocumentEmbeddedFontTests.Document());
        using var view = new DocumentView(); view.LoadDocument(document);
        view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
        var formatted = view.Build("e\u0301", DocumentEmbeddedFontTests.Formatting());
        void Draw(DrawingContext context)
        {
            using var transform = context.PushTransform(Matrix.CreateTranslation(7, 11));
            using var clip = context.PushClip(new Rect(40, 50, 100, 80));
            using var opacity = context.PushOpacity(0.4);
            context.DrawText(formatted, new Point(60, 70));
        }
        var drawing = new DrawingGroup(); using (var context = drawing.Open()) Draw(context);
        var painted = Drawings(drawing, Matrix.Identity).Should().ContainSingle(node => node.Drawing is GlyphRunDrawing).Which;
        var glyph = ((GlyphRunDrawing)painted.Drawing).GlyphRun!;
        var baseline = glyph.BaselineOrigin.Transform(painted.Transform);
        var pageDrawing = new DrawingGroup(); using (var context = pageDrawing.Open()) view.Render(context);
        var paper = Drawings(pageDrawing, Matrix.Identity).Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush { Color: var color }, Geometry: { } } && color == Colors.White)
            .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
            .Should().ContainSingle(rect => Math.Abs(rect.Width - 816) < 0.001 && Math.Abs(rect.Height - 1056) < 0.001).Which;
        using var legacy = view.AcquireEmbeddedFontExport();
        using var source = new DocumentView.ShapedPdfExportSource(legacy.Open);
        view.TryRecordPdfGlyphText(Draw, 0, document.Page.HeightPt, source, out var operations).Should().BeTrue();
        var text = Flatten(operations).OfType<PdfText>().Should().ContainSingle().Which;
        text.Shaping!.Glyphs.Select(item => item.GlyphId).Should().Equal(glyph.GlyphInfos.Select(item => item.GlyphIndex));
        text.X.Should().BeApproximately((baseline.X - paper.X) / DipPerPoint, 0.001);
        text.Y.Should().BeApproximately(document.Page.HeightPt - (baseline.Y - paper.Y) / DipPerPoint, 0.001);
        var groups = NestedOperations(operations).ToArray();
        groups.OfType<PdfOpacityGroup>().Should().ContainSingle().Which.Opacity.Should().Be(0.4);
        var clipGroup = groups.OfType<PdfClipGroup>().Should().ContainSingle().Which;
        clipGroup.X.Should().BeApproximately((47 - paper.X) / DipPerPoint, 0.001);
        clipGroup.Y.Should().BeApproximately(document.Page.HeightPt - (141 - paper.Y) / DipPerPoint, 0.001);
        clipGroup.Width.Should().Be(75); clipGroup.Height.Should().Be(60);
        var pdf = SkiaPdfWriter.WriteToBytes(new PdfContentDocument([new(612, 792, operations)]), null, source.Open);
        SaveEvidence("nested-recorder.pdf", pdf);
    }, CancellationToken.None);

    [Theory]
    [InlineData("empty")]
    [InlineData("geometry")]
    [InlineData("scaled")]
    [InlineData("dashed-geometry")]
    public Task NormalDrawingRecorderDeclinesUnrepresentedOrEmptyOutput(string scenario) => Session.Dispatch(() =>
    {
        using var view = new DocumentView(); view.LoadDocument(DocumentEmbeddedFontTests.Document());
        view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
        var text = view.Build("e\u0301", DocumentEmbeddedFontTests.Formatting());
        using var legacy = view.AcquireEmbeddedFontExport();
        using var source = new DocumentView.ShapedPdfExportSource(legacy.Open);
        view.TryRecordPdfGlyphText(context =>
        {
            if (scenario == "empty") return;
            if (scenario == "geometry") { context.FillRectangle(Brushes.Black, new Rect(10, 10, 20, 20)); return; }
            using var transform = context.PushTransform(scenario == "scaled" ? Matrix.CreateScale(2, 1) : Matrix.Identity);
            context.DrawText(text, new Point(10, 10));
            if (scenario == "dashed-geometry")
                context.DrawLine(new Pen(Brushes.Black, 1, new DashStyle([2d, 1d], 0)),
                    new Point(10, 30), new Point(40, 30));
        }, 0, 792, source, out var operations).Should().BeFalse();
        operations.Should().BeEmpty();
        source.Diagnostics.Should().Contain(message => message.Contains("text may look different") && !message.Contains("fonts:"));
    }, CancellationToken.None);

    private static IEnumerable<PdfDrawOp> NestedOperations(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            yield return operation;
            var children = operation switch { PdfClipGroup clip => clip.Ops, PdfOpacityGroup opacity => opacity.Ops, PdfRotationGroup rotation => rotation.Ops, _ => null };
            if (children is not null) foreach (var child in NestedOperations(children)) yield return child;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WrappedHeaderTableKeepsAuthoredBoldClusterGlyphsAcrossStrutMeasurement(bool projectedCase) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph());
        var format = DocumentEmbeddedFontTests.Formatting() with
        { ColorHex = "#602B80", AllCaps = projectedCase, LanguageTag = "en-US" };
        var bold = format with { Bold = true, FontSizePt = 18 };
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 100;
        table.DefaultCellMargins = new(3, 5, 3, 5);
        var paragraph = table.Rows[0].Cells[0].Paragraphs.Single(); paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run(projectedCase ? "alpha beta " : "e\u0301 alpha beta ", format));
        paragraph.Runs.Add(new Run(projectedCase ? "gamma delta" : "e\u0301 gamma delta", bold));
        paragraph.Formatting = ParagraphFormatting.Default with
        { Alignment = FreeW.Core.Model.TextAlignment.Right, LineRule = LineSpacingRule.Exact, LineHeightPt = 24, SpaceAfterPt = 0 };
        document.Header = HeaderFooter.FromOrderedBlocks([table]); document = DocumentEmbeddedFontTests.Reopen(document);
        using var view = new DocumentView(); view.LoadDocument(document);
        view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
        var before = Capture();
        // Independent, intact normal Avalonia draw of the authored cluster, with the same
        // actual embedded face/size. This is not a PDF payload or a second layout of the table.
        var normal = new DrawingGroup();
        using (var context = normal.Open()) context.DrawText(view.Build(before.Text, bold), new Point());
        var normalRun = Drawings(normal, Matrix.Identity).Select(node => node.Drawing).OfType<GlyphRunDrawing>()
            .Should().ContainSingle().Which.GlyphRun!;
        var expectedGlyphs = normalRun.GlyphInfos.ToArray();
        DocumentEmbeddedFontTests.FontHash(normalRun.GlyphTypeface).Should().Be(DocumentEmbeddedFontTests.Hash(before.FontBytes));
        _ = view.Build("Ag", bold).Height;
        var after = Capture();
        SaveEvidence($"wrapped-source-glyph-ownership-{projectedCase}.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            before.Text,
            fontSHA256 = DocumentEmbeddedFontTests.Hash(before.FontBytes),
            expectedGlyphs = expectedGlyphs.Select(item => new { item.GlyphIndex, item.GlyphCluster, item.GlyphAdvance }).ToArray(),
            beforeGlyphs = before.Glyphs.Select(item => new { item.GlyphIndex, item.GlyphCluster, item.GlyphAdvance }).ToArray(),
            afterGlyphs = after.Glyphs.Select(item => new { item.GlyphIndex, item.GlyphCluster, item.GlyphAdvance }).ToArray(),
        }));
        before.Glyphs.Select(item => item.GlyphIndex).Should().Equal(expectedGlyphs.Select(item => item.GlyphIndex),
            "a cached wrapped line must retain the authored bold cluster rather than borrowed strut glyphs");
        after.Glyphs.Should().Equal(before.Glyphs);

        PaintedText Capture()
        {
            var captured = new List<PaintedText>();
            using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
            {
                if (node.GlyphRun is not { } glyph || glyph.GlyphTypeface.Weight != FontWeight.Bold
                    || !glyph.Characters.Span.ToString().StartsWith(projectedCase ? "GAMMA" : "e\u0301", StringComparison.Ordinal)) return;
                glyph.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
                using (stream) using (var copy = new MemoryStream())
                {
                    stream!.CopyTo(copy); captured.Add(new(glyph.Characters.Span.ToString(), glyph.GlyphInfos.ToArray(),
                        glyph.FontRenderingEmSize, glyph.BaselineOrigin, copy.ToArray()));
                }
            }))
            {
                var drawing = new DrawingGroup(); using var context = drawing.Open(); view.Render(context);
            }
            return captured.Should().ContainSingle().Which;
        }
    }, CancellationToken.None);

    private sealed record PaintedText(string Text, GlyphInfo[] Glyphs, double EmSizeDip, Point Baseline, byte[] FontBytes);
    private static IEnumerable<HeaderFooter> Stories(SectionHeadersFooters store)
    {
        foreach (var story in new[] { store.Header, store.Footer, store.FirstHeader, store.FirstFooter, store.EvenHeader, store.EvenFooter })
            if (story is not null) yield return story;
    }
    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            var children = operation switch { PdfClipGroup clip => clip.Ops, PdfOpacityGroup opacity => opacity.Ops, PdfRotationGroup rotation => rotation.Ops, _ => null };
            if (children is null) yield return operation;
            else foreach (var child in Flatten(children)) yield return child;
        }
    }

    private static string Outline(SKFont font, ushort glyph)
    {
        using var path = font.GetGlyphPath(glyph);
        return path is null ? "no-outline" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToSvgPathData())));
    }

    private static string SelectableText(Page page)
    {
        var replacements = new Dictionary<Letter, string>(ReferenceEqualityComparer.Instance);
        foreach (var marked in OutermostReplacements(page.GetMarkedContents()))
        {
            var letters = marked.Letters.ToArray();
            letters.Should().NotBeEmpty();
            for (var index = 0; index < letters.Length; index++)
                replacements[letters[index]] = index == 0 ? marked.ActualText! : "";
        }
        return string.Concat(page.Letters.Select(letter => replacements.GetValueOrDefault(letter, letter.Value)));
    }

    private static IEnumerable<MarkedContentElement> OutermostReplacements(IEnumerable<MarkedContentElement> elements)
    {
        foreach (var element in elements)
            if (element.ActualText is not null) yield return element;
            else
                foreach (var child in OutermostReplacements(element.Children)) yield return child;
    }

    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Drawings(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested)
                foreach (var item in Drawings(nested, transform)) yield return item;
            else yield return (child, transform);
    }

    private static void SaveEvidence(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEX_HF_GLYPH_PDF_EVIDENCE") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
    }

    private static void SavePaintedEvidence(Drawing drawing)
    {
        if (Environment.GetEnvironmentVariable("FREEX_HF_GLYPH_PDF_EVIDENCE") is not { Length: > 0 } directory) return;
        using var bitmap = new RenderTargetBitmap(new PixelSize(816, 1200), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext()) drawing.Draw(context);
        bitmap.Save(Path.Combine(directory, "header-table-painted.png"));
    }
}
