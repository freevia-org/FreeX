extern alias ProductionAvalonia;

using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PrintPreviewPivotChartInstructionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task PreviewIncludesPivotFieldLabelsInScaledChart()
    {
        var workbook = new Workbook("Pivot chart preview");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B2", sheet.Id),
            Width = 300, Height = 100, IsPivotChart = true, PivotTableName = "SalesPivot"
        };
        sheet.Charts.Add(chart);
        var block = new PageChartBlock(chart.Id, new LayoutRect(20, 30, 150, 50), null,
            new(20, 30, 40), 1, []);
        var instruction = new PrintPreviewPaintInstruction(PrintPreviewPaintKind.Chart, 20, 30, 150, 50,
            null, null, 0, "", default, PageTextAlignment.Left) { ChartBlock = block };
        return Session.Dispatch(() =>
        {
            var mainWindowType = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvas = (Canvas)Activator.CreateInstance(
                mainWindowType.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, new[] { instruction }, workbook]);
            var scaled = canvas.Children.OfType<Viewbox>().Single();
            scaled.Width.Should().Be(150);
            var chartVisual = scaled.Child.Should().BeAssignableTo<Canvas>().Subject;
            var labels = chartVisual!.Children.OfType<StackPanel>().Single();
            labels.Children.OfType<Border>().Select(border => ((TextBlock)border.Child!).Text)
                .Should().Equal("SalesPivot", "Axis Fields", "Values");
            return true;
        }, CancellationToken.None);
    }
}
