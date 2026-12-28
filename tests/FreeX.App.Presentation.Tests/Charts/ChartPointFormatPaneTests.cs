using FluentAssertions;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartPointFormatPaneTests
{
    [Fact]
    public void Point_rows_follow_chart_family_and_reject_invalid_values()
    {
        var sheet = SheetId.New();
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet, 1, 1), new CellAddress(sheet, 5, 3))
        };
        var theme = WorkbookTheme.Office;
        ChartPointFormatPanePlanner.Build(chart, 0, 1, theme).Select(row => row.Id)
            .Should().Equal(ChartPointFormatPanePlanner.Fill, ChartPointFormatPanePlanner.FillTransparency,
                ChartPointFormatPanePlanner.Border, ChartPointFormatPanePlanner.BorderWidth,
                ChartPointFormatPanePlanner.BorderTransparency, ChartPointFormatPanePlanner.NoBorder);
        ChartPointFormatPanePlanner.Plan(sheet, chart, 0, 1, theme, ChartPointFormatPanePlanner.FillTransparency, "101").Should().BeNull();
        ChartPointFormatPanePlanner.Plan(sheet, chart, 0, 1, theme, ChartPointFormatPanePlanner.Fill, "invalid").Should().BeNull();
        ChartPointFormatPanePlanner.Plan(sheet, chart, 0, 1, theme, ChartPointFormatPanePlanner.Border, "invalid").Should().BeNull();
        ChartPointFormatPanePlanner.Plan(sheet, chart, 0, 1, theme, ChartPointFormatPanePlanner.BorderWidth, "-1").Should().BeNull();
        ChartPointFormatPanePlanner.Plan(sheet, chart, 0, 1, theme, ChartPointFormatPanePlanner.BorderWidth, "NaN").Should().BeNull();
        ChartPointFormatPanePlanner.Plan(sheet, chart, 0, 1, theme, ChartPointFormatPanePlanner.BorderTransparency, "101").Should().BeNull();
        ChartPointFormatPanePlanner.Plan(sheet, chart, 0, 1, theme, ChartPointFormatPanePlanner.NoBorder, "invalid").Should().BeNull();
        chart.Type = ChartType.Line;
        ChartPointFormatPanePlanner.Build(chart, 0, 1, theme).Should().Contain(row => row.Id == ChartPointFormatPanePlanner.MarkerStyle);
        ChartPointFormatPanePlanner.Plan(sheet, chart, 0, 1, theme, ChartPointFormatPanePlanner.MarkerSize, "0").Should().BeNull();
    }
}
