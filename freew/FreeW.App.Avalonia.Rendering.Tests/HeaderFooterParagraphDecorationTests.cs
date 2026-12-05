using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Free.Shared.Drawing;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Graphics.Colors;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterParagraphDecorationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, "legacy")]
    [InlineData(true, "legacy")]
    [InlineData(false, "ordered")]
    [InlineData(true, "ordered")]
    [InlineData(false, "cell")]
    [InlineData(true, "cell")]
    [InlineData(false, "nested")]
    [InlineData(true, "nested")]
    public Task ActualHeaderFooterPaintAndPublicPdfKeepParagraphPatternAndIndependentEdges(bool footer, string container) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document();
            document.Blocks.Clear();
            var body = new Paragraph(); body.Runs.Add(new Run("BODY", DocumentEmbeddedFontTests.Formatting()));
            document.Blocks.Add(body);
            document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
            document.Page.MarginTopPt = document.Page.MarginBottomPt = 180;
            document.Page.HeaderDistancePt = document.Page.FooterDistancePt = 24;
            document.Theme = document.Theme with { ColorScheme = document.Theme.ColorScheme with
                { Accent1 = "CC2233", Accent2 = "E07020", Accent3 = "20A0D0" } };
            var source = new ParagraphFormatting
            {
                SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
                LineRule = LineSpacingRule.Exact, LineHeightPt = 36, LineSpacingIsSet = true,
                Shading = new() { PatternToken = "pct25", SourceXml = "<shd preserve='source'/>",
                    Foreground = WordParagraphColor.FromTheme(new("accent2", "010203")),
                    Background = WordParagraphColor.FromTheme(new("accent3", "040506")) },
                BorderDefinition = ParagraphBorder.FromNative(new(
                    Top: new() { WidthPt = 2, Color = WordParagraphColor.FromTheme(new("accent1", "070809")) },
                    Left: new() { WidthPt = 3, Color = WordParagraphColor.Literal("229944") },
                    Bottom: new() { WidthPt = 4, Color = WordParagraphColor.Literal("2255CC") },
                    Right: new() { WidthPt = 5, Color = WordParagraphColor.Literal("AA22BB") }), "<pBdr preserve='source'/>")
            };
            var paragraph = new Paragraph { Formatting = source };
            paragraph.Runs.Add(new Run("HFTAG", DocumentEmbeddedFontTests.Formatting()));
            HeaderFooter story;
            var tables = new List<Table>();
            if (container is "cell" or "nested")
            {
                var table = CreateTable(); tables.Add(table);
                var cell = table.Rows[0].Cells[0];
                if (container == "nested")
                {
                    var nested = CreateTable(); tables.Add(nested);
                    nested.PreferredWidthPt = 190; nested.ColumnWidthsPt.Clear(); nested.ColumnWidthsPt.Add(190);
                    nested.Rows[0].Cells[0].Paragraphs.Clear(); nested.Rows[0].Cells[0].Paragraphs.Add(paragraph);
                    cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(0);
                }
                else { cell.Paragraphs.Clear(); cell.Paragraphs.Add(paragraph); }
                story = HeaderFooter.FromOrderedBlocks([table]);
            }
            else if (container == "ordered") story = HeaderFooter.FromOrderedBlocks([paragraph]);
            else { story = new HeaderFooter(); story.Paragraphs.Add(paragraph); }
            if (footer) document.Footer = story; else document.Header = story;
            var before = JsonSerializer.Serialize(source);
            var runs = paragraph.Runs.ToArray();
            var tableRows = tables.Select(table => table.Rows.ToArray()).ToArray();
            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            using var bitmap = Pixels(view);
            foreach (var rgb in new[] { "#CC2233", "#229944", "#2255CC", "#AA22BB" })
                Count(bitmap, rgb).Should().BeGreaterThan(10, "the actual H/F paint must retain each paragraph edge independently");
            var foreground = Count(bitmap, "#E07020"); var background = Count(bitmap, "#20A0D0");
            foreground.Should().BeGreaterThan(30); background.Should().BeGreaterThan(30);
            (foreground / (double)(foreground + background)).Should().BeApproximately(.25, .08,
                "the H/F paragraph uses both channels of the shared percentage mask");
            using var fonts = view.AcquireEmbeddedFontExport();
            using var shaped = new DocumentView.ShapedPdfExportSource(fonts.Open);
            var operations = view.BuildPdfContentForSave(shaped);
            var pattern = operations.Pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfFillRectPattern>()
                .Should().ContainSingle("adapters and table hosts must not paint the same paragraph twice").Which.Pattern;
            pattern.WordPatternToken.Should().Be("pct25");
            pattern.Foreground.Should().Be(new PdfColor(224, 112, 32)); pattern.Background.Should().Be(new PdfColor(32, 160, 208));
            pattern.Recipe.Should().BeEquivalentTo(WordShadingPatternFillPlanner.Plan("pct25"));
            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            using var pdf = PdfDocument.Open(output.ToArray()); pdf.NumberOfPages.Should().Be(1);
            var page = pdf.GetPage(1);
            string.Concat(page.Letters.Select(letter => letter.Value)).Should().Contain("HFTAG");
            foreach (var (rgb, width) in new[] { ("#CC2233", 2d), ("#229944", 3d), ("#2255CC", 4d), ("#AA22BB", 5d) })
            {
                var paths = page.ExperimentalAccess.Paths.Where(path => path.IsStroked && Hex(path.StrokeColor) == rgb).ToArray();
                paths.Should().NotBeEmpty();
                paths.Should().OnlyContain(path => Math.Abs((double)path.LineWidth - width) < .02);
            }
            paragraph.Formatting.Should().BeSameAs(source); JsonSerializer.Serialize(source).Should().Be(before);
            paragraph.Runs.Should().Equal(runs); runs.Single().Text.Should().Be("HFTAG");
            runs.Single().Formatting.FontFamily.Should().Be("Carlito");
            source.Shading!.Foreground!.Theme!.ValueToken.Should().Be("010203");
            source.Shading.Background!.Theme!.ValueToken.Should().Be("040506");
            (footer ? document.Footer : document.Header).Should().BeSameAs(story);
            story.Paragraphs.Should().Contain(paragraph);
            for (var index = 0; index < tables.Count; index++) tables[index].Rows.Should().Equal(tableRows[index]);
        }, CancellationToken.None);

    private static Table CreateTable()
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed;
        table.PreferredWidthPt = 300; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(300);
        table.DefaultCellMargins = new(12, 12, 12, 12);
        return table;
    }

    private static SKBitmap Pixels(DocumentView view)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(1600, 1600), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext()) view.Render(context);
        using var bytes = new MemoryStream(); bitmap.Save(bytes); return SKBitmap.Decode(bytes.ToArray());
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
