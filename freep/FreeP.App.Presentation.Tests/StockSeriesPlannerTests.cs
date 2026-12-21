using System.IO.Compression;
using System.Xml.Linq;
using FreeP.Core.IO;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class StockSeriesPlannerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeparateVolumePlotUsesPositionalPricesAndRoundTrips(bool withOpen)
    {
        var chart = new ChartShape { ChartType = ChartType.Stock, HasHighLowLines = true };
        chart.Categories.AddRange(["A", "B"]);
        foreach (double value in withOpen ? new double[] { 10, 14, 8, 12 } : new double[] { 14, 8, 12 })
        {
            var price = new ChartSeries { Name = "Localized" };
            price.Values.AddRange([value, value + 1]);
            chart.Series.Add(price);
        }
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.ColumnClustered });
        var volume = new ChartSeries { Name = "Transactions", PlotGroupIndex = 1,
            OverrideChartType = ChartType.ColumnClustered };
        volume.Values.AddRange([1000, null]);
        chart.Series.Add(volume);

        var deck = new Presentation();
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape { Id = 2, Kind = SlideShapeKind.Chart, Chart = chart,
            ExtentCxEmu = 4000000, ExtentCyEmu = 3000000 });
        deck.Slides.Add(slide);
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(deck, stream);
        // Exercise the common OOXML order with the column group before the stock group.
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.Entries.Single(e => e.FullName.StartsWith("ppt/charts/chart", StringComparison.Ordinal) &&
                e.FullName.EndsWith(".xml", StringComparison.Ordinal));
            XDocument doc;
            using (var input = entry.Open()) doc = XDocument.Load(input);
            XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
            var area = doc.Descendants(c + "plotArea").Single();
            var bar = area.Element(c + "barChart")!;
            bar.Remove();
            area.Element(c + "stockChart")!.AddBeforeSelf(bar);
            entry.Delete();
            using var output = zip.CreateEntry(entry.FullName).Open();
            doc.Save(output);
        }
        stream.Position = 0;
        var loaded = PptxPackageReader.Read(stream).Slides[0].Shapes.Single().Chart!;
        Assert.True(StockSeriesPlanner.TryResolve(loaded, out var dimensions));
        Assert.Equal(withOpen ? 0 : (int?)null, dimensions!.Open);
        Assert.Equal(withOpen ? 1 : 0, dimensions.High);
        Assert.Equal(withOpen ? 4 : 3, dimensions.Volume);
        Assert.Equal(new double?[] { 1000, null }, loaded.Series[dimensions.Volume!.Value].Values);
        var range = ChartRenderPlanner.ComputePrimaryValueAxisRange(loaded);
        Assert.True(range.max < 1000);
        Assert.Single(ChartRenderPlanner.BuildStockVolumePrimitives(loaded, new(0, 0, 200, 100)));
        Assert.Equal(2, ChartRenderPlanner.BuildStockPrimitivePlan(loaded, new(0, 0, 200, 100)).HighLowLines.Count);
    }

    [Fact]
    public void UnsupportedSeriesCountsAndGroupsAreNotGuessed()
    {
        var chart = new ChartShape { ChartType = ChartType.Stock };
        for (int i = 0; i < 6; i++) chart.Series.Add(new ChartSeries());
        Assert.False(StockSeriesPlanner.TryResolve(chart, out _));
        Assert.Empty(ChartRenderPlanner.BuildStockPrimitivePlan(chart, new(0, 0, 200, 100)).HighLowLines);
    }

    [Fact]
    public void VolumeUsesItsAuthoredSecondaryScale()
    {
        var chart = new ChartShape { ChartType = ChartType.Stock,
            SecondaryValueAxis = new ChartAxis { Min = 0, Max = 2000 } };
        foreach (double value in new[] { 14d, 8d, 12d, 1000d })
        {
            var series = new ChartSeries { PlotGroupIndex = chart.Series.Count == 3 ? 1 : 0,
                OnSecondaryAxis = chart.Series.Count == 3 };
            series.Values.Add(value);
            chart.Series.Add(series);
        }
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.ColumnClustered });
        var bar = Assert.Single(ChartRenderPlanner.BuildStockVolumePrimitives(chart, new(0, 0, 200, 100)));
        Assert.Equal(50, bar.Bounds.Height);
        Assert.Equal(100, bar.Bounds.Bottom);
    }
}
