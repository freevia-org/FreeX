using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Drawing;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ChartPrintColorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrintVisualChangesOnlyWhenBlackAndWhiteIsEnabled(bool blackAndWhite)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Column, Title = "Red title", ChartTitleTextColor = new CellColor(255, 0, 0) };
            var layout = new ChartLayout { Type = chart.Type, PlotArea = new LayoutRect(40, 35, 200, 100), Series = [] };
            var visual = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 300, 180);
            var apply = typeof(AvaloniaChartRenderer).Assembly.GetType("FreeX.App.Avalonia.Charts.AvaloniaChartPrintColors")!
                .GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!;
            apply.Invoke(null, [visual, blackAndWhite]);
            var title = visual.Children.OfType<TextBlock>().Single(text => text.Text == "Red title");
            var color = ((ISolidColorBrush)title.Foreground!).Color;
            if (blackAndWhite)
                Assert.Equal(Color.FromRgb(54, 54, 54), color);
            else
                Assert.Equal(Color.FromRgb(255, 0, 0), color);
            Assert.Equal(new CellColor(255, 0, 0), chart.ChartTitleTextColor);
        }, CancellationToken.None);
    }
}
