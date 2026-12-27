using Avalonia.Controls.Shapes;
using Avalonia.Media;
using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed partial class AdvancedChartFamilyPixelTests
{
    [Theory]
    [InlineData(AxisSide.Bottom, 0.25)]
    [InlineData(AxisSide.Left, 0.25)]
    [InlineData(AxisSide.Bottom, 2.0)]
    [InlineData(AxisSide.Left, 2.0)]
    public Task Gridlines_RespectAuthoredWidth(AxisSide side, double width) => Session.Dispatch(() =>
    {
        var horizontal = side == AxisSide.Bottom;
        var chart = new ChartModel
        {
            Type = ChartType.Column, ShowLegend = false,
            ShowXAxisMajorGridlines = horizontal, ShowYAxisMajorGridlines = !horizontal,
            ShowXAxisMinorGridlines = horizontal, ShowYAxisMinorGridlines = !horizontal,
            XAxisGridlineThickness = width, YAxisGridlineThickness = width,
            XAxisMajorGridlineColor = new CellColor(210, 0, 210),
            YAxisMajorGridlineColor = new CellColor(210, 0, 210),
            XAxisMinorGridlineColor = new CellColor(0, 210, 210),
            YAxisMinorGridlineColor = new CellColor(0, 210, 210),
        };
        var plot = new PlotRect(40, 40, 140, 100);
        var axis = new AxisLayout
        {
            Side = side, Scale = AxisScale.CreateValueAxis(0, 10, plot, side),
            Ticks = [new AxisTick(5, 90, "")], MinorTicks = [new AxisTick(2, 70, "")],
        };
        var layout = new ChartLayout
        {
            Type = chart.Type, PlotArea = new LayoutRect(40, 40, 140, 100), Series = [],
            ValueAxis = horizontal ? null : axis, CategoryAxis = horizontal ? axis : null,
        };
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 240, 200);
        var lines = canvas.Children.OfType<Line>().ToArray();
        var major = lines.Single(line => line.Stroke is ISolidColorBrush brush && brush.Color == Color.FromRgb(210, 0, 210));
        var minor = lines.Single(line => line.Stroke is ISolidColorBrush brush && brush.Color == Color.FromRgb(0, 210, 210));
        major.StrokeThickness.Should().Be(width);
        minor.StrokeThickness.Should().Be(Math.Max(0.25, width * 0.75));
        return true;
    }, CancellationToken.None);
}
