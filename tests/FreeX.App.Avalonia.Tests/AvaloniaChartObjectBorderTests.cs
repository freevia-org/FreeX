using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using FluentAssertions;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class AvaloniaChartObjectBorderTests
{
    [Fact]
    public void DefaultBorder_IsDrawnInsideTheChartAfterItsContents()
    {
        var canvas = Render(new ChartModel { Type = ChartType.Column });
        var border = canvas.Children.Last().Should().BeOfType<Rectangle>().Subject;

        border.Stroke.Should().BeAssignableTo<ISolidColorBrush>()
            .Which.Color.Should().Be(Color.FromRgb(166, 166, 166));
        border.StrokeThickness.Should().Be(1);
        border.Width.Should().Be(199);
        border.Height.Should().Be(119);
        Canvas.GetLeft(border).Should().Be(0.5);
        Canvas.GetTop(border).Should().Be(0.5);
    }

    [Fact]
    public void ExplicitBorder_UsesItsColorAndThickness()
    {
        var canvas = Render(new ChartModel
        {
            Type = ChartType.Column,
            ChartAreaBorderColor = new CellColor(12, 34, 56),
            ChartAreaBorderThickness = 4,
        });
        var border = canvas.Children.Last().Should().BeOfType<Rectangle>().Subject;
        border.Stroke.Should().BeAssignableTo<ISolidColorBrush>()
            .Which.Color.Should().Be(Color.FromRgb(12, 34, 56));
        border.StrokeThickness.Should().Be(4);
        Canvas.GetLeft(border).Should().Be(2);
        border.Width.Should().Be(196);
    }

    [Fact]
    public void NoLine_SuppressesEvenAnExplicitBorder()
    {
        var canvas = Render(new ChartModel
        {
            Type = ChartType.Column,
            ChartAreaNoLine = true,
            ChartAreaBorderColor = new CellColor(12, 34, 56),
            ChartAreaBorderThickness = 4,
        });
        canvas.Children.OfType<Rectangle>().Should().NotContain(rect => rect.StrokeThickness == 4);
    }

    private static Canvas Render(ChartModel chart) =>
        new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(new ChartLayout
        {
            Type = chart.Type,
            PlotArea = new LayoutRect(20, 20, 160, 80),
            Series = [],
        }, 200, 120);
}
