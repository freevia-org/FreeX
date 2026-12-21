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
        var chart = new ChartShape { ChartType = ChartType.Stock, HasHighLowLines = true,
            DataLabels = new ChartDataLabels { ShowValue = true },
            SecondaryValueAxis = new ChartAxis { Min = 0, Max = 2000 } };
        chart.ValueAxis.Min = 5;
        chart.ValueAxis.Max = 20;
        chart.Categories.AddRange(["A", "B"]);
        foreach (double value in withOpen ? new double[] { 10, 14, 8, 12 } : new double[] { 14, 8, 12 })
        {
            var price = new ChartSeries { Name = "Localized" };
            price.Values.AddRange([value, value + 1]);
            chart.Series.Add(price);
        }
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.ColumnClustered,
            DataLabels = new ChartDataLabels { ShowCategoryName = true } });
        var volume = new ChartSeries { Name = "Transactions", PlotGroupIndex = 1,
            OverrideChartType = ChartType.ColumnClustered, OnSecondaryAxis = true };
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
            bar.Descendants(c + "cat").Descendants(c + "v").First().Value = "Volume category";
            var valueAxes = area.Elements(c + "valAx").ToArray();
            Assert.Equal(2, valueAxes.Length);
            valueAxes[1].Remove();
            valueAxes[0].AddBeforeSelf(valueAxes[1]);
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
        Assert.Equal(new[] { "A", "B" }, loaded.Categories);
        Assert.Equal(5d, loaded.ValueAxis.Min);
        Assert.Equal(20d, loaded.ValueAxis.Max);
        Assert.Equal(2000d, loaded.SecondaryValueAxis!.Max);
        Assert.All(loaded.Series.Take(withOpen ? 4 : 3), series => Assert.False(series.OnSecondaryAxis));
        Assert.True(loaded.Series[dimensions.Volume.Value].OnSecondaryAxis);
        Assert.True(loaded.DataLabels!.ShowValue);
        Assert.False(loaded.DataLabels.ShowCategoryName);
        Assert.True(loaded.AdditionalPlotGroups[0].DataLabels!.ShowCategoryName);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VolumeLabelsAlignWithRenderedRectangles(bool reverseCategories)
    {
        var chart = new ChartShape { ChartType = ChartType.Stock,
            SecondaryValueAxis = new ChartAxis { Min = 0, Max = 2000 } };
        chart.CategoryAxis.ReverseOrder = reverseCategories;
        chart.Categories.AddRange(["A", "B", "C"]);
        foreach (double value in new[] { 14d, 8d, 12d, 1000d })
        {
            var series = new ChartSeries { PlotGroupIndex = chart.Series.Count == 3 ? 1 : 0,
                OnSecondaryAxis = chart.Series.Count == 3 };
            series.Values.AddRange([value, null, value / 2]);
            chart.Series.Add(series);
        }
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.ColumnClustered,
            DataLabels = new ChartDataLabels { ShowValue = true, Position = DataLabelPosition.Center } });
        var plot = new ChartPlanRect(10, 20, 300, 200);
        var bars = ChartRenderPlanner.BuildStockVolumePrimitives(chart, plot);
        var labels = ChartRenderPlanner.BuildDataLabelPlans(chart, plot).Where(label => label.SeriesIndex == 3).ToArray();
        Assert.Equal(2, labels.Length);
        foreach (var label in labels)
        {
            var bar = bars.Single(b => b.CategoryIndex == label.CategoryIndex).Bounds;
            Assert.Equal(bar.X + bar.Width / 2, label.Bounds.X + label.Bounds.Width / 2, 8);
            Assert.Equal(bar.Y + bar.Height / 2, label.Bounds.Y + label.Bounds.Height / 2, 8);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VolumeGeometryAndLabelsUseTypedSeriesOwnershipNotNames(bool legacy)
    {
        var chart = new ChartShape { ChartType = ChartType.Stock };
        chart.Categories.Add("A");
        void Add(double value, string? name, int group = 0)
        {
            var series = new ChartSeries { Name = name ?? string.Empty, PlotGroupIndex = group };
            series.Values.Add(value);
            if (value == 1000)
                series.DataLabels = new ChartDataLabels { ShowValue = true, Position = DataLabelPosition.Center };
            chart.Series.Add(series);
        }
        if (legacy)
        {
            Add(1000, null);
            Add(10, "Volume");
            Add(14, "High");
            Add(8, "Low");
            Add(12, "Close");
        }
        else
        {
            chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.ColumnClustered });
            Add(10, "Volume");
            Add(1000, null, 1);
            Add(14, "High");
            Add(8, "Low");
            Add(12, "Close");
        }
        var plot = new ChartPlanRect(0, 0, 200, 100);
        var bar = Assert.Single(ChartRenderPlanner.BuildStockVolumePrimitives(chart, plot));
        var label = Assert.Single(ChartRenderPlanner.BuildDataLabelPlans(chart, plot));
        Assert.Equal(legacy ? 0 : 1, bar.SeriesIndex);
        Assert.Equal(bar.SeriesIndex, label.SeriesIndex);
        Assert.Equal(bar.Bounds.X + bar.Bounds.Width / 2, label.Bounds.X + label.Bounds.Width / 2, 8);
        Assert.Equal(bar.Bounds.Y + bar.Bounds.Height / 2, label.Bounds.Y + label.Bounds.Height / 2, 8);
    }

    [Fact]
    public void AmbiguousFourSeriesRequiresExplicitVolumeOwnership()
    {
        var chart = new ChartShape { ChartType = ChartType.Stock };
        foreach (string name in new[] { "Volume", "High", "Low", "Close" })
            chart.Series.Add(new ChartSeries { Name = name });
        Assert.False(StockSeriesPlanner.TryResolve(chart, out _));
        chart.Series[0].OverrideChartType = ChartType.ColumnClustered;
        Assert.True(StockSeriesPlanner.TryResolve(chart, out var dimensions));
        Assert.Null(dimensions!.Open);
        Assert.Equal(0, dimensions.Volume);
        Assert.Equal(1, dimensions.High);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedAxisVolumeUsesAuthoredBoundsAndDirection(bool reverse)
    {
        var chart = new ChartShape { ChartType = ChartType.Stock };
        chart.ValueAxis.Min = 25;
        chart.ValueAxis.Max = 100;
        chart.ValueAxis.ReverseOrder = reverse;
        foreach (double value in new[] { 70d, 40d, 60d, 75d })
        {
            var series = new ChartSeries { PlotGroupIndex = chart.Series.Count == 3 ? 1 : 0 };
            series.Values.Add(value);
            chart.Series.Add(series);
        }
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.ColumnClustered });
        var bar = Assert.Single(ChartRenderPlanner.BuildStockVolumePrimitives(chart, new(0, 0, 200, 150)));
        Assert.Equal(100, bar.Bounds.Height, 8);
        Assert.Equal(reverse ? 0 : 50, bar.Bounds.Y, 8);
    }
}
