using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartXYDataTableTests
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
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public void LiveTablesUseVisiblePlottedSeriesAndPoints(ChartType type)
    {
        var sheet = new Sheet(SheetId.New(), "Source");
        sheet.HiddenRows.Add(3);
        sheet.HiddenCols.Add(2);
        var chart = new ChartModel
        {
            Type = type, FirstRowIsHeader = true, FirstColIsCategories = false,
            DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 4, type == ChartType.Bubble ? 5u : 3u)),
            DataTable = new ChartDataTableModel { ShowLegendKeys = true }
        };
        // Bubble requires both Y and size columns to be visible.
        if (type == ChartType.Bubble)
        {
            sheet.HiddenCols.Clear();
            sheet.HiddenCols.Add(4);
            chart.DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 4, 5));
        }
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer(), sheet)!;
        var rows = request.DataTableRows!;
        Assert.Equal(3, rows.Count);
        if (type == ChartType.Bubble)
        {
            Assert.Equal(new[] { "X", "* R1C2", "R1C2 Size" }, rows[0]);
            Assert.Equal(new[] { "R2C1", "R2C2", "R2C3" }, rows[1]);
            Assert.Equal(new[] { "R4C1", "R4C2", "R4C3" }, rows[2]);
        }
        else
        {
            Assert.Equal(new[] { "X", "* R1C3" }, rows[0]);
            Assert.Equal(new[] { "R2C1", "R2C3" }, rows[1]);
            Assert.Equal(new[] { "R4C1", "R4C3" }, rows[2]);
        }
        Assert.Equal(request.Series[0].SeriesIndex, Assert.Single(ChartDataTableLegendKeyPlanner.GetKeys(chart, request, rows)).Value);
    }

    [Fact]
    public void TransposedBubbleTableUsesTheSamePhysicalCellsAsThePlot()
    {
        var sheet = new Sheet(SheetId.New(), "Source");
        sheet.HiddenRows.Add(4);
        sheet.HiddenCols.Add(3);
        var chart = new ChartModel
        {
            Type = ChartType.Bubble, SeriesInRows = true, FirstRowIsHeader = true,
            FirstColIsCategories = false,
            DataRange = new GridRange(new CellAddress(default, 1, 1), new CellAddress(default, 5, 4)),
            DataTable = new ChartDataTableModel { ShowLegendKeys = true }
        };
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellAccessor)Read, new Measurer(), sheet)!;

        Assert.Equal(new[] { "X", "* R2C1", "R2C1 Size" }, request.DataTableRows![0]);
        Assert.Equal(new[] { "R1C2", "R2C2", "R3C2" }, request.DataTableRows[1]);
        Assert.Equal(new[] { "R1C4", "R2C4", "R3C4" }, request.DataTableRows[2]);
    }

    [Fact]
    public void NumericFallbacksUseAuthoredFormatsAndKeepSourceText()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Bubble, XAxisNumberFormatCode = "0.000",
            DataLabelNumberFormatCode = "0.00"
        };
        ChartSeriesData[] series =
        [
            new() { SeriesIndex = 0, Name = "A", XValues = [1.25, 2.5], Values = [3.25, 4.5],
                DisplayValues = ["source", "source"], SizeValues = [5.25, 6.5] }
        ];
        var rows = ChartXYDataTablePlanner.Build(chart, series);
        Assert.Equal(new[] { "1.250", "source", "5.25" }, rows[1]);
        Assert.Equal(new[] { "2.500", "source", "6.50" }, rows[2]);
    }

    [Fact]
    public void EqualXCoordinatesWithDifferentSourceFormatsKeepBothDisplays()
    {
        var chart = new ChartModel { Type = ChartType.Scatter, DataTable = new ChartDataTableModel { ShowLegendKeys = true } };
        ChartSeriesData[] series =
        [
            new() { SeriesIndex = 0, Name = "A", XValues = [1, 2], XDisplayValues = ["1.0", "2.0"], Values = [4, 5] },
            new() { SeriesIndex = 1, Name = "B", XValues = [1, 2], XDisplayValues = ["01", "02"], Values = [6, 7] }
        ];
        var rows = ChartXYDataTablePlanner.Build(chart, series);
        Assert.Equal(new[] { "A X", "* A", "B X", "* B" }, rows[0]);
        Assert.Equal(new[] { "1.0", "4", "01", "6" }, rows[1]);
        Assert.Equal(new[] { "2.0", "5", "02", "7" }, rows[2]);
    }

    [Fact]
    public void ImplicitXCoordinatesMatchThePlottedPointIndexes()
    {
        var chart = new ChartModel { Type = ChartType.Scatter };
        ChartSeriesData[] series = [new() { SeriesIndex = 0, Name = "A", Values = [4, 5] }];
        var rows = ChartXYDataTablePlanner.Build(chart, series);
        Assert.Equal(new[] { "0", "4" }, rows[1]);
        Assert.Equal(new[] { "1", "5" }, rows[2]);
    }

    [Fact]
    public void LegendKeysUseValueColumnsEvenWhenSeriesNamesStartWithAnAsterisk()
    {
        var chart = new ChartModel { Type = ChartType.Bubble, DataTable = new ChartDataTableModel { ShowLegendKeys = true } };
        ChartSeriesData[] series =
        [
            new() { SeriesIndex = 3, Name = "* A", XValues = [1], Values = [4], SizeValues = [9] },
            new() { SeriesIndex = 7, Name = "* B", XValues = [2], Values = [6], SizeValues = [8] }
        ];
        var rows = ChartXYDataTablePlanner.Build(chart, series);
        var request = new ChartLayoutRequest
        {
            Chart = chart, Series = series, Categories = [], PlotArea = new PlotRect(0, 0, 400, 300), TextMeasurer = new Measurer()
        };
        Assert.Equal(new Dictionary<int, int> { [1] = 3, [4] = 7 }, ChartDataTableLegendKeyPlanner.GetKeys(chart, request, rows));
    }

    [Fact]
    public void IndependentCachedXValuesKeepTheirSeriesAndLegendKeys()
    {
        var chart = new ChartModel { Type = ChartType.Bubble, DataTable = new ChartDataTableModel { ShowLegendKeys = true } };
        ChartSeriesData[] series =
        [
            new() { SeriesIndex = 3, Name = "A", XValues = [1, 2], XDisplayValues = ["one", "two"], Values = [4, null], SizeValues = [9, 8] },
            new() { SeriesIndex = 7, Name = "B", XValues = [5], Values = [6], SizeValues = [7] }
        ];
        var rows = ChartXYDataTablePlanner.Build(chart, series);
        Assert.Equal(new[] { "A X", "* A", "A Size", "B X", "* B", "B Size" }, rows[0]);
        Assert.Equal(new[] { "one", "4", "9", "5", "6", "7" }, rows[1]);
        Assert.Equal(new[] { "two", "", "8", "", "", "" }, rows[2]);
        var request = new ChartLayoutRequest
        {
            Chart = chart, Series = series, Categories = [], PlotArea = new PlotRect(0, 0, 400, 300), TextMeasurer = new Measurer()
        };
        Assert.Equal(new Dictionary<int, int> { [1] = 3, [4] = 7 }, ChartDataTableLegendKeyPlanner.GetKeys(chart, request, rows));
    }
}
