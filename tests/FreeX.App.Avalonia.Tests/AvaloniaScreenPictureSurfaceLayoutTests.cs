using System.Reflection;
using System.Threading;

using global::Avalonia.Automation;
using global::Avalonia.Controls;
using global::Avalonia.Headless;

using FluentAssertions;

using FreeX.App.Services;
using FreeX.Core.Model;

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
