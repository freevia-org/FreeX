using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using FluentAssertions.Execution;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.IO;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using PdfLine = Free.Shared.Pdf.PdfLine;
using UglyToad.PdfPig.Graphics.Core;
using DrawingGroup = global::Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyTabLeaderPdfParityTests
{
    private const double DipPerPoint = 4d / 3;
    private static readonly PdfColor Ink = new(0x60, 0x2B, 0x80);
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(TabLeader.None, false)]
    [InlineData(TabLeader.Underline, false)]
    [InlineData(TabLeader.Dots, false)]
    [InlineData(TabLeader.Dashes, false)]
    [InlineData(TabLeader.None, true)]
    [InlineData(TabLeader.Underline, true)]
    [InlineData(TabLeader.Dots, true)]
    [InlineData(TabLeader.Dashes, true)]
    public Task AuthoredBodyTabLeaderKeepsPaintedGeometryInPublicContentAndSavedPdf(TabLeader leader, bool secondPage) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document();
            document.Blocks.Clear();
            if (secondPage) document.Blocks.Add(new Paragraph { Runs = { new Run("FIRST", DocumentEmbeddedFontTests.Formatting()) } });
            var paragraph = new Paragraph
            {
                Formatting = new ParagraphFormatting
                {
                    TabStops = [new TabStop(144, TabStopAlignment.Left, leader)],
                    PageBreakBefore = secondPage, PageBreakBeforeIsSet = true,
                },
                Runs = { new Run("A\tB", DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" }) },
            };
            document.Blocks.Add(paragraph);
            // Start from the public IO projection, preserving a real authored tab rather than
            // relying on a layout cache or injecting a synthetic line into the painter.
            document = DocumentEmbeddedFontTests.Reopen(document);
            paragraph = (Paragraph)document.Blocks.Last();
            var sourceRun = paragraph.Runs.Should().ContainSingle().Which;
            var sourceFormat = sourceRun.Formatting;
            var sourceParagraph = paragraph.Formatting;
            var rawBefore = DocxXml(document);
            paragraph.PlainText.Should().Be("A\tB");
            paragraph.Formatting.TabStops.Should().ContainSingle().Which.Should().Be(new TabStop(144, TabStopAlignment.Left, leader));
            rawBefore.Should().Contain("w:tab");
            using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
            view.LoadDocument(document);
            view.Measure(new Size(816, 2400)); view.Arrange(new Rect(0, 0, 816, 2400));
            var drawing = new DrawingGroup();
            using (var context = drawing.Open()) view.Render(context);
            var nodes = Nodes(drawing, Matrix.Identity).ToArray();
            var papers = nodes.Where(node => node.Drawing is GeometryDrawing
                    { Brush: ISolidColorBrush { Color: var color }, Geometry: not null } && color == Colors.White)
                .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
                .Where(rect => Math.Abs(rect.Width - document.Page.WidthPt * DipPerPoint) < .001
                    && Math.Abs(rect.Height - document.Page.HeightPt * DipPerPoint) < .001)
                .OrderBy(rect => rect.Y).ToArray();
            papers.Should().HaveCount(secondPage ? 2 : 1);
            var paper = papers.Last();
            var glyphs = nodes.Where(node => node.Drawing is GlyphRunDrawing { GlyphRun: { } glyph }
                && glyph.Characters.Span.ToString() == "B").ToArray();
            glyphs.Should().ContainSingle();
            var glyph = ((GlyphRunDrawing)glyphs[0].Drawing).GlyphRun!;
            glyph.GlyphInfos.Should().OnlyContain(info => info.GlyphIndex != 0);
            DocumentEmbeddedFontTests.FontHash(glyph.GlyphTypeface).Should()
                .Be(DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false)));
            (glyph.BaselineOrigin.Transform(glyphs[0].Transform).X - paper.X).Should()
                .BeApproximately((document.Page.MarginLeftPt + 144) * DipPerPoint, .001);
            var nativeInk = nodes.Where(node => node.Drawing is GeometryDrawing geometry && HasInk(geometry))
                .Select(node => PaintedBounds((GeometryDrawing)node.Drawing, node.Transform, paper, document.Page.HeightPt)).ToArray();
            if (leader == TabLeader.None) nativeInk.Should().BeEmpty();
            else nativeInk.Should().NotBeEmpty("the actual live painter must establish the leader before testing export");
            if (leader is TabLeader.Underline or TabLeader.Dashes) nativeInk.Should().ContainSingle();

            view.FindNext("B").Should().BeTrue();
            view.SelectedText.Should().Be("B");
            var selected = view.GetSelectionRichSnapshot();
            selected.Document.Should().BeSameAs(document);
            selected.Ranges.Should().ContainSingle();
            var caret = (view.CaretLeft, view.CaretTop, view.CaretPageIndex);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            var content = view.BuildPdfContent();
            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            BodyTableGlyphPdfSaveTests.SaveEvidence($"tab-leader-{leader}-{secondPage}.pdf", output.ToArray());
            using var saved = PdfDocument.Open(output.ToArray());
            saved.NumberOfPages.Should().Be(secondPage ? 2 : 1);
            var savedPage = saved.GetPage(saved.NumberOfPages);
            string.Concat(savedPage.Letters.Where(letter => !string.IsNullOrWhiteSpace(letter.Value)).Select(letter => letter.Value)).Should().Be("AB");
            var savedPaths = savedPage.ExperimentalAccess.Paths
                .Where(path => (path.IsStroked && IsInk(path.StrokeColor)) || (path.IsFilled && IsInk(path.FillColor))).ToArray();
            BodyTableGlyphPdfSaveTests.SaveEvidence($"tab-leader-{leader}-{secondPage}-vectors.json",
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(savedPaths.Select(path => new
                {
                    path.IsStroked, path.IsFilled, path.LineWidth, dash = path.LineDashPattern?.Array,
                    subpaths = path.Select(subpath => subpath.Commands.OfType<PdfSubpath.Line>()
                        .Select(line => new { x1 = line.From.X, y1 = line.From.Y, x2 = line.To.X, y2 = line.To.Y }).ToArray()).ToArray(),
                })));
            var savedInk = savedPaths.Select(path =>
                {
                    var points = path.SelectMany(subpath => subpath.Commands.OfType<PdfSubpath.Line>())
                        .SelectMany(line => new[] { line.From, line.To }).ToArray();
                    points.Should().NotBeEmpty();
                    var pad = path.IsStroked ? (double)path.LineWidth / 2 : 0;
                    // Flat-cap horizontal strokes have no extension along their X axis.
                    return new Rect(points.Min(point => point.X), points.Min(point => point.Y) - pad,
                        points.Max(point => point.X) - points.Min(point => point.X),
                        points.Max(point => point.Y) - points.Min(point => point.Y) + 2 * pad);
                }).ToArray();
            var operations = content.Pages.Last().Ops;
            var publicInk = operations.SelectMany(Flat).Where(IsInkOperation).Select(OperationBounds).ToArray();
            paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun);
            sourceRun.Formatting.Should().BeSameAs(sourceFormat); paragraph.Formatting.Should().BeSameAs(sourceParagraph);
            paragraph.PlainText.Should().Be("A\tB"); DocxXml(document).Should().Be(rawBefore);
            var reopened = DocumentEmbeddedFontTests.Reopen(document);
            var reloaded = (Paragraph)reopened.Blocks.Last();
            reloaded.PlainText.Should().Be("A\tB"); reloaded.Formatting.TabStops.Should().Equal(paragraph.Formatting.TabStops);
            view.SelectedText.Should().Be("B");
            view.GetSelectionRichSnapshot().Should().BeEquivalentTo(selected);
            (view.CaretLeft, view.CaretTop, view.CaretPageIndex).Should().Be(caret);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            // Both export carriers run before the aggregate feature assertions, so a missing
            // public draw op cannot conceal a separate saved-PDF omission.
            using var scope = new AssertionScope();
            AssertBounds(publicInk, nativeInk, .00001, "public PDF content");
            AssertBounds(savedInk, nativeInk, .03, "the actual public Save PDF");
            if (leader == TabLeader.Dashes)
            {
                var nativePen = nodes.Select(node => node.Drawing).OfType<GeometryDrawing>()
                    .Single(HasInk).Pen!;
                var expectedDash = nativePen.DashStyle!.Dashes!.Select(length => length * nativePen.Thickness / DipPerPoint).ToArray();
                var dash = operations.SelectMany(Flat).OfType<PdfPath>().SingleOrDefault(path => path.StrokeColor == Ink)?.StrokeDash;
                dash.Should().NotBeNull();
                if (dash is not null) dash.Segments.Should().Equal(expectedDash);
                savedPaths.Should().ContainSingle();
                if (savedPaths.Length == 1)
                {
                    if (savedPaths[0].LineDashPattern is { } savedDash)
                        savedDash.Array.Select(length => (double)length).Should()
                            .Equal(expectedDash, (actual, expected) => Math.Abs(actual - expected) < .001);
                    else
                    {
                        // Skia can lower a dash effect into separate physical subpaths instead
                        // of emitting a PDF dash operator. Verify every painted dash and gap.
                        var expectedPieces = new List<Rect>();
                        var gap = nativeInk.Single();
                        nativePen.DashStyle!.Offset.Should().Be(0);
                        for (var x = gap.X; x < gap.Right; x += expectedDash.Sum())
                            expectedPieces.Add(new Rect(x, gap.Y, Math.Min(expectedDash[0], gap.Right - x), gap.Height));
                        var actualPieces = savedPaths[0].Select(subpath =>
                        {
                            var lines = subpath.Commands.OfType<PdfSubpath.Line>().ToArray();
                            lines.Should().NotBeEmpty();
                            var points = lines.SelectMany(line => new[] { line.From, line.To }).ToArray();
                            if (savedPaths[0].IsStroked)
                            {
                                lines.Should().OnlyContain(line => Math.Abs(line.From.Y - line.To.Y) < .001,
                                    "a lowered dashed stroke must consist of horizontal segments");
                                return new Rect(points.Min(point => point.X), points.Min(point => point.Y) - (double)savedPaths[0].LineWidth / 2,
                                    points.Max(point => point.X) - points.Min(point => point.X), (double)savedPaths[0].LineWidth);
                            }
                            savedPaths[0].IsFilled.Should().BeTrue();
                            lines.Should().OnlyContain(line => Math.Abs(line.From.Y - line.To.Y) < .001 || Math.Abs(line.From.X - line.To.X) < .001,
                                "outlined flat-cap dashes must have rectangular axis-aligned edges");
                            return new Rect(points.Min(point => point.X), points.Min(point => point.Y),
                                points.Max(point => point.X) - points.Min(point => point.X), points.Max(point => point.Y) - points.Min(point => point.Y));
                        }).OrderBy(rect => rect.X).ToArray();
                        actualPieces.Length.Should().BeGreaterThan(1, "a solid line is not a dashed leader");
                        AssertBounds(actualPieces, expectedPieces.ToArray(), .03, "the actual saved dash segments and gaps");
                    }
                }
            }
        }, CancellationToken.None);

    private static bool HasInk(GeometryDrawing drawing) =>
        drawing.Pen?.Brush is ISolidColorBrush stroke && stroke.Color == Color.FromRgb(0x60, 0x2B, 0x80)
        || drawing.Brush is ISolidColorBrush fill && fill.Color == Color.FromRgb(0x60, 0x2B, 0x80);

    private static Rect PaintedBounds(GeometryDrawing drawing, Matrix parent, Rect paper, double heightPt)
    {
        var geometry = drawing.Geometry!;
        var transform = (geometry.Transform?.Value ?? Matrix.Identity) * parent;
        var bounds = geometry.Bounds.TransformToAABB(transform);
        var pad = drawing.Pen?.Thickness / 2 ?? 0;
        return new Rect((bounds.X - paper.X) / DipPerPoint,
            heightPt - (bounds.Bottom - paper.Y + pad) / DipPerPoint,
            bounds.Width / DipPerPoint, (bounds.Height + 2 * pad) / DipPerPoint);
    }

    private static bool IsInk(UglyToad.PdfPig.Graphics.Colors.IColor? color) => color?.ToRGBValues() is { } rgb
        && Math.Round(rgb.Item1 * 255) == 0x60 && Math.Round(rgb.Item2 * 255) == 0x2B && Math.Round(rgb.Item3 * 255) == 0x80;

    private static bool IsInkOperation(PdfDrawOp operation) => operation switch
    {
        PdfLine line => line.Color == Ink,
        PdfFillRect rect => rect.Color == Ink,
        PdfPath path => path.StrokeColor == Ink,
        _ => false,
    };

    private static Rect OperationBounds(PdfDrawOp operation) => operation switch
    {
        PdfLine line => new Rect(Math.Min(line.X1, line.X2), line.Y1 - line.LineWidth / 2, Math.Abs(line.X2 - line.X1), line.LineWidth),
        PdfFillRect rect => new Rect(rect.X, rect.Y, rect.Width, rect.Height),
        PdfPath path => new Rect(path.Contours.Single().Start.X, path.Contours.Single().Start.Y - path.StrokeWidth / 2,
            path.Contours.Single().Segments.Single().End.X - path.Contours.Single().Start.X, path.StrokeWidth),
        _ => throw new InvalidOperationException("Unexpected leader operation."),
    };

    private static void AssertBounds(Rect[] actual, Rect[] expected, double tolerance, string carrier)
    {
        actual.Should().HaveCount(expected.Length, carrier + " must carry the painted leader cohort");
        for (var index = 0; index < Math.Min(actual.Length, expected.Length); index++)
        {
            actual[index].X.Should().BeApproximately(expected[index].X, tolerance, carrier);
            actual[index].Y.Should().BeApproximately(expected[index].Y, tolerance, carrier);
            actual[index].Width.Should().BeApproximately(expected[index].Width, tolerance, carrier);
            actual[index].Height.Should().BeApproximately(expected[index].Height, tolerance, carrier);
        }
    }

    private static IEnumerable<PdfDrawOp> Flat(PdfDrawOp operation) => operation switch
    {
        PdfClipGroup clip => clip.Ops.SelectMany(Flat),
        PdfOpacityGroup opacity => opacity.Ops.SelectMany(Flat),
        _ => [operation],
    };

    private static string DocxXml(TextDocument document)
    {
        using var output = new MemoryStream(); DocxWriter.Write(document, output); output.Position = 0;
        using var zip = new System.IO.Compression.ZipArchive(output);
        using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open()); return reader.ReadToEnd();
    }

    private sealed record Node(Drawing Drawing, Matrix Transform);
    private static IEnumerable<Node> Nodes(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var drawing in group.Children)
        {
            if (drawing is DrawingGroup nested)
            {
                foreach (var node in Nodes(nested, transform)) yield return node;
            }
            else yield return new Node(drawing, transform);
        }
    }
}
