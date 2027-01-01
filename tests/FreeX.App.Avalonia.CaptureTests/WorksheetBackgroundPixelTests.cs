using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class WorksheetBackgroundPixelTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WorksheetChart_KeepCategoryOrderOnRightToLeftSheets(bool rightToLeft) =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.IsRightToLeft = rightToLeft;
                sheet.ShowHeadings = false;
                sheet.ShowGridlines = false;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                for (uint i = 0; i < 3; i++)
                {
                    sheet.SetCell(new CellAddress(sheet.Id, i + 2, 1), new TextValue($"Item {i}"));
                    sheet.SetCell(new CellAddress(sheet.Id, i + 2, 2), new NumberValue(10 * (1 << (int)i)));
                }
                sheet.Charts.Add(new ChartModel
                {
                    Title = "Sales", Type = ChartType.Column, Width = 320, Height = 240, ShowLegend = false,
                    DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
                    SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(17, 90, 150))]
                });
                window.Session.UpdateViewportSize(300, 500);
                var root = new global::Avalonia.Controls.Grid
                {
                    FlowDirection = global::Avalonia.Media.FlowDirection.LeftToRight,
                    Children = { window.RebuildSheetGridForTest() }
                };
                root.Measure(new Size(500, 300));
                root.Arrange(new Rect(0, 0, 500, 300));
                using var rendered = new RenderTargetBitmap(new PixelSize(500, 300), new Vector(96, 96));
                rendered.Render(root);
                using var png = new MemoryStream();
                rendered.Save(png);
                using var bitmap = SKBitmap.Decode(png.ToArray());
                var pixels = new List<(int X, int Y)>();
                for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                    if (bitmap.GetPixel(x, y) == new SKColor(17, 90, 150))
                        pixels.Add((x, y));
                pixels.Should().NotBeEmpty("the chart series must render");
                var top = pixels.Min(p => p.Y);
                var bottom = pixels.Max(p => p.Y);
                var upper = pixels.Where(p => p.Y < top + (bottom - top) / 3).Select(p => p.X).ToList();
                var lower = pixels.Where(p => p.Y >= top + (bottom - top) / 3).Select(p => p.X).ToList();
                upper.Should().NotBeEmpty("the tallest column must render");
                lower.Should().NotBeEmpty("the columns must render");
                upper.Average().Should().BeGreaterThan(lower.Average(),
                    "the last category is tallest and remains on the right");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task WorksheetPicture_RetainsAuthoredOrientationOnRightToLeftSheets(bool rightToLeft, bool flipHorizontal) =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            using var source = new SKBitmap(20, 10);
            using (var canvas = new SKCanvas(source))
            using (var paint = new SKPaint { Color = SKColors.Red })
            {
                canvas.Clear(SKColors.Blue);
                canvas.DrawRect(0, 0, 10, 10, paint);
            }
            using var image = SKImage.FromBitmap(source);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.IsRightToLeft = rightToLeft;
                sheet.ShowHeadings = false;
                sheet.ShowGridlines = false;
                sheet.Pictures.Add(new PictureModel
                {
                    Anchor = new CellAddress(sheet.Id, 2, 2),
                    Kind = PictureKind.Image,
                    ImageBytes = encoded.ToArray(),
                    ContentType = "image/png",
                    FlipHorizontal = flipHorizontal,
                    Width = 40,
                    Height = 20
                });
                window.Session.UpdateViewportSize(140, 360);
                var grid = window.RebuildSheetGridForTest();
                var root = new global::Avalonia.Controls.Grid
                {
                    FlowDirection = global::Avalonia.Media.FlowDirection.LeftToRight,
                    Children = { grid }
                };
                root.Measure(new Size(360, 140));
                root.Arrange(new Rect(0, 0, 360, 140));
                using var rendered = new RenderTargetBitmap(new PixelSize(360, 140), new Vector(96, 96));
                rendered.Render(root);
                using var png = new MemoryStream();
                rendered.Save(png);
                using var bitmap = SKBitmap.Decode(png.ToArray());
                var red = new List<int>();
                var blue = new List<int>();
                for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.Red > 240 && pixel.Green < 20 && pixel.Blue < 20) red.Add(x);
                    if (pixel.Blue > 240 && pixel.Red < 20 && pixel.Green < 20) blue.Add(x);
                }
                red.Should().NotBeEmpty("the picture must render");
                blue.Should().NotBeEmpty("the picture must render");
                (red.Average() > blue.Average()).Should().Be(flipHorizontal,
                    "the authored flip determines picture orientation regardless of sheet direction");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BackgroundTilesKeepAuthoredColorOrderOnRightToLeftSheets(bool rightToLeft) =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            using var source = new SKBitmap(18, 12);
            using (var canvas = new SKCanvas(source))
            using (var paint = new SKPaint())
            {
                foreach (var (x, color) in new[] { (0, SKColors.Red), (6, SKColors.Lime), (12, SKColors.Blue) })
                {
                    paint.Color = color;
                    canvas.DrawRect(x, 0, 6, 12, paint);
                }
            }
            using var image = SKImage.FromBitmap(source);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.IsRightToLeft = rightToLeft;
                sheet.ShowHeadings = false;
                sheet.ShowGridlines = false;
                sheet.BackgroundImage = new WorksheetBackgroundImage(encoded.ToArray(), "image/png");
                window.Session.UpdateViewportSize(120, 240);
                var root = new global::Avalonia.Controls.Grid
                {
                    FlowDirection = global::Avalonia.Media.FlowDirection.LeftToRight,
                    Children = { window.RebuildSheetGridForTest() }
                };
                root.Measure(new Size(240, 120));
                root.Arrange(new Rect(0, 0, 240, 120));
                using var rendered = new RenderTargetBitmap(new PixelSize(240, 120), new Vector(96, 96));
                rendered.Render(root);
                using var png = new MemoryStream();
                rendered.Save(png);
                using var bitmap = SKBitmap.Decode(png.ToArray());
                var forward = 0;
                var reverse = 0;
                for (var y = 0; y < bitmap.Height; y++)
                for (var x = 1; x < bitmap.Width - 12; x++)
                {
                    var first = bitmap.GetPixel(x, y);
                    var second = bitmap.GetPixel(x + 6, y);
                    var third = bitmap.GetPixel(x + 12, y);
                    if (first == SKColors.Red && second == SKColors.Lime && third == SKColors.Blue) forward++;
                    if (first == SKColors.Blue && second == SKColors.Lime && third == SKColors.Red) reverse++;
                }
                forward.Should().BeGreaterThan(0, "sheet direction must not mirror the background image");
                reverse.Should().Be(0);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task BackgroundTilePhaseFollowsScrolledRowsAndColumns(bool scrollRows, bool rightToLeft) =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            using var source = new SKBitmap(18, 18);
            using (var canvas = new SKCanvas(source))
            using (var paint = new SKPaint())
            {
                foreach (var (x, color) in new[] { (0, SKColors.Red), (6, SKColors.Lime), (12, SKColors.Blue) })
                {
                    paint.Color = color;
                    canvas.DrawRect(scrollRows ? 0 : x, scrollRows ? x : 0, scrollRows ? 18 : 6, scrollRows ? 6 : 18, paint);
                }
            }
            using var image = SKImage.FromBitmap(source);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.IsRightToLeft = rightToLeft;
                sheet.ShowHeadings = false;
                sheet.ShowGridlines = false;
                sheet.BackgroundImage = new WorksheetBackgroundImage(encoded.ToArray(), "image/png");
                window.Session.UpdateViewportSize(120, 240);

                SKBitmap Render()
                {
                    var grid = window.RebuildSheetGridForTest();
                    grid.Measure(new Size(240, 120));
                    grid.Arrange(new Rect(0, 0, 240, 120));
                    using var rendered = new RenderTargetBitmap(new PixelSize(240, 120), new Vector(96, 96));
                    rendered.Render(grid);
                    using var png = new MemoryStream();
                    rendered.Save(png);
                    return SKBitmap.Decode(png.ToArray());
                }

                using var before = Render();
                window.Session.SetViewportOrigin(scrollRows ? 2u : 1u, scrollRows ? 1u : 2u);
                var offset = scrollRows
                    ? WorksheetBackgroundLayoutPlanner.Rows(sheet, window.Session.Viewport.RowMetrics)[0].Offset
                    : WorksheetBackgroundLayoutPlanner.Columns(sheet, window.Session.Viewport.ColMetrics)[0].Offset;
                using var after = Render();
                // Scrolling moves the cells and their background toward the leading edge: left in a
                // left-to-right sheet, right in a right-to-left one, where A1 is at the right.
                var phase = (int)Math.Round(offset % 18) * (rightToLeft && !scrollRows ? -1 : 1);
                var matches = 0;
                var mismatches = 0;
                for (var coordinate = 40; coordinate < 100; coordinate++)
                {
                    var expected = scrollRows ? before.GetPixel(120, coordinate + phase) : before.GetPixel(110 + coordinate + phase, 60);
                    var actual = scrollRows ? after.GetPixel(120, coordinate) : after.GetPixel(110 + coordinate, 60);
                    // Ignore antialiased boundary pixels.
                    if (expected != SKColors.Red && expected != SKColors.Lime && expected != SKColors.Blue ||
                        actual != SKColors.Red && actual != SKColors.Lime && actual != SKColors.Blue)
                        continue;
                    if (actual == expected) matches++;
                    else mismatches++;
                }
                matches.Should().BeGreaterThan(30);
                mismatches.Should().Be(0, "scrolling preserves the worksheet-anchored tile phase");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task BackgroundTilesRemainVisibleThroughUnfilledCells() =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            using var source = new SKBitmap(8, 8);
            using (var canvas = new SKCanvas(source))
            using (var paint = new SKPaint { Color = SKColors.Red })
            {
                canvas.Clear(SKColors.Blue);
                canvas.DrawRect(0, 0, 4, 8, paint);
            }
            using var image = SKImage.FromBitmap(source);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.ShowHeadings = false;
                sheet.ShowGridlines = false;
                sheet.BackgroundImage = new WorksheetBackgroundImage(encoded.ToArray(), "image/png", "tiles.png");
                window.Session.UpdateViewportSize(160, 240);
                var grid = window.RebuildSheetGridForTest();
                grid.Measure(new Size(240, 160));
                grid.Arrange(new Rect(0, 0, 240, 160));
                using var rendered = new RenderTargetBitmap(new PixelSize(240, 160), new Vector(96, 96));
                rendered.Render(grid);
                using var png = new MemoryStream();
                rendered.Save(png);
                using var bitmap = SKBitmap.Decode(png.ToArray());
                var redPixels = 0;
                var bluePixels = 0;
                var repeatedPixels = 0;
                for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width - 8; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.Red > 240 && pixel.Green < 20 && pixel.Blue < 20)
                        redPixels++;
                    else if (pixel.Blue > 240 && pixel.Green < 20 && pixel.Red < 20)
                        bluePixels++;
                    else
                        continue;
                    if (pixel == bitmap.GetPixel(x + 8, y))
                        repeatedPixels++;
                }
                redPixels.Should().BeGreaterThan(100);
                bluePixels.Should().BeGreaterThan(100);
                repeatedPixels.Should().BeGreaterThan(100, "the image should repeat across unfilled cells");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task WorksheetShape_ClipsRichTextToItsRenderedBounds() =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.ShowHeadings = false;
                sheet.ShowGridlines = false;
                var document = new DrawingShapeTextDocument(Enumerable.Range(0, 12)
                    .Select(_ => new DrawingShapeTextParagraph(
                        [new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "MMMMMMMM",
                            style: new DrawingShapeTextRunStyle(FontSizePoints: 10, Bold: true, Color: new CellColor(255, 0, 0)))])));
                sheet.DrawingShapes.Add(new DrawingShapeModel
                {
                    Anchor = new CellAddress(sheet.Id, 2, 2),
                    Width = 120, Height = 30, Kind = DrawingShapeKind.Rectangle,
                    FillColor = new CellColor(0, 0, 255), ShapeTextDocument = document
                });
                window.Session.UpdateViewportSize(180, 400);
                var root = new global::Avalonia.Controls.Grid { Children = { window.RebuildSheetGridForTest() } };
                root.Measure(new Size(400, 180));
                root.Arrange(new Rect(0, 0, 400, 180));
                using var rendered = new RenderTargetBitmap(new PixelSize(400, 180), new Vector(96, 96));
                rendered.Render(root);
                using var png = new MemoryStream();
                rendered.Save(png);
                using var bitmap = SKBitmap.Decode(png.ToArray());
                var fill = new List<(int X, int Y)>();
                var text = new List<(int X, int Y)>();
                for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.Blue > 240 && pixel.Red < 20 && pixel.Green < 20) fill.Add((x, y));
                    if (pixel.Red > 200 && pixel.Green < 80 && pixel.Blue < 80) text.Add((x, y));
                }
                fill.Should().NotBeEmpty("the authored shape fill must render");
                text.Should().NotBeEmpty("the authored rich text must render");
                var left = fill.Min(p => p.X);
                var right = fill.Max(p => p.X);
                var top = fill.Min(p => p.Y);
                var bottom = fill.Max(p => p.Y);
                // The rectangle geometry is inset from its layout bounds by the outline.
                var outside = text.Count(p => p.X < left - 3 || p.X > right + 3 ||
                    p.Y < top - 3 || p.Y > bottom + 3);
                outside.Should().Be(0, "rich text must stay inside the shape with fill bounds {0},{1} to {2},{3} and text bounds {4},{5} to {6},{7}",
                    left, top, right, bottom, text.Min(p => p.X), text.Min(p => p.Y), text.Max(p => p.X), text.Max(p => p.Y));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);


    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task CenterAcrossSelectionPaintsAtTheSpanCenter(bool rtl, bool scrolled = false) =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            double RenderCenter(bool acrossSelection)
            {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.IsRightToLeft = rtl;
                sheet.ShowHeadings = false;
                sheet.ShowGridlines = false;
                var across = window.Session.Workbook.RegisterStyle(new CellStyle
                {
                    HorizontalAlignment = HorizontalAlignment.CenterAcrossSelection,
                    FontColor = new CellColor(240, 0, 0)
                });
                var center = window.Session.Workbook.RegisterStyle(new CellStyle
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    FontColor = new CellColor(240, 0, 0)
                });
                void Set(uint col, ScalarValue value, StyleId style)
                {
                    var cell = Cell.FromValue(value);
                    cell.StyleId = style;
                    sheet.SetCell(new CellAddress(sheet.Id, 1, col), cell);
                }
                for (uint col = 1; col <= 3; col++)
                    Set(col, col == (acrossSelection ? 1u : 2u) ? new TextValue("Across") : BlankValue.Instance,
                        acrossSelection || col != 2 ? across : center);
                if (acrossSelection)
                    FreeX.Core.Calc.CenterAcrossSelectionPlanner.FindSpan(window.Session.Workbook, sheet, 1, 1)
                        .Should().Be((1u, 3u));
                window.Session.UpdateViewportSize(120, 300);
                if (scrolled)
                    window.Session.SetViewportOrigin(1, 2);

                {
                    var grid = window.RebuildSheetGridForTest();
                    var root = new Grid
                    {
                        FlowDirection = global::Avalonia.Media.FlowDirection.LeftToRight,
                        Children = { grid }
                    };
                    root.Measure(new Size(300, 120));
                    root.Arrange(new Rect(0, 0, 300, 120));
                    using var rendered = new RenderTargetBitmap(new PixelSize(300, 120), new Vector(96, 96));
                    rendered.Render(root);
                    using var png = new MemoryStream();
                    rendered.Save(png);
                    using var bitmap = SKBitmap.Decode(png.ToArray());
                    var red = new List<int>();
                    for (var y = 0; y < bitmap.Height; y++)
                    for (var x = 0; x < bitmap.Width; x++)
                    {
                        var pixel = bitmap.GetPixel(x, y);
                        if (pixel.Red > 180 && pixel.Green < 80 && pixel.Blue < 80) red.Add(x);
                    }
                    red.Should().NotBeEmpty();
                    return red.Average();
                }


            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            }
            var actual = RenderCenter(true);
            var reference = RenderCenter(false);
            actual.Should().BeApproximately(reference, 3);
            return true;
        }, CancellationToken.None);
    [Theory]
    [InlineData(true, false, 0, false)]
    [InlineData(false, true, 0, false)]
    [InlineData(false, false, 45, false)]
    [InlineData(true, false, 0, true)]
    [InlineData(false, true, 0, true)]
    [InlineData(false, false, 45, true)]
    public Task CenterAcrossSelectionUsesCellTextFormatting(bool wrap, bool shrink, int rotation, bool gridlines) =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            (int Left, int Top, int Right, int Bottom) Paint(bool across)
            {
                var window = new MainWindow([]);
                try
                {
                    var sheet = window.Session.ActiveSheet;
                    sheet.ShowHeadings = false;
                    window.Session.SetShowGridlines(gridlines);
                    sheet.RowHeights[1] = 65;
                    var style = window.Session.Workbook.RegisterStyle(new CellStyle
                    {
                        HorizontalAlignment = across ? HorizontalAlignment.CenterAcrossSelection : HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        WrapText = wrap,
                        ShrinkToFit = shrink,
                        TextRotation = rotation,
                        FontColor = new CellColor(240, 0, 0)
                    });
                    for (uint col = 1; col <= 3; col++)
                    {
                        var cell = Cell.FromValue(col == 1 ? new TextValue("A long worksheet heading") : BlankValue.Instance);
                        cell.StyleId = style;
                        sheet.SetCell(new CellAddress(sheet.Id, 1, col), cell);
                    }
                    if (!across)
                        sheet.AddMergedRegion(GridRange.Parse("A1:C1", sheet.Id));
                    // Keep the selection outline off the text under test. A merged A1:C1
                    // selection has a different perimeter from the unmerged A1 selection.
                    window.Session.SelectCell(new CellAddress(sheet.Id, 2, 5));
                    window.Session.UpdateViewportSize(120, 300);
                    var root = new Grid { Children = { window.RebuildSheetGridForTest() } };
                    root.Measure(new Size(300, 120));
                    root.Arrange(new Rect(0, 0, 300, 120));
                    using var rendered = new RenderTargetBitmap(new PixelSize(300, 120), new Vector(96, 96));
                    rendered.Render(root);
                    using var png = new MemoryStream();
                    rendered.Save(png);
                    using var bitmap = SKBitmap.Decode(png.ToArray());
                    var points = new List<(int X, int Y)>();
                    for (var y = 0; y < bitmap.Height; y++)
                    for (var x = 0; x < bitmap.Width; x++)
                    {
                        var pixel = bitmap.GetPixel(x, y);
                        if (pixel.Red > 180 && pixel.Green < 80 && pixel.Blue < 80) points.Add((x, y));
                    }
                    points.Should().NotBeEmpty();
                    return (points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
                }
                finally
                {
                    window.AllowCloseWithoutDirtyPromptForParityCapture();
                    window.Close();
                }
            }

            var actual = Paint(true);
            var expected = Paint(false);
            actual.Left.Should().BeCloseTo(expected.Left, 3);
            actual.Right.Should().BeCloseTo(expected.Right, 3);
            actual.Top.Should().BeCloseTo(expected.Top, 3);
            actual.Bottom.Should().BeCloseTo(expected.Bottom, 3);
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task CenterAcrossSelectionClipsEachSplitPaneSeparately() =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var style = window.Session.Workbook.RegisterStyle(new CellStyle
                {
                    HorizontalAlignment = HorizontalAlignment.CenterAcrossSelection
                });
                for (uint col = 1; col <= 5; col++)
                {
                    var cell = Cell.FromValue(col == 1 ? new TextValue("Across") : BlankValue.Instance);
                    cell.StyleId = style;
                    sheet.SetCell(new CellAddress(sheet.Id, 1, col), cell);
                }
                window.Session.UpdateViewportSize(120, 500);
                window.Session.SetSplitPanes(null, 3u).Success.Should().BeTrue();
                window.Session.SetViewportOrigin(1, 4);
                var split = window.Session.Viewport.SplitPanes!;
                var divider = split.LeftColumns.Count + (window.Session.IsShowingHeadings ? 1 : 0);
                var grid = (Grid)window.RebuildSheetGridForTest();
                var spans = grid.Children.OfType<Border>().Where(b => b.ZIndex == 51)
                    .Select(b => (Start: Grid.GetColumn(b), End: Grid.GetColumn(b) + Grid.GetColumnSpan(b), b.ClipToBounds))
                    .ToArray();
                spans.Should().Contain(s => s.Start < divider && s.End <= divider && s.ClipToBounds);
                spans.Should().Contain(s => s.Start >= divider && s.ClipToBounds);
                spans.Should().OnlyContain(s => s.End <= divider || s.Start >= divider);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

}
