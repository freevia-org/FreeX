using System.IO.Compression;
using System.Xml.Linq;
using FreeP.Core.IO;

namespace FreeP.App.Compositor.Tests;

public sealed class ChartDateAxisPackageTests
{
    [Fact]
    public void Combo_MultipleCategoryAxesPreserveIdentityAndSharedReferences()
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered, Categories = { "A", "B" },
            SecondaryValueAxis = new ChartAxis { AxisPosition = "r" } };
        var first = new ChartAxis { AxisId = 101, AxisPosition = "t", ReverseOrder = true };
        var second = new ChartAxis { AxisId = 102, AxisPosition = "t", IsDateAxis = true, MajorUnit = 2 };
        foreach (var axis in new[] { first, second, first })
        {
            chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.Line, XAxis = axis });
            chart.Series.Add(new ChartSeries { PlotGroupIndex = chart.AdditionalPlotGroups.Count,
                OverrideChartType = ChartType.Line, OnSecondaryAxis = true, Values = { 1, 2 } });
        }
        chart.Series.Insert(0, new ChartSeries { Values = { 2, 3 } });
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape { Id = 1, Kind = SlideShapeKind.Chart, Chart = chart, ExtentCxEmu = 1000000, ExtentCyEmu = 1000000 });
        var presentation = new Presentation();
        presentation.Slides.Add(slide);
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        stream.Position = 0;
        var restored = PptxPackageReader.Read(stream).Slides[0].Shapes[0].Chart!;
        var axes = restored.AdditionalPlotGroups.Select(g => g.XAxis!).ToArray();
        axes.Select(a => a.AxisId).Should().Equal(101u, 102u, 101u);
        axes[0].ReverseOrder.Should().BeTrue();
        axes[1].IsDateAxis.Should().BeTrue();
        axes[1].MajorUnit.Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Combo_IndependentCategoryAxisRoundTrips(bool regenerate)
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered, RegenerateWorkbookOnSave = regenerate, SecondaryValueAxis = new ChartAxis { AxisPosition = "r" } };
        chart.Categories.AddRange(["2024-02-28", "2024-02-29", "2024-03-03"]);
        chart.CategoryAxis.IsDateAxis = true;
        var axis = new ChartAxis
        {
            IsDateAxis = true, AxisPosition = "t", ReverseOrder = true,
            NumberFormatCode = "mmm d", MajorTimeUnit = ChartDateAxisTimeUnit.Days, MajorUnit = 2
        };
        var group = new ChartPlotGroup { ChartType = ChartType.Line, XAxis = axis };
        group.Categories.AddRange(["2024-01-01", "2024-01-02", "2024-01-05", "2024-01-09"]);
        chart.AdditionalPlotGroups.Add(group);
        chart.Series.Add(new ChartSeries { Values = { 2, 4, 3 } });
        chart.Series.Add(new ChartSeries { PlotGroupIndex = 1, OverrideChartType = ChartType.Line, OnSecondaryAxis = true, Values = { 1, 2, 3, 4 } });
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape { Id = 1, Kind = SlideShapeKind.Chart, Chart = chart, ExtentCxEmu = 1000000, ExtentCyEmu = 1000000 });
        SlideCloner.CloneSlide(slide).Shapes.Single().Chart!.AdditionalPlotGroups.Single().Categories
            .Should().Equal(group.Categories);
        var presentation = new Presentation();
        presentation.Slides.Add(slide);
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        stream.Position = 0;
        var restored = PptxPackageReader.Read(stream).Slides[0].Shapes[0].Chart!;
        var secondary = restored.AdditionalPlotGroups.Single().XAxis!;
        secondary.IsDateAxis.Should().BeTrue();
        secondary.ReverseOrder.Should().BeTrue();
        secondary.AxisPosition.Should().Be("t");
        secondary.NumberFormatCode.Should().Be("mmm d");
        secondary.MajorUnit.Should().Be(2);
        restored.CategoryAxis.ReverseOrder.Should().BeFalse();
        restored.Categories.Should().Equal(chart.Categories);
        restored.AdditionalPlotGroups.Single().Categories.Should().Equal(group.Categories);
    }

    [Fact]
    public void DateAxis_RoundTripsIdentityUnitsIntervalsAndBounds()
    {
        var chart = new ChartShape { ChartType = ChartType.Line };
        chart.CategoryAxis.IsDateAxis = true;
        chart.CategoryAxis.BaseTimeUnit = ChartDateAxisTimeUnit.Days;
        chart.CategoryAxis.MajorTimeUnit = ChartDateAxisTimeUnit.Months;
        chart.CategoryAxis.MinorTimeUnit = ChartDateAxisTimeUnit.Years;
        chart.CategoryAxis.MajorUnit = 2;
        chart.CategoryAxis.MinorUnit = 0.5;
        chart.CategoryAxis.Min = 45000;
        chart.CategoryAxis.Max = 46000;
        chart.CategoryAxis.ReverseOrder = true;
        chart.CategoryAxis.AutoCrossing = true;
        chart.Series.Add(new ChartSeries { Values = { 1, 2, 3 } });
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape { Id = 1, Kind = SlideShapeKind.Chart, Chart = chart, ExtentCxEmu = 1000000, ExtentCyEmu = 1000000 });
        var clone = SlideCloner.CloneSlide(slide).Shapes.Single().Chart!.CategoryAxis;
        clone.Should().NotBeSameAs(chart.CategoryAxis);
        clone.IsDateAxis.Should().BeTrue();
        clone.BaseTimeUnit.Should().Be(ChartDateAxisTimeUnit.Days);
        clone.MajorTimeUnit.Should().Be(ChartDateAxisTimeUnit.Months);
        clone.MinorTimeUnit.Should().Be(ChartDateAxisTimeUnit.Years);

        var presentation = new Presentation();
        presentation.Slides.Add(slide);
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var entry = zip.Entries.Single(e => e.FullName == "ppt/charts/chart1.xml").Open();
            var doc = XDocument.Load(entry);
            XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
            var axis = doc.Descendants(c + "dateAx").Single();
            axis.Elements().Select(e => e.Name.LocalName).Should()
                .ContainInOrder("auto", "baseTimeUnit", "majorUnit", "majorTimeUnit", "minorUnit", "minorTimeUnit");
            axis.Element(c + "baseTimeUnit")!.Attribute("val")!.Value.Should().Be("days");
            axis.Element(c + "majorTimeUnit")!.Attribute("val")!.Value.Should().Be("months");
            axis.Element(c + "minorTimeUnit")!.Attribute("val")!.Value.Should().Be("years");
        }
        stream.Position = 0;
        var restored = PptxPackageReader.Read(stream).Slides[0].Shapes[0].Chart!.CategoryAxis;
        restored.IsDateAxis.Should().BeTrue();
        restored.BaseTimeUnit.Should().Be(ChartDateAxisTimeUnit.Days);
        restored.MajorTimeUnit.Should().Be(ChartDateAxisTimeUnit.Months);
        restored.MinorTimeUnit.Should().Be(ChartDateAxisTimeUnit.Years);
        restored.MajorUnit.Should().Be(2);
        restored.MinorUnit.Should().Be(0.5);
        restored.Min.Should().Be(45000);
        restored.Max.Should().Be(46000);
        restored.ReverseOrder.Should().BeTrue();
    }

    [Fact]
    public void CategoryAxis_DoesNotBecomeDateAxis()
    {
        var chart = new ChartShape { ChartType = ChartType.Line };
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape { Id = 1, Kind = SlideShapeKind.Chart, Chart = chart, ExtentCxEmu = 1000000, ExtentCyEmu = 1000000 });
        var presentation = new Presentation();
        presentation.Slides.Add(slide);
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        stream.Position = 0;
        var axis = PptxPackageReader.Read(stream).Slides[0].Shapes[0].Chart!.CategoryAxis;
        axis.IsDateAxis.Should().BeFalse();
        axis.BaseTimeUnit.Should().BeNull();
        axis.MajorTimeUnit.Should().BeNull();
        axis.MinorTimeUnit.Should().BeNull();
    }
}
