using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartDefaultTextColorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task Render_UsesChartDefaultForTitleAndLabelsUnlessOverridden()
    {
        await Session.Dispatch(() =>
        {
            var inherited = new CellColor(30, 70, 110);
            var explicitColor = new CellColor(160, 30, 50);
            var chart = new ChartModel
            {
                Type = ChartType.Column, Title = "Revenue", ChartDefaultTextColor = inherited,
                PointDataLabelFormats = [new ChartPointDataLabelFormat(0, 1, TextColor: explicitColor)]
            };
            var layout = new ChartLayout
            {
                Type = ChartType.Column, PlotArea = new LayoutRect(0, 0, 200, 150), Series = [],
                DataLabels =
                [
                    new DataLabelBox(0, 0, "Inherited", new LayoutPoint(30, 50), new LayoutRect(25, 45, 10, 10)),
                    new DataLabelBox(0, 1, "Override", new LayoutPoint(90, 50), new LayoutRect(85, 45, 10, 10))
                ]
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 200, 150);
            var labels = canvas.GetVisualDescendants().OfType<TextBlock>().ToDictionary(t => t.Text!);
            ColorOf(labels["Revenue"]).Should().Be(Color.FromRgb(30, 70, 110));
            ColorOf(labels["Inherited"]).Should().Be(Color.FromRgb(30, 70, 110));
            ColorOf(labels["Override"]).Should().Be(Color.FromRgb(160, 30, 50));
        }, CancellationToken.None);
    }

    [Fact]
    public void AxisAndLegendColorsPreferSpecificFormatting()
    {
        var inherited = new CellColor(30, 70, 110);
        var explicitColor = new CellColor(160, 30, 50);
        var chart = new ChartModel { ChartDefaultTextColor = inherited };
        var theme = WorkbookTheme.Office;
        ChartAxisTitleStyle.Color(chart, theme, true).Should().Be(inherited);
        ChartAxisLabelStyle.Color(chart, theme, true).Should().Be(inherited);
        ChartAxisLabelStyle.Color(chart, theme, false, true).Should().Be(inherited);
        ChartLegendTextStyle.Color(chart, theme, null).Should().Be(inherited);
        chart.XAxisLabelTextColor = explicitColor;
        chart.AxisTitleTextColor = explicitColor;
        chart.LegendTextColor = explicitColor;
        ChartAxisTitleStyle.Color(chart, theme, true).Should().Be(explicitColor);
        ChartAxisLabelStyle.Color(chart, theme, true).Should().Be(explicitColor);
        ChartLegendTextStyle.Color(chart, theme, null).Should().Be(explicitColor);
    }

    private static Color ColorOf(TextBlock text) => ((ISolidColorBrush)text.Foreground!).Color;
}
