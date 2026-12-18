using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

using FluentAssertions;

using Free.Shared.Drawing;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class AvaloniaWaterfallChartRenderingTests
{
    [Fact]
    public void WaterfallConnectors_AreHiddenUnlessSeriesLinesAreEnabled()
    {
        var hidden = RenderWaterfall(new ChartModel { Type = ChartType.Waterfall });
        hidden.Children.OfType<Line>().Should().BeEmpty(
            "Waterfall series connectors are controlled by the off-by-default ShowSeriesLines option");

        var chart = new ChartModel
        {
            Type = ChartType.Waterfall,
            ShowSeriesLines = true,
            SeriesLineColor = new CellColor(215, 20, 40),
            SeriesLineThickness = 2.5,
            SeriesLineDashStyle = ChartLineDashStyle.Dash,
        };
        var connector = RenderWaterfall(chart).Children.OfType<Line>().Should().ContainSingle().Subject;

        connector.StartPoint.Should().Be(new Point(10, 20));
        connector.EndPoint.Should().Be(new Point(30, 20));
        ((ISolidColorBrush)connector.Stroke!).Color.Should().Be(Color.FromRgb(215, 20, 40));
        connector.StrokeThickness.Should().Be(2.5);
        connector.StrokeDashArray.Should().Equal(4, 3);
    }

    private static Canvas RenderWaterfall(ChartModel chart)
    {
        var layout = new ChartLayout
        {
            Type = ChartType.Waterfall,
            PlotArea = new LayoutRect(0, 0, 100, 100),
            Series =
            [
                new SeriesLayout
                {
                    SeriesIndex = 0,
                    Kind = SeriesGeometryKind.Columns,
                    WaterfallConnectors = [(new LayoutPoint(10, 20), new LayoutPoint(30, 20))],
                },
            ],
        };

        return new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 100, 100);
    }
}
