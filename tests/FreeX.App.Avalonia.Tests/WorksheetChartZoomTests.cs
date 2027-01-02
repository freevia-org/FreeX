using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FluentAssertions;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class WorksheetChartZoomTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChartScrollOffsetsFollowDisplayedFormulaColumnWidths(bool frozen)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.ColumnWidths[1] = 10;
                sheet.ColumnWidths[2] = 12;
                if (frozen)
                {
                    window.Session.SelectCell(new CellAddress(sheet.Id, 2, 2));
                    window.Session.FreezePanesAtActiveCell().Success.Should().BeTrue();
                }
                window.Session.SetViewportOrigin(3, 3);
                var getOffset = typeof(MainWindow).GetMethod("GetChartScrollOffset", BindingFlags.Instance | BindingFlags.NonPublic)!;
                ((double Body, double PinnedBand) Horizontal, (double Body, double PinnedBand) Vertical) ReadOffset() =>
                    (((double Body, double PinnedBand) Horizontal, (double Body, double PinnedBand) Vertical))getOffset.Invoke(window, [sheet])!;
                var normal = ReadOffset();
                normal.Horizontal.Body.Should().BeGreaterThan(0);
                window.Session.SetShowFormulas(true).Success.Should().BeTrue();
                window.Session.SetViewportOrigin(3, 3);
                var formulas = ReadOffset();
                formulas.Horizontal.Body.Should().BeApproximately(normal.Horizontal.Body * 2, 0.001);
                formulas.Horizontal.PinnedBand.Should().BeApproximately(normal.Horizontal.PinnedBand * 2, 0.001);
                formulas.Vertical.Should().Be(normal.Vertical);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecordedDrawingOrderAppliesAcrossChartsAndShapes(bool frozen)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                var first = new DrawingShapeModel { Anchor = new CellAddress(sheet.Id, 1, 1), Width = 150, Height = 80 };
                var last = new DrawingShapeModel { Anchor = new CellAddress(sheet.Id, 1, 1), Width = 150, Height = 80 };
                var chart = new ChartModel
                {
                    Type = ChartType.Column, Left = 0, Top = 0, Width = 150, Height = 80,
                    DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2))
                };
                sheet.DrawingShapes.Add(first);
                sheet.DrawingShapes.Add(last);
                sheet.Charts.Add(chart);
                var order = new[]
                {
                    new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, first.Id),
                    new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Chart, chart.Id),
                    new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, last.Id)
                };
                sheet.DrawingObjectZOrder.AddRange(order);
                if (frozen)
                {
                    window.Session.SelectCell(new CellAddress(sheet.Id, 2, 2));
                    window.Session.FreezePanesAtActiveCell().Success.Should().BeTrue();
                    window.Session.SetViewportOrigin(3, 3);
                }
                else
                    window.Session.SetViewportOrigin(1, 2);

                var overlay = (Canvas)typeof(MainWindow).GetMethod("BuildDrawingObjectOverlay",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [window.Session.Viewport])!;
                var keys = overlay.Children.Select(child => child.Tag switch
                {
                    DrawingObjectZOrderEntry entry => (DrawingObjectZOrderEntry?)entry,
                    DrawingObjectRenderPlan plan => new DrawingObjectZOrderEntry(plan.Bounds.Kind, plan.Bounds.Id),
                    _ => null
                }).Where(key => key.HasValue).Select(key => key!.Value).ToArray();
                var copies = frozen ? 4 : 1;
                keys.Should().Equal(order.SelectMany(key => Enumerable.Repeat(key, copies)));

                var placeholders = new Canvas { Width = 400, Height = 300 };
                typeof(MainWindow).GetMethod("AddWorksheetObjectPlaceholders", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [placeholders, window.Session.Viewport, false, 1d]);
                typeof(MainWindow).GetMethod("ApplyDrawingObjectZOrder", BindingFlags.Static | BindingFlags.NonPublic)!
                    .Invoke(null, [placeholders, sheet]);
                var placeholderKeys = placeholders.Children.Select(child => child.Tag)
                    .OfType<DrawingObjectZOrderEntry>().ToArray();
                placeholderKeys.Should().Equal(order.SelectMany(key => Enumerable.Repeat(key, copies)));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChartCrossingPaneBoundariesIsClippedInEachBand(bool split)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                var chart = new ChartModel
                {
                    Type = ChartType.Column, Title = "Sales", Left = 0, Top = 0, Width = 150, Height = 80,
                    DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2))
                };
                sheet.Charts.Add(chart);
                if (split)
                    window.Session.SetSplitPanes(2, 2).Success.Should().BeTrue();
                else
                {
                    window.Session.SelectCell(new CellAddress(sheet.Id, 2, 2));
                    window.Session.FreezePanesAtActiveCell().Success.Should().BeTrue();
                }
                window.Session.SetViewportOrigin(3, 3);
                var overlay = new Canvas { Width = 400, Height = 300 };
                typeof(MainWindow).GetMethod("AddChartOverlays", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [overlay, window.Session.Viewport]);
                var layers = overlay.Children.OfType<Canvas>().Where(layer => layer.Clip is not null).ToArray();
                layers.Should().HaveCount(4);
                layers.Should().OnlyContain(layer => layer.Children.OfType<Grid>().Any(child =>
                    AutomationProperties.GetAutomationId(child) == $"Chart{chart.Id:N}"));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(50, ChartType.Column)]
    [InlineData(100, ChartType.Column)]
    [InlineData(200, ChartType.Column)]
    [InlineData(200, ChartType.Waterfall)]
    public async Task ChartAndElementHitTestingUseTheSameUnzoomedCoordinates(int zoom, ChartType type)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                var chart = new ChartModel
                {
                    Type = type, Title = "Sales chart", Width = 400, Height = 300,
                    DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2)),
                };
                sheet.Charts.Add(chart);
                window.Session.SetZoomPercent(zoom).Success.Should().BeTrue();
                var overlay = new Canvas();
                typeof(MainWindow).GetMethod("AddChartOverlays", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [overlay, window.Session.Viewport]);
                var container = overlay.Children.OfType<Grid>().Single(child =>
                    AutomationProperties.GetAutomationId(child) == $"Chart{chart.Id:N}");
                var scale = zoom / 100d;
                container.Width.Should().Be(400 * scale);
                container.Height.Should().Be(300 * scale);
                if (zoom == 100)
                    container.Children[0].Should().BeOfType<Canvas>();
                else
                {
                    var viewbox = container.Children[0].Should().BeOfType<Viewbox>().Subject;
                    viewbox.Stretch.Should().Be(Stretch.Fill);
                    var drawing = viewbox.Child.Should().BeOfType<Canvas>().Subject;
                    drawing.Width.Should().Be(400);
                    drawing.Height.Should().Be(300);
                    viewbox.Measure(new Size(400 * scale, 300 * scale));
                    viewbox.Arrange(new Rect(0, 0, 400 * scale, 300 * scale));
                    var transform = drawing.TransformToVisual(viewbox)!.Value;
                    transform.M11.Should().BeApproximately(scale, 0.001);
                    transform.M22.Should().BeApproximately(scale, 0.001);
                    if (type == ChartType.Waterfall)
                    {
                        var points = container.Children[1].Should().BeOfType<Viewbox>().Subject;
                        points.IsHitTestVisible.Should().BeTrue();
                        var pointCanvas = points.Child.Should().BeOfType<Canvas>().Subject;
                        pointCanvas.Width.Should().Be(400);
                        pointCanvas.Children.OfType<Border>().Should().NotBeEmpty();
                    }
                }

                var maps = (System.Collections.IDictionary)typeof(MainWindow)
                    .GetField("_lastChartElementMaps", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                var map = (ChartElementMap)maps[chart.Id]!;
                map.Width.Should().Be(400);
                map.Height.Should().Be(300);
                var title = new ChartElementRef(ChartElementKind.ChartTitle);
                var center = map.GetHighlightBounds(title).Single().Center;
                var local = MainWindow.ToChartPoint(new Point(center.X * scale, center.Y * scale), scale);
                map.ResolveClick(local, null).Should().Be(title);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
