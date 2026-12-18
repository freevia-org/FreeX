using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;
using Xunit;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class RangeDataLabelGeometryTests
{
    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.ThreeDPie)]
    [InlineData(ChartType.Doughnut)]
    [InlineData(ChartType.PieOfPie)]
    [InlineData(ChartType.BarOfPie)]
    public void PieFamilyUsesCellTextOnBothPrimaryAndSecondaryPlots(ChartType type)
    {
        var chart = Chart(type, c =>
        {
            c.OfPieSplitType = ChartOfPieSplitType.Custom;
            c.OfPieCustomSplitPoints = [2, 3];
            c.ShowDataLabels = true;
            c.DataLabelPosition = ChartDataLabelPosition.OutsideEnd;
        });
        chart.RangeDataLabels.AddRange([new(0, 0, "Primary"), new(0, 1, ""),
            new(0, 2, "Secondary"), new(0, 3, "Deleted")]);
        chart.PointDataLabelFormats.Add(new ChartPointDataLabelFormat(0, 3, IsDeleted: true));
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C", "D"],
            [Series(0, "First", 40, 30, 20, 10)]));
        var expected = type is ChartType.PieOfPie or ChartType.BarOfPie
            ? new[] { "30", "Primary", "Secondary" }
            : ["Primary", "Secondary"];
        Assert.Equal(expected, layout.DataLabels.Select(label => label.Text).OrderBy(text => text));
        Assert.All(layout.DataLabels, label => Assert.Equal(0, label.SeriesIndex));
    }

    [Fact]
    public void ComboLabelUsesPlottedSecondaryScale()
    {
        var chart = Chart(ChartType.Column, c =>
        {
            c.ShowSecondaryAxis = true;
            c.SecondaryAxisSeriesIndexes = [1];
            c.YAxisMinimum = 0;
            c.YAxisMaximum = 1000;
            c.SecondaryAxisMinimum = 0;
            c.SecondaryAxisMaximum = 10;
            c.DataLabelPosition = ChartDataLabelPosition.OutsideEnd;
        });
        chart.RangeDataLabels.Add(new ChartRangeDataLabel(1, 0, "Growth"));
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A"],
            [Series(0, "Primary", 100), Series(1, "Secondary", 5)]));
        var label = Assert.Single(layout.DataLabels);
        Assert.Equal("Growth", label.Text);
        Assert.Equal(layout.Series.Single(s => s.SeriesIndex == 1).Bars[0].Rect.Top - 2, label.Bounds.Bottom, 6);
    }

    [Theory]
    [InlineData(ChartType.Bar)]
    [InlineData(ChartType.StackedBar)]
    public void HorizontalLabelsFollowThePlottedEndpoint(ChartType type)
    {
        var chart = Chart(type, c => c.DataLabelPosition = ChartDataLabelPosition.OutsideEnd);
        chart.RangeDataLabels.Add(new ChartRangeDataLabel(0, 0, "Total"));
        chart.RangeDataLabels.Add(new ChartRangeDataLabel(1, 0, "Duplicate"));
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A"],
            [Series(0, "First", 10), Series(1, "Second", 20)]));
        Assert.Equal(2, layout.DataLabels.Count);
        foreach (var label in layout.DataLabels)
        {
            var bar = layout.Series.Single(s => s.SeriesIndex == label.SeriesIndex).Bars[0];
            Assert.Equal(bar.Rect.Right + 2, label.Bounds.Left, 6);
            Assert.Equal(bar.Rect.Center.Y, label.Anchor.Y, 6);
        }
        Assert.Equal(new[] { "Total", "Duplicate" }, layout.DataLabels.Select(label => label.Text));
    }

    [Theory]
    [InlineData(ChartType.Column, false)]
    [InlineData(ChartType.StackedColumn, false)]
    [InlineData(ChartType.Column, true)]
    [InlineData(ChartType.StackedColumn, true)]
    public void VerticalLabelsFollowTheirOwnPositiveAndNegativeEndpoints(ChartType type, bool reversed)
    {
        var chart = Chart(type, c =>
        {
            c.YAxisReverseOrder = reversed;
            c.DataLabelPosition = ChartDataLabelPosition.OutsideEnd;
        });
        chart.RangeDataLabels.AddRange([
            new(0, 0, "First"), new(1, 0, "Second"),
            new(0, 1, "Negative"), new(1, 1, "Other negative"),
            new(1, 0, "Repeated")
        ]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"],
            [Series(0, "First", 10, -5), Series(1, "Second", 20, -8)]));
        Assert.Equal(4, layout.DataLabels.Count);
        foreach (var label in layout.DataLabels)
        {
            var bar = layout.Series.Single(s => s.SeriesIndex == label.SeriesIndex)
                .Bars.Single(b => b.PointIndex == label.PointIndex);
            var atTop = (bar.Value >= 0) != reversed;
            Assert.Equal(atTop ? bar.Rect.Top - 2 : bar.Rect.Bottom + 2,
                atTop ? label.Bounds.Bottom : label.Bounds.Top, 6);
            Assert.Equal(bar.Rect.Center.X, label.Anchor.X, 6);
        }
    }

    [Fact]
    public void CellTextReplacesOrdinaryLabelsAndRespectsDeletedPoints()
    {
        var chart = Chart(ChartType.Column, c => c.ShowDataLabels = true);
        chart.RangeDataLabels.AddRange([new(0, 0, "Cell text"), new(0, 1, "Deleted")]);
        chart.PointDataLabelFormats.Add(new ChartPointDataLabelFormat(0, 1, IsDeleted: true));
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"], [Series(0, "First", 10, 20)]));
        var label = Assert.Single(layout.DataLabels);
        Assert.Equal("Cell text", label.Text);
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Bar)]
    public void CellLabelsHonorPointAndSeriesPositions(ChartType type)
    {
        var chart = Chart(type);
        chart.RangeDataLabels.AddRange([new(0, 0, "Center"), new(0, 1, "Left"), new(1, 0, "Base")]);
        chart.SeriesDataLabelFormats.Add(new ChartSeriesDataLabelFormat(0, Position: ChartDataLabelPosition.Center));
        chart.SeriesDataLabelFormats.Add(new ChartSeriesDataLabelFormat(1, Position: ChartDataLabelPosition.InsideBase));
        chart.PointDataLabelFormats.Add(new ChartPointDataLabelFormat(0, 1, Position: ChartDataLabelPosition.Left));
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"],
            [Series(0, "First", 10, 15), Series(1, "Second", 20, 25)]));
        var center = layout.Series.Single(s => s.SeriesIndex == 0).Bars[0].Rect.Center;
        Assert.Equal(center, layout.DataLabels.Single(label => label.Text == "Center").Anchor);
        var second = layout.Series.Single(s => s.SeriesIndex == 0).Bars[1].Rect;
        Assert.Equal((type == ChartType.Bar ? second.Right : second.Center.X) - 2,
            layout.DataLabels.Single(label => label.Text == "Left").Bounds.Right, 6);
        var baseLabel = layout.DataLabels.Single(label => label.Text == "Base");
        var bar = layout.Series.Single(s => s.SeriesIndex == 1).Bars[0].Rect;
        if (type == ChartType.Bar)
            Assert.Equal(bar.Left + 2, baseLabel.Bounds.Left, 6);
        else
            Assert.Equal(bar.Bottom - 2, baseLabel.Bounds.Bottom, 6);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NumericLabelsUseTheirOwnSeriesAndXCoordinate(bool bubble)
    {
        var chart = Chart(bubble ? ChartType.Bubble : ChartType.Scatter);
        chart.RangeDataLabels.Add(new ChartRangeDataLabel(1, 0, "Second"));
        var series = bubble
            ? new[] { BubbleSeries(0, "First", [1, 2], [4, 5], [1, 1]), BubbleSeries(1, "Second", [8, 9], [2, 3], [1, 1]) }
            : new[] { ScatterSeries(0, "First", [1, 2], 4, 5), ScatterSeries(1, "Second", [8, 9], 2, 3) };
        var layout = ChartLayoutEngine.Layout(Request(chart, [], series));
        var label = Assert.Single(layout.DataLabels);
        var second = layout.Series.Single(item => item.SeriesIndex == 1);
        var expected = bubble ? second.Bubbles[0].Center : second.Points[0].Position;
        Assert.Equal(1, label.SeriesIndex);
        Assert.Equal(expected, label.Anchor);
    }
}
