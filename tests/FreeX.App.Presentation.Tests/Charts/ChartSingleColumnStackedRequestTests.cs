using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartSingleColumnStackedRequestTests
{
    private sealed class Measurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) => TextSize.Empty;
    }

    private static bool Read(uint row, uint col, out double value, out string text)
    {
        value = row switch { 2 => 0.30, 3 => 0.15, _ => 0 };
        text = row == 1 ? "Progress" : value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return true;
    }

    private static ChartModel Chart(ChartType type) => new()
    {
        Type = type,
        FirstRowIsHeader = true,
        FirstColIsCategories = false,
        DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 3, 1)),
        YAxisMinimum = 0,
        YAxisMaximum = 1
    };

    [Theory]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.PercentStackedColumn)]
    [InlineData(ChartType.StackedBar)]
    [InlineData(ChartType.PercentStackedBar)]
    public void RepeatedColumnMappings_PlotRowsAsSegmentsOfOneCategory(ChartType type)
    {
        var chart = Chart(type);
        chart.SeriesColumnMappings = [new(4, 1), new(2, 1)];
        chart.SeriesPlotOrder = [4, 2];
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer())!;

        Assert.Equal(new[] { "" }, request.Categories);
        Assert.Equal(new[] { 4, 2 }, request.Series.Select(series => series.SeriesIndex));
        Assert.Equal(new double?[] { 0.30 }, request.Series[0].Values);
        Assert.Equal(new double?[] { 0.15 }, request.Series[1].Values);
        Assert.Equal(0d, request.Chart.YAxisMinimum);
        Assert.Equal(1d, request.Chart.YAxisMaximum);
        if (type is ChartType.StackedBar or ChartType.PercentStackedBar)
        {
            Assert.Equal(0d, request.Chart.XAxisMinimum);
            Assert.Equal(1d, request.Chart.XAxisMaximum);
            Assert.Null(chart.XAxisMinimum);
            Assert.Null(chart.XAxisMaximum);
        }
    }

    [Theory]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.StackedBar)]
    public void ProgressSegments_UseLiveReferencesAndRespectHiddenSources(ChartType type)
    {
        var chart = Chart(type);
        chart.SeriesColumnMappings = [new(0, 1), new(1, 1)];
        var live = new Dictionary<int, ChartSeriesValueData>
        {
            [0] = new([0.75], ["75%"], Name: "Edited"),
            [1] = new([0.25], ["25%"], SourceVisible: false)
        };
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer(), seriesValues: live)!;

        var segment = Assert.Single(request.Series);
        Assert.Equal(0, segment.SeriesIndex);
        Assert.Equal("Edited", segment.Name);
        Assert.Equal(new double?[] { 0.75 }, segment.Values);
        Assert.Equal(new[] { "75%" }, segment.DisplayValues);
    }

    [Fact]
    public void ProgressSegments_UseLiveReferenceWhenOriginalCellIsBlank()
    {
        var chart = Chart(ChartType.StackedColumn);
        chart.SeriesColumnMappings = [new(0, 1), new(1, 1)];
        static bool Blank(uint row, uint col, out double value, out string text)
        {
            value = 0;
            text = "";
            return false;
        }
        var live = new Dictionary<int, ChartSeriesValueData>
        {
            [0] = new([0.75], ["75%"]),
            [1] = new([0.25], ["25%"], VisiblePointIndexes: [])
        };
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Blank, new Measurer(), seriesValues: live)!;

        var segment = Assert.Single(request.Series);
        Assert.Equal(new double?[] { 0.75 }, segment.Values);
    }

    [Theory]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.StackedBar)]
    public void ProgressSegments_JoinWithinOneBar(ChartType type)
    {
        var chart = Chart(type);
        chart.SeriesColumnMappings = [new(0, 1), new(1, 1)];
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer())!;
        var layout = ChartLayoutEngine.Layout(request);
        Assert.Equal(2, layout.Series.Count);
        var first = Assert.Single(layout.Series[0].Bars).Rect;
        var second = Assert.Single(layout.Series[1].Bars).Rect;
        var gap = type == ChartType.StackedBar ? second.Left - first.Right : first.Top - second.Bottom;
        Assert.InRange(Math.Abs(gap), 0, 1e-6);
    }

    [Theory]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.StackedBar)]
    public void MissingYBounds_FallBackToXBoundsWithoutChangingSource(ChartType type)
    {
        var chart = Chart(type);
        chart.YAxisMinimum = null;
        chart.YAxisMaximum = null;
        chart.XAxisMinimum = 0;
        chart.XAxisMaximum = 1;
        chart.SeriesColumnMappings = [new(0, 1), new(1, 1)];
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer())!;
        if (type == ChartType.StackedColumn)
        {
            Assert.Equal(0d, request.Chart.YAxisMinimum);
            Assert.Equal(1d, request.Chart.YAxisMaximum);
        }
        else
        {
            Assert.Equal(0d, request.Chart.XAxisMinimum);
            Assert.Equal(1d, request.Chart.XAxisMaximum);
        }
        Assert.Null(chart.YAxisMinimum);
        Assert.Null(chart.YAxisMaximum);
    }

    [Fact]
    public void OrdinarySingleColumnStackedChart_KeepsRowsAsCategories()
    {
        var chart = Chart(ChartType.StackedColumn);
        chart.SeriesColumnMappings = [new(0, 1)];
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer())!;

        Assert.Empty(request.Categories);
        var series = Assert.Single(request.Series);
        Assert.Equal(new double?[] { 0.30, 0.15 }, series.Values);
    }

    [Fact]
    public void CategoryLabelsPreventSingleCategorySynthesis()
    {
        var chart = Chart(ChartType.StackedColumn);
        chart.FirstColIsCategories = true;
        chart.DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 3, 2));
        chart.SeriesColumnMappings = [new(0, 2), new(1, 2)];
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer())!;

        Assert.Equal(2, request.Categories.Count);
        Assert.All(request.Series, series => Assert.Equal(2, series.Values.Count));
    }
}
