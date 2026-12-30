using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using Free.Shared.Shell.Avalonia;
using SkiaSharp;

using FreeX.App.Avalonia.Pdf;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.DrawingInteraction;
using FreeX.App.Presentation.Drawing;
using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.Shapes;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class PrintPreviewPicturePixelTests
{
    private static readonly HeadlessUnitTestSession Session = AvaloniaParityCaptureSession.Session;

    [Theory]
    [InlineData(0.5)]
    [InlineData(2.0)]
    public Task ScaledShapeDefaultInsetsMatchAuthoredInsetsInPreview(double scale) => Session.Dispatch(() =>
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet");
        var model = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1), Kind = DrawingShapeKind.Rectangle,
            Width = 90, Height = 40, ShapeText = "Inset", ShapeTextVAnchor = DrawingShapeTextVAnchor.Top
        };
        using var fallback = Render();
        model.ShapeTextInsets = new DrawingShapeTextInsets(38100, 38100, 38100, 38100);
        using var authored = Render();
        var differences = 0;
        for (var y = 0; y < fallback.Height; y++)
        for (var x = 0; x < fallback.Width; x++)
            if (fallback.GetPixel(x, y) != authored.GetPixel(x, y)) differences++;
        differences.Should().Be(0, "default insets and authored four-DIP insets scale equally");
        model.ShapeText = null;
        using var noText = Render();
        var textPixels = 0;
        for (var y = 0; y < fallback.Height; y++)
        for (var x = 0; x < fallback.Width; x++)
            if (fallback.GetPixel(x, y) != noText.GetPixel(x, y)) textPixels++;
        textPixels.Should().BeGreaterThan(10, "the comparison must include painted text");
        return true;

        SKBitmap Render()
        {
            var shape = PageShapeLayoutPlanner.Build([model], sheet, workbook.Theme, [1], [1], 0, 0,
                new PrintGridMeasurement(0, 0, 100 * scale, 50 * scale), scale).Single();
            var layout = new PageContentLayout(1, new LayoutRect(0, 0, 220, 110), new LayoutRect(0, 0, 220, 110),
                new LayoutRect(0, 0, 0, 0), Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [],
                Charts: [], TextBoxes: [], HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []) { Shapes = [shape] };
            var canvas = new PrintPreviewTextCanvas { Width = 220, Height = 110, Background = Brushes.White };
            typeof(MainWindow).GetMethod("RenderPreviewInstructions",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, workbook]);
            canvas.Measure(new Size(220, 110));
            canvas.Arrange(new Rect(0, 0, 220, 110));
            using var rendered = new RenderTargetBitmap(new PixelSize(220, 110), new Vector(96, 96));
            rendered.Render(canvas);
            using var png = new MemoryStream();
            rendered.Save(png);
            return SKBitmap.Decode(png.ToArray());
        }
    }, CancellationToken.None);

    [Fact]
    public Task FormattedHeaderRendersColorAndRaisedText() => Session.Dispatch(() =>
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Data"));
        sheet.PageHeader = new WorksheetHeaderFooter("", "&KFF0000&BReport&B &X2&X", "");
        using var measurer = new SkiaPdfTextMeasurer();
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, measurer, out var context).Should().BeTrue();
        var painting = context.BuildPainting(0)!;
        var title = painting.Instructions.Single(item => item.Kind == PrintPreviewPaintKind.Text && item.Text == "Report");
        var exponent = painting.Instructions.Single(item => item.Kind == PrintPreviewPaintKind.Text && item.Text == "2");
        title.Font.Bold.Should().BeTrue();
        exponent.Baseline.Should().BeLessThan(title.Baseline!.Value);
        var width = (int)Math.Ceiling(painting.PageBounds.Width);
        var height = (int)Math.Ceiling(painting.PageBounds.Height);
        var canvas = new PrintPreviewTextCanvas { Width = width, Height = height };
        typeof(MainWindow).GetMethod("RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [canvas, painting.Instructions, workbook]);
        canvas.Measure(new Size(width, height));
        canvas.Arrange(new Rect(0, 0, width, height));
        using var rendered = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        var red = 0;
        for (var y = 0; y < Math.Min(height, 180); y++)
        for (var x = 0; x < width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100)
                red++;
        }
        red.Should().BeGreaterThan(20, "the preview must paint the authored header color");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task OleCachedRasterPreviewRendersOnPrintedPage() => Session.Dispatch(() =>
    {
        using var source = new SKBitmap(4, 4);
        source.Erase(new SKColor(20, 180, 40));
        using var encoded = source.Encode(SKEncodedImageFormat.Png, 100);
        var picture = new PagePictureBlock(Guid.NewGuid(), new LayoutRect(20, 10, 80, 60), default, [], "")
        {
            OlePreview = new OleObjectPreviewPlan(OleObjectPreviewKind.Raster, encoded.ToArray(), null, "Object")
        };
        var layout = new PageContentLayout(1, new LayoutRect(0, 0, 120, 80), new LayoutRect(0, 0, 120, 80),
            new LayoutRect(0, 0, 0, 0), Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [],
            Charts: [], TextBoxes: [], HeaderRuns: [], FooterRuns: [], Pictures: [picture], Comments: []);
        var canvas = new PrintPreviewTextCanvas { Width = 120, Height = 80 };
        typeof(MainWindow).GetMethod("RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, null]);
        canvas.Measure(new Size(120, 80));
        canvas.Arrange(new Rect(0, 0, 120, 80));
        using var rendered = new RenderTargetBitmap(new PixelSize(120, 80), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        var center = bitmap.GetPixel(60, 40);
        center.Green.Should().BeGreaterThan((byte)140);
        center.Red.Should().BeLessThan((byte)60);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData("textInflate")]
    [InlineData(null)]
    public Task WordArtPreviewPaintsAuthoredFont(string? preset) => Session.Dispatch(() =>
    {
        byte[] Render(string font)
        {
            var workbook = new Workbook("Font");
            var model = new DrawingShapeModel { Kind = DrawingShapeKind.Rectangle, HasFill = false, IsWordArt = true };
            var bounds = new LayoutRect(0, 0, 240, 100);
            var shape = new PageShapeBlock(model.Id, bounds, ShapeGeometryBuilder.Build(model.Kind, bounds),
                DrawingObjectRenderMetadataPlanner.ResolveDrawingShapeRenderMetadata(model, workbook.Theme),
                "FreeX Warp", new PageTextFont(font, 28, false, false, new PresentationRgb(230, 0, 0)),
                DrawingShapeTextHAlign.Center, DrawingShapeTextVAnchor.Middle, false)
            {
                BodyClip = bounds,
                WordArt = new PageWordArtTextStyle(new CellColor(230, 0, 0), null, new CellColor(230, 0, 0), 1, false),
                WordArtWarpPreset = preset
            };
            var layout = new PageContentLayout(1, bounds, bounds, new LayoutRect(0, 0, 0, 0),
                Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [], TextBoxes: [],
                HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []) { Shapes = [shape] };
            var canvas = new PrintPreviewTextCanvas { Width = 240, Height = 100 };
            typeof(MainWindow).GetMethod("RenderPreviewInstructions",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, workbook]);
            canvas.Measure(new Size(240, 100));
            canvas.Arrange(new Rect(0, 0, 240, 100));
            using var rendered = new RenderTargetBitmap(new PixelSize(240, 100), new Vector(96, 96));
            rendered.Render(canvas);
            using var png = new MemoryStream();
            rendered.Save(png);
            return png.ToArray();
        }

        Render("Arial").SequenceEqual(Render("Courier New")).Should().BeFalse();
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData("textArchUp")]
    [InlineData("textArchDown")]
    [InlineData("textWave1")]
    [InlineData("textWave2")]
    [InlineData("textDoubleWave1")]
    public Task WordArtPreviewUsesAuthoredWarpPreset(string preset) => Session.Dispatch(() =>
    {
        var workbook = new Workbook("Warp");
        var model = new DrawingShapeModel { Kind = DrawingShapeKind.Rectangle, HasFill = false, IsWordArt = true, WarpPreset = preset };
        var bounds = new LayoutRect(0, 0, 240, 100);
        var shape = new PageShapeBlock(model.Id, bounds, ShapeGeometryBuilder.Build(model.Kind, bounds),
            DrawingObjectRenderMetadataPlanner.ResolveDrawingShapeRenderMetadata(model, workbook.Theme),
            "FreeX Warp", new PageTextFont("Arial", 28, true, false, new PresentationRgb(230, 0, 0)),
            DrawingShapeTextHAlign.Center, DrawingShapeTextVAnchor.Middle, false)
        {
            BodyClip = bounds,
            WordArt = new PageWordArtTextStyle(new CellColor(230, 0, 0), null, null, 0, false),
            WordArtWarpPreset = model.WarpPreset
        };
        var layout = new PageContentLayout(1, bounds, bounds, new LayoutRect(0, 0, 0, 0),
            Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [], TextBoxes: [],
            HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []) { Shapes = [shape] };
        var canvas = new PrintPreviewTextCanvas { Width = 240, Height = 100 };
        typeof(MainWindow).GetMethod("RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, workbook]);
        canvas.Measure(new Size(240, 100));
        canvas.Arrange(new Rect(0, 0, 240, 100));
        using var rendered = new RenderTargetBitmap(new PixelSize(240, 100), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        var bands = new List<double>();
        for (var start = 0; start < 240; start += 24)
        {
            var ys = new List<int>();
            for (var x = start; x < start + 24; x++)
            for (var y = 0; y < 100; y++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100) ys.Add(y);
            }
            if (ys.Count > 10) bands.Add(ys.Average());
        }
        bands.Count.Should().BeGreaterThan(5);
        (bands.Max() - bands.Min()).Should().BeGreaterThan(5, "the baseline follows the authored curve");
        if (preset == "textArchUp") bands.Skip(3).Take(3).Average().Should().BeLessThan(bands.Take(2).Average());
        if (preset == "textArchDown") bands.Skip(3).Take(3).Average().Should().BeGreaterThan(bands.Take(2).Average());
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData("textSlantUp")]
    [InlineData("textSlantDown")]
    [InlineData("textInflate")]
    [InlineData("textDeflate")]
    [InlineData("textInflateTop")]
    [InlineData("textInflateBottom")]
    [InlineData("textDeflateTop")]
    [InlineData("textDeflateBottom")]
    [InlineData("textTriangle")]
    [InlineData("textTriangleInverted")]
    [InlineData("textChevron")]
    [InlineData("textChevronInverted")]
    [InlineData("textFadeRight")]
    [InlineData("textFadeLeft")]
    [InlineData("textFadeUp")]
    [InlineData("textFadeDown")]
    [InlineData("textCurveUp")]
    [InlineData("textCurveDown")]
    [InlineData("textCanUp")]
    [InlineData("textCanDown")]
    [InlineData("textCascadeUp")]
    [InlineData("textCascadeDown")]
    [InlineData("textStop")]
    [InlineData("textWave1")]
    [InlineData("textWave2")]
    [InlineData("textDoubleWave1")]
    [InlineData("textWave4")]
    public Task WordArtEnvelopeChangesGlyphHeightAndPosition(string preset) => RenderWordArtEnvelope(preset, false);

    [Fact]
    public Task WordArtEnvelopeHonorsAuthoredGuide() => RenderWordArtEnvelope("textInflate", true);

    [Fact]
    public Task WordArtWaveHonorsAuthoredGuide() => RenderWordArtEnvelope("textWave1", true);

    [Fact]
    public Task WordArtVerticalFadeHonorsAuthoredGuide() => RenderWordArtEnvelope("textFadeUp", true);

    [Theory]
    [InlineData("textDeflateInflate")]
    [InlineData("textDeflateInflateDeflate")]
    public Task WordArtMultilineEnvelopesPaintInteriorPaths(string preset) => RenderWordArtEnvelope(preset, false);

    [Theory]
    [InlineData("textArchUp")]
    [InlineData("textCirclePour")]
    [InlineData("textRingInside")]
    public Task WordArtMultilineCircularPathsPaintDistinctLines(string preset) => Session.Dispatch(() =>
    {
        SKBitmap Render(string text)
        {
            var workbook = new Workbook("Circular lines");
            var model = new DrawingShapeModel { Kind = DrawingShapeKind.Rectangle, HasFill = false, IsWordArt = true };
            var bounds = new LayoutRect(0, 0, 240, 120);
            var shape = new PageShapeBlock(model.Id, bounds, ShapeGeometryBuilder.Build(model.Kind, bounds),
                DrawingObjectRenderMetadataPlanner.ResolveDrawingShapeRenderMetadata(model, workbook.Theme),
                text, new PageTextFont("Arial", 24, true, false, new PresentationRgb(230, 0, 0)),
                DrawingShapeTextHAlign.Center, DrawingShapeTextVAnchor.Middle, false)
            {
                BodyClip = bounds,
                WordArt = new PageWordArtTextStyle(new CellColor(230, 0, 0), null, null, 0, false),
                WordArtWarpPreset = preset
            };
            var layout = new PageContentLayout(1, bounds, bounds, new LayoutRect(0, 0, 0, 0),
                Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [], TextBoxes: [],
                HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []) { Shapes = [shape] };
            var canvas = new PrintPreviewTextCanvas { Width = 240, Height = 120 };
            typeof(MainWindow).GetMethod("RenderPreviewInstructions",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, workbook]);
            canvas.Measure(new Size(240, 120));
            canvas.Arrange(new Rect(0, 0, 240, 120));
            canvas.GetVisualDescendants().Should().Contain(control => control.GetType().Name == "WordArtWarpControl");
            using var rendered = new RenderTargetBitmap(new PixelSize(240, 120), new Vector(96, 96));
            rendered.Render(canvas);
            using var png = new MemoryStream();
            rendered.Save(png);
            return SKBitmap.Decode(png.ToArray())!;
        }

        using var single = Render("MMMMMMMM");
        using var multiple = Render("MMMMMMMM\nMMMMMMMM\nMMMMMMMM");
        static int RedInk(SKBitmap bitmap) =>
            bitmap.Pixels.Count(pixel => pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100);
        RedInk(single).Should().BeGreaterThan(50);
        RedInk(multiple).Should().BeGreaterThan(50);
        single.Pixels.Zip(multiple.Pixels).Count(pair => pair.First != pair.Second).Should().BeGreaterThan(50);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData("textCircle")]
    [InlineData("textArchUpPour")]
    [InlineData("textArchDownPour")]
    [InlineData("textCirclePour")]
    [InlineData("textRingInside")]
    [InlineData("textRingOutside")]
    [InlineData("textButton")]
    [InlineData("textButtonPour")]
    public Task WordArtCircularEnvelopesPaintAlongEllipse(string preset) => RenderWordArtEnvelope(preset, false);

    [Theory]
    [InlineData(10000)]
    [InlineData(-10000)]
    public Task WordArtWaveHonorsHorizontalGuide(int offset) => RenderWordArtEnvelope("textWave1", true, offset);

    private static Task RenderWordArtEnvelope(string preset, bool customGuide, int? horizontalGuide = null) => Session.Dispatch(() =>
    {
        var workbook = new Workbook("Envelope");
        var model = new DrawingShapeModel { Kind = DrawingShapeKind.Rectangle, HasFill = false, IsWordArt = true };
        var bounds = new LayoutRect(0, 0, 240, 100);
        var shape = new PageShapeBlock(model.Id, bounds, ShapeGeometryBuilder.Build(model.Kind, bounds),
            DrawingObjectRenderMetadataPlanner.ResolveDrawingShapeRenderMetadata(model, workbook.Theme),
            preset is "textDeflateInflate" or "textDeflateInflateDeflate"
                ? (preset == "textDeflateInflate" ? "MMMMMMMM\nMMMMMMMM\nMMMMMMMM" : "MMMMMMMM\nMMMMMMMM\nMMMMMMMM\nMMMMMMMM\nMMMMMMMM")
                : horizontalGuide.HasValue ? "H" : "MMMMMMMMMM", new PageTextFont("Arial", 28, true, false, new PresentationRgb(230, 0, 0)),
            DrawingShapeTextHAlign.Center, DrawingShapeTextVAnchor.Middle, false)
        {
            BodyClip = bounds,
            WordArt = new PageWordArtTextStyle(new CellColor(230, 0, 0), null, null, 0, false),
            WordArtWarpPreset = preset,
            WordArtWarpAdjustValues = horizontalGuide is { } offset
                ? [new DrawingShapeAdjustValue("adj1", "val 0"), new DrawingShapeAdjustValue("adj2", $"val {offset}")]
                : customGuide
                ? [new DrawingShapeAdjustValue(preset == "textWave1" ? "adj1" : "adj", "val 0")] : null
        };
        var layout = new PageContentLayout(1, bounds, bounds, new LayoutRect(0, 0, 0, 0),
            Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [], TextBoxes: [],
            HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []) { Shapes = [shape] };
        var canvas = new PrintPreviewTextCanvas { Width = 240, Height = 100 };
        typeof(MainWindow).GetMethod("RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, workbook]);
        canvas.Measure(new Size(240, 100));
        canvas.Arrange(new Rect(0, 0, 240, 100));
        using var rendered = new RenderTargetBitmap(new PixelSize(240, 100), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        if (preset is "textCircle" or "textArchUpPour" or "textArchDownPour" or "textCirclePour" or "textRingInside" or "textRingOutside" or "textButton" or "textButtonPour")
        {
            var ink = new List<(int X, int Y)>();
            for (var x = 0; x < 240; x++)
            for (var y = 0; y < 100; y++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100) ink.Add((x, y));
            }
            ink.Count.Should().BeGreaterThan(100);
            (ink.Max(p => p.X) - ink.Min(p => p.X)).Should().BeGreaterThan(preset == "textButtonPour" ? 80 : 120);
            (ink.Max(p => p.Y) - ink.Min(p => p.Y)).Should().BeGreaterThan(25);
            return true;
        }
        if (preset is "textDeflateInflate" or "textDeflateInflateDeflate")
        {
            int FirstBandBottom(int left, int right)
            {
                var lastInk = -1;
                for (var y = 0; y < 100; y++)
                {
                    var hasInk = false;
                    for (var x = left; x < right; x++)
                    {
                        var pixel = bitmap.GetPixel(x, y);
                        if (pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100) hasInk = true;
                    }
                    if (hasInk) lastInk = y;
                    else if (lastInk >= 0) break;
                }
                lastInk.Should().BeGreaterThan(0);
                return lastInk;
            }
            FirstBandBottom(12, 48).Should().BeGreaterThan(FirstBandBottom(102, 138) + 2);
            return true;
        }
        if (preset is "textFadeUp" or "textFadeDown")
        {
            var ink = new List<(int X, int Y)>();
            for (var y = 0; y < 100; y++)
            for (var x = 0; x < 240; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100) ink.Add((x, y));
            }
            var top = ink.Min(p => p.Y);
            var bottom = ink.Max(p => p.Y);
            double Span(double fraction)
            {
                var y = top + (bottom - top) * fraction;
                var row = ink.Where(p => Math.Abs(p.Y - y) < 3).ToArray();
                return row.Where(p => p.X >= 120).Average(p => p.X) - row.Where(p => p.X < 120).Average(p => p.X);
            }
            if (customGuide) Math.Abs(Span(0.2) - Span(0.8)).Should().BeLessThan(5);
            else if (preset == "textFadeUp") Span(0.2).Should().BeLessThan(Span(0.8) - 15);
            else Span(0.2).Should().BeGreaterThan(Span(0.8) + 15);
            return true;
        }
        if (horizontalGuide is { } horizontalOffset)
        {
            double CenterAt(int start, int end)
            {
                var xs = new List<int>();
                for (var y = start; y < end; y++)
                for (var x = 0; x < 240; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100) xs.Add(x);
                }
                xs.Should().NotBeEmpty();
                return xs.Average();
            }
            var displacement = CenterAt(65, 75) - CenterAt(25, 35);
            (displacement * Math.Sign(horizontalOffset)).Should().BeGreaterThan(2);
            return true;
        }
        (int Top, int Bottom) Ink(int start, int end)
        {
            var rows = new List<int>();
            for (var x = start; x < end; x++)
            for (var y = 0; y < 100; y++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100) rows.Add(y);
            }
            rows.Should().NotBeEmpty();
            return (rows.Min(), rows.Max());
        }
        var left = Ink(12, 48);
        var middle = Ink(102, 138);
        var right = Ink(192, 228);
        if (preset == "textSlantUp") left.Top.Should().BeGreaterThan(right.Top + 20);
        if (preset == "textSlantDown") right.Top.Should().BeGreaterThan(left.Top + 15);
        if (customGuide) Math.Abs((middle.Bottom - middle.Top) - (left.Bottom - left.Top)).Should().BeLessThan(5);
        if (preset == "textInflate" && !customGuide) (middle.Bottom - middle.Top).Should().BeGreaterThan(left.Bottom - left.Top + 8);
        if (preset == "textDeflate") (middle.Bottom - middle.Top).Should().BeLessThan(left.Bottom - left.Top - 8);
        if (preset == "textInflateTop") middle.Top.Should().BeLessThan(left.Top - 8);
        if (preset == "textInflateBottom") middle.Bottom.Should().BeGreaterThan(left.Bottom + 8);
        if (preset == "textDeflateTop") middle.Top.Should().BeGreaterThan(left.Top + 8);
        if (preset == "textDeflateBottom") middle.Bottom.Should().BeLessThan(left.Bottom - 8);
        if (preset == "textTriangle") middle.Top.Should().BeLessThan(left.Top - 8);
        if (preset == "textTriangleInverted") middle.Bottom.Should().BeGreaterThan(left.Bottom + 8);
        if (preset == "textChevron") middle.Top.Should().BeLessThan(left.Top - 4);
        if (preset == "textChevronInverted") middle.Top.Should().BeGreaterThan(left.Top + 4);
        if (preset == "textFadeRight") (right.Bottom - right.Top).Should().BeLessThan(left.Bottom - left.Top - 8);
        if (preset == "textFadeLeft") (left.Bottom - left.Top).Should().BeLessThan(right.Bottom - right.Top - 8);
        if (preset == "textCurveUp") (left.Bottom - left.Top).Should().BeLessThan(right.Bottom - right.Top - 8);
        if (preset == "textCurveDown") (right.Bottom - right.Top).Should().BeLessThan(left.Bottom - left.Top - 8);
        if (preset == "textCanUp") middle.Top.Should().BeLessThan(left.Top - 2);
        if (preset == "textCanDown") middle.Bottom.Should().BeGreaterThan(left.Bottom + 2);
        if (preset == "textCascadeUp") right.Top.Should().BeLessThan(left.Top - 5);
        if (preset == "textCascadeDown") right.Top.Should().BeGreaterThan(left.Top + 5);
        if (preset == "textStop") (middle.Bottom - middle.Top).Should().BeGreaterThan(left.Bottom - left.Top + 5);
        if (preset == "textWave1" && !customGuide) Ink(50, 80).Top.Should().BeLessThan(Ink(160, 190).Top - 8);
        if (preset == "textWave1" && customGuide) Math.Abs(Ink(50, 80).Top - Ink(160, 190).Top).Should().BeLessThan(4);
        if (preset == "textWave2") Ink(50, 80).Top.Should().BeGreaterThan(Ink(160, 190).Top + 8);
        if (preset == "textDoubleWave1") Ink(24, 42).Top.Should().BeLessThan(Ink(78, 96).Top - 4);
        if (preset == "textWave4") Ink(24, 42).Top.Should().BeGreaterThan(Ink(78, 96).Top + 4);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WordArtGradientSpansTheTextBox(bool warped) => Session.Dispatch(() =>
    {
        var workbook = new Workbook("WordArt");
        var model = new DrawingShapeModel { Kind = DrawingShapeKind.Rectangle, HasFill = false };
        var bounds = new LayoutRect(0, 0, 240, 150);
        var shape = new PageShapeBlock(model.Id, bounds, ShapeGeometryBuilder.Build(model.Kind, bounds),
            DrawingObjectRenderMetadataPlanner.ResolveDrawingShapeRenderMetadata(model, workbook.Theme),
            warped ? "MMMMMMMM" : "MMMM\nMMMM", new PageTextFont("Arial", 36, true, false, new PresentationRgb(230, 0, 0)),
            DrawingShapeTextHAlign.Center, DrawingShapeTextVAnchor.Middle, false)
        {
            BodyClip = bounds,
            WordArt = new PageWordArtTextStyle(new CellColor(230, 0, 0), new CellColor(0, 0, 230), null, 0, false,
                warped ? 0 : 5400000),
            WordArtWarpPreset = warped ? "textWave1" : null
        };
        var layout = new PageContentLayout(1, bounds, bounds, new LayoutRect(0, 0, 0, 0),
            Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [], TextBoxes: [],
            HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []) { Shapes = [shape] };
        var canvas = new PrintPreviewTextCanvas { Width = 240, Height = 150, Background = Brushes.White };
        typeof(MainWindow).GetMethod("RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, workbook]);
        canvas.Measure(new Size(240, 150));
        canvas.Arrange(new Rect(0, 0, 240, 150));
        using var rendered = new RenderTargetBitmap(new PixelSize(240, 150), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        var upperRed = 0;
        var lowerBlue = 0;
        double firstDifference = 0, secondDifference = 0;
        var firstCount = 0;
        var secondCount = 0;
        for (var y = 0; y < 150; y++)
        for (var x = 0; x < 240; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if ((warped ? x < 120 : y < 75) && pixel.Red > pixel.Blue + 60 && pixel.Red > pixel.Green + 60) upperRed++;
            if ((warped ? x >= 120 : y >= 75) && pixel.Blue > pixel.Red + 60 && pixel.Blue > pixel.Green + 60) lowerBlue++;
            if (pixel.Green < 150 && Math.Abs(pixel.Red - pixel.Blue) > 10)
            {
                if (warped ? x < 120 : y < 75) { firstDifference += pixel.Red - pixel.Blue; firstCount++; }
                else { secondDifference += pixel.Red - pixel.Blue; secondCount++; }
            }
        }
        upperRed.Should().BeGreaterThan(100);
        lowerBlue.Should().BeGreaterThan(100);
        var minimumDifference = warped ? 55 : 25;
        (firstDifference / firstCount).Should().BeGreaterThan(minimumDifference);
        (secondDifference / secondCount).Should().BeLessThan(-minimumDifference);
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task WordArtPreviewPaintsGlyphStrokeAndRespectsNoFill() => Session.Dispatch(() =>
    {
        var workbook = new Workbook("WordArt");
        var model = new DrawingShapeModel { Kind = DrawingShapeKind.Rectangle };
        var appearance = DrawingObjectRenderMetadataPlanner.ResolveDrawingShapeRenderMetadata(model, workbook.Theme);
        var bounds = new LayoutRect(0, 0, 120, 90);
        var shape = new PageShapeBlock(model.Id, bounds, ShapeGeometryBuilder.Build(model.Kind, bounds),
            appearance, "OO", new PageTextFont("Arial", 48, true, false, new PresentationRgb(0, 180, 0)),
            DrawingShapeTextHAlign.Center, DrawingShapeTextVAnchor.Middle, false)
        {
            BodyClip = new LayoutRect(0, 0, 240, 90),
            WordArt = new PageWordArtTextStyle(new CellColor(0, 180, 0), null, new CellColor(230, 0, 0), 2, false)
        };
        var secondBounds = new LayoutRect(120, 0, 120, 90);
        var layout = new PageContentLayout(1, new LayoutRect(0, 0, 240, 90), new LayoutRect(0, 0, 240, 90),
            new LayoutRect(0, 0, 0, 0), Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [],
            Charts: [], TextBoxes: [], HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: [])
        {
            Shapes = [shape, shape with { Id = Guid.NewGuid(), Bounds = secondBounds,
                Geometry = ShapeGeometryBuilder.Build(model.Kind, secondBounds),
                WordArt = shape.WordArt! with { HasNoFill = true } }]
        };
        var canvas = new PrintPreviewTextCanvas { Width = 240, Height = 90 };
        typeof(MainWindow).GetMethod("RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, workbook]);
        canvas.Measure(new Size(240, 90));
        canvas.Arrange(new Rect(0, 0, 240, 90));
        using var rendered = new RenderTargetBitmap(new PixelSize(240, 90), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        int Count(int start, int end, bool green)
        {
            var count = 0;
            for (var y = 8; y < 82; y++)
            for (var x = start + 5; x < end - 5; x++)
            {
                var p = bitmap.GetPixel(x, y);
                if (green ? p.Green > p.Red + 50 && p.Green > p.Blue + 50
                          : p.Red > p.Green + 70 && p.Red > p.Blue + 70)
                    count++;
            }
            return count;
        }
        Count(0, 120, true).Should().BeGreaterThan(100);
        Count(0, 120, false).Should().BeGreaterThan(50);
        Count(120, 240, true).Should().Be(0);
        Count(120, 240, false).Should().BeGreaterThan(50);
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task WorksheetPictureCropRendersTheVisibleSourceRange() => Session.Dispatch(() =>
    {
        var imageBytes = CreateFourColumnPng();
        var picture = new PagePictureBlock(
            Guid.NewGuid(),
            new LayoutRect(0, 0, 100, 80),
            new PictureCropRatios(0.25, 0, 0.25, 0),
            imageBytes,
            "image/png");
        var layout = new PageContentLayout(
            1,
            new LayoutRect(0, 0, 100, 80),
            new LayoutRect(0, 0, 100, 80),
            new LayoutRect(0, 0, 0, 0),
            Cells: [],
            GridLines: [],
            ColumnHeadings: [],
            RowHeadings: [],
            Charts: [],
            TextBoxes: [],
            HeaderRuns: [],
            FooterRuns: [],
            Pictures: [picture],
            Comments: []);
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        var canvas = new PrintPreviewTextCanvas { Width = 100, Height = 80 };

        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        renderInstructions.Should().NotBeNull();
        renderInstructions!.Invoke(null, [canvas, instructions, null]);

        canvas.Measure(new Size(100, 80));
        canvas.Arrange(new Rect(0, 0, 100, 80));
        using var rendered = new RenderTargetBitmap(new PixelSize(100, 80), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Should().NotBeNull("the Avalonia print-preview page should rasterize the picture");

        var left = bitmap!.GetPixel(10, 40);
        var right = bitmap.GetPixel(90, 40);
        ((int)left.Green).Should().BeGreaterThan(left.Red + 80,
            "the left sample should come from the green source column after cropping");
        ((int)right.Red).Should().BeGreaterThan(right.Green + 80,
            "the right sample should come from the red source column after cropping");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task WorksheetPictureTransformsAndClipsToPageBody() => Session.Dispatch(() =>
    {
        var picture = new PagePictureBlock(
            Guid.NewGuid(), new LayoutRect(20, 20, 100, 80), default, CreateFourColumnPng(), "image/png")
        {
            RotationDegrees = 90,
            FlipHorizontal = true,
            BodyClip = new LayoutRect(50, 15, 40, 90)
        };
        var layout = new PageContentLayout(
            1, new LayoutRect(0, 0, 140, 120), new LayoutRect(0, 0, 140, 120), new LayoutRect(0, 0, 0, 0),
            Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [], TextBoxes: [],
            HeaderRuns: [], FooterRuns: [], Pictures: [picture], Comments: []);
        var canvas = new PrintPreviewTextCanvas { Width = 140, Height = 120 };
        var renderInstructions = typeof(MainWindow).GetMethod("RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        renderInstructions.Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, null]);
        canvas.Measure(new Size(140, 120));
        canvas.Arrange(new Rect(0, 0, 140, 120));
        using var rendered = new RenderTargetBitmap(new PixelSize(140, 120), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        var top = bitmap.GetPixel(70, 22);
        var bottom = bitmap.GetPixel(70, 98);
        ((int)top.Red).Should().BeGreaterThan(top.Blue + 80);
        ((int)bottom.Blue).Should().BeGreaterThan(bottom.Red + 80);
        bitmap.GetPixel(40, 60).Should().Be(bitmap.GetPixel(10, 60),
            "the rotated picture must not paint outside the page-body clip");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task CellRangeSnapshotPrintPreviewRendersItsCopiedCellFillsAndText() => Session.Dispatch(() =>
    {
        var workbook = new Workbook { Name = "SnapshotPrintPreview.xlsx" };
        var grid = new DrawingPictureGrid(2, 2,
        [
            new PictureCellSnapshot(0, 0, "red", new CellStyle { FillColor = new CellColor(230, 30, 30) }),
            new PictureCellSnapshot(0, 1, "green", new CellStyle { FillColor = new CellColor(30, 190, 60) }),
        ]);
        var picture = new PagePictureBlock(
            Guid.NewGuid(),
            new LayoutRect(20, 20, 160, 80),
            default,
            [],
            string.Empty)
        {
            CellRangeSnapshot = grid,
        };
        var layout = new PageContentLayout(
            1,
            new LayoutRect(0, 0, 200, 120),
            new LayoutRect(0, 0, 200, 120),
            new LayoutRect(0, 0, 0, 0),
            Cells: [],
            GridLines: [],
            ColumnHeadings: [],
            RowHeadings: [],
            Charts: [],
            TextBoxes: [],
            HeaderRuns: [],
            FooterRuns: [],
            Pictures: [picture],
            Comments: []);
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        var canvas = new PrintPreviewTextCanvas { Width = 200, Height = 120 };
        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        renderInstructions.Should().NotBeNull();
        renderInstructions!.Invoke(null, [canvas, instructions, workbook]);
        canvas.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text)
            .Should().Contain(["red", "green"], "the snapshot should retain the copied cell text");

        canvas.Measure(new Size(200, 120));
        canvas.Arrange(new Rect(0, 0, 200, 120));
        using var rendered = new RenderTargetBitmap(new PixelSize(200, 120), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Should().NotBeNull("the cell-range snapshot page should rasterize");

        var redCell = bitmap!.GetPixel(70, 30);
        ((int)redCell.Red).Should().BeGreaterThan(redCell.Green + 100,
            "the first copied cell should retain its red fill");
        var greenCell = bitmap.GetPixel(150, 30);
        ((int)greenCell.Green).Should().BeGreaterThan(greenCell.Red + 100,
            "the adjacent copied cell should retain its green fill");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task PrintPreviewPaintsOverlappingDrawingObjectsInBackToFrontOrder() => Session.Dispatch(() =>
    {
        var textBoxId = Guid.NewGuid();
        var pictureId = Guid.NewGuid();
        var textBox = new PageTextBoxBlock(
            textBoxId,
            new LayoutRect(20, 20, 80, 80),
            new LayoutRect(20, 20, 80, 80),
            string.Empty,
            new PresentationRgb(30, 70, 220),
            255,
            null,
            0,
            new PageTextFont("Arial", 12, false, false, new PresentationRgb(0, 0, 0)));
        var picture = new PagePictureBlock(
            pictureId,
            new LayoutRect(20, 20, 80, 80),
            default,
            [],
            string.Empty)
        {
            CellRangeSnapshot = new DrawingPictureGrid(1, 1,
            [
                new PictureCellSnapshot(0, 0, string.Empty, new CellStyle { FillColor = new CellColor(30, 190, 60) }),
            ]),
        };

        var pictureOnTop = RenderPreviewCenterPixel(
            textBox,
            picture,
            [new(SelectionPaneObjectKind.TextBox, textBoxId), new(SelectionPaneObjectKind.Picture, pictureId)]);
        pictureOnTop.Green.Should().BeGreaterThan(pictureOnTop.Blue,
            "the cell-range picture is later in the back-to-front order and must cover the text box");

        var textBoxOnTop = RenderPreviewCenterPixel(
            textBox,
            picture,
            [new(SelectionPaneObjectKind.Picture, pictureId), new(SelectionPaneObjectKind.TextBox, textBoxId)]);
        textBoxOnTop.Blue.Should().BeGreaterThan(textBoxOnTop.Green,
            "the text box is later in the back-to-front order and must cover the cell-range picture");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task PrintPreviewKeepsChartAndShapeInBackToFrontOrder() => Session.Dispatch(() =>
    {
        var workbook = new Workbook { Name = "PrintPreviewChartShapeOrder.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            Title = string.Empty,
            ShowLegend = false,
            ShowXAxisLabels = false,
            ShowYAxisLabels = false,
            ShowXAxisMajorGridlines = false,
            ShowXAxisMinorGridlines = false,
            ShowYAxisMajorGridlines = false,
            ShowYAxisMinorGridlines = false,
            ChartAreaFillColor = new CellColor(30, 190, 60),
            PlotAreaFillColor = new CellColor(30, 190, 60),
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 3, 2)),
        };
        sheet.Charts.Add(chart);

        var shapeModel = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            AnchorOffsetX = 20,
            AnchorOffsetY = 20,
            Width = 80,
            Height = 80,
            FillColor = new CellColor(220, 40, 35),
            OutlineHasNoFill = true,
        };
        var measurement = new PrintGridMeasurement(0, 0, 120, 120);
        var shape = PageShapeLayoutPlanner.Build(
            [shapeModel], sheet, workbook.Theme, [1], [1], 0, 0, measurement, uniformGrid: true).Single();
        var chartBlock = new PageChartBlock(
            chart.Id,
            new LayoutRect(20, 20, 80, 80),
            new PresentationRgb(30, 190, 60),
            new PresentationRgb(30, 190, 60),
            0,
            []);

        var chartOnTop = RenderPreviewChartShapePixel(
            workbook,
            shape,
            chartBlock,
            [new(SelectionPaneObjectKind.Shape, shape.Id), new(SelectionPaneObjectKind.Chart, chart.Id)]);
        chartOnTop.Green.Should().BeGreaterThan(chartOnTop.Red,
            "the chart's Avalonia Viewbox is later in back-to-front order and covers the shape");

        var shapeOnTop = RenderPreviewChartShapePixel(
            workbook,
            shape,
            chartBlock,
            [new(SelectionPaneObjectKind.Chart, chart.Id), new(SelectionPaneObjectKind.Shape, shape.Id)]);
        shapeOnTop.Red.Should().BeGreaterThan(shapeOnTop.Green,
            "the shape's Avalonia path is later in back-to-front order and covers the chart");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task WorksheetChartPrintPreviewRendersChartSeriesInsteadOfOnlyItsFallbackFrame() => Session.Dispatch(() =>
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sales");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            Title = string.Empty,
            ShowLegend = true,
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 3, 2)),
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(17, 90, 150))],
            DataTable = new ChartDataTableModel { ShowLegendKeys = true, ShowOutline = true },
        };
        sheet.Charts.Add(chart);
        var chartBlock = new PageChartBlock(
            chart.Id,
            new LayoutRect(20, 20, 320, 240),
            new PresentationRgb(255, 255, 255),
            new PresentationRgb(0, 0, 0),
            1,
            []);
        var layout = new PageContentLayout(
            1,
            new LayoutRect(0, 0, 360, 280),
            new LayoutRect(0, 0, 360, 280),
            new LayoutRect(0, 0, 0, 0),
            Cells: [],
            GridLines: [],
            ColumnHeadings: [],
            RowHeadings: [],
            Charts: [chartBlock],
            TextBoxes: [],
            HeaderRuns: [],
            FooterRuns: [],
            Pictures: [],
            Comments: []);
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        var canvas = new PrintPreviewTextCanvas { Width = 360, Height = 280 };

        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        renderInstructions.Should().NotBeNull();
        renderInstructions!.Invoke(null, [canvas, instructions, workbook]);

        var chartVisual = GetScaledChartVisual(canvas);
        var chartLabels = chartVisual.Children.OfType<TextBlock>().Select(text => text.Text).ToArray();
        chartLabels.Should().Contain("Sales", "the print-preview chart visual should retain the enabled series legend");
        chartLabels.Count(label => label == "Sales").Should().BeGreaterThanOrEqualTo(2,
            "the data table retains the series name beside its graphical key");
        chartVisual.Children.OfType<global::Avalonia.Controls.Shapes.Rectangle>()
            .Count(key => key.Width == 8 && key.Height == 8 && key.Fill is not null)
            .Should().BeGreaterThan(0, "the data table paints a series key");

        canvas.Measure(new Size(360, 280));
        canvas.Arrange(new Rect(0, 0, 360, 280));
        using var rendered = new RenderTargetBitmap(new PixelSize(360, 280), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Should().NotBeNull("the Avalonia print-preview page should rasterize the worksheet chart");

        var seriesPixels = 0;
        for (var y = 20; y < 260; y++)
        for (var x = 20; x < 340; x++)
        {
            var pixel = bitmap!.GetPixel(x, y);
            if (pixel.Blue > pixel.Red + 30 && pixel.Blue > pixel.Green + 20)
                seriesPixels++;
        }
        seriesPixels.Should().BeGreaterThan(100,
            "the chart's series bars should render in the page preview instead of leaving only the fallback chart frame");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task FitToWidthPrintPreviewKeepsFarRightWorksheetChartInsideTheRenderedPage() => Session.Dispatch(() =>
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Wide Sales");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
        for (uint column = 3; column <= 20; column++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, column), new TextValue($"Column {column}"));

        var chart = new ChartModel
        {
            Type = ChartType.Column,
            Title = string.Empty,
            ShowLegend = false,
            Left = 1200,
            Top = 50,
            Width = 320,
            Height = 240,
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 3, 2)),
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(17, 90, 150))],
        };
        sheet.Charts.Add(chart);

        using var textMeasurer = new FreeX.App.Avalonia.Pdf.SkiaPdfTextMeasurer();
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, textMeasurer, out var naturalContext)
            .Should().BeTrue("the unscaled wide worksheet should produce a paginated preview");
        naturalContext.PageCount.Should().BeGreaterThan(1,
            "the 20-column worksheet and far-right chart exceed a single natural-width page");
        Enumerable.Range(0, naturalContext.PageCount)
            .Count(pageIndex => naturalContext.BuildPage(pageIndex)?.Charts.Any(block => block.Id == chart.Id) == true)
            .Should().BeGreaterThan(0,
                "the far-right chart should appear on the natural multi-page print preview before scaling is changed");

        sheet.ScaleToFit = new WorksheetScaleToFit(null, FitToPagesWide: 1, FitToPagesTall: null);
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, textMeasurer, out var fitContext)
            .Should().BeTrue("Fit All Columns on One Page should produce a preview context");
        fitContext.PageCount.Should().Be(1,
            "a short worksheet fitted to one page wide should no longer split horizontally");

        var page = fitContext.BuildPage(0);
        page.Should().NotBeNull();
        var chartBlock = page!.Charts.Should().ContainSingle().Which;
        chartBlock.Bounds.Left.Should().BeGreaterThanOrEqualTo(page.PrintableArea.Left);
        chartBlock.Bounds.Top.Should().BeGreaterThanOrEqualTo(page.PrintableArea.Top);
        chartBlock.Bounds.Right.Should().BeLessThanOrEqualTo(page.PrintableArea.Right,
            "the chart's right edge must remain on the fitted printed page");
        chartBlock.Bounds.Bottom.Should().BeLessThanOrEqualTo(page.PrintableArea.Bottom);

        var painting = fitContext.BuildPainting(0);
        painting.Should().NotBeNull();
        var canvas = new PrintPreviewTextCanvas
        {
            Width = painting!.PageBounds.Width,
            Height = painting.PageBounds.Height,
        };
        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        renderInstructions.Should().NotBeNull();
        renderInstructions!.Invoke(null, [canvas, painting.Instructions, workbook]);

        canvas.Measure(new Size(canvas.Width, canvas.Height));
        canvas.Arrange(new Rect(0, 0, canvas.Width, canvas.Height));
        var pixelSize = new PixelSize((int)Math.Ceiling(canvas.Width), (int)Math.Ceiling(canvas.Height));
        using var rendered = new RenderTargetBitmap(pixelSize, new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Should().NotBeNull("the complete fitted print-preview page should rasterize");

        var left = Math.Max(0, (int)Math.Floor(chartBlock.Bounds.Left));
        var top = Math.Max(0, (int)Math.Floor(chartBlock.Bounds.Top));
        var right = Math.Min(pixelSize.Width, (int)Math.Ceiling(chartBlock.Bounds.Right));
        var bottom = Math.Min(pixelSize.Height, (int)Math.Ceiling(chartBlock.Bounds.Bottom));
        var seriesPixels = 0;
        for (var y = top; y < bottom; y++)
        for (var x = left; x < right; x++)
        {
            var pixel = bitmap!.GetPixel(x, y);
            if (pixel.Blue > pixel.Red + 30 && pixel.Blue > pixel.Green + 20)
                seriesPixels++;
        }
        seriesPixels.Should().BeGreaterThan(100,
            "the far-right chart should render its series pixels inside the one-page fit, not just its frame");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task RoundTrippedChartsheetPrintPreviewRendersItsLegend() => Session.Dispatch(() =>
    {
        var fixture = FindRepositoryFile("test-corpus/public/tealeg-xlsx/testchartsheet.xlsx");
        using var stream = File.OpenRead(fixture);
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(stream);
        using var roundTrip = new MemoryStream();
        adapter.Save(workbook, roundTrip);
        roundTrip.Position = 0;
        workbook = adapter.Load(roundTrip);
        var sheet = workbook.Sheets.Single(candidate => candidate.IsChartsheet);
        var maybeChart = sheet.ChartsheetChart;
        maybeChart.Should().NotBeNull();
        var chart = maybeChart!;
        chart.ShowLegend.Should().BeTrue("the source workbook declares a right-side legend");

        using var textMeasurer = new FreeX.App.Avalonia.Pdf.SkiaPdfTextMeasurer();
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, textMeasurer, out var context)
            .Should().BeTrue("the real XLSX chartsheet should produce print-preview pages");
        var page = context.BuildPage(0);
        page.Should().NotBeNull();
        var chartBlock = page!.Charts.Should().ContainSingle().Which;
        chartBlock.Bounds.Left.Should().BeGreaterThanOrEqualTo(page.PrintableArea.Left);
        chartBlock.Bounds.Top.Should().BeGreaterThanOrEqualTo(page.PrintableArea.Top);
        chartBlock.Bounds.Right.Should().BeLessThanOrEqualTo(page.PrintableArea.Right,
            "a chartsheet chart should fit the printable page width");
        chartBlock.Bounds.Bottom.Should().BeLessThanOrEqualTo(page.PrintableArea.Bottom,
            "a chartsheet chart should fit the printable page height");
        var painting = context.BuildPainting(0);
        painting.Should().NotBeNull();
        painting!.Instructions.Should().Contain(instruction => instruction.ChartBlock != null && instruction.ChartBlock.Id == chart.Id,
            "the real page planner should include the chartsheet chart");
        var canvas = new PrintPreviewTextCanvas
        {
            Width = painting.PageBounds.Width,
            Height = painting.PageBounds.Height,
        };
        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        renderInstructions.Should().NotBeNull();
        renderInstructions!.Invoke(null, [canvas, painting.Instructions, workbook]);

        var chartVisual = GetScaledChartVisual(canvas);
        canvas.Measure(new Size(canvas.Width, canvas.Height));
        canvas.Arrange(new Rect(0, 0, canvas.Width, canvas.Height));
        // The chart's automatic title (its <c:title> has no text, so Excel shows the only series'
        // name) also reads "Value"; the legend entry is the right-most one (legendPos="r").
        var valueLabels = chartVisual.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.Text == "Value")
            .ToList();
        valueLabels.Should().HaveCount(2, "the chartsheet shows its automatic series-name title and its legend entry");
        var legendLabel = valueLabels
            .MaxBy(text => text.TranslatePoint(new Point(0, 0), chartVisual)?.X ?? double.MinValue);
        legendLabel.Should().NotBeNull("print preview should retain the chartsheet legend from the loaded workbook");
        var legendOrigin = legendLabel!.TranslatePoint(new Point(0, 0), chartVisual);
        legendOrigin.Should().NotBeNull("the legend should have a position in the rendered chart visual");
        var legendBounds = new Rect(legendOrigin!.Value, legendLabel.Bounds.Size);
        legendBounds.Left.Should().BeGreaterThanOrEqualTo(0);
        legendBounds.Top.Should().BeGreaterThanOrEqualTo(0);
        legendBounds.Right.Should().BeLessThanOrEqualTo(chartVisual.Bounds.Width,
            "the chart visual should not clip the right-side legend within its own bounds");
        legendBounds.Bottom.Should().BeLessThanOrEqualTo(chartVisual.Bounds.Height);

        var pixelSize = new PixelSize((int)Math.Ceiling(canvas.Width), (int)Math.Ceiling(canvas.Height));
        using var rendered = new RenderTargetBitmap(pixelSize, new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Should().NotBeNull("the complete paginated chart page should rasterize");
        var scaledChart = GetScaledChartViewbox(canvas);
        var chartLeft = Canvas.GetLeft(scaledChart);
        var chartTop = Canvas.GetTop(scaledChart);
        var scaleX = scaledChart.Width / chartVisual.Bounds.Width;
        var scaleY = scaledChart.Height / chartVisual.Bounds.Height;
        var left = Math.Max(0, (int)Math.Floor(chartLeft + (legendBounds.Left * scaleX)));
        var top = Math.Max(0, (int)Math.Floor(chartTop + (legendBounds.Top * scaleY)));
        var right = Math.Min(pixelSize.Width, (int)Math.Ceiling(chartLeft + (legendBounds.Right * scaleX)));
        var bottom = Math.Min(pixelSize.Height, (int)Math.Ceiling(chartTop + (legendBounds.Bottom * scaleY)));
        var legendInkPixels = 0;
        for (var y = top; y < bottom; y++)
        for (var x = left; x < right; x++)
        {
            var pixel = bitmap!.GetPixel(x, y);
            if (pixel.Alpha > 0 && pixel.Red < 210 && pixel.Green < 210 && pixel.Blue < 210)
                legendInkPixels++;
        }
        legendInkPixels.Should().BeGreaterThan(5,
            $"the chartsheet legend text should paint inside the visible page bounds (legend={legendBounds}, chart=({chartLeft},{chartTop}) {chartVisual.Bounds}, page={canvas.Bounds}, sample=({left},{top})-({right},{bottom}))");

        sheet.PageOrientation = WorksheetPageOrientation.Landscape;
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, textMeasurer, out var landscapeContext)
            .Should().BeTrue("the round-tripped chartsheet should paginate in landscape too");
        var landscapePage = landscapeContext.BuildPage(0);
        landscapePage.Should().NotBeNull();
        var landscapeChart = landscapePage!.Charts.Should().ContainSingle().Which;
        landscapeChart.Bounds.Left.Should().BeGreaterThanOrEqualTo(landscapePage.PrintableArea.Left);
        landscapeChart.Bounds.Top.Should().BeGreaterThanOrEqualTo(landscapePage.PrintableArea.Top);
        landscapeChart.Bounds.Right.Should().BeLessThanOrEqualTo(landscapePage.PrintableArea.Right);
        landscapeChart.Bounds.Bottom.Should().BeLessThanOrEqualTo(landscapePage.PrintableArea.Bottom);
        return true;
    }, CancellationToken.None);

    private static string FindRepositoryFile(string relativePath) =>
        TestWorkspaceFileLocator.FindFromWorkspaceRoot(relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public Task VolumeStockPrintPreviewRendersVolumePriceAndDataTable() => Session.Dispatch(() =>
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Stock");
        var headers = new[] { "Date", "Volume", "Open", "High", "Low", "Close" };
        for (var index = 0; index < headers.Length; index++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, (uint)index + 1), new TextValue(headers[index]));

        var values = new (string Category, double Volume, double Open, double High, double Low, double Close)[]
        {
            ("D1", 100, 18, 22, 16, 20),
            ("D2", 200, 20, 25, 19, 24),
            ("D3", 300, 22, 27, 21, 26),
        };
        for (var index = 0; index < values.Length; index++)
        {
            var value = values[index];
            var row = (uint)index + 2;
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(value.Category));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(value.Volume));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(value.Open));
            sheet.SetCell(new CellAddress(sheet.Id, row, 4), new NumberValue(value.High));
            sheet.SetCell(new CellAddress(sheet.Id, row, 5), new NumberValue(value.Low));
            sheet.SetCell(new CellAddress(sheet.Id, row, 6), new NumberValue(value.Close));
        }

        var chart = new ChartModel
        {
            Type = ChartType.Stock,
            StockSubtype = StockChartSubtype.VolumeOpenHighLowClose,
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 4, 6)),
            ShowLegend = false,
            DataTable = new ChartDataTableModel { ShowLegendKeys = true, ShowOutline = true },
        };
        sheet.Charts.Add(chart);
        var chartBlock = new PageChartBlock(
            chart.Id,
            new LayoutRect(20, 20, 320, 240),
            new PresentationRgb(255, 255, 255),
            new PresentationRgb(0, 0, 0),
            1,
            []);
        var layout = new PageContentLayout(
            1,
            new LayoutRect(0, 0, 360, 280),
            new LayoutRect(0, 0, 360, 280),
            new LayoutRect(0, 0, 0, 0),
            Cells: [],
            GridLines: [],
            ColumnHeadings: [],
            RowHeadings: [],
            Charts: [chartBlock],
            TextBoxes: [],
            HeaderRuns: [],
            FooterRuns: [],
            Pictures: [],
            Comments: []);
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        var canvas = new PrintPreviewTextCanvas { Width = 360, Height = 280 };
        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        renderInstructions.Should().NotBeNull();
        renderInstructions!.Invoke(null, [canvas, instructions, workbook]);

        GetScaledChartVisual(canvas).GetVisualDescendants().OfType<TextBlock>()
            .Select(text => text.Text)
            .Should().Contain(["Volume", "Open", "High", "Low", "Close", "100", "27"]);
        GetScaledChartVisual(canvas).GetVisualDescendants()
            .OfType<global::Avalonia.Controls.Shapes.Rectangle>()
            .Count(key => key.Width == 8 && key.Height == 8 && key.Fill is not null)
            .Should().BeGreaterThanOrEqualTo(5, "each stock data-table dimension has a graphical key");

        canvas.Measure(new Size(360, 280));
        canvas.Arrange(new Rect(0, 0, 360, 280));
        using var rendered = new RenderTargetBitmap(new PixelSize(360, 280), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Should().NotBeNull("the Avalonia print-preview page should rasterize the volume-stock chart");
        bitmap!.Pixels.Count(pixel => pixel == new SKColor(21, 96, 130)).Should().BeGreaterThan(80,
            "the print-preview visual should include the Accent 1 volume columns");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task WaterfallPrintPreviewRendersIncreaseDecreaseAndTotalBars() => Session.Dispatch(() =>
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Cash Flow");
        var headers = new[] { "Stage", "Cash Flow" };
        for (var index = 0; index < headers.Length; index++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, (uint)index + 1), new TextValue(headers[index]));

        var values = new (string Category, double Amount)[]
        {
            ("Opening", 100),
            ("Costs", -30),
            ("Growth", 50),
            ("Ending", 120),
        };
        for (var index = 0; index < values.Length; index++)
        {
            var value = values[index];
            var row = (uint)index + 2;
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(value.Category));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(value.Amount));
        }

        var chart = new ChartModel
        {
            Type = ChartType.Waterfall,
            ShowLegend = false,
            ShowSeriesLines = true,
            WaterfallTotalPointIndices = [0, 3],
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 5, 2)),
        };
        sheet.Charts.Add(chart);
        var chartBlock = new PageChartBlock(
            chart.Id,
            new LayoutRect(20, 20, 320, 240),
            new PresentationRgb(255, 255, 255),
            new PresentationRgb(0, 0, 0),
            1,
            []);
        var layout = new PageContentLayout(
            1,
            new LayoutRect(0, 0, 360, 280),
            new LayoutRect(0, 0, 360, 280),
            new LayoutRect(0, 0, 0, 0),
            Cells: [],
            GridLines: [],
            ColumnHeadings: [],
            RowHeadings: [],
            Charts: [chartBlock],
            TextBoxes: [],
            HeaderRuns: [],
            FooterRuns: [],
            Pictures: [],
            Comments: []);
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        var canvas = new PrintPreviewTextCanvas { Width = 360, Height = 280 };
        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        renderInstructions.Should().NotBeNull();
        renderInstructions!.Invoke(null, [canvas, instructions, workbook]);

        canvas.Measure(new Size(360, 280));
        canvas.Arrange(new Rect(0, 0, 360, 280));
        using var rendered = new RenderTargetBitmap(new PixelSize(360, 280), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Should().NotBeNull("the Avalonia print-preview page should rasterize the waterfall chart");
        bitmap!.Pixels.Count(pixel => pixel == new SKColor(21, 96, 130)).Should().BeGreaterThan(100,
            "the print-preview visual should include Accent 1 positive bars");
        bitmap.Pixels.Count(pixel => pixel == new SKColor(233, 113, 50)).Should().BeGreaterThan(50,
            "the print-preview visual should include the Accent 2 decrease bar");
        bitmap.Pixels.Count(pixel => pixel == new SKColor(25, 107, 36)).Should().BeGreaterThan(50,
            "the print-preview visual should include the Accent 3 total bars");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task PrintPreviewAndPdfRenderDataBarGradientBorderAndAxis() => Session.Dispatch(() =>
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data bars");
        sheet.PrintArea = GridRange.Parse("A1:A2", sheet.Id);
        sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new NumberValue(-100));
        sheet.SetCell(CellAddress.Parse("A2", sheet.Id), new NumberValue(100));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = GridRange.Parse("A1:A2", sheet.Id),
            RuleType = CfRuleType.DataBar,
            DataBarColor = new RgbColor(20, 90, 180),
            DataBarNegativeFillColor = new RgbColor(200, 20, 30),
            DataBarBorderColor = new RgbColor(30, 30, 200),
            DataBarNegativeBorderColor = new RgbColor(120, 20, 180),
            DataBarAxisColor = new RgbColor(0, 150, 50),
            DataBarGradient = true,
            DataBarBorder = true,
            DataBarShowValue = false,
            DataBarMinThresholdType = CfThresholdType.AutoMin,
            DataBarMaxThresholdType = CfThresholdType.AutoMax,
        });

        using var measurer = new SkiaPdfTextMeasurer();
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, measurer, out var context).Should().BeTrue();
        var page = context.BuildPage(0)!;
        var cell = page.Cells.Single(c => c.Row == 1 && c.Column == 1);
        cell.DataBar.Should().NotBeNull();
        cell.DataBar!.Value.AxisFraction.Should().BeApproximately(0.5, 1e-9);
        cell.DataBar.Value.AxisColor.Should().Be(new PresentationRgb(0, 150, 50));
        var painting = context.BuildPainting(0)!;
        painting.Instructions.Should().Contain(i => i.DataBarGradient && i.DataBarIsNegative);
        var canvas = new PrintPreviewTextCanvas
        {
            Width = painting.PageBounds.Width, Height = painting.PageBounds.Height,
            Background = Brushes.White, ClipToBounds = true,
        };
        typeof(MainWindow).GetMethod("RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [canvas, painting.Instructions, workbook]);
        canvas.Measure(new Size(painting.PageBounds.Width, painting.PageBounds.Height));
        canvas.Arrange(new Rect(0, 0, painting.PageBounds.Width, painting.PageBounds.Height));
        using var rendered = new RenderTargetBitmap(
            new PixelSize((int)Math.Ceiling(painting.PageBounds.Width), (int)Math.Ceiling(painting.PageBounds.Height)),
            new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var preview = SKBitmap.Decode(png.ToArray());

        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan, textMeasurer: measurer);
        using var pdf = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(document, dpi: 96).Single());
        foreach (var (output, surface) in new[] { (preview!, "preview"), (pdf!, "PDF") })
        {
            var bounds = cell.Bounds;
            var y = (int)(bounds.Top + bounds.Height / 2);
            var solid = output.GetPixel((int)(bounds.Left + bounds.Width * 0.10), y);
            var faded = output.GetPixel((int)(bounds.Left + bounds.Width * 0.40), y);
            solid.Green.Should().BeLessThan(faded.Green, "negative bars fade toward the zero axis");
            var colors = new List<SKColor>();
            for (var yPixel = (int)bounds.Top; yPixel < (int)bounds.Bottom; yPixel++)
            for (var xPixel = (int)bounds.Left; xPixel < (int)bounds.Right; xPixel++)
                colors.Add(output.GetPixel(xPixel, yPixel));
            var greenest = colors.OrderByDescending(p => p.Green - p.Red).First();
            colors.Should().Contain(p => p.Green > p.Red + 30 && p.Green > p.Blue + 20,
                "the {0} zero axis uses its authored color, strongest green pixel {1}", surface, greenest);
            colors.Should().Contain(p => p.Blue > 100 && p.Red > 70 && p.Green < 70, "the {0} negative border uses its authored color", surface);
        }
        canvas.ReleaseOwnedResources();
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(SparklineKind.Line, false)]
    [InlineData(SparklineKind.Line, true)]
    [InlineData(SparklineKind.Column, false)]
    [InlineData(SparklineKind.WinLoss, false)]
    public Task PrintPreviewRendersSparklineKinds(SparklineKind kind, bool dateAxis) => Session.Dispatch(() =>
    {
        var workbook = new Workbook { Name = $"{kind}PrintPreview.xlsx" };
        var sheet = workbook.AddSheet("Sales");
        sheet.PrintArea = GridRange.Parse("A1:E3", sheet.Id);
        var values = new[] { 2d, -4d, 6d, 1d };
        for (var index = 0; index < values.Length; index++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 1, (uint)index + 1), dateAxis
                ? new NumberValue(new[] { 45000d, 45001d, 45002d, 45100d }[index])
                : new TextValue($"P{index + 1}"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, (uint)index + 1), new NumberValue(values[index]));
        }
        sheet.Sparklines.Add(new SparklineModel
        {
            DataRange = GridRange.Parse("A2:D2", sheet.Id),
            DateAxisRange = dateAxis ? GridRange.Parse("A1:D1", sheet.Id) : null,
            Location = CellAddress.Parse("E2", sheet.Id),
            Kind = kind,
            ShowAxis = true,
            ShowMarkers = kind == SparklineKind.Line,
            ShowNegativePoints = true,
            SeriesColor = new CellColor(21, 96, 130),
            NegativeColor = new CellColor(233, 113, 50),
            AxisColor = new CellColor(89, 89, 89),
            MarkersColor = new CellColor(25, 107, 36),
        });

        using var textMeasurer = new SkiaPdfTextMeasurer();
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, textMeasurer, out var previewContext)
            .Should().BeTrue("the shared print-preview planner should produce a page for the sparkline fixture");
        var painting = previewContext.BuildPainting(0);
        painting.Should().NotBeNull();
        var previewCanvas = new PrintPreviewTextCanvas
        {
            Width = painting!.PageBounds.Width,
            Height = painting.PageBounds.Height,
            Background = Brushes.White,
            ClipToBounds = true,
        };
        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        renderInstructions.Should().NotBeNull();
        renderInstructions!.Invoke(null, [previewCanvas, painting.Instructions, workbook]);
        previewCanvas.Measure(new Size(painting.PageBounds.Width, painting.PageBounds.Height));
        previewCanvas.Arrange(new Rect(0, 0, painting.PageBounds.Width, painting.PageBounds.Height));
        using var rendered = new RenderTargetBitmap(
            new PixelSize((int)Math.Ceiling(painting.PageBounds.Width), (int)Math.Ceiling(painting.PageBounds.Height)),
            new Vector(96, 96));
        rendered.Render(previewCanvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Should().NotBeNull($"the {kind} print-preview visual should rasterize");

        var seriesPixels = bitmap!.Pixels.Count(pixel =>
            pixel.Alpha > 0 && pixel.Blue > 100 && pixel.Green > 50 && pixel.Red < 80);
        seriesPixels.Should().BeGreaterThan(8,
            $"the {kind} sparkline should paint its authored Accent 1 series color");
        var negativePixels = bitmap.Pixels.Count(pixel =>
            pixel.Alpha > 0 && pixel.Red > 170 && pixel.Green is > 60 and < 180 && pixel.Blue < 100);
        negativePixels.Should().BeGreaterThan(0,
            $"the {kind} sparkline should paint the authored negative-point/bar color");
        if (kind == SparklineKind.Line)
        {
            var markerPixels = bitmap.Pixels.Count(pixel =>
                pixel.Alpha > 0 && pixel.Green > 70 && pixel.Green > pixel.Red * 1.5 && pixel.Blue < 100);
            markerPixels.Should().BeGreaterThan(0, "line sparkline markers should appear in the authored marker color");
        }

        var exportPrintPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
            workbook,
            new WorkbookExportPrintIntent(
                WorkbookExportPrintScope.ActiveSheet,
                WorkbookExportPrintOutputKind.Pdf,
                ActiveSheetIndex: 0));
        exportPrintPlan.IsReady.Should().BeTrue(exportPrintPlan.StatusText);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(exportPrintPlan, workbook);
        pdfPlan.IsReady.Should().BeTrue(pdfPlan.StatusText);
        var pdfDocument = WorkbookPdfContentBuilder.BuildWithPageSetup(
            workbook,
            pdfPlan,
            textMeasurer: textMeasurer);
        var pdfPng = SkiaPdfWriter.RenderPagesToPng(pdfDocument, dpi: 96).Should().ContainSingle().Subject;
        using var pdfBitmap = SKBitmap.Decode(pdfPng);
        pdfBitmap.Should().NotBeNull($"the {kind} production PDF page should rasterize");
        pdfBitmap!.Width.Should().Be(bitmap.Width);
        pdfBitmap.Height.Should().Be(bitmap.Height);
        pdfBitmap.Pixels.Count(pixel => pixel.Alpha > 0 && pixel.Blue > 100 && pixel.Green > 50 && pixel.Red < 80)
            .Should().BeGreaterThan(8, $"the PDF {kind} sparkline should retain its series color");
        pdfBitmap.Pixels.Count(pixel =>
            pixel.Alpha > 0 && pixel.Red > 170 && pixel.Green is > 60 and < 180 && pixel.Blue < 100)
            .Should().BeGreaterThan(0, $"the PDF {kind} sparkline should retain its negative color");
        var sparklineBounds = previewContext.BuildPage(0)!.Sparklines.Should().ContainSingle().Subject.Bounds;
        var left = Math.Clamp((int)Math.Floor(sparklineBounds.Left), 0, bitmap.Width - 1);
        var top = Math.Clamp((int)Math.Floor(sparklineBounds.Top), 0, bitmap.Height - 1);
        var right = Math.Clamp((int)Math.Ceiling(sparklineBounds.Right), left + 1, bitmap.Width);
        var bottom = Math.Clamp((int)Math.Ceiling(sparklineBounds.Bottom), top + 1, bitmap.Height);
        var sparklineGeometryOverlap = CountPixelMaskOverlap(
            bitmap,
            pdfBitmap,
            left,
            top,
            right,
            bottom,
            pixel => pixel.Alpha > 0 && pixel.Blue > 100 && pixel.Green > 50 && pixel.Red < 80);
        sparklineGeometryOverlap.Union.Should().BeGreaterThan(8,
            $"both {kind} outputs should render the sparkline geometry inside its anchored cell");
        sparklineGeometryOverlap.IoU.Should().BeGreaterThan(0.55,
            $"the {kind} preview and PDF sparkline geometry should occupy matching page pixels");
        if (dateAxis)
        {
            previewContext.BuildPage(0)!.Sparklines.Single().DateAxisPositions
                .Should().Equal(45000d, 45001d, 45002d, 45100d);
            foreach (var output in new[] { bitmap, pdfBitmap })
            {
                var middleStart = left + (int)((right - left) * 0.30);
                var middleEnd = left + (int)((right - left) * 0.70);
                var markerPixelsInMiddle = 0;
                var markerPixelsAtLeft = 0;
                for (var y = top; y < bottom; y++)
                for (var x = left; x < right; x++)
                {
                    var pixel = output!.GetPixel(x, y);
                    if (pixel.Alpha == 0 || pixel.Green <= 70 || pixel.Green <= pixel.Red * 1.5 || pixel.Blue >= 100)
                        continue;
                    if (x >= middleStart && x < middleEnd) markerPixelsInMiddle++;
                    if (x < middleStart) markerPixelsAtLeft++;
                }
                markerPixelsAtLeft.Should().BeGreaterThan(0);
                markerPixelsInMiddle.Should().Be(0, "nearby dates cluster their markers at the left edge");
            }
        }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task PiePrintPreviewRendersMultipleSliceColors() => Session.Dispatch(() =>
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Products");
        var rows = new (string Label, double Value)[]
        {
            ("Product", 0),
            ("Alpha", 10),
            ("Beta", 20),
            ("Gamma", 30),
        };
        for (var index = 0; index < rows.Length; index++)
        {
            var row = (uint)index + 1;
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(rows[index].Label));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(rows[index].Value));
        }

        var chart = new ChartModel
        {
            Type = ChartType.Pie,
            ShowLegend = false,
            ShowDataLabels = true,
            ShowDataLabelCategoryName = true,
            DataLabelPosition = ChartDataLabelPosition.OutsideEnd,
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 4, 2)),
        };
        sheet.Charts.Add(chart);
        var chartBlock = new PageChartBlock(
            chart.Id,
            new LayoutRect(20, 20, 320, 240),
            new PresentationRgb(255, 255, 255),
            new PresentationRgb(0, 0, 0),
            1,
            []);
        var layout = new PageContentLayout(
            1,
            new LayoutRect(0, 0, 360, 280),
            new LayoutRect(0, 0, 360, 280),
            new LayoutRect(0, 0, 0, 0),
            Cells: [],
            GridLines: [],
            ColumnHeadings: [],
            RowHeadings: [],
            Charts: [chartBlock],
            TextBoxes: [],
            HeaderRuns: [],
            FooterRuns: [],
            Pictures: [],
            Comments: []);
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        var canvas = new PrintPreviewTextCanvas { Width = 360, Height = 280 };
        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        renderInstructions.Should().NotBeNull();
        renderInstructions!.Invoke(null, [canvas, instructions, workbook]);

        canvas.Measure(new Size(360, 280));
        canvas.Arrange(new Rect(0, 0, 360, 280));
        using var rendered = new RenderTargetBitmap(new PixelSize(360, 280), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Should().NotBeNull("the Avalonia print-preview page should rasterize the pie chart");
        foreach (var color in new[]
        {
            new SKColor(21, 96, 130),
            new SKColor(233, 113, 50),
            new SKColor(25, 107, 36),
        })
            bitmap!.Pixels.Count(pixel => pixel == color).Should().BeGreaterThan(100,
                $"the print-preview visual should include the pie slice color {color}");
        bitmap!.Pixels.Count(pixel => pixel.Red < 150 && pixel.Green < 150 && pixel.Blue < 150)
            .Should().BeGreaterThan(100,
                "outside category labels and their leader connectors should reach the print-preview raster");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task DoughnutPrintPreviewRendersMultipleSeriesAsConcentricRings() => Session.Dispatch(() =>
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sales");
        var rows = new (string Label, double Current, double Previous)[]
        {
            ("Product", 0, 0),
            ("Alpha", 10, 15),
            ("Beta", 20, 25),
            ("Gamma", 30, 35),
        };
        for (var index = 0; index < rows.Length; index++)
        {
            var row = (uint)index + 1;
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(rows[index].Label));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(rows[index].Current));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(rows[index].Previous));
        }

        var chart = new ChartModel
        {
            Type = ChartType.Doughnut,
            DoughnutHoleSize = 0.4,
            ShowLegend = false,
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 4, 3)),
        };
        sheet.Charts.Add(chart);
        using var bitmap = RenderPreviewChart(workbook, chart);
        var centerX = 180;
        var centerY = 140;
        int PixelsInBand(double radius, double tolerance)
        {
            var count = 0;
            for (var y = centerY - (int)radius - 5; y <= centerY + (int)radius + 5; y++)
            for (var x = centerX - (int)radius - 5; x <= centerX + (int)radius + 5; x++)
            {
                var distance = Math.Sqrt(Math.Pow(x - centerX, 2) + Math.Pow(y - centerY, 2));
                if (Math.Abs(distance - radius) <= tolerance && bitmap.GetPixel(x, y) != SKColors.White)
                    count++;
            }
            return count;
        }

        PixelsInBand(42, 4).Should().BeGreaterThan(100,
            "the print preview should render the first data series as an inner ring");
        PixelsInBand(78, 4).Should().BeGreaterThan(100,
            "the print preview should render the second data series as an outer ring");
        bitmap.GetPixel(centerX, centerY).Should().Be(SKColors.White,
            "the configured doughnut hole should stay clear of all series rings");
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.PercentStackedColumn)]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.ThreeDPie)]
    [InlineData(ChartType.Doughnut)]
    [InlineData(ChartType.Bar)]
    [InlineData(ChartType.StackedBar)]
    [InlineData(ChartType.PercentStackedBar)]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    [InlineData(ChartType.Area)]
    [InlineData(ChartType.StackedArea)]
    [InlineData(ChartType.PercentStackedArea)]
    [InlineData(ChartType.Radar)]
    [InlineData(ChartType.Funnel)]
    [InlineData(ChartType.Histogram)]
    [InlineData(ChartType.Pareto)]
    [InlineData(ChartType.BoxAndWhisker)]
    [InlineData(ChartType.Treemap)]
    [InlineData(ChartType.Sunburst)]
    [InlineData(ChartType.Waterfall)]
    [InlineData(ChartType.Surface)]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
    [InlineData(ChartType.ThreeDArea)]
    [InlineData(ChartType.ThreeDLine)]
    [InlineData(ChartType.ThreeDSurface)]
    [InlineData(ChartType.PieOfPie)]
    [InlineData(ChartType.BarOfPie)]
    public Task AdvancedChartFamilyPrintPreviewRendersChartContent(ChartType chartType) => Session.Dispatch(() =>
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sales");
        var rows = new (string Category, double FirstSeries, double SecondSeries)[]
        {
            ("North", 8, 4),
            ("South", 24, 12),
            ("East", 15, 9),
            ("West", 31, 18),
        };
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Costs"));
        for (var index = 0; index < rows.Length; index++)
        {
            var row = (uint)index + 2;
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(rows[index].Category));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(rows[index].FirstSeries));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(rows[index].SecondSeries));
        }

        var chart = new ChartModel
        {
            Type = chartType,
            ShowLegend = false,
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 5, 3)),
        };
        sheet.Charts.Add(chart);

        using var bitmap = RenderPreviewChart(workbook, chart);
        var chartInkPixels = bitmap.Pixels.Count(pixel =>
            pixel.Alpha > 0 && (pixel.Red < 225 || pixel.Green < 225 || pixel.Blue < 225));
        chartInkPixels.Should().BeGreaterThan(300,
            $"the {chartType} print-preview visual should render chart content instead of only its frame fallback");
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Funnel)]
    [InlineData(ChartType.Histogram)]
    [InlineData(ChartType.Pareto)]
    [InlineData(ChartType.BoxAndWhisker)]
    [InlineData(ChartType.Treemap)]
    [InlineData(ChartType.Sunburst)]
    [InlineData(ChartType.Surface)]
    [InlineData(ChartType.ThreeDSurface)]
    [InlineData(ChartType.Column)]
    public Task ChartFamily_PrintPreviewAndPdfRastersSharePrintedGeometry(ChartType chartType) => Session.Dispatch(() =>
    {
        var workbook = new Workbook { Name = $"{chartType}RasterParity.xlsx" };
        var sheet = workbook.AddSheet("Sales");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var rows = new (string Category, double Sales, double Costs)[]
        {
            ("North", 8, 4),
            ("South", 24, 12),
            ("East", 15, 9),
            ("West", 31, 18),
        };
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Costs"));
        for (var index = 0; index < rows.Length; index++)
        {
            var row = (uint)index + 2;
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(rows[index].Category));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(rows[index].Sales));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(rows[index].Costs));
        }

        var chart = new ChartModel
        {
            Type = chartType,
            DataRange = GridRange.Parse("A1:C5", sheet.Id),
            // Where the chart printed before anchors used Excel's 64px columns (Left 160 and Width 360
            // in 67.44px columns): inside the A1:H20 print area (8 x 64 = 512px), so it is not clipped.
            Left = 152,
            Top = 100,
            Width = 342,
            Height = 240,
            ShowLegend = false,
            DataTable = new ChartDataTableModel { ShowLegendKeys = true, ShowOutline = true },
            ShowDataLabels = chartType == ChartType.Pie,
            ShowDataLabelCategoryName = chartType == ChartType.Pie,
            DataLabelPosition = ChartDataLabelPosition.OutsideEnd,
        };
        sheet.Charts.Add(chart);

        using var textMeasurer = new SkiaPdfTextMeasurer();
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, textMeasurer, out var previewContext)
            .Should().BeTrue("the shared print-preview planner should produce a page for the fixture");
        var maybePainting = previewContext.BuildPainting(0);
        maybePainting.Should().NotBeNull();
        var painting = maybePainting!;
        var previewCanvas = new PrintPreviewTextCanvas
        {
            Width = painting.PageBounds.Width,
            Height = painting.PageBounds.Height,
            Background = Brushes.White,
            ClipToBounds = true,
        };
        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        renderInstructions.Should().NotBeNull();
        renderInstructions!.Invoke(null, [previewCanvas, painting.Instructions, workbook]);
        previewCanvas.Measure(new Size(painting.PageBounds.Width, painting.PageBounds.Height));
        previewCanvas.Arrange(new Rect(0, 0, painting.PageBounds.Width, painting.PageBounds.Height));
        using var renderedPreview = new RenderTargetBitmap(
            new PixelSize((int)Math.Ceiling(painting.PageBounds.Width), (int)Math.Ceiling(painting.PageBounds.Height)),
            new Vector(96, 96));
        renderedPreview.Render(previewCanvas);
        using var previewPng = new MemoryStream();
        renderedPreview.Save(previewPng);
        using var previewBitmap = SKBitmap.Decode(previewPng.ToArray());
        previewBitmap.Should().NotBeNull("the production Avalonia preview page should rasterize");

        var exportPrintPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
            workbook,
            new WorkbookExportPrintIntent(
                WorkbookExportPrintScope.ActiveSheet,
                WorkbookExportPrintOutputKind.Pdf,
                ActiveSheetIndex: 0));
        exportPrintPlan.IsReady.Should().BeTrue(exportPrintPlan.StatusText);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(exportPrintPlan, workbook);
        pdfPlan.IsReady.Should().BeTrue(pdfPlan.StatusText);
        var pdfDocument = WorkbookPdfContentBuilder.BuildWithPageSetup(
            workbook,
            pdfPlan,
            textMeasurer: textMeasurer);
        var pdfPage = pdfDocument.Pages.Should().ContainSingle().Subject;
        var pdfPng = SkiaPdfWriter.RenderPagesToPng(pdfDocument, dpi: 96).Should().ContainSingle().Subject;
        using var pdfBitmap = SKBitmap.Decode(pdfPng);
        pdfBitmap.Should().NotBeNull("the matching PDF page should rasterize through the production Skia writer");
        pdfBitmap!.Width.Should().Be(previewBitmap!.Width);
        pdfBitmap.Height.Should().Be(previewBitmap.Height);

        if (Environment.GetEnvironmentVariable("FREEX_PARITY_PREVIEW_PDF_CAPTURE_DIR") is { Length: > 0 } captureDirectory)
        {
            Directory.CreateDirectory(captureDirectory);
            File.WriteAllBytes(Path.Combine(captureDirectory, $"{chartType}-preview.png"), previewPng.ToArray());
            File.WriteAllBytes(Path.Combine(captureDirectory, $"{chartType}-pdf.png"), pdfPng);
        }

        var chartBlock = painting.Instructions
            .Where(instruction => instruction.ChartBlock?.Id == chart.Id)
            .Select(instruction => instruction.ChartBlock)
            .FirstOrDefault();
        chartBlock.Should().NotBeNull("the preview page should place the exact chart fixture on its printed page");
        var bounds = chartBlock!.Bounds;
        var left = Math.Clamp((int)Math.Floor(bounds.Left), 0, previewBitmap.Width - 1);
        var top = Math.Clamp((int)Math.Floor(bounds.Top), 0, previewBitmap.Height - 1);
        var right = Math.Clamp((int)Math.Ceiling(bounds.Right), left + 1, previewBitmap.Width);
        var bottom = Math.Clamp((int)Math.Ceiling(bounds.Bottom), top + 1, previewBitmap.Height);
        HasChartOutlineNearTopEdge(previewBitmap, left, top, right)
            .Should().BeTrue($"Avalonia preview should paint the page-level chart outline ({chartType})");
        HasChartOutlineNearTopEdge(pdfBitmap, left, top, right)
            .Should().BeTrue($"PDF should paint the same page-level chart outline ({chartType})");
        var inkOverlap = CountPixelMaskOverlap(previewBitmap, pdfBitmap, left, top, right, bottom, IsInk);
        var seriesOverlap = CountPixelMaskOverlap(previewBitmap, pdfBitmap, left, top, right, bottom, IsSeriesInk);
        Console.WriteLine(
            $"{chartType}: preview/PDF ink IoU={inkOverlap.IoU:F3}; colored-series IoU={seriesOverlap.IoU:F3}");
        seriesOverlap.Union.Should().BeGreaterThan(300,
            $"both {chartType} outputs should contain printed chart geometry in the same page bounds");
        seriesOverlap.IoU.Should().BeGreaterThan(0.7,
            $"Avalonia preview and PDF colored series geometry should occupy substantially the same printed pixels ({chartType})");
        var chartText = GetScaledChartVisual(previewCanvas).GetVisualDescendants().OfType<TextBlock>().ToArray();
        var previewLabels = chartText.Select(label => label.Text ?? string.Empty).ToArray();
        previewLabels.Should().Contain(label => label.Contains("Sales", StringComparison.Ordinal),
            $"the {chartType} Avalonia chart data table should include its first series");
        previewLabels.Should().Contain(label => label.Contains("Costs", StringComparison.Ordinal),
            $"the {chartType} Avalonia chart data table should include its second series");
        if (OperatingSystem.IsMacOS())
        {
            var dataTableLabels = chartText.Where(label =>
                label.Text?.Contains("Sales", StringComparison.Ordinal) == true ||
                label.Text?.Contains("Costs", StringComparison.Ordinal) == true).ToArray();
            dataTableLabels
                .Should().NotBeEmpty($"the {chartType} Mac chart data table should expose its series labels");
            dataTableLabels
                .Should().OnlyContain(label => label.FontFamily.Name == AvaloniaCompactDialogChrome.MacOsUiFontFamily.Name,
                    $"the {chartType} chart data table should use the Mac UI font chain");
        }
        var pdfLabels = pdfPage.Ops.OfType<PdfText>().Select(label => label.Text).ToArray();
        pdfLabels.Should().Contain(label => label.Contains("Sales", StringComparison.Ordinal),
            $"the {chartType} PDF chart data table should include its first series");
        pdfLabels.Should().Contain(label => label.Contains("Costs", StringComparison.Ordinal),
            $"the {chartType} PDF chart data table should include its second series");
        if (chartType == ChartType.Column)
        {
            var tableTop = top + (bottom - top) * 70 / 100;
            var tableInk = CountPixelMaskOverlap(previewBitmap, pdfBitmap, left, tableTop, right, bottom, IsNeutralInk);
            Console.WriteLine($"Column data table preview/PDF neutral ink IoU={tableInk.IoU:F3}");
            tableInk.Intersection.Should().BeGreaterThan(30,
                "the chart footer should paint corresponding table lines and text in both outputs");
        }
        if (chartType == ChartType.Pie)
        {
            var neutralOverlap = CountPixelMaskOverlap(previewBitmap, pdfBitmap, left, top, right, bottom, IsNeutralInk);
            Console.WriteLine($"Pie outside-label preview/PDF neutral ink IoU={neutralOverlap.IoU:F3}");
            neutralOverlap.Union.Should().BeGreaterThan(60,
                "the pie outside labels and connector strokes should render in both output paths");
            neutralOverlap.IoU.Should().BeGreaterThan(0.2,
                "the pie outside-label and connector ink should occupy corresponding preview/PDF positions");
        }
        return true;
    }, CancellationToken.None);

    private static (int Intersection, int Union, double IoU) CountPixelMaskOverlap(
        SKBitmap preview,
        SKBitmap pdf,
        int left,
        int top,
        int right,
        int bottom,
        Func<SKColor, bool> isIncluded)
    {
        var intersection = 0;
        var union = 0;
        for (var y = top; y < bottom; y++)
        for (var x = left; x < right; x++)
        {
            var previewPixel = preview.GetPixel(x, y);
            var pdfPixel = pdf.GetPixel(x, y);
            var previewIncluded = isIncluded(previewPixel);
            var pdfIncluded = isIncluded(pdfPixel);
            if (previewIncluded || pdfIncluded)
                union++;
            if (previewIncluded && pdfIncluded)
                intersection++;
        }

        return (intersection, union, union == 0 ? 0 : intersection / (double)union);
    }

    private static bool HasChartOutlineNearTopEdge(SKBitmap bitmap, int left, int top, int right)
    {
        var sampleLeft = Math.Clamp((left + right) / 2 - 8, 0, bitmap.Width - 1);
        var sampleRight = Math.Clamp((left + right) / 2 + 8, sampleLeft + 1, bitmap.Width);
        var sampleBottom = Math.Clamp(top + 7, 0, bitmap.Height);
        for (var y = Math.Max(0, top - 3); y < sampleBottom; y++)
        for (var x = sampleLeft; x < sampleRight; x++)
        {
            var color = bitmap.GetPixel(x, y);
            if (color.Red is > 160 and < 250 &&
                Math.Abs(color.Red - color.Green) <= 6 && Math.Abs(color.Green - color.Blue) <= 6)
                return true;
        }

        return false;
    }

    private static bool IsInk(SKColor pixel) =>
        pixel.Alpha > 0 && (pixel.Red < 245 || pixel.Green < 245 || pixel.Blue < 245);

    private static bool IsNeutralInk(SKColor pixel) =>
        IsInk(pixel) && Math.Max(pixel.Red, Math.Max(pixel.Green, pixel.Blue)) -
        Math.Min(pixel.Red, Math.Min(pixel.Green, pixel.Blue)) <= 20;

    private static bool IsSeriesInk(SKColor pixel)
    {
        var darkest = Math.Min(pixel.Red, Math.Min(pixel.Green, pixel.Blue));
        var brightest = Math.Max(pixel.Red, Math.Max(pixel.Green, pixel.Blue));
        return pixel.Alpha > 0 && brightest - darkest >= 24 && darkest < 245;
    }

    private static SKBitmap RenderPreviewChart(Workbook workbook, ChartModel chart)
    {
        var chartBlock = new PageChartBlock(
            chart.Id,
            new LayoutRect(20, 20, 320, 240),
            new PresentationRgb(255, 255, 255),
            new PresentationRgb(0, 0, 0),
            1,
            []);
        var layout = new PageContentLayout(
            1,
            new LayoutRect(0, 0, 360, 280),
            new LayoutRect(0, 0, 360, 280),
            new LayoutRect(0, 0, 0, 0),
            Cells: [],
            GridLines: [],
            ColumnHeadings: [],
            RowHeadings: [],
            Charts: [chartBlock],
            TextBoxes: [],
            HeaderRuns: [],
            FooterRuns: [],
            Pictures: [],
            Comments: []);
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        var canvas = new PrintPreviewTextCanvas { Width = 360, Height = 280 };
        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        renderInstructions.Should().NotBeNull();
        renderInstructions!.Invoke(null, [canvas, instructions, workbook]);

        canvas.Measure(new Size(360, 280));
        canvas.Arrange(new Rect(0, 0, 360, 280));
        using var rendered = new RenderTargetBitmap(new PixelSize(360, 280), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Should().NotBeNull("the Avalonia print-preview page should rasterize the worksheet chart");
        return bitmap!;
    }

    private static byte[] CreateFourColumnPng()
    {
        using var bitmap = new SKBitmap(4, 2);
        var columns = new[]
        {
            new SKColor(20, 40, 220),
            new SKColor(20, 220, 40),
            new SKColor(220, 30, 30),
            new SKColor(220, 30, 30),
        };
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
            bitmap.SetPixel(x, y, columns[x]);

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static Canvas GetScaledChartVisual(Canvas pageCanvas)
    {
        var viewbox = GetScaledChartViewbox(pageCanvas);
        return viewbox.Child as Canvas
            ?? throw new InvalidOperationException("The print-preview chart Viewbox should contain its Avalonia chart canvas.");
    }

    private static Viewbox GetScaledChartViewbox(Canvas pageCanvas) => pageCanvas.Children.OfType<Viewbox>().Single();

    private static SKColor RenderPreviewCenterPixel(
        PageTextBoxBlock textBox,
        PagePictureBlock picture,
        IReadOnlyList<DrawingObjectZOrderEntry> drawingOrder)
    {
        var workbook = new Workbook { Name = "PrintPreviewLayering.xlsx" };
        var layout = new PageContentLayout(
            1,
            new LayoutRect(0, 0, 120, 120),
            new LayoutRect(0, 0, 120, 120),
            new LayoutRect(0, 0, 0, 0),
            Cells: [],
            GridLines: [],
            ColumnHeadings: [],
            RowHeadings: [],
            Charts: [],
            TextBoxes: [textBox],
            HeaderRuns: [],
            FooterRuns: [],
            Pictures: [picture],
            Comments: [])
        {
            DrawingOrder = drawingOrder,
        };
        var canvas = new PrintPreviewTextCanvas { Width = 120, Height = 120 };
        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            ?? throw new InvalidOperationException("The Avalonia print-preview renderer should be available.");
        renderInstructions.Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, workbook]);
        canvas.Measure(new Size(120, 120));
        canvas.Arrange(new Rect(0, 0, 120, 120));
        using var rendered = new RenderTargetBitmap(new PixelSize(120, 120), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())
            ?? throw new InvalidOperationException("The Avalonia print-preview layering sample should rasterize.");
        return bitmap.GetPixel(60, 60);
    }

    private static SKColor RenderPreviewChartShapePixel(
        Workbook workbook,
        PageShapeBlock shape,
        PageChartBlock chart,
        IReadOnlyList<DrawingObjectZOrderEntry> drawingOrder)
    {
        var layout = new PageContentLayout(
            1,
            new LayoutRect(0, 0, 120, 120),
            new LayoutRect(0, 0, 120, 120),
            new LayoutRect(0, 0, 0, 0),
            Cells: [],
            GridLines: [],
            ColumnHeadings: [],
            RowHeadings: [],
            Charts: [chart],
            TextBoxes: [],
            HeaderRuns: [],
            FooterRuns: [],
            Pictures: [],
            Comments: [])
        {
            Shapes = [shape],
            DrawingOrder = drawingOrder,
        };
        var canvas = new PrintPreviewTextCanvas { Width = 120, Height = 120 };
        var renderInstructions = typeof(MainWindow).GetMethod(
            "RenderPreviewInstructions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            ?? throw new InvalidOperationException("The Avalonia print-preview renderer should be available.");
        renderInstructions.Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, workbook]);
        canvas.Children.OfType<Viewbox>().Should().ContainSingle(
            "the chart should use its full Avalonia visual so this check covers real chart/shape stacking");

        canvas.Measure(new Size(120, 120));
        canvas.Arrange(new Rect(0, 0, 120, 120));
        using var rendered = new RenderTargetBitmap(new PixelSize(120, 120), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())
            ?? throw new InvalidOperationException("The Avalonia chart/shape layering sample should rasterize.");
        return bitmap.GetPixel(60, 60);
    }

    [Theory]
    [InlineData("AV office", false)]
    [InlineData("سلام", true)]
    [InlineData("abc שלום 123", false)]
    [InlineData("ABC سلام 123", false)]
    [InlineData("שלום Hello 123", true)]
    public Task StraightWordArtRetainsWholeLineShaping(string text, bool rightToLeft) => Session.Dispatch(() =>
    {
        const int width = 320, height = 80;
        var font = new FontFamily("Arial");
        var type = typeof(MainWindow).Assembly.GetType("FreeX.App.Avalonia.WordArtWarpControl")!;
        var warped = (Control)Activator.CreateInstance(type, text, "textSlantUp", 40d, font,
            FontWeight.Normal, FontStyle.Normal, false, Brushes.Black, null,
            new[] { new DrawingShapeAdjustValue("adj", "val 0") })!;
        type.GetProperty("ParagraphDirections", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(warped, new[] { rightToLeft });
        byte[] Capture(Control control)
        {
            control.Width = width;
            control.Height = height;
            control.Measure(new Size(width, height));
            control.Arrange(new Rect(0, 0, width, height));
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            bitmap.Render(control);
            using var stream = new MemoryStream();
            bitmap.Save(stream);
            return stream.ToArray();
        }

        using var actual = SKBitmap.Decode(Capture(warped))!;
        using var expected = SKBitmap.Decode(Capture(new ShapedLineReference(text, font, rightToLeft)))!;
        var intersection = 0;
        var union = 0;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var a = actual.GetPixel(x, y).Alpha > 100;
            var b = expected.GetPixel(x, y).Alpha > 100;
            if (a && b) intersection++;
            if (a || b) union++;
        }
        union.Should().BeGreaterThan(100);
        (intersection / (double)union).Should().BeGreaterThan(0.85,
            "a straight warp should retain the shaped line's glyphs and positions");
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, false, "שלום")]
    [InlineData(true, false, "שלום")]
    [InlineData(false, true, "שלום")]
    [InlineData(true, true, "שלום")]
    [InlineData(false, false, "سلام")]
    [InlineData(true, false, "سلام")]
    [InlineData(false, true, "سلام")]
    [InlineData(true, true, "سلام")]
    public Task DistributedWorksheetTextPaintsMixedRunsInVisualOrder(bool rtl, bool sheetRtl, string strongRtl) => Session.Dispatch(() =>
    {
        if (!OperatingSystem.IsMacOS()) return true;
        const int width = 400, height = 60;
        var source = new TextBlock
        {
            FontFamily = new FontFamily("Arial"), FontSize = 30,
            FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            TextWrapping = TextWrapping.NoWrap
        };
        void Add(string text, IBrush color) => source.Inlines!.Add(new global::Avalonia.Controls.Documents.Run(text)
            { Foreground = color });
        Add("abc", Brushes.Red);
        Add(" ", Brushes.Black);
        Add(strongRtl, Brushes.Blue);
        Add(" ", Brushes.Black);
        Add("123", Brushes.Green);
        var type = typeof(MainWindow).Assembly.GetType("FreeX.App.Avalonia.DistributedCellText")!;
        var create = type.GetMethod("Create", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public)!;
        var control = (Control)create.Invoke(null, [source, (double)width, (double)height, true, null])!;
        var parent = new Border
        {
            Width = width, Height = height, Child = control,
            FlowDirection = sheetRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };
        parent.Measure(new Size(width, height));
        parent.Arrange(new Rect(0, 0, width, height));
        using var rendered = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        rendered.Render(parent);
        using var stream = new MemoryStream();
        rendered.Save(stream);
        using var bitmap = SKBitmap.Decode(stream.ToArray())!;
        double Center(Func<SKColor, bool> matches)
        {
            long sum = 0, count = 0;
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if (matches(bitmap.GetPixel(x, y))) { sum += x; count++; }
            count.Should().BeGreaterThan(20);
            return sum / (double)count;
        }
        var latin = Center(c => c.Alpha > 100 && c.Red > 180 && c.Green < 80 && c.Blue < 80);
        var hebrew = Center(c => c.Alpha > 100 && c.Blue > 180 && c.Red < 80 && c.Green < 80);
        var digits = Center(c => c.Alpha > 100 && c.Green > 70 && c.Red < 80 && c.Blue < 80);
        if (rtl) { digits.Should().BeLessThan(hebrew); hebrew.Should().BeLessThan(latin); }
        else { latin.Should().BeLessThan(digits); digits.Should().BeLessThan(hebrew); }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task OutlinedWordArtUsesAuthoredParagraphDirections() => Session.Dispatch(() =>
    {
        const int width = 320, height = 120;
        var type = typeof(MainWindow).Assembly.GetType("FreeX.App.Avalonia.WordArtOutlineControl")!;
        var control = (Control)Activator.CreateInstance(type, "שלום Hello 123\nABC سلام 123", 32d,
            new FontFamily("Arial"), FontWeight.Normal, FontStyle.Normal, TextAlignment.Left,
            global::Avalonia.Layout.VerticalAlignment.Top, true, false, Brushes.Black, new Pen(Brushes.Black, 1))!;
        var directions = type.GetProperty("ParagraphDirections", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!;
        byte[] Capture(bool rtl)
        {
            directions.SetValue(control, new[] { rtl, false });
            control.Width = width;
            control.Height = height;
            control.Measure(new Size(width, height));
            control.Arrange(new Rect(0, 0, width, height));
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            bitmap.Render(control);
            using var stream = new MemoryStream();
            bitmap.Save(stream);
            return stream.ToArray();
        }
        using var rtl = SKBitmap.Decode(Capture(true))!;
        using var ltr = SKBitmap.Decode(Capture(false))!;
        var changed = 0;
        var unchangedSecondLine = 0;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var same = rtl.GetPixel(x, y).Equals(ltr.GetPixel(x, y));
            if (y < 40 && !same) changed++;
            if (y >= 45 && y < 80 && same && rtl.GetPixel(x, y).Alpha > 100) unchangedSecondLine++;
        }
        changed.Should().BeGreaterThan(100);
        unchangedSecondLine.Should().BeGreaterThan(100);
        return true;
    }, CancellationToken.None);

    private sealed class ShapedLineReference(string text, FontFamily font, bool rightToLeft) : Control
    {
        public override void Render(DrawingContext context)
        {
            var formatted = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture,
                rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, new Typeface(font), 40, Brushes.Black);
            var geometry = formatted.BuildGeometry(new Point(0, 0));
            using (context.PushTransform(Matrix.CreateScale(
                       Bounds.Width / formatted.WidthIncludingTrailingWhitespace, Bounds.Height / formatted.Height)))
                if (geometry is not null)
                    context.DrawGeometry(Brushes.Black, null, geometry);
        }
    }

}
