using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartSeriesTableOrderTests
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

    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Bar)]
    public void CachedTableValuesUseTheirAssignedValueAxisFormat(ChartType type)
    {
        var chart = new ChartModel
        {
            Type = type, FirstRowIsHeader = false, FirstColIsCategories = false,
            XAxisNumberFormatCode = "0.00", YAxisNumberFormatCode = "0.000",
            SecondaryAxisNumberFormatCode = "0.0000", ShowSecondaryAxis = true,
            SecondaryAxisSeriesIndexes = [4],
            DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 1, 1)),
            DataTable = new ChartDataTableModel(),
            EmbeddedSeriesData = [new(2, "Primary", ["A"], [1.25]), new(4, "Secondary", ["A"], [2.5])]
        };
        static bool Missing(uint row, uint col, out double value, out string text)
        {
            value = 0;
            text = string.Empty;
            return false;
        }
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Missing, new Measurer())!;
        // Excel's series-by-category table: one row per series, one column per category.
        Assert.Equal(new[] { "", "A" }, request.DataTableRows![0]);
        Assert.Equal(new[] { "Primary", type == ChartType.Bar ? "1.25" : "1.250" }, request.DataTableRows[1]);
        Assert.Equal(new[] { "Secondary", "2.5000" }, request.DataTableRows[2]);
    }

    [Fact]
    public void LiveCategoryTable_UsesPlotOrderAndMatchingLegendKeys()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column, FirstRowIsHeader = true, FirstColIsCategories = true,
            DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 3, 3)),
            DataTable = new ChartDataTableModel { ShowLegendKeys = true },
            SeriesOrderOverrides = [new(0, 1), new(1, 0)]
        };
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer())!;
        Assert.Equal(new[] { 1, 0 }, request.Series.Select(series => series.SeriesIndex));
        Assert.Equal(new[] { "", "R2C1", "R3C1" }, request.DataTableRows![0]);
        Assert.Equal(new[] { "* R1C3", "R2C3", "R3C3" }, request.DataTableRows[1]);
        Assert.Equal(new[] { "* R1C2", "R2C2", "R3C2" }, request.DataTableRows[2]);
        var keys = ChartDataTableLegendKeyPlanner.GetKeys(chart, request, request.DataTableRows);
        Assert.Equal(1, keys[1]);
        Assert.Equal(0, keys[2]);
    }

    [Fact]
    public void CachedCategoryTable_UsesPlotOrder()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Line, FirstRowIsHeader = false, FirstColIsCategories = false,
            DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 1, 1)),
            DataTable = new ChartDataTableModel { ShowLegendKeys = true },
            SeriesOrderOverrides = [new(0, 1), new(1, 0)],
            EmbeddedSeriesData =
            [
                new(0, "North", ["A"], [10]),
                new(1, "South", ["A"], [20])
            ]
        };
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer())!;
        Assert.Equal(new[] { 1, 0 }, request.Series.Select(series => series.SeriesIndex));
        Assert.Equal(new[] { "", "A" }, request.DataTableRows![0]);
        Assert.Equal(new[] { "* South", "20" }, request.DataTableRows[1]);
        Assert.Equal(new[] { "* North", "10" }, request.DataTableRows[2]);
    }

    [Fact]
    public void CachedCategoryTable_UsesAuthoredAxisFormatWhenSourceTextIsUnavailable()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Line, FirstRowIsHeader = false, FirstColIsCategories = false,
            YAxisNumberFormatCode = "0.000",
            DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 1, 1)),
            DataTable = new ChartDataTableModel(),
            EmbeddedSeriesData = [new(0, "North", ["A"], [1.25])]
        };
        static bool Missing(uint row, uint col, out double value, out string text)
        {
            value = 0;
            text = string.Empty;
            return false;
        }
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Missing, new Measurer())!;
        Assert.Equal(new[] { "North", "1.250" }, request.DataTableRows![1]);
    }

    [Fact]
    public void BubbleTable_KeepsSizeColumnsWithTheirSeries()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Bubble, FirstRowIsHeader = true, FirstColIsCategories = false,
            DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 3, 5)),
            DataTable = new ChartDataTableModel { ShowLegendKeys = true },
            SeriesOrderOverrides = [new(0, 1), new(1, 0)]
        };
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer())!;
        Assert.Equal(new[] { "X", "* R1C4", "R1C4 Size", "* R1C2", "R1C2 Size" }, request.DataTableRows![0]);
        Assert.Equal(new[] { "R2C1", "R2C4", "R2C5", "R2C2", "R2C3" }, request.DataTableRows[1]);
        var keys = ChartDataTableLegendKeyPlanner.GetKeys(chart, request, request.DataTableRows);
        Assert.Equal(1, keys[1]);
        Assert.Equal(0, keys[3]);
    }
}
