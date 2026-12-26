using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartStockDataTableTests
{
    private sealed class Measurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) => TextSize.Empty;
    }

    private static bool Read(uint row, uint col, out double value, out string text)
    {
        value = row * 10 + col;
        text = $"R{row}C{col}";
        return true;
    }

    [Fact]
    public void NumericFallbacksUseAuthoredFormat()
    {
        var chart = new ChartModel { Type = ChartType.Stock, DataLabelNumberFormatCode = "0.000" };
        var series = new ChartSeriesData { SeriesIndex = 0, Values = [1.25], HighValues = [2.5], LowValues = [1] };
        var rows = ChartStockDataTablePlanner.Build(chart, series, ["Day"]);
        Assert.Equal(new[] { "Day", "2.500", "1.000", "1.250" }, rows[1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VolumeOhlcTableUsesOnlyPlottedDimensionsAndVisiblePoints(bool transposed)
    {
        var sheet = new Sheet(SheetId.New(), "Source");
        if (transposed)
        {
            sheet.HiddenCols.Add(3);
            sheet.HiddenRows.Add(7);
        }
        else
        {
            sheet.HiddenRows.Add(3);
            sheet.HiddenCols.Add(7);
        }
        var chart = new ChartModel
        {
            Type = ChartType.Stock, StockSubtype = StockChartSubtype.VolumeOpenHighLowClose,
            FirstRowIsHeader = true, FirstColIsCategories = true, SeriesInRows = transposed,
            DataRange = new GridRange(new CellAddress(default, 1, 1),
                new CellAddress(default, transposed ? 7u : 4u, transposed ? 4u : 7u)),
            DataTable = new ChartDataTableModel { ShowLegendKeys = true }
        };
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer(), sheet)!;
        var rows = request.DataTableRows!;
        Assert.Equal(3, rows.Count);
        Assert.Equal(transposed
            ? new[] { "", "* R2C1", "* R3C1", "* R4C1", "* R5C1", "* R6C1" }
            : new[] { "", "* R1C2", "* R1C3", "* R1C4", "* R1C5", "* R1C6" }, rows[0]);
        Assert.Equal(transposed
            ? new[] { "R1C4", "R2C4", "R3C4", "R4C4", "R5C4", "R6C4" }
            : new[] { "R4C1", "R4C2", "R4C3", "R4C4", "R4C5", "R4C6" }, rows[2]);
        var keys = ChartDataTableLegendKeyPlanner.GetKeys(chart, request, rows);
        Assert.Equal(ChartDataTableLegendKeyPlanner.StockVolume, keys[1]);
        Assert.All(Enumerable.Range(2, 4), column => Assert.Equal(ChartDataTableLegendKeyPlanner.StockPrice, keys[column]));
    }

    [Fact]
    public void ReferencedDimensionsKeepTheirRolesAndFilteredDisplayText()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Stock, DataTable = new ChartDataTableModel { ShowLegendKeys = true },
            DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 1, 1)),
            StockDataReferences =
            [
                new(StockChartDimension.Close, 3, "A1:A2"),
                new(StockChartDimension.Low, 2, "B1:B2"),
                new(StockChartDimension.High, 1, "C1:C2"),
                new(StockChartDimension.Volume, 0, "D1:D2")
            ]
        };
        var values = new Dictionary<int, ChartSeriesValueData>
        {
            [(int)StockChartDimension.Volume] = new([100, 200], ["100 lots", "200 lots"], ["D1", "D2"], Name: "Trades", VisiblePointIndexes: [1]),
            [(int)StockChartDimension.High] = new([20, 25], ["$20", "$25"], Name: "Peak"),
            [(int)StockChartDimension.Low] = new([10, 12], ["$10", "$12"], Name: "Floor"),
            [(int)StockChartDimension.Close] = new([15, 18], ["$15", "$18"], Name: "Last")
        };
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer(), seriesValues: values)!;
        Assert.Equal(new[] { "", "* Trades", "* Peak", "* Floor", "* Last" }, request.DataTableRows![0]);
        Assert.Equal(new[] { "D2", "200 lots", "$25", "$12", "$18" }, request.DataTableRows[1]);
        Assert.Equal(2, request.DataTableRows.Count);
    }

    [Theory]
    [InlineData(StockChartDimension.Volume)]
    [InlineData(StockChartDimension.Open)]
    [InlineData(StockChartDimension.High)]
    public void HiddenReferencedDimensionsPreserveRemainingPriceData(StockChartDimension hidden)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Prices");
        for (uint col = 1; col <= 5; col++)
            for (uint row = 1; row <= 3; row++)
                sheet.SetCell(new(sheet.Id, row, col), new NumberValue(col * 10 + row));
        sheet.HiddenCols.Add((uint)hidden + 1);
        sheet.HiddenRows.Add(2);
        var chart = new ChartModel
        {
            Type = ChartType.Stock, StockSubtype = StockChartSubtype.VolumeOpenHighLowClose,
            DataRange = GridRange.Parse("A1:E3", sheet.Id),
            DataTable = new ChartDataTableModel(),
            StockDataReferences = Enum.GetValues<StockChartDimension>().Select(dimension =>
                new ChartStockDataReference(dimension, (int)dimension,
                    $"{(char)('A' + (int)dimension)}1:{(char)('A' + (int)dimension)}3")).ToList()
        };

        ChartLayoutRequest Build() => ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer(), sheet,
            seriesValues: LiveChartSeriesValueResolver.Create(workbook, chart))!;

        var request = Build();
        if (hidden == StockChartDimension.High)
        {
            Assert.Empty(request.Series);
            Assert.Null(request.DataTableRows);
        }
        else
        {
            var series = Assert.Single(request.Series);
            Assert.Equal(new double?[] { 51, 53 }, series.Values);
            Assert.Equal(hidden == StockChartDimension.Volume, series.VolumeValues is null);
            Assert.Equal(hidden == StockChartDimension.Open, series.OpenValues is null);
            Assert.Equal(5, request.DataTableRows![0].Count);
            var legend = ChartLayoutEngine.Layout(request).Legend.Entries;
            Assert.Equal(hidden != StockChartDimension.Volume, legend.Any(entry => entry.IsStockVolume));
            Assert.Equal(new[] { 0, 2 }, request.SourcePointIndexes);
        }

        chart.ShowDataInHiddenRowsAndColumns = true;
        var all = Assert.Single(Build().Series);
        Assert.NotNull(all.VolumeValues);
        Assert.NotNull(all.OpenValues);
        Assert.Equal(3, all.Values.Count);
    }

    [Fact]
    public void CachedHighLowCloseUsesAuthoredNamesAndBlankValues()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Stock, FirstRowIsHeader = false,
            DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 1, 1)),
            DataTable = new ChartDataTableModel { ShowLegendKeys = true },
            EmbeddedSeriesData =
            [
                new(0, "Peak", ["Day 1", "Day 2"], [20, null], StockVolumeValues: [100, 200], StockVolumeName: "Trades"),
                new(1, "Floor", ["Day 1", "Day 2"], [10, 11]),
                new(2, "Close", ["Day 1", "Day 2"], [15, 16])
            ]
        };
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer())!;
        Assert.Equal(new[] { "", "* Trades", "* Peak", "* Floor", "* Close" }, request.DataTableRows![0]);
        Assert.Equal(new[] { "Day 2", "200", "", "11", "16" }, request.DataTableRows[2]);
    }
}
