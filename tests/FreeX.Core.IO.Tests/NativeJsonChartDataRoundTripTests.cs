using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class NativeJsonChartDataRoundTripTests
{
    [Fact]
    public void NativeSavePreservesChartSourceMappingsAndFormattingMetadata()
    {
        var workbook = new Workbook("Chart sources");
        var sheet = workbook.AddSheet("Data");
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:D4", sheet.Id),
            Hyperlink = new DrawingObjectHyperlink("https://example.com/report", "External", "Report"),
            SeriesColumnMappings = [new(0, 2), new(1, 4)],
            SeriesPlotOrder = [1, 0],
            ComboScatterSeriesIndexes = [1],
            DataLabelSeparator = ChartDataLabelSeparator.Custom,
            DataLabelSeparatorText = ".",
            QuartileMethod = "inclusive",
            VerbatimSeriesFormulas = [new(0, "Data!$B$2:$B$4", "Data!$A$2:$A$4", "Data!$B$1")],
            AdditionalPlotGroupDataLabels = [new(1, "<dLbls />")],
            AdditionalSeriesErrorBarsXml = [new(1, "<errBars />")],
            AdditionalSeriesTrendlinesXml = [new(1, "<trendline />")],
            ErrorBarPlusRangeCacheXml = "<numCache />",
            ErrorBarMinusRangeCacheXml = "<numCache />",
            StockVolumeSeriesXml = "<ser />"
        };
        sheet.Charts.Add(chart);
        var loaded = RoundTrip(workbook);

        loaded.Hyperlink.Should().Be(chart.Hyperlink);
        loaded.SeriesColumnMappings.Should().Equal(chart.SeriesColumnMappings);
        loaded.SeriesPlotOrder.Should().Equal(chart.SeriesPlotOrder);
        loaded.ComboScatterSeriesIndexes.Should().Equal(chart.ComboScatterSeriesIndexes);
        loaded.DataLabelSeparatorText.Should().Be(".");
        loaded.QuartileMethod.Should().Be("inclusive");
        loaded.VerbatimSeriesFormulas.Should().Equal(chart.VerbatimSeriesFormulas!);
        loaded.AdditionalPlotGroupDataLabels.Should().Equal(chart.AdditionalPlotGroupDataLabels);
        loaded.AdditionalSeriesErrorBarsXml.Should().Equal(chart.AdditionalSeriesErrorBarsXml);
        loaded.AdditionalSeriesTrendlinesXml.Should().Equal(chart.AdditionalSeriesTrendlinesXml);
        loaded.ErrorBarPlusRangeCacheXml.Should().Be(chart.ErrorBarPlusRangeCacheXml);
        loaded.ErrorBarMinusRangeCacheXml.Should().Be(chart.ErrorBarMinusRangeCacheXml);
        loaded.StockVolumeSeriesXml.Should().Be(chart.StockVolumeSeriesXml);
    }

    [Fact]
    public void NativeSavePreservesCachedSeriesForUnresolvedNamedRanges()
    {
        var workbook = new Workbook("Cached chart");
        var sheet = workbook.AddSheet("Data");
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Line,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1)),
            EmbeddedSeriesData =
            [
                new(0, "Revenue", ["Jan", "Feb", "Mar"], [10, null, 30]),
                new(1, "Cost", ["Jan", "Feb", "Mar"], [4, 5, 6], [1, 2, 3], [7, 8, 9], "Volume")
            ],
            VerbatimSeriesFormulas = [new(0, "Data!Revenue", "Data!Months", null)]
        });

        var loaded = RoundTrip(workbook);
        loaded.EmbeddedSeriesData.Should().BeEquivalentTo(sheet.Charts.Single().EmbeddedSeriesData);
        ChartTypeSupport.GetDataSeriesCount(loaded).Should().Be(2);
        ChartTypeSupport.GetDataPointCount(loaded).Should().Be(3);
    }

    private static ChartModel RoundTrip(Workbook workbook)
    {
        using var stream = new MemoryStream();
        var adapter = new NativeJsonAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        return adapter.Load(stream).GetSheetAt(0).Charts.Single();
    }
}
