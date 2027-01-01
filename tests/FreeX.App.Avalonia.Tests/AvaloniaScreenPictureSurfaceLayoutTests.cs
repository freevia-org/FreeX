using System.Reflection;
using System.Threading;

using global::Avalonia;
using global::Avalonia.VisualTree;
using global::Avalonia.Automation;
using global::Avalonia.Controls;
using global::Avalonia.Headless;

using FluentAssertions;

using FreeX.App.Services;
using FreeX.Core.Model;
using SkiaSharp;
using global::Avalonia.Media;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Exercises the source-linked shipping capture surface and its real layout children. These
/// structural headless checks do not claim native raster pixels or OS clipboard delivery.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaScreenPictureSurfaceLayoutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    private const string OverflowText =
        "Screen picture text must continue through the empty neighboring cells without pane clipping";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WorksheetAndCapture_RespectSheetColumnDirection(bool rightToLeft) =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            sheet.IsRightToLeft = rightToLeft;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("First"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Second"));
            var range = Range(sheet, 1, 2);
            window.Session.SelectRange(range);
            window.Session.UpdateViewportSize(300, 600);

            static double CenterX(Border cell, Grid grid) =>
                cell.TranslatePoint(new global::Avalonia.Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), grid)!.Value.X;

            var live = (Grid)window.RebuildSheetGridForTest();
            live.Measure(new global::Avalonia.Size(1000, 500));
            live.Arrange(new global::Avalonia.Rect(0, 0, 1000, 500));
            var liveCells = live.Children.OfType<Grid>().FirstOrDefault() ?? live;
            var liveA = CenterX(Cell(liveCells, "Cell_A1"), live);
            var liveB = CenterX(Cell(liveCells, "Cell_B1"), live);
            (liveA > liveB).Should().Be(rightToLeft);

            var plan = Plan(window, range);
            WithSurface(window, window.Session.BuildScreenPictureViewport(plan), plan, 1, capture =>
            {
                var captureCells = rightToLeft ? capture.Children.OfType<Grid>().Single() : capture;
                var captureA = CenterX(Cell(captureCells, "Cell_A1"), capture);
                var captureB = CenterX(Cell(captureCells, "Cell_B1"), capture);
                (captureA > captureB).Should().Be(rightToLeft);
            });
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WorksheetHost_MapsPointerToDisplayedColumn(bool rightToLeft) =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            sheet.IsRightToLeft = rightToLeft;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("First"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Second"));
            window.Session.UpdateViewportSize(881, 1440);
            window.Show();
            window.Measure(new global::Avalonia.Size(1120, 720));
            window.Arrange(new global::Avalonia.Rect(0, 0, 1120, 720));
            typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, ["Ready"]);
            window.UpdateLayout();

            var host = (Control)typeof(MainWindow).GetField("_sheetGridHost", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(window)!;
            var cells = host.GetVisualDescendants().OfType<Border>().ToArray();
            var resolve = typeof(MainWindow).GetMethod(
                "TryResolveCellAddressFromSheetGridPosition", BindingFlags.Instance | BindingFlags.NonPublic)!;
            double? firstX = null;
            foreach (var column in new uint[] { 1, 2 })
            {
                var cell = cells.Single(control =>
                    AutomationProperties.GetAutomationId(control) == $"Cell_{CellAddress.NumberToColumnName(column)}1");
                var center = new global::Avalonia.Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2);
                var screenPoint = cell.TranslatePoint(center, window)!.Value;
                var hostPoint = cell.TranslatePoint(center, host)!.Value;
                object?[] args = [hostPoint, null];
                ((bool)resolve.Invoke(window, args)!).Should().BeTrue();
                ((CellAddress)args[1]!).Should().Be(new CellAddress(sheet.Id, 1, column));
                if (firstX is { } x)
                    (x > screenPoint.X).Should().Be(rightToLeft);
                else
                    firstX = screenPoint.X;
            }
        });

    [Theory]
    [InlineData(1d)]
    [InlineData(1.5d)]
    public Task CaptureSurface_ContainsCompleteLastCellAfterMixedMetricMinimums(double zoom) =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            var range = Range(sheet, 2, 2);
            window.Session.SelectRange(range);
            var viewport = new ViewportModel(
                Cells: [],
                RowMetrics: [new RowMetric(1, 1, 0), new RowMetric(2, 20, 1)],
                ColMetrics: [new ColMetric(1, 1, 0), new ColMetric(2, 20, 1)]);
            // This is the valid preliminary metric plan, before the surface applies each
            // individual row/column's display minimum. Do not rearrange to this size afterward:
            // the returned surface must expose the complete extent for bitmap allocation.
            var preliminaryPlan = new ScreenPictureViewportPlan(
                range, 21, 21, (int)Math.Ceiling(21 * zoom), (int)Math.Ceiling(21 * zoom), 2, 2);

            WithSurface(window, viewport, preliminaryPlan, zoom, surface =>
            {
                var lastCell = Cell(surface, "Cell_B2");
                lastCell.Bounds.X.Should().BeApproximately(2 * zoom, 0.001);
                lastCell.Bounds.Y.Should().BeApproximately(2 * zoom, 0.001);
                lastCell.Bounds.Width.Should().BeApproximately(20 * zoom, 0.001,
                    "fitting the bitmap must not shrink the final worksheet column");
                lastCell.Bounds.Height.Should().BeApproximately(20 * zoom, 0.001,
                    "fitting the bitmap must not shrink the final worksheet row");
                surface.Bounds.Width.Should().BeGreaterThanOrEqualTo(lastCell.Bounds.Right,
                    "the returned capture bounds must contain the entire final cell");
                surface.Bounds.Height.Should().BeGreaterThanOrEqualTo(lastCell.Bounds.Bottom,
                    "the returned capture bounds must contain the entire final cell");
            });
        });

    [Fact]
    public Task CaptureSurface_RejectsRenderedExtentsAboveRasterBounds() =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            var cases = new[]
            {
                (Viewport: new ViewportModel(
                    Cells: [], RowMetrics: [new RowMetric(1, 20, 0)],
                    ColMetrics: [new ColMetric(1, 1, 0), new ColMetric(2, 8191, 1)]),
                    Range: Range(sheet, 1, 2), Width: 8192, Height: 20),
                (Viewport: new ViewportModel(
                    Cells: [], RowMetrics: [new RowMetric(1, 1, 0), new RowMetric(2, 3999, 1)],
                    ColMetrics: [new ColMetric(1, 4000, 0)]),
                    Range: Range(sheet, 2, 1), Width: 4000, Height: 4000),
            };

            foreach (var item in cases)
            {
                var plan = new ScreenPictureViewportPlan(
                    item.Range, item.Width, item.Height, item.Width, item.Height,
                    item.Viewport.RowMetrics.Count, item.Viewport.ColMetrics.Count);
                var resources = new List<IDisposable>();
                try
                {
                    var factory = typeof(MainWindow).GetMethod(
                        "CreateScreenPictureSurface", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    factory.Invoke(window, [item.Viewport, plan, 1d, resources]).Should().BeNull(
                        "per-cell display minimums must not bypass either bitmap-axis or pixel-count limits");
                }
                finally
                {
                    foreach (var resource in resources)
                        resource.Dispose();
                }
            }
        });

    [Fact]
    public Task CaptureSurface_PaintsOpaqueDrawingAboveCellTextOverflow() =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            sheet.RowHeights[1] = 40;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue(OverflowText));
            var shape = new DrawingShapeModel
            {
                Anchor = new CellAddress(sheet.Id, 1, 2),
                Width = 45,
                Height = 40,
                Kind = DrawingShapeKind.Rectangle,
                HasFill = true,
                FillColor = new CellColor(210, 30, 40),
                OutlineHasNoFill = true,
            };
            sheet.DrawingShapes.Add(shape);
            var range = Range(sheet, 2, 4);
            window.Session.SelectRange(range);
            window.Session.UpdateViewportSize(300, 600);
            window.RebuildSheetGridForTest();
            var plan = Plan(window, range);
            var viewport = window.Session.BuildScreenPictureViewport(plan);

            WithSurface(window, viewport, plan, 1, surface =>
            {
                var overflow = Layer(surface, "WorksheetCellTextOverflowOverlay");
                overflow.Children.Should().NotBeEmpty("this fixture must actually paint text beyond A1");
                var objects = Layer(surface, "ScreenPictureObjectOverlay");
                objects.Children.Should().ContainSingle(control =>
                    AutomationProperties.GetAutomationId(control) == $"ScreenPictureDrawingObjectShape{shape.Id:N}");
                var blankNeighbor = Cell(surface, "Cell_B1");
                overflow.Children.Should().Contain(control =>
                    Canvas.GetLeft(control) < blankNeighbor.Bounds.Right &&
                    Canvas.GetLeft(control) + control.Bounds.Width > blankNeighbor.Bounds.Left,
                    "the text continuation must overlap the cell occupied by the opaque drawing");

                // Avalonia paints ascending ZIndex, then insertion order for equal ZIndex.
                // Accept either valid ordering policy, without requiring a particular magic index.
                var objectsPaintLater = objects.ZIndex > overflow.ZIndex ||
                    (objects.ZIndex == overflow.ZIndex &&
                     surface.Children.IndexOf(objects) > surface.Children.IndexOf(overflow));
                objectsPaintLater.Should().BeTrue(
                    "worksheet objects must cover overflowing cell text, as in the Windows screen surface");
            });
        });

    [Fact]
    public Task CaptureSurface_UsesFlatOverflowWhileLiveGridRetainsFrozenBoundary() =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            sheet.FrozenCols = 1;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue(OverflowText));
            var range = Range(sheet, 1, 3);
            window.Session.SelectRange(range);
            window.Session.UpdateViewportSize(300, 600);
            window.Session.GetEffectiveFrozenCols().Should().Be(1);
            var liveViewport = window.Session.Viewport;
            liveViewport.FrozenPanes.Should().NotBeNull();
            liveViewport.FrozenPanes!.Cols.Should().Be(1);
            AssertLiveGridHasNoCrossPaneOverflow(window);

            var plan = Plan(window, range);
            var captureViewport = window.Session.BuildScreenPictureViewport(plan);
            captureViewport.FrozenPanes.Should().BeNull("a range image has one continuous worksheet surface");

            WithSurface(window, captureViewport, plan, 1, surface =>
            {
                var overflow = Layer(surface, "WorksheetCellTextOverflowOverlay");
                var neighbor = Cell(surface, "Cell_B1");
                overflow.Children.Should().Contain(control =>
                    Canvas.GetLeft(control) < neighbor.Bounds.Right &&
                    Canvas.GetLeft(control) + control.Bounds.Width > neighbor.Bounds.Left,
                    "capture text must continue from A1 into blank B1 despite the live window's frozen column");
            });

            window.Session.Viewport.Should().BeSameAs(liveViewport);
            window.Session.GetEffectiveFrozenCols().Should().Be(1);
            AssertLiveGridHasNoCrossPaneOverflow(window);
        });

    [Fact]
    public Task CaptureSurface_PreservesLiveActiveCellFocusTarget() =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            window.Session.SelectCell(new CellAddress(sheet.Id, 1, 1));
            window.Session.UpdateViewportSize(881, 1440);
            window.RebuildSheetGridForTest();
            var activeBorder = window.ActiveCellBorderForTest;
            activeBorder.Should().NotBeNull();
            var plan = Plan(window, Range(sheet, 3, 3));
            WithSurface(window, window.Session.BuildScreenPictureViewport(plan), plan, 1, _ => { });
            window.ActiveCellBorderForTest.Should().BeSameAs(activeBorder,
                "off-screen picture rendering must not replace the live keyboard focus target");
        });

    [Fact]
    public Task CaptureSurface_PaintsSharedAndSelectionBoundaryBorders() =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            var workbook = window.Session.Workbook;
            var thick = new CellBorder(BorderStyle.Thick, CellColor.Black);
            var thin = new CellBorder(BorderStyle.Thin, new CellColor(255, 0, 0));
            sheet.SetStyleOnly(1, 1, workbook.RegisterStyle(new CellStyle { BorderRight = thick }));
            sheet.SetStyleOnly(1, 2, workbook.RegisterStyle(new CellStyle { BorderLeft = thin, BorderRight = thick }));
            var plan = Plan(window, Range(sheet, 1, 2));
            WithSurface(window, window.Session.BuildScreenPictureViewport(plan), plan, 1, surface =>
            {
                var panels = surface.Children.OfType<CellBorderPanel>().OrderBy(Grid.GetColumn).ToArray();
                panels.Should().HaveCount(2);
                panels.Should().OnlyContain(panel => panel.ZIndex == 40 && !panel.IsHitTestVisible);
                var first = panels[0].Children.OfType<global::Avalonia.Controls.Shapes.Line>().Single();
                var second = panels[1].Children.OfType<global::Avalonia.Controls.Shapes.Line>().ToArray();
                first.StartPoint.X.Should().BeApproximately(panels[0].Bounds.Width, 0.001);
                second.Should().Contain(line => line.StartPoint.X == 0 &&
                    line.StrokeThickness == first.StrokeThickness);
                second.Should().Contain(line => line.StartPoint.X == panels[1].Bounds.Width,
                    "the last selected column retains its outside border");
            });
        });

    [Fact]
    public Task CaptureSurface_PaintsMergedCellPerimeter() =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            var anchor = new CellAddress(sheet.Id, 1, 1);
            var cell = FreeX.Core.Model.Cell.FromValue(new TextValue("Merged"));
            var border = new CellBorder(BorderStyle.Thick, CellColor.Black);
            cell.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle { BorderTop = border, BorderLeft = border });
            sheet.SetCell(anchor, cell);
            sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 2, 2)));
            var range = Range(sheet, 3, 3);
            var plan = Plan(window, range);
            var viewport = window.Session.BuildScreenPictureViewport(plan);
            WithSurface(window, viewport, plan, 1, surface =>
            {
                var perimeter = Layer(surface, "WorksheetMergedBorderPerimeter");
                perimeter.Children.Should().NotBeEmpty("merged cell borders must appear in copied pictures");
                perimeter.Bounds.Width.Should().BeApproximately(Cell(surface, "Cell_A1").Bounds.Width, 0.001);
                perimeter.Bounds.Height.Should().BeApproximately(Cell(surface, "Cell_A1").Bounds.Height, 0.001);
            });
        });

    [Fact]
    public Task CaptureSurface_PreservesBordersOnHiddenMergeBoundaries() =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            var border = new CellBorder(BorderStyle.Thick, CellColor.Black);
            void Style(uint row, uint col, CellStyle style)
            {
                var cell = FreeX.Core.Model.Cell.FromValue(new BlankValue());
                cell.StyleId = window.Session.Workbook.RegisterStyle(style);
                sheet.SetCell(new CellAddress(sheet.Id, row, col), cell);
            }
            Style(2, 1, new CellStyle { BorderBottom = border });
            Style(1, 2, new CellStyle { BorderRight = border });
            sheet.AddMergedRegion(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2)));
            sheet.HiddenRows.Add(2);
            sheet.HiddenCols.Add(2);
            var plan = Plan(window, Range(sheet, 3, 3));
            WithSurface(window, window.Session.BuildScreenPictureViewport(plan), plan, 1, surface =>
            {
                Layer(surface, "WorksheetMergedBorderPerimeter").Children.Should().NotBeEmpty(
                    "the hidden bottom and right boundaries still outline the visible merged cell");
            });
        });

    [Fact]
    public Task CaptureSurface_AnchorsBackgroundAtRangeAndLeavesBlankCellsTransparent() =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            using var image = new SKBitmap(16, 16);
            image.Erase(SKColors.Red);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            sheet.BackgroundImage = new WorksheetBackgroundImage(png.ToArray(), "image/png");
            sheet.RowHeights[2] = 23.5;
            var filledAddress = new CellAddress(sheet.Id, 5, 4);
            var filled = FreeX.Core.Model.Cell.FromValue(new TextValue("fill"));
            filled.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle { FillColor = new CellColor(210, 30, 40) });
            sheet.SetCell(filledAddress, filled);
            var range = new GridRange(new CellAddress(sheet.Id, 5, 3), filledAddress);
            var plan = Plan(window, range);
            var viewport = window.Session.BuildScreenPictureViewport(plan);
            WithSurface(window, viewport, plan, 1, surface =>
            {
                var brush = surface.Children.OfType<Border>().Where(b => !b.IsHitTestVisible)
                    .Select(b => b.Background).OfType<ImageBrush>().Single();
                var bitmap = (global::Avalonia.Media.Imaging.Bitmap)brush.Source!;
                brush.DestinationRect.Rect.Y.Should().Be(83.5 % bitmap.PixelSize.Height);
                Cell(surface, "Cell_C5").Background.Should().BeNull("blank cells expose the worksheet background");
                Cell(surface, "Cell_D5").Background.Should().NotBeNull("authored fills cover the background");
            });
        });

    [Fact]
    public Task CaptureSurface_PaintsObjectsOverlappingFromOutsideSelection() =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            sheet.HiddenRows.Add(2);
            sheet.HiddenCols.Add(2);
            var shape = new DrawingShapeModel
            {
                Anchor = new CellAddress(sheet.Id, 1, 1),
                Width = 150,
                Height = 70,
                AnchorOffsetX = 3,
                AnchorOffsetY = 4
            };
            var outside = new DrawingShapeModel
            {
                Anchor = new CellAddress(sheet.Id, 1, 1),
                Width = 10,
                Height = 10
            };
            sheet.DrawingShapes.Add(shape);
            sheet.DrawingShapes.Add(outside);
            var range = new GridRange(new CellAddress(sheet.Id, 3, 3), new CellAddress(sheet.Id, 4, 4));
            var plan = Plan(window, range);
            var viewport = window.Session.BuildScreenPictureViewport(plan);
            var bounds = viewport.DrawingObjects!.Should().ContainSingle().Subject;
            bounds.Id.Should().Be(shape.Id);
            bounds.Left.Should().BeApproximately(-61, 0.001);
            bounds.Top.Should().BeApproximately(-16, 0.001);
            WithSurface(window, viewport, plan, 1, surface =>
            {
                var overlay = Layer(surface, "ScreenPictureObjectOverlay");
                overlay.Children.Should().ContainSingle(child =>
                    AutomationProperties.GetAutomationId(child) == $"ScreenPictureDrawingObjectShape{shape.Id:N}");
            });
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WorksheetDrawingLayers_ClipFrozenAndSplitBands(bool split) =>
        WithWindow(window =>
        {
            var sheet = AddSheet(window);
            var shape = new DrawingShapeModel
            {
                Anchor = new CellAddress(sheet.Id, 1, 1),
                Width = 150,
                Height = 80
            };
            sheet.DrawingShapes.Add(shape);
            if (split)
                window.Session.SetSplitPanes(2, 2).Success.Should().BeTrue();
            else
            {
                window.Session.SelectCell(new CellAddress(sheet.Id, 2, 2));
                window.Session.FreezePanesAtActiveCell().Success.Should().BeTrue();
            }
            window.Session.SetViewportOrigin(3, 3);
            window.RebuildSheetGridForTest();

            var field = typeof(MainWindow).GetField("_cellAffordanceOverlay", BindingFlags.Instance | BindingFlags.NonPublic);
            var overlay = (Canvas)field!.GetValue(window)!;
            var layers = overlay.Children.OfType<Canvas>().Where(layer => layer.Clip is not null).ToArray();
            layers.Should().HaveCount(4);
            layers.Should().OnlyContain(layer => layer.Children.Count > 0);

            var placeholders = new Canvas { Width = 400, Height = 300 };
            typeof(MainWindow).GetMethod("AddWorksheetObjectPlaceholders", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, [placeholders, window.Session.Viewport, false, 1d]);
            var placeholderLayers = placeholders.Children.OfType<Canvas>().Where(layer => layer.Clip is not null).ToArray();
            placeholderLayers.Should().HaveCount(4);
            placeholderLayers.Should().OnlyContain(layer => layer.Children.Count > 0);
        });

    private static Sheet AddSheet(MainWindow window)
    {
        var sheet = window.Session.Workbook.AddSheet("ScreenSurfaceLayout");
        sheet.ShowHeadings = false;
        window.Session.SelectSheet(sheet.Id);
        return sheet;
    }

    private static GridRange Range(Sheet sheet, uint rows, uint columns) => new(
        new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, rows, columns));

    private static ScreenPictureViewportPlan Plan(MainWindow window, GridRange range)
    {
        ScreenPictureViewportPlanner.TryPlan(
                window.Session.ComputeRangeMetrics, range, 1,
                minimumColumnWidthDip: 2, minimumRowHeightDip: 2, out var plan)
            .Should().BeTrue();
        return plan;
    }

    private static Border Cell(Grid surface, string id) =>
        surface.Children.OfType<Border>().Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static Canvas Layer(Grid surface, string id)
    {
        var matches = surface.Children.OfType<Canvas>()
            .Where(control => AutomationProperties.GetAutomationId(control) == id).ToArray();
        matches.Should().ContainSingle($"the complete capture must contain its {id} layer");
        return matches.Single();
    }

    private static void AssertLiveGridHasNoCrossPaneOverflow(MainWindow window)
    {
        var liveGrid = (Grid)window.RebuildSheetGridForTest();
        liveGrid.Children.OfType<Canvas>().Where(control =>
                AutomationProperties.GetAutomationId(control) == "WorksheetCellTextOverflowOverlay")
            .Should().BeEmpty("the live pane still clips A1 overflow at its frozen-column boundary");
    }

    private static void WithSurface(
        MainWindow window, ViewportModel viewport, ScreenPictureViewportPlan plan, double zoom, Action<Grid> assertions)
    {
        var resources = new List<IDisposable>();
        try
        {
            var factory = typeof(MainWindow).GetMethod(
                "CreateScreenPictureSurface", BindingFlags.Instance | BindingFlags.NonPublic);
            factory.Should().NotBeNull();
            var result = factory!.Invoke(window, [viewport, plan, zoom, resources]);
            result.Should().BeAssignableTo<Grid>();
            assertions((Grid)result!);
        }
        finally
        {
            foreach (var resource in resources)
                resource.Dispose();
        }
    }

    private static Task WithWindow(Action<MainWindow> action) =>
        Session.Dispatch(() =>
        {
            using var temp = new TestTemporaryDirectory("freex-screen-picture-layout-");
            var oldProduct = global::Free.Shared.AppServices.AppProduct.Current;
            var optionsVariable = AppOptionsStore.OptionsPathEnvironmentVariable;
            var colorsVariable = RecentColorsStore.RecentColorsPathEnvironmentVariable;
            var oldOptions = Environment.GetEnvironmentVariable(optionsVariable);
            var oldColors = Environment.GetEnvironmentVariable(colorsVariable);
            MainWindow? window = null;
            try
            {
                var profile = Path.Combine(temp.Path, "profile");
                global::Free.Shared.AppServices.AppProduct.Current = new global::Free.Shared.AppServices.AppProductIdentity(
                    profile, "FREEX_DIAGNOSTICS", "FreeX");
                Environment.SetEnvironmentVariable(optionsVariable, Path.Combine(profile, "options.json"));
                Environment.SetEnvironmentVariable(colorsVariable, Path.Combine(profile, "colors.json"));
                window = new MainWindow([]);
                action(window);
            }
            finally
            {
                try
                {
                    if (window is not null)
                    {
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                    }
                }
                finally
                {
                    global::Free.Shared.AppServices.AppProduct.Current = oldProduct;
                    Environment.SetEnvironmentVariable(optionsVariable, oldOptions);
                    Environment.SetEnvironmentVariable(colorsVariable, oldColors);
                }
            }
            return true;
        }, CancellationToken.None);
}
