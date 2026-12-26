using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartHiddenSourceLayoutTests
{
    private sealed class TextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) => TextSize.Empty;
    }

    private static ChartModel Chart(bool transposed = false) => new()
    {
        Type = ChartType.Column,
        FirstRowIsHeader = true,
        FirstColIsCategories = true,
        SeriesInRows = transposed,
        DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 4, 4)),
        DataTable = new ChartDataTableModel(),
    };

    private static bool Read(uint row, uint col, out double value, out string text)
    {
        value = row * 10 + col;
        text = $"{row},{col}";
        return row > 1 && col > 1;
    }

    private static ChartLayoutRequest Build(ChartModel chart, Sheet sheet) =>
        ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new TextMeasurer(), sheet)!;

    [Fact]
    public void HiddenRowsAndColumnsAreRemovedWithoutRenumberingSeries()
    {
        var sheet = new Sheet(SheetId.New(), "Source");
        sheet.FilterHiddenRows.Add(3);
        sheet.HiddenCols.Add(3);
        sheet.HiddenRows.Add(1);
        sheet.HiddenCols.Add(1);
        var request = Build(Chart(), sheet);

        Assert.Equal(new[] { "2,1", "4,1" }, request.Categories);
        Assert.Equal(new[] { 0, 2 }, request.Series.Select(s => s.SeriesIndex));
        Assert.Equal("1,2", request.Series[0].Name);
        Assert.Equal(new double?[] { 22, 42 }, request.Series[0].Values);
        Assert.Equal(new double?[] { 24, 44 }, request.Series[1].Values);
        Assert.Equal(3, request.DataTableRows!.Count);
        Assert.All(request.DataTableRows, row => Assert.Equal(3, row.Count));
    }

    [Fact]
    public void TransposedChartsApplyVisibilityToPhysicalRowsAndColumns()
    {
        var sheet = new Sheet(SheetId.New(), "Source");
        sheet.HiddenRows.Add(3);
        sheet.GroupHiddenCols.Add(4);
        var request = Build(Chart(transposed: true), sheet);

        Assert.Equal(new[] { "1,2", "1,3" }, request.Categories);
        Assert.Equal(new[] { 0, 2 }, request.Series.Select(s => s.SeriesIndex));
        Assert.Equal(new double?[] { 22, 23 }, request.Series[0].Values);
        Assert.Equal(new double?[] { 42, 43 }, request.Series[1].Values);
        Assert.Equal(new[] { "", "1,2", "1,3" }, request.DataTableRows![0]);
        Assert.Equal(new[] { "2,1", "2,2", "2,3" }, request.DataTableRows[1]);
        Assert.Equal(new[] { "4,1", "4,2", "4,3" }, request.DataTableRows[2]);
    }

    [Fact]
    public void DataTableOmitsRemovedSeriesAndRetainsLegendKeysWithoutHeaderCells()
    {
        var chart = Chart();
        chart.FirstRowIsHeader = false;
        chart.FirstColIsCategories = false;
        chart.DataTable!.ShowLegendKeys = true;
        chart.SeriesColumnMappings = [new(0, 1), new(1, 4)];
        var request = Build(chart, new Sheet(SheetId.New(), "Source"));

        Assert.Equal("* Series 1", request.DataTableRows![1][0]);
        Assert.Equal("* Series 2", request.DataTableRows[2][0]);
        Assert.Equal("2,1", request.DataTableRows[1][2]);
        Assert.Equal("2,4", request.DataTableRows[2][2]);
        Assert.Equal(3, request.DataTableRows.Count);
        Assert.All(request.DataTableRows, row => Assert.Equal(request.DataTableRows[0].Count, row.Count));
        Assert.Equal(new Dictionary<int, int> { [1] = 0, [2] = 1 },
            ChartDataTableLegendKeyPlanner.GetKeys(chart, request, request.DataTableRows));
    }

    [Fact]
    public void PointOverridesFollowVisibleCategoriesWithoutMutatingTheChart()
    {
        var sheet = new Sheet(SheetId.New(), "Source");
        sheet.HiddenRows.Add(3);
        var chart = Chart();
        chart.PointFillColors.Add(new ChartPointFillFormat(0, 1));
        chart.PointFillColors.Add(new ChartPointFillFormat(0, 2));
        chart.PointMarkerFormats.Add(new ChartPointMarkerFormat(0, 2));
        chart.RangeDataLabels.Add(new ChartRangeDataLabel(0, 2, "last"));

        var request = Build(chart, sheet);

        Assert.Single(request.Chart.PointFillColors);
        Assert.Equal(1, request.Chart.PointFillColors[0].PointIndex);
        Assert.Equal(1, request.Chart.PointMarkerFormats[0].PointIndex);
        Assert.Equal(1, request.Chart.RangeDataLabels[0].PointIndex);
        Assert.Equal(2, chart.PointFillColors.Count);
        Assert.Equal(2, chart.PointMarkerFormats[0].PointIndex);
    }

    [Fact]
    public void PieLegendOverridesFollowVisibleSourcePoints()
    {
        var sheet = new Sheet(SheetId.New(), "Source");
        sheet.HiddenRows.Add(3);
        var chart = Chart();
        chart.Type = ChartType.Pie;
        chart.LegendEntries.Add(new ChartLegendEntryModel(1, true));
        chart.LegendEntries.Add(new ChartLegendEntryModel(2, false, TextBold: true));

        var request = Build(chart, sheet);

        var entry = Assert.Single(request.Chart.LegendEntries);
        Assert.Equal(1, entry.Index);
        Assert.True(entry.TextBold);
        Assert.False(ChartRenderPolicyPlanner.IsPieLegendEntryDeleted(request.Chart, 1));
        Assert.Equal(2, chart.LegendEntries.Count);
    }

    [Fact]
    public void BubblePairsRetainTheirRolesWhenAColumnIsHidden()
    {
        var sheet = new Sheet(SheetId.New(), "Source");
        sheet.HiddenCols.Add(3);
        sheet.HiddenRows.Add(3);
        var chart = Chart();
        chart.Type = ChartType.Bubble;
        chart.FirstColIsCategories = false;
        chart.DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 4, 5));

        var request = Build(chart, sheet);

        var series = Assert.Single(request.Series);
        Assert.Equal(1, series.SeriesIndex);
        Assert.Equal(new double?[] { 24, 44 }, series.Values);
        Assert.Equal(new double?[] { 25, 45 }, series.SizeValues);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ScatterKeepsSharedXValuesAlignedWithVisiblePoints(bool firstColumnIsCategories, bool hideXColumn)
    {
        var sheet = new Sheet(SheetId.New(), "Source");
        sheet.HiddenRows.Add(3);
        sheet.HiddenCols.Add(3);
        if (hideXColumn)
            sheet.HiddenCols.Add(1);
        var chart = Chart();
        chart.Type = ChartType.Scatter;
        chart.FirstColIsCategories = firstColumnIsCategories;

        var request = Build(chart, sheet);

        Assert.Equal(new[] { 0, 2 }, request.Series.Select(series => series.SeriesIndex));
        Assert.All(request.Series, series => Assert.Equal(new double[] { 0, 2 }, series.XValues));
        Assert.Equal(new double?[] { 22, 42 }, request.Series[0].Values);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentReferencesUseTheirOwnHiddenRowsAndColumns(bool snapshot)
    {
        var workbook = new Workbook("Book");
        var host = workbook.AddSheet("Host");
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        var hidden = workbook.AddSheet("Hidden");
        for (uint row = 1; row <= 4; row++)
        {
            first.SetCell(new(first.Id, row, 1), new NumberValue(row * 10));
            second.SetCell(new(second.Id, row, 1), new NumberValue(row * 20));
            hidden.SetCell(new(hidden.Id, row, 1), new NumberValue(row * 30));
        }
        first.HiddenRows.Add(2);
        first.HiddenRows.Add(3);
        second.HiddenRows.Add(1);
        second.FilterHiddenRows.Add(2);
        hidden.HiddenCols.Add(1);
        host.HiddenCols.Add(1);
        host.HiddenRows.Add(2);
        var chart = new ChartModel
        {
            Type = ChartType.Column, FirstRowIsHeader = false, FirstColIsCategories = false,
            DataRange = GridRange.Parse(snapshot ? "A1:A1" : "A1:C4", host.Id),
            VerbatimSeriesFormulas = [new(0, "'First'!A1:A4", null, null),
                new(1, "'Second'!A1:A4", null, null), new(2, "'Hidden'!A1:A4", null, null)]
        };
        chart.PointFillColors.Add(new ChartPointFillFormat(1, 2));
        if (snapshot)
            chart.EmbeddedSeriesData = [new(0, "One", [], [10, 20, 30, 40]),
                new(1, "Two", [], [20, 40, 60, 80]), new(2, "Three", [], [30, 60, 90, 120])];

        var live = LiveChartSeriesValueResolver.Create(workbook, chart);
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new TextMeasurer(), host, seriesValues: live)!;

        Assert.Equal(new[] { 0, 2, 3 }, request.SourcePointIndexes);
        Assert.Equal(new[] { 0, 1 }, request.Series.Select(item => item.SeriesIndex));
        Assert.Equal(new double?[] { 10, null, 40 }, request.Series[0].Values);
        Assert.Equal(new double?[] { null, 60, 80 }, request.Series[1].Values);
        Assert.Equal(1, Assert.Single(request.Chart.PointFillColors).PointIndex);
        Assert.Equal(2, Assert.Single(chart.PointFillColors).PointIndex);

        chart.ShowDataInHiddenRowsAndColumns = true;
        var all = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new TextMeasurer(), host, seriesValues: live)!;
        Assert.Equal(new[] { 0, 1, 2 }, all.Series.Select(item => item.SeriesIndex));
        Assert.Equal(new double?[] { 10, 20, 30, 40 }, all.Series[0].Values);
        Assert.Equal(new double?[] { 30, 60, 90, 120 }, all.Series[2].Values);
    }

    [Fact]
    public void MixedReferencesKeepOriginalSeriesVisibility()
    {
        var workbook = new Workbook("Book");
        var host = workbook.AddSheet("Host");
        var first = workbook.AddSheet("First");
        for (uint row = 1; row <= 4; row++)
            first.SetCell(new(first.Id, row, 1), new NumberValue(row * 10));
        first.HiddenRows.Add(3);
        host.HiddenCols.Add(1);
        host.HiddenRows.Add(3);
        var chart = new ChartModel
        {
            Type = ChartType.Column, FirstRowIsHeader = false, FirstColIsCategories = false,
            DataRange = GridRange.Parse("A2:B5", host.Id),
            VerbatimSeriesFormulas = [new(0, "'First'!A1:A4", null, null)]
        };

        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new TextMeasurer(), host,
            seriesValues: LiveChartSeriesValueResolver.Create(workbook, chart))!;

        Assert.Equal(new[] { 0, 1 }, request.Series.Select(item => item.SeriesIndex));
        Assert.Equal(new double?[] { 10, 20, null, 40 }, request.Series[0].Values);
        Assert.Equal(new double?[] { 22, null, 42, 52 }, request.Series[1].Values);
    }

    [Fact]
    public void ShowHiddenDataIncludesAllPointsAndSeries()
    {
        var sheet = new Sheet(SheetId.New(), "Source");
        sheet.HiddenRows.Add(3);
        sheet.HiddenCols.Add(3);
        var chart = Chart();
        chart.ShowDataInHiddenRowsAndColumns = true;
        var request = Build(chart, sheet);

        Assert.Equal(3, request.Categories.Count);
        Assert.Equal(3, request.Series.Count);
        Assert.Equal(new double?[] { 23, 33, 43 }, request.Series[1].Values);
    }
}
