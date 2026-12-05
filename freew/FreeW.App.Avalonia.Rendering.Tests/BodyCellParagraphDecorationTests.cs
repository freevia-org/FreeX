using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyCellParagraphDecorationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task ActualCellPaintFollowsItsSurfaceAndDoesNotJoinEqualBordersAcrossForeignCells(bool verticalMerge, bool draft) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var source = new ParagraphFormatting
            {
                SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 6, SpaceAfterIsSet = true,
                LineRule = LineSpacingRule.Exact, LineHeightPt = 24, LineSpacingIsSet = true,
                Shading = new() { PatternToken = "pct25", Foreground = WordParagraphColor.Literal("E07020"),
                    Background = WordParagraphColor.Literal("20A0D0"), SourceXml = "<shd preserve='source'/>" },
                BorderDefinition = ParagraphBorder.FromNative(new(
                    Top: Stroke("CC2233", 2), Left: Stroke("229944", 3), Bottom: Stroke("2255CC", 4),
                    Right: Stroke("AA22BB", 5), Between: Stroke("11AABB", 1)), "<pBdr preserve='source'/>")
            };
            var table = Table.Create(verticalMerge ? 2 : 1, 2);
            table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 440;
            table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.AddRange([220, 220]);
            table.DefaultCellMargins = new(12, 12, 12, 12);
            var first = table.Rows[0].Cells[0]; first.Paragraphs.Clear();
            var a = Text("FIRSTTOP", source); var b = Text("FIRSTBOTTOM", source);
            first.Paragraphs.AddRange([a, b]); first.ShadingColorHex = "#EEEEEE";
            first.VerticalAlignment = TableCellVerticalAlignment.Center;
            var neighbor = table.Rows[0].Cells[1]; neighbor.Paragraphs.Clear();
            var c = Text("NEIGHBOR", source); neighbor.Paragraphs.Add(c); neighbor.ShadingColorHex = "#EEEEEE";
            if (verticalMerge)
            {
                first.VerticalMerge = VerticalMergeState.Restart;
                table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
            }
            document.Blocks.Add(table);
            var rows = table.Rows.ToArray(); var cells = rows.SelectMany(row => row.Cells).ToArray();
            var paragraphs = cells.SelectMany(cell => cell.Paragraphs).ToArray();
            var runs = paragraphs.SelectMany(paragraph => paragraph.Runs).ToArray();
            var text = runs.Select(run => run.Text).ToArray(); var raw = JsonSerializer.Serialize(source);
            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            if (draft) view.ViewMode = DocumentViewMode.Draft;
            using var bitmap = Pixels(view);
            foreach (var rgb in new[] { "#CC2233", "#229944", "#2255CC", "#AA22BB" })
                Count(bitmap, rgb).Should().BeGreaterThan(10, "paragraph edges must paint above the cell's own grey fill");
            var foreground = Count(bitmap, "#E07020"); var background = Count(bitmap, "#20A0D0");
            foreground.Should().BeGreaterThan(30); background.Should().BeGreaterThan(30);
            (foreground / (double)(foreground + background)).Should().BeApproximately(.25, .08);
            using var fonts = view.AcquireEmbeddedFontExport();
            using var shaped = new DocumentView.ShapedPdfExportSource(fonts.Open);
            var operations = view.BuildPdfContentForSave(shaped);
            var patterns = operations.Pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfFillRectPattern>().ToArray();
            patterns.Should().HaveCount(3, "only the three authored paragraph sources paint; absorbed merge cells must not duplicate them");
            patterns.Should().OnlyContain(fill => fill.Pattern.WordPatternToken == "pct25"
                && fill.Pattern.Foreground == new PdfColor(224, 112, 32) && fill.Pattern.Background == new PdfColor(32, 160, 208));
            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            using var pdf = PdfDocument.Open(output.ToArray()); pdf.NumberOfPages.Should().Be(1);
            var page = pdf.GetPage(1);
            foreach (var (rgb, width) in new[] { ("#CC2233", 2d), ("#229944", 3d), ("#2255CC", 4d), ("#AA22BB", 5d) })
            {
                var paths = page.ExperimentalAccess.Paths.Where(path => path.IsStroked && Hex(path.StrokeColor) == rgb).ToArray();
                paths.SelectMany(path => path.SelectMany(subpath => subpath.Commands.OfType<PdfSubpath.Line>())).Should().HaveCount(2,
                    "the two distinct cells own separate outer border groups despite sharing the same formatting object");
                paths.Should().OnlyContain(path => Math.Abs((double)path.LineWidth - width) < .02);
            }
            page.ExperimentalAccess.Paths.Where(path => path.IsStroked && Hex(path.StrokeColor) == "#11AABB")
                .SelectMany(path => path.SelectMany(subpath => subpath.Commands.OfType<PdfSubpath.Line>())).Should().ContainSingle(
                    "only the actual adjacent paragraphs within the first cell share a between edge");
            var selectable = string.Concat(page.Letters.Select(letter => letter.Value));
            foreach (var token in new[] { "FIRSTTOP", "FIRSTBOTTOM", "NEIGHBOR" }) selectable.Should().Contain(token);
            JsonSerializer.Serialize(source).Should().Be(raw);
            foreach (var paragraph in new[] { a, b, c }) paragraph.Formatting.Should().BeSameAs(source);
            document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
            table.Rows.Should().Equal(rows); rows.SelectMany(row => row.Cells).Should().Equal(cells);
            cells.SelectMany(cell => cell.Paragraphs).Should().Equal(paragraphs);
            paragraphs.SelectMany(paragraph => paragraph.Runs).Should().Equal(runs);
            runs.Select(run => run.Text).Should().Equal(text);
        }, CancellationToken.None);

    private static ParagraphBorderStroke Stroke(string color, double width) => new()
        { Color = WordParagraphColor.Literal(color), WidthPt = width, SourceXml = "<edge preserve='source'/>" };
    private static Paragraph Text(string text, ParagraphFormatting format)
    {
        var paragraph = new Paragraph { Formatting = format };
        paragraph.Runs.Add(new Run(text, DocumentEmbeddedFontTests.Formatting())); return paragraph;
    }
    private static SKBitmap Pixels(DocumentView view)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(1600, 1600), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext()) view.Render(context);
        using var output = new MemoryStream(); bitmap.Save(output); return SKBitmap.Decode(output.ToArray());
    }
    private static int Count(SKBitmap bitmap, string hex)
    {
        var color = SKColor.Parse(hex); var count = 0;
        for (var y = 0; y < bitmap.Height; y++) for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.Red == color.Red && pixel.Green == color.Green && pixel.Blue == color.Blue && pixel.Alpha > 240) count++;
        }
        return count;
    }
    private static string? Hex(IColor? color)
    {
        if (color is null) return null; var (r, g, b) = color.ToRGBValues();
        return $"#{(int)Math.Round((double)r * 255):X2}{(int)Math.Round((double)g * 255):X2}{(int)Math.Round((double)b * 255):X2}";
    }
    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var item in operations)
        {
            if (item is PdfClipGroup clip)
                foreach (var child in Flatten(clip.Ops)) yield return child;
            else if (item is PdfOpacityGroup opacity)
                foreach (var child in Flatten(opacity.Ops)) yield return child;
            else if (item is PdfRotationGroup rotation)
                foreach (var child in Flatten(rotation.Ops)) yield return child;
            else yield return item;
        }
    }
}
