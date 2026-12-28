using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartAutomaticTitleTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId id) => Workbook.GetSheet(id)!;
    }

    private static ChartLayoutRequest Request(ChartModel chart, params string[] names) => new()
    {
        Chart = chart,
        Categories = ["A", "B"],
        Series = names.Select((name, index) => new ChartSeriesData
        {
            SeriesIndex = index, Name = name, Values = [10, 20]
        }).ToArray(),
        PlotArea = new PlotRect(28, 28, 344, 244),
        TextMeasurer = new FakeTextMeasurer()
    };

    [Theory]
    [InlineData(true, false, "Revenue")]
    [InlineData(false, false, "Chart Title")]
    [InlineData(true, true, null)]
    public void AutomaticTitleUsesHeaderWithoutMutatingSavedChart(bool header, bool deleted, string? expected)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A3", sheet.Id),
            FirstColIsCategories = false, FirstRowIsHeader = header, AutoTitleKept = true, AutoTitleDeleted = deleted
        };
        var projected = LiveChartRangeDataLabelResolver.Apply(workbook, Request(chart, "Revenue"), sheet.Id);
        projected.Chart.Title.Should().Be(expected);
        chart.Title.Should().BeNull();
        chart.AutoTitleKept.Should().BeTrue();
    }

    [Fact]
    public void MultipleSeriesUseGenericTitleAndExplicitTitlesTakePrecedence()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B3", sheet.Id),
            FirstColIsCategories = false, FirstRowIsHeader = true, AutoTitleKept = true
        };
        LiveChartRangeDataLabelResolver.Apply(workbook, Request(chart, "Revenue", "Costs"), sheet.Id)
            .Chart.Title.Should().Be("Chart Title");
        chart.Title = "Quarterly";
        LiveChartRangeDataLabelResolver.Apply(workbook, Request(chart, "Revenue"), sheet.Id)
            .Chart.Title.Should().Be("Quarterly");
        chart.Title = "";
        LiveChartRangeDataLabelResolver.Apply(workbook, Request(chart, "Revenue"), sheet.Id)
            .Chart.Title.Should().BeEmpty();
    }

    [Fact]
    public void ClearingAutomaticTitleIsUndoableAndDoesNotReappear()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A3", sheet.Id),
            FirstColIsCategories = false, FirstRowIsHeader = true, AutoTitleKept = true
        };
        sheet.Charts.Add(chart);
        var context = new Context(workbook);
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions { Title = "" });
        command.Apply(context).Success.Should().BeTrue();
        chart.AutoTitleKept.Should().BeFalse();
        chart.AutoTitleDeleted.Should().BeTrue();
        string.IsNullOrEmpty(LiveChartRangeDataLabelResolver.Apply(workbook, Request(chart, "Revenue"), sheet.Id).Chart.Title)
            .Should().BeTrue();
        command.Revert(context);
        chart.Title.Should().BeNull();
        chart.AutoTitleKept.Should().BeTrue();
        chart.AutoTitleDeleted.Should().BeFalse();
        LiveChartRangeDataLabelResolver.Apply(workbook, Request(chart, "Revenue"), sheet.Id)
            .Chart.Title.Should().Be("Revenue");
    }
}
