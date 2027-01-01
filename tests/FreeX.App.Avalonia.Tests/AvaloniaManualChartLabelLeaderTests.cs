using Avalonia.Headless;
using FluentAssertions;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class AvaloniaManualChartLabelLeaderTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(0.08, 0.06)]
    [InlineData(-0.15, -0.08)]
    [InlineData(-0.65, 0.12)]
    public async Task MovedOutsidePieLabel_KeepsLeaderAttachedToSliceAndLabel(double dx, double dy)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Pie,
                ShowLegend = false,
                ShowDataLabels = true,
                ShowDataLabelCategoryName = true,
                DataLabelPosition = ChartDataLabelPosition.OutsideEnd
            };
            ChartLayoutRequest Request() => new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["North", "South"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Share", Values = [30, 70] }],
                PlotArea = new PlotRect(0, 0, 320, 240),
                TextMeasurer = new AvaloniaTextMeasurer()
            }.WithChartSize(320, 240);

            var automatic = ChartLayoutEngine.Layout(Request()).DataLabels.Single(label => label.PointIndex == 0);
            chart.PointDataLabelFormats = [new(0, 0)
            {
                Layout = new ChartManualLayoutModel { XMode = "factor", YMode = "factor", X = dx, Y = dy }
            }];
            var moved = ChartLayoutEngine.Layout(Request()).DataLabels.Single(label => label.PointIndex == 0);
            var originalLeader = automatic.LeaderLinePoints!;
            var movedLeader = moved.LeaderLinePoints!;
            movedLeader[0].Should().Be(originalLeader[0], "the leader remains attached to the slice");
            movedLeader[^1].Y.Should().BeApproximately(moved.Anchor.Y, 1e-6);
            Math.Abs(movedLeader[^1].X - moved.Anchor.X)
                .Should().BeApproximately(Math.Abs(originalLeader[^1].X - automatic.Anchor.X), 1e-6);
            Math.Sign(moved.Anchor.X - movedLeader[^1].X)
                .Should().Be(Math.Sign(moved.Anchor.X - movedLeader[0].X));
            movedLeader[^1].Should().NotBe(originalLeader[^1]);
        }, CancellationToken.None);
    }
}
