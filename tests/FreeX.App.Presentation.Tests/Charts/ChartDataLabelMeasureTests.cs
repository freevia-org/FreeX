using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartDataLabelMeasureTests
{
    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Pie)]
    public void Layout_UsesAuthoredRunSizesForLabelBounds(ChartType type)
    {
        const string xml = """
            <c:tx xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                  xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:rich><a:p><a:r><a:rPr b="1" sz="2400"/><a:t>Large</a:t></a:r>
                <a:br/><a:r><a:t>Small</a:t></a:r></a:p></c:rich>
            </c:tx>
            """;
        var chart = new ChartModel
        {
            Type = type, ShowLegend = false,
            PointDataLabelFormats = [new(0, 0, CustomTextXml: xml)]
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10] }],
            PlotArea = new PlotRect(40, 35, 240, 150), TextMeasurer = new FakeTextMeasurer()
        };
        var label = Assert.Single(ChartLayoutEngine.Layout(request).DataLabels);
        Assert.Equal("Large\nSmall", label.Text);
        Assert.True(label.Bounds.Width > 5 * 24 * .6);
        Assert.True(label.Bounds.Height >= 24 + (label.FontSize ?? 10));
        Assert.Equal(label.Anchor, label.Bounds.Center);
    }

    [Fact]
    public void Measure_UnstyledLabelsKeepExistingMeasurement()
    {
        var request = new ChartLayoutRequest
        {
            Chart = new ChartModel(), TextMeasurer = new FakeTextMeasurer(),
            Categories = [], Series = [], PlotArea = new PlotRect(0, 0, 100, 100)
        };
        Assert.Equal(request.TextMeasurer.Measure("plain", null, 10, false, false),
            ChartDataLabelMeasure.Measure(request, "plain", 0, 0, 10));
    }
}
