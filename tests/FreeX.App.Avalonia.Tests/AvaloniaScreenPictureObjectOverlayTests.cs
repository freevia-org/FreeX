using System.Reflection;
using System.Threading;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FluentAssertions;

using FreeX.App.Presentation.PageLayout;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaScreenPictureObjectOverlayTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ScreenPictureOverlay_RendersRangeObjectsAndTranslatedChartWithoutSelectionChrome()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var ownedResources = new List<IDisposable>();
            try
            {
                var sheet = window.Session.Workbook.AddSheet("ScreenPictureObjects");
                window.Session.SelectSheet(sheet.Id);
                sheet.ShowHeadings = false;

                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Series"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("North"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("South"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(15));

                var range = new GridRange(
                    new CellAddress(sheet.Id, 5, 3),
                    new CellAddress(sheet.Id, 16, 6));
                window.Session.SelectRange(range);
                var originLeft = ChartAnchorGeometry.SumColumnPixels(sheet, 1, range.Start.Col - 1);
                var originTop = ChartAnchorGeometry.SumRowPixels(sheet, 1, range.Start.Row - 1);
                var chart = new ChartModel
                {
                    Type = ChartType.Column,
                    DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
                    Left = originLeft + 17,
                    Top = originTop + 23,
                    Width = 100,
                    Height = 80,
                };
                sheet.Charts.Add(chart);

                var shape = new DrawingShapeModel
                {
                    Anchor = range.Start,
                    Width = 40,
                    Height = 25,
                    Kind = DrawingShapeKind.Rectangle,
                    RotationDegrees = 30,
                    HasFill = true,
                    FillColor = new CellColor(210, 30, 40),
                    OutlineHasNoFill = true,
                };
                sheet.DrawingShapes.Add(shape);

                ScreenPictureViewportPlanner.TryPlan(
                        window.Session.ComputeRangeMetrics,
                        range,
                        zoomFactor: 1,
                        minimumColumnWidthDip: 0,
                        minimumRowHeightDip: 0,
                        out var plan)
                    .Should().BeTrue();
                var viewport = window.Session.BuildScreenPictureViewport(plan);
                viewport.DrawingObjects.Should().ContainSingle(item => item.Id == shape.Id);
                viewport.ChartDataCells.Should().Contain(item => item.SheetId == sheet.Id && item.Row == 2 && item.Col == 2,
                    "chart source values remain available even though their cells lie outside the copied range");

                var overlay = (Canvas)InvokePrivate(
                    window,
                    "CreateScreenPictureObjectOverlay",
                    viewport,
                    plan,
                    1d,
                    ownedResources)!;

                overlay.IsHitTestVisible.Should().BeFalse();
                overlay.Children.Should().HaveCount(2, "one passive chart and one anchored drawing shape are painted");
                var chartVisual = overlay.Children.Single(child =>
                    (AutomationProperties.GetAutomationId(child) ?? string.Empty)
                    .StartsWith("ScreenPictureChart", StringComparison.Ordinal));
                Canvas.GetLeft(chartVisual).Should().BeApproximately(17, 0.001);
                Canvas.GetTop(chartVisual).Should().BeApproximately(23, 0.001);
                AutomationProperties.GetAutomationId(chartVisual).Should().NotContain("SelectionAdorner");
                foreach (var zoom in new[] { 0.5, 2d })
                {
                    var scaledOverlay = (Canvas)InvokePrivate(window, "CreateScreenPictureObjectOverlay",
                        viewport, plan, zoom, ownedResources)!;
                    var scaledChart = scaledOverlay.Children.Single(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty)
                        .StartsWith("ScreenPictureChart", StringComparison.Ordinal));
                    var viewbox = scaledChart.Should().BeOfType<Viewbox>().Subject;
                    viewbox.Width.Should().Be(100 * zoom);
                    viewbox.Height.Should().Be(80 * zoom);
                    var logicalChart = viewbox.Child.Should().BeOfType<Canvas>().Subject;
                    logicalChart.Width.Should().Be(100);
                    logicalChart.Height.Should().Be(80);
                    Canvas.GetLeft(viewbox).Should().BeApproximately(17 * zoom, 0.001);
                    Canvas.GetTop(viewbox).Should().BeApproximately(23 * zoom, 0.001);
                }
                var originalLeft = chart.Left;
                var displayOptions = GetLiveOptions(window);
                var originalObjectDisplay = displayOptions.ObjectsDisplay;
                try
                {
                    window.Session.SetShowFormulas(true).Success.Should().BeTrue();
                    chart.Left = originLeft * 2 + 17;
                    var formulaViewport = window.Session.BuildScreenPictureViewport(plan);
                    foreach (var display in new[] { AppOptionsObjectDisplay.All, AppOptionsObjectDisplay.Placeholders })
                    {
                        displayOptions.ObjectsDisplay = display;
                        var formulaOverlay = (Canvas)InvokePrivate(window, "CreateScreenPictureObjectOverlay",
                            formulaViewport, plan, 1d, ownedResources)!;
                        var formulaChart = formulaOverlay.Children.Single(child =>
                            (AutomationProperties.GetAutomationId(child) ?? string.Empty).StartsWith(
                                display == AppOptionsObjectDisplay.All ? "ScreenPictureChart" : "ScreenPicturePlaceholderChart",
                                StringComparison.Ordinal));
                        Canvas.GetLeft(formulaChart).Should().BeApproximately(17, 0.001);
                    }
                }
                finally
                {
                    displayOptions.ObjectsDisplay = originalObjectDisplay;
                    chart.Left = originalLeft;
                    window.Session.SetShowFormulas(false);
                }
                var shapeVisual = overlay.Children.Single(child =>
                    (AutomationProperties.GetAutomationId(child) ?? string.Empty)
                    .StartsWith("ScreenPictureDrawingObjectShape", StringComparison.Ordinal));
                overlay.Children.ToList().IndexOf(chartVisual).Should().BeLessThan(overlay.Children.ToList().IndexOf(shapeVisual),
                    "Excel paints charts below shapes when no explicit drawing z-order is present");

                sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, shape.Id));
                sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Chart, chart.Id));
                var explicitlyOrderedOverlay = (Canvas)InvokePrivate(
                    window,
                    "CreateScreenPictureObjectOverlay",
                    viewport,
                    plan,
                    1d,
                    ownedResources)!;
                var explicitlyOrderedShape = explicitlyOrderedOverlay.Children.Single(child =>
                    (AutomationProperties.GetAutomationId(child) ?? string.Empty)
                    .StartsWith("ScreenPictureDrawingObjectShape", StringComparison.Ordinal));
                var explicitlyOrderedChart = explicitlyOrderedOverlay.Children.Single(child =>
                    (AutomationProperties.GetAutomationId(child) ?? string.Empty)
                    .StartsWith("ScreenPictureChart", StringComparison.Ordinal));
                explicitlyOrderedOverlay.Children.ToList().IndexOf(explicitlyOrderedShape)
                    .Should().BeLessThan(explicitlyOrderedOverlay.Children.ToList().IndexOf(explicitlyOrderedChart),
                        "authored drawing-object order overrides the default chart-behind-shapes order");

                var options = GetLiveOptions(window);
                var originalDisplay = options.ObjectsDisplay;
                try
                {
                    options.ObjectsDisplay = AppOptionsObjectDisplay.Placeholders;
                    var placeholders = (Canvas)InvokePrivate(
                        window,
                        "CreateScreenPictureObjectOverlay",
                        viewport,
                        plan,
                        1d,
                        ownedResources)!;
                    placeholders.Children.Should().HaveCount(2);
                    placeholders.Children.Should().OnlyContain(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty).StartsWith("ScreenPicturePlaceholder", StringComparison.Ordinal));
                    var rotatedShape = placeholders.Children.Single(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty).StartsWith("ScreenPicturePlaceholderShape", StringComparison.Ordinal));
                    rotatedShape.RenderTransform.Should().BeOfType<RotateTransform>().Which.Angle.Should().Be(30);
                    rotatedShape.RenderTransformOrigin.Should().Be(new global::Avalonia.RelativePoint(0.5, 0.5, global::Avalonia.RelativeUnit.Relative));
                    var chartPlaceholder = placeholders.Children.Single(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty).StartsWith("ScreenPicturePlaceholderChart", StringComparison.Ordinal));
                    chartPlaceholder.RenderTransform.Should().BeNull();

                    options.ObjectsDisplay = AppOptionsObjectDisplay.Nothing;
                    var hidden = (Canvas)InvokePrivate(
                        window,
                        "CreateScreenPictureObjectOverlay",
                        viewport,
                        plan,
                        1d,
                        ownedResources)!;
                    hidden.Children.Should().BeEmpty("the Excel object-display option hides all drawing layers");
                }
                finally
                {
                    options.ObjectsDisplay = originalDisplay;
                }

                window.Session.SelectedRange.Should().Be(range);
                window.AllowCloseWithoutDirtyPromptForParityCapture();
            }
            finally
            {
                foreach (var resource in ownedResources)
                    resource.Dispose();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ScreenPicturePlaceholders_OmitObjectsOutsideRangeAndKeepIntersectingObjects()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var ownedResources = new List<IDisposable>();
            try
            {
                var sheet = window.Session.Workbook.AddSheet("ScreenPicturePlaceholderBounds");
                window.Session.SelectSheet(sheet.Id);
                sheet.ShowHeadings = false;
                var range = new GridRange(
                    new CellAddress(sheet.Id, 5, 3),
                    new CellAddress(sheet.Id, 8, 6));
                window.Session.SelectRange(range);

                ScreenPictureViewportPlanner.TryPlan(
                        window.Session.ComputeRangeMetrics,
                        range,
                        zoomFactor: 1,
                        minimumColumnWidthDip: 0,
                        minimumRowHeightDip: 0,
                        out var plan)
                    .Should().BeTrue();
                var chartOriginLeft = ChartAnchorGeometry.SumColumnPixels(sheet, 1, range.Start.Col - 1);
                var chartOriginTop = ChartAnchorGeometry.SumRowPixels(sheet, 1, range.Start.Row - 1);
                var intersectingChart = new ChartModel
                {
                    Type = ChartType.Column,
                    Left = chartOriginLeft + plan.WidthDip - 20,
                    Top = chartOriginTop + 10,
                    Width = 60,
                    Height = 50,
                };
                var outsideChart = new ChartModel
                {
                    Type = ChartType.Column,
                    Left = chartOriginLeft + plan.WidthDip + 40,
                    Top = chartOriginTop + 10,
                    Width = 60,
                    Height = 50,
                };
                sheet.Charts.Add(intersectingChart);
                sheet.Charts.Add(outsideChart);

                var intersectingShape = new DrawingShapeModel
                {
                    Anchor = range.Start,
                    AnchorOffsetX = plan.WidthDip - 12,
                    AnchorOffsetY = 10,
                    Width = 32,
                    Height = 28,
                    Kind = DrawingShapeKind.Rectangle,
                };
                var outsideShape = new DrawingShapeModel
                {
                    Anchor = range.Start,
                    AnchorOffsetX = plan.WidthDip + 40,
                    AnchorOffsetY = 10,
                    Width = 32,
                    Height = 28,
                    Kind = DrawingShapeKind.Rectangle,
                };
                sheet.DrawingShapes.Add(intersectingShape);
                sheet.DrawingShapes.Add(outsideShape);

                var viewport = window.Session.BuildScreenPictureViewport(plan);
                viewport.DrawingObjects.Should().Contain(item => item.Id == intersectingShape.Id);
                viewport.DrawingObjects.Should().NotContain(item => item.Id == outsideShape.Id,
                    "a shape wholly outside the copied surface is excluded even when anchored in-range");
                var options = GetLiveOptions(window);
                var originalDisplay = options.ObjectsDisplay;
                try
                {
                    options.ObjectsDisplay = AppOptionsObjectDisplay.Placeholders;
                    var overlay = (Canvas)InvokePrivate(
                        window,
                        "CreateScreenPictureObjectOverlay",
                        viewport,
                        plan,
                        1d,
                        ownedResources)!;
                    var automationIds = overlay.Children
                        .Select(AutomationProperties.GetAutomationId)
                        .ToArray();

                    automationIds.Should().Contain($"ScreenPicturePlaceholderChart{intersectingChart.Id:N}");
                    automationIds.Should().NotContain($"ScreenPicturePlaceholderChart{outsideChart.Id:N}");
                    automationIds.Should().Contain($"ScreenPicturePlaceholderShape{intersectingShape.Id:N}");
                    automationIds.Should().NotContain($"ScreenPicturePlaceholderShape{outsideShape.Id:N}");
                }
                finally
                {
                    options.ObjectsDisplay = originalDisplay;
                }

                window.AllowCloseWithoutDirtyPromptForParityCapture();
            }
            finally
            {
                foreach (var resource in ownedResources)
                    resource.Dispose();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task WorksheetObjectDisplayOption_AppliesAllPlaceholdersAndNothingModes()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("ObjectDisplayModes");
                window.Session.SelectSheet(sheet.Id);
                sheet.ShowHeadings = false;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Series"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("North"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("South"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(15));

                var range = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 8, 4));
                window.Session.SelectRange(range);
                var chart = new ChartModel
                {
                    Type = ChartType.Column,
                    DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
                    Width = 100,
                    Height = 80,
                };
                sheet.Charts.Add(chart);
                var shape = new DrawingShapeModel
                {
                    Anchor = range.Start,
                    Width = 40,
                    Height = 25,
                    Kind = DrawingShapeKind.Rectangle,
                    HasFill = true,
                    FillColor = new CellColor(210, 30, 40),
                    OutlineHasNoFill = true,
                };
                sheet.DrawingShapes.Add(shape);
                var anchor = new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0),
                    new DrawingAnchorPoint(1, 0, 2, 0));
                var ole = new OleObjectModel { Anchor = anchor, FileName = "report.docx" };
                var hiddenOle = new OleObjectModel { Anchor = anchor, IsVisible = false };
                sheet.OleObjects.Add(ole);
                sheet.OleObjects.Add(hiddenOle);
                sheet.DrawingObjectZOrder.Add(new(SelectionPaneObjectKind.OleObject, ole.Id));
                sheet.DrawingObjectZOrder.Add(new(SelectionPaneObjectKind.Shape, shape.Id));
                sheet.DrawingObjectZOrder.Add(new(SelectionPaneObjectKind.Chart, chart.Id));

                ScreenPictureViewportPlanner.TryPlan(
                        window.Session.ComputeRangeMetrics,
                        range,
                        zoomFactor: 1,
                        minimumColumnWidthDip: 0,
                        minimumRowHeightDip: 0,
                        out var plan)
                    .Should().BeTrue();
                var viewport = window.Session.BuildScreenPictureViewport(plan);
                var options = GetLiveOptions(window);
                var originalDisplay = options.ObjectsDisplay;
                try
                {
                    options.ObjectsDisplay = AppOptionsObjectDisplay.All;
                    var all = (Canvas)InvokePrivate(window, "BuildDrawingObjectOverlay", viewport)!;
                    all.Children.Should().Contain(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty) == $"Chart{chart.Id:N}");
                    all.Children.Should().Contain(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty) == $"DrawingObjectShape{shape.Id:N}");

                    options.ObjectsDisplay = AppOptionsObjectDisplay.Placeholders;
                    var placeholders = (Canvas)InvokePrivate(window, "BuildDrawingObjectOverlay", viewport)!;
                    placeholders.Children.Should().Contain(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty) == $"WorksheetPlaceholderChart{chart.Id:N}");
                    placeholders.Children.Should().Contain(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty) == $"WorksheetPlaceholderShape{shape.Id:N}");
                    placeholders.Children.Should().NotContain(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty) == $"Chart{chart.Id:N}");
                    placeholders.Children.Should().Contain(child =>
                        AutomationProperties.GetAutomationId(child) == $"WorksheetPlaceholderOleObject{ole.Id:N}");
                    placeholders.Children.Should().NotContain(child =>
                        AutomationProperties.GetAutomationId(child) == $"WorksheetPlaceholderOleObject{hiddenOle.Id:N}");
                    var resources = new List<IDisposable>();
                    var capture = (Canvas)InvokePrivate(window, "CreateScreenPictureObjectOverlay", viewport, plan, 1d, resources)!;
                    capture.Children.Should().Contain(child =>
                        AutomationProperties.GetAutomationId(child) == $"ScreenPicturePlaceholderOleObject{ole.Id:N}");
                    capture.Children.Should().NotContain(child =>
                        AutomationProperties.GetAutomationId(child) == $"ScreenPicturePlaceholderOleObject{hiddenOle.Id:N}");
                    var captureIds = capture.Children.Select(AutomationProperties.GetAutomationId).ToList();
                    captureIds.IndexOf($"ScreenPicturePlaceholderOleObject{ole.Id:N}").Should()
                        .BeLessThan(captureIds.IndexOf($"ScreenPicturePlaceholderShape{shape.Id:N}"));
                    captureIds.IndexOf($"ScreenPicturePlaceholderShape{shape.Id:N}").Should()
                        .BeLessThan(captureIds.IndexOf($"ScreenPicturePlaceholderChart{chart.Id:N}"));
                    var liveIds = placeholders.Children.Select(AutomationProperties.GetAutomationId).ToList();
                    liveIds.IndexOf($"WorksheetPlaceholderOleObject{ole.Id:N}").Should()
                        .BeLessThan(liveIds.IndexOf($"WorksheetPlaceholderShape{shape.Id:N}"));


                    options.ObjectsDisplay = AppOptionsObjectDisplay.Nothing;
                    var hidden = (Canvas)InvokePrivate(window, "BuildDrawingObjectOverlay", viewport)!;
                    hidden.Children.Should().NotContain(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty) == $"Chart{chart.Id:N}");
                    hidden.Children.Should().NotContain(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty) == $"DrawingObjectShape{shape.Id:N}");
                    hidden.Children.Should().NotContain(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty) == $"WorksheetPlaceholderChart{chart.Id:N}");
                    hidden.Children.Should().NotContain(child =>
                        (AutomationProperties.GetAutomationId(child) ?? string.Empty) == $"WorksheetPlaceholderShape{shape.Id:N}");
                    hidden.Children.Should().NotContain(child =>
                        AutomationProperties.GetAutomationId(child) == $"WorksheetPlaceholderOleObject{ole.Id:N}");
                }
                finally
                {
                    options.ObjectsDisplay = originalDisplay;
                }

                window.AllowCloseWithoutDirtyPromptForParityCapture();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ScreenPictureFilters_UseDrawingHostSheetAndOleUsesAuthoredSize()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var resources = new List<IDisposable>();
            try
            {
                var workbook = window.Session.Workbook;
                var sheet = workbook.AddSheet("DrawingHost");
                var other = workbook.AddSheet("OtherHost");
                window.Session.SelectSheet(sheet.Id);
                var anchor = new DrawingAnchorRange(
                    new DrawingAnchorPoint(1, 0, 1, 0),
                    new DrawingAnchorPoint(1, 20 * 9525, 1, 12 * 9525));
                workbook.Slicers.Add(new SlicerModel { Name = "Here", SourceSheetName = sheet.Name, DrawingAnchor = anchor });
                workbook.Slicers.Add(new SlicerModel { Name = "Elsewhere", SourceSheetName = other.Name, DrawingAnchor = anchor });
                workbook.Timelines.Add(new TimelineModel { Name = "Here", SourceSheetName = sheet.Name, DrawingAnchor = anchor });
                workbook.Timelines.Add(new TimelineModel { Name = "Elsewhere", SourceSheetName = other.Name, DrawingAnchor = anchor });
                sheet.OleObjects.Add(new OleObjectModel { Anchor = anchor });
                var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 8, 6));
                ScreenPictureViewportPlanner.TryPlan(window.Session.ComputeRangeMetrics, range, 1, 0, 0, out var plan).Should().BeTrue();
                var viewport = window.Session.BuildScreenPictureViewport(plan);
                var overlay = (Canvas)InvokePrivate(window, "CreateScreenPictureObjectOverlay", viewport, plan, 1d, resources)!;
                var ids = overlay.Children.Select(AutomationProperties.GetAutomationId).ToArray();
                ids.Should().Contain("SlicerHere").And.Contain("TimelineHere");
                ids.Should().NotContain("SlicerElsewhere").And.NotContain("TimelineElsewhere");
                var ole = overlay.Children.Single(child => child.GetType().Name == "OleObjectPreviewVisual");
                ((Control)ole).Width.Should().BeApproximately(20, 0.01);
                ((Control)ole).Height.Should().BeApproximately(12, 0.01);
            }
            finally
            {
                foreach (var resource in resources)
                    resource.Dispose();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, 0.75)]
    [InlineData(true, 0.75)]
    [InlineData(true, 1.5)]
    public async Task ScreenPictureAnchors_MatchWorksheetGeometryWithFormulaColumns(bool showFormulas, double zoom)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var resources = new List<IDisposable>();
            try
            {
                var workbook = window.Session.Workbook;
                var sheet = window.Session.ActiveSheet;
                var range = new GridRange(new CellAddress(sheet.Id, 5, 3), new CellAddress(sheet.Id, 12, 8));
                window.Session.SelectRange(range);
                window.Session.SetShowFormulas(showFormulas).Success.Should().BeTrue();
                var anchor = new DrawingAnchorRange(
                    new DrawingAnchorPoint(4, 5 * 9525, 5, 3 * 9525),
                    new DrawingAnchorPoint(6, 12 * 9525, 7, 8 * 9525));
                workbook.Slicers.Add(new SlicerModel { Name = "Anchored", SourceSheetName = sheet.Name, DrawingAnchor = anchor });
                workbook.Timelines.Add(new TimelineModel { Name = "Anchored", SourceSheetName = sheet.Name, DrawingAnchor = anchor });
                sheet.OleObjects.Add(new OleObjectModel { Anchor = anchor });
                sheet.FormControls.Add(new FormControlModel
                {
                    Kind = FormControlKind.CheckBox,
                    Anchor = new GridRange(new CellAddress(sheet.Id, 6, 5), new CellAddress(sheet.Id, 7, 6))
                });
                sheet.FormControls.Add(new FormControlModel { Kind = FormControlKind.CheckBox, AnchorOffsets = anchor });

                ScreenPictureViewportPlanner.TryPlan(window.Session.ComputeRangeMetrics, range, zoom, 0, 0, out var plan).Should().BeTrue();
                var viewport = window.Session.BuildScreenPictureViewport(plan);
                var overlay = (Canvas)InvokePrivate(window, "CreateScreenPictureObjectOverlay", viewport, plan, zoom, resources)!;
                var scale = showFormulas ? 2 : 1;
                var colWidth = ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.DefaultColumnWidth);
                var rowHeight = sheet.DefaultRowHeight;
                var left = 2 * colWidth * scale;
                var top = rowHeight;
                var anchored = overlay.Children.Where(child =>
                    (AutomationProperties.GetAutomationId(child) ?? string.Empty) is "SlicerAnchored" or "TimelineAnchored" ||
                    child.GetType().Name == "OleObjectPreviewVisual").ToArray();
                anchored.Should().HaveCount(3);
                foreach (var visual in anchored)
                {
                    Canvas.GetLeft(visual).Should().BeApproximately((left + 5) * zoom, 0.01);
                    Canvas.GetTop(visual).Should().BeApproximately((top + 3) * zoom, 0.01);
                    visual.Width.Should().BeApproximately((2 * colWidth * scale + 7) * zoom, 0.01);
                    visual.Height.Should().BeApproximately((2 * rowHeight + 5) * zoom, 0.01);
                }
                var controls = overlay.Children.OfType<FormControlVisual>().ToArray();
                controls.Should().HaveCount(2);
                Canvas.GetLeft(controls[0]).Should().BeApproximately(left * zoom, 0.01);
                controls[0].Width.Should().BeApproximately(2 * colWidth * scale * zoom, 0.01);
                Canvas.GetLeft(controls[1]).Should().BeApproximately((left + 5) * zoom, 0.01);
            }
            finally
            {
                foreach (var resource in resources)
                    resource.Dispose();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static object? InvokePrivate(object target, string name, params object?[] args) =>
        target.GetType()
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?.Invoke(target, args);

    private static AppOptions GetLiveOptions(MainWindow window)
    {
        var session = typeof(MainWindow)
            .GetField("_optionsRuntimeSession", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(window);
        return (AppOptions?)session?.GetType().GetProperty("LiveOptions")?.GetValue(session)
            ?? throw new InvalidOperationException("The Avalonia options runtime session was unavailable.");
    }
}
