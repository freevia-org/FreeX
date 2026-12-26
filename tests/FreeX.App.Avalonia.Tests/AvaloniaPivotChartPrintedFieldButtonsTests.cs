using Avalonia.Controls;
using Avalonia.Headless;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaPivotChartPrintedFieldButtonsTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task ChartVisual_IncludesNoninteractiveFieldLabelsWithinChartBounds() =>
        Session.Dispatch(() =>
        {
            var workbook = new Workbook();
            var sheet = workbook.AddSheet("Data");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                Width = 320,
                Height = 240,
                DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2)),
                IsPivotChart = true,
                PivotTableName = "SalesPivot",
            };

            var visual = DrawingObjectClipboardImageRenderer.CreateChartVisual(workbook, chart);
            visual.Should().NotBeNull();
            visual!.ClipToBounds.Should().BeTrue();
            var panel = visual.Children.OfType<StackPanel>().Single();
            Canvas.GetLeft(panel).Should().Be(4);
            Canvas.GetTop(panel).Should().Be(4);
            panel.IsHitTestVisible.Should().BeFalse();
            panel.Children.OfType<Border>().Select(border => ((TextBlock)border.Child!).Text)
                .Should().Equal("SalesPivot", "Axis Fields", "Values");
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task ChartVisual_HonorsFieldButtonFlagsAndMissingPivotName() =>
        Session.Dispatch(() =>
        {
            var workbook = new Workbook();
            var sheet = workbook.AddSheet("Data");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2)),
                IsPivotChart = true,
                ShowPivotChartAxisFieldButtons = false,
                ShowPivotChartValueFieldButtons = false,
            };

            var visual = DrawingObjectClipboardImageRenderer.CreateChartVisual(workbook, chart);
            var panel = visual!.Children.OfType<StackPanel>().Single();
            panel.Children.OfType<Border>().Select(border => ((TextBlock)border.Child!).Text)
                .Should().Equal("PivotTable");

            chart.ShowPivotChartReportFilterButtons = false;
            DrawingObjectClipboardImageRenderer.CreateChartVisual(workbook, chart)!
                .Children.OfType<StackPanel>().Should().BeEmpty();
            chart.ShowPivotChartAxisFieldButtons = true;
            chart.ShowPivotChartFieldButtons = false;
            DrawingObjectClipboardImageRenderer.CreateChartVisual(workbook, chart)!
                .Children.OfType<StackPanel>().Should().BeEmpty();
            chart.ShowPivotChartFieldButtons = true;
            chart.IsPivotChart = false;
            DrawingObjectClipboardImageRenderer.CreateChartVisual(workbook, chart)!
                .Children.OfType<StackPanel>().Should().BeEmpty();
            return true;
        }, CancellationToken.None);
}
