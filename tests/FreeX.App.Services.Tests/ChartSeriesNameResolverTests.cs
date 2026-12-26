using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ChartSeriesNameResolverTests
{
    [Fact]
    public void ReferencedNamesUpdatePlottedSeriesAndDataTable()
    {
        var workbook = new Workbook("Test");
        var data = workbook.AddSheet("Data");
        var labels = workbook.AddSheet("Label Sheet");
        labels.SetCell(new CellAddress(labels.Id, 1, 1), new TextValue("Revenue"));
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(data.Id, 1, 1), new CellAddress(data.Id, 3, 3)),
            DataTable = new ChartDataTableModel(),
            SeriesNameOverrides = [new(0, "'Label Sheet'!$A$1"), new(1, "Missing!$A$1")]
        };
        var resolver = ChartSeriesNameResolver.Create(workbook, chart);
        Assert.NotNull(resolver);
        Assert.Equal("Revenue", resolver(0));
        Assert.Null(resolver(1));

        static bool Read(uint row, uint col, out double value, out string text)
        {
            value = row + col;
            text = $"{row},{col}";
            return true;
        }

        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer(), data, resolver)!;
        Assert.Equal("Revenue", request.Series[0].Name);
        Assert.Equal("Revenue", request.DataTableRows![1][0]);

        labels.SetCell(new CellAddress(labels.Id, 1, 1), new TextValue("Updated"));
        Assert.Equal("Updated", ChartSeriesNameResolver.Create(workbook, chart)!(0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StockDimensionsUseOriginalIndexesAndSeparateVolumeReference(bool cached)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var labels = workbook.AddSheet("Labels");
        for (uint row = 1; row <= 4; row++)
            labels.SetCell(new CellAddress(labels.Id, row, 1), new TextValue($"Label {row}"));
        var chart = new ChartModel
        {
            Type = ChartType.Stock,
            StockSubtype = StockChartSubtype.VolumeHighLowClose,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, cached ? 1u : 3u, cached ? 1u : 5u)),
            StockPriceSeriesIndexes = [4, 8, 12],
            StockVolumeNameFormula = "Labels!$A$1",
            SeriesNameOverrides = [new(4, "Labels!$A$2"), new(8, "Labels!$A$3"), new(12, "Labels!$A$4")],
            EmbeddedSeriesData = cached
                ? [new(4, "High", ["D1"], [10], StockVolumeValues: [100], StockVolumeName: "Volume"),
                   new(8, "Low", ["D1"], [5]), new(12, "Close", ["D1"], [8])]
                : null
        };
        static bool Read(uint row, uint col, out double value, out string text)
        {
            value = row + col;
            text = $"{row},{col}";
            return true;
        }
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer(), sheet,
            ChartSeriesNameResolver.Create(workbook, chart))!;

        Assert.Equal("Label 1", request.Series[0].StockVolumeName);
        Assert.Equal(new[] { "Label 2", "Label 3", "Label 4" }, request.Series[0].StockLegendNames);
    }

    private sealed class Measurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) => TextSize.Empty;
    }
}
