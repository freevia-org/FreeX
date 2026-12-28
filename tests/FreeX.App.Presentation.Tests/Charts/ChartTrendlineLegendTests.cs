using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartTrendlineLegendTests
{
    [Fact]
    public void Trendline_legend_entries_are_individually_formatted_selected_and_hidden()
    {
        var chart = Chart(ChartType.Line, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
            c.ShowLinearTrendline = true;
            c.LegendEntries = [new ChartLegendEntryModel(3, null, TextBold: true, TextFontFamily: "Courier New")];
        });
        var request = Request(chart, ["A", "B", "C"],
            [Series(0, "North", 1, 2, 3), Series(1, "South", 3, 2, 1)], new PlotRect(30, 20, 300, 180));
        var layout = ChartLayoutEngine.Layout(request);
        var trends = layout.Legend.Entries.Where(e => e.IsTrendline).ToArray();
        trends.Select(e => e.TrendlineLegendIndex).Should().Equal(2, 3);
        ChartLegendTextStyle.Entry(chart, trends[0]).Should().BeNull();
        ChartLegendTextStyle.Entry(chart, trends[1])!.TextFontFamily.Should().Be("Courier New");

        var map = ChartElementMapPlanner.Plan(chart, layout, 400, 300, request.TextMeasurer);
        var selected = ChartElementRef.ForTrendlineLegend(3);
        map.Contains(selected).Should().BeTrue();
        map.GetDisplayName(selected).Should().Be("Linear (South)");
        var edit = ChartFormatPanePlanner.Plan(chart, selected, ChartFormatPanePlanner.RowLegendFontFamily, "Georgia");
        edit!.LegendEntries!.Single().Should().Be(new ChartLegendEntryModel(3, null, TextBold: true, TextFontFamily: "Georgia"));
        var deletion = ChartElementCommandPlanner.PlanDelete(chart, selected);
        chart.LegendEntries = deletion.Options!.LegendEntries!.ToList();
        chart.LegendEntries.Single().IsDeleted.Should().BeTrue();
        var remaining = ChartLayoutEngine.Layout(request).Legend.Entries;
        remaining.Select(e => e.Label).Should().Equal("North", "South", "Linear (North)");
        remaining.Last().TrendlineLegendIndex.Should().Be(2);

        chart.LegendEntries =
        [
            new ChartLegendEntryModel(2, true),
            new ChartLegendEntryModel(3, null, TextItalic: true)
        ];
        var lastTrend = ChartLayoutEngine.Layout(request).Legend.Entries.Single(e => e.IsTrendline);
        lastTrend.TrendlineLegendIndex.Should().Be(3);
        ChartLegendTextStyle.Entry(chart, lastTrend)!.TextItalic.Should().BeTrue();
    }
}
