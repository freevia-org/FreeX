using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

// Checked in Excel 365: Excel saves 3-D, stock, surface, Pie of Pie, Bar of Pie and combination
// charts to .xls and reads them back as the same chart types with the same series. FreeX left
// these charts out of an .xls it wrote from a workbook read from another format (or made in
// FreeX), with a warning that it could not write them. A volume stock chart is a column group and
// a stock group, which Excel puts on a second pair of axes.
public class ThreeDStockAndComboChartsXlsTests
{
    private static Workbook ChartWorkbook()
    {
        var workbook = new Workbook("T");
        var data = workbook.AddSheet("Data");
        string[] headers = ["Day", "High", "Low", "Close", "Last"];
        for (uint column = 1; column <= 5; column++)
            data.SetCell(new CellAddress(data.Id, 1, column), new TextValue(headers[column - 1]));
        for (uint row = 2; row <= 6; row++)
        {
            data.SetCell(new CellAddress(data.Id, row, 1), new TextValue($"d{row}"));
            data.SetCell(new CellAddress(data.Id, row, 2), new NumberValue(20 + row));
            data.SetCell(new CellAddress(data.Id, row, 3), new NumberValue(10 + row));
            data.SetCell(new CellAddress(data.Id, row, 4), new NumberValue(15 + row));
            data.SetCell(new CellAddress(data.Id, row, 5), new NumberValue(16 + row));
        }

        var index = 0;
        ChartModel Add(ChartType type, string range)
        {
            var chart = new ChartModel
            {
                Name = type.ToString(), Type = type, DataRange = GridRange.Parse(range, data.Id),
                FirstRowIsHeader = true, FirstColIsCategories = true,
                Left = 300 + index % 3 * 430, Top = 10 + index / 3 * 290, Width = 420, Height = 280,
            };
            index++;
            data.Charts.Add(chart);
            return chart;
        }

        Add(ChartType.ThreeDColumn, "A1:D6");
        Add(ChartType.ThreeDPie, "A1:B6");
        Add(ChartType.ThreeDLine, "A1:D6");
        Add(ChartType.ThreeDArea, "A1:D6");
        Add(ChartType.Stock, "A1:D6");
        Add(ChartType.ThreeDSurface, "A1:D6");
        Add(ChartType.PieOfPie, "A1:B6");
        Add(ChartType.BarOfPie, "A1:B6");
        var combo = Add(ChartType.Column, "A1:D6");
        combo.Name = "Combo";
        combo.ComboLineSeriesIndexes = [2];
        combo.SecondaryAxisSeriesIndexes = [2];
        combo.UseComboLineForSecondarySeries = true;
        combo.ShowSecondaryAxis = true;
        Add(ChartType.Stock, "A1:E6").StockSubtype = StockChartSubtype.VolumeHighLowClose;
        return workbook;
    }

    [Fact]
    public void ThreeDStockSurfaceOfPieAndComboCharts_AreWrittenToXls()
    {
        var adapter = new LegacyXlsFileAdapter();
        using var stream = new MemoryStream();

        var warnings = adapter.SaveWithWarnings(ChartWorkbook(), stream).Warnings;

        warnings.Should().BeEmpty();
        var reloaded = new LegacyXlsFileAdapter().Load(new MemoryStream(stream.ToArray()));
        var charts = reloaded.GetSheet("Data")!.Charts;
        charts.Select(chart => chart.Type).Should().Equal(
            ChartType.ThreeDColumn, ChartType.ThreeDPie, ChartType.ThreeDLine, ChartType.ThreeDArea, ChartType.Stock,
            ChartType.ThreeDSurface, ChartType.PieOfPie, ChartType.BarOfPie, ChartType.Column, ChartType.Stock);
        charts.Select(chart => ChartTypeSupport.GetDataSeriesCount(chart)).Should().Equal(3, 1, 3, 3, 3, 3, 1, 1, 3, 4);
        charts[8].ComboLineSeriesIndexes.Should().Equal(2);
        charts[8].SecondaryAxisSeriesIndexes.Should().Equal(2);
        charts[9].StockSubtype.Should().Be(StockChartSubtype.VolumeHighLowClose);
    }
}
