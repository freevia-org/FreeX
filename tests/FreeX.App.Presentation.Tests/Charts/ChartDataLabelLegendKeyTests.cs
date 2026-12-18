using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartDataLabelLegendKeyTests
{
    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Pie)]
    public void KeyOnlyLabelsRetainSpaceAndPointOverrides(ChartType type)
    {
        var chart = ChartLayoutTestData.Chart(type, c =>
        {
            c.ShowDataLabels = true;
            c.ShowDataLabelValue = false;
            c.ShowDataLabelLegendKey = true;
        });
        chart.PointDataLabelFormats.Add(new ChartPointDataLabelFormat(0, 1, ShowLegendKey: false, IsDeleted: true));
        var request = ChartLayoutTestData.Request(chart, ["A", "B"],
            [ChartLayoutTestData.Series(0, "Sales", 2, 5)]);

        var label = ChartLayoutEngine.Layout(request).DataLabels.Should().ContainSingle().Subject;
        label.Text.Should().BeEmpty();
        label.LegendKeyWidth.Should().BeGreaterThan(0);
        label.Bounds.Width.Should().BeGreaterThanOrEqualTo(label.LegendKeyWidth);
    }

    [Fact]
    public void LegendKeyUsesPointThenSeriesAndPaletteColors()
    {
        var chart = new ChartModel { Type = ChartType.Pie };
        var color = new CellColor(12, 34, 56);
        chart.PointFillColors.Add(new ChartPointFillFormat(0, 1, FillColor: color));
        var palette = ChartStylePlanner.BuildExcelSeriesPalette(WorkbookTheme.Office);
        ChartStylePlanner.ResolveDataLabelLegendKeyColor(chart, 0, 1, 1, WorkbookTheme.Office, palette).Should().Be(color);
        ChartStylePlanner.ResolveDataLabelLegendKeyColor(chart, 0, 2, 1, WorkbookTheme.Office, palette).Should().Be(palette[2]);
    }

    [Fact]
    public void LineKeyUsesSeriesStrokeDashAndPointMarkerOverrides()
    {
        var chart = new ChartModel { Type = ChartType.Line };
        var stroke = new CellColor(20, 40, 60);
        var marker = new CellColor(70, 80, 90);
        chart.SeriesFormats.Add(new ChartSeriesFormat(0, StrokeColor: stroke,
            DashStyle: ChartLineDashStyle.Dash, StrokeAlpha: 0.5, FillAlpha: 0.25));
        chart.PointMarkerFormats.Add(new ChartPointMarkerFormat(0, 2, ChartMarkerStyle.Diamond,
            FillColor: marker, BorderColor: marker));
        var series = new[] { new SeriesLayout { SeriesIndex = 0, Kind = SeriesGeometryKind.Line } };
        var key = ChartDataLabelLegendKeyPlanner.Resolve(chart, 0, 2, series, WorkbookTheme.Office,
            ChartStylePlanner.BuildExcelSeriesPalette(WorkbookTheme.Office));
        key.IsSymbol.Should().BeTrue();
        key.DrawLine.Should().BeTrue();
        key.Dash.Should().Be(ChartLineDashStyle.Dash);
        key.Stroke.Should().Be(stroke);
        key.Marker.Should().Be(ChartMarkerStyle.Diamond);
        key.MarkerFill.Should().Be(marker);
        key.MarkerStroke.Should().Be(marker);
        key.StrokeOpacity.Should().Be(0.5);
        key.MarkerFillOpacity.Should().Be(1);
        key.MarkerStrokeOpacity.Should().Be(1);
    }

    [Fact]
    public void PointMarkerOpacityOverridesSeriesOpacityInLegendKeys()
    {
        var chart = new ChartModel { Type = ChartType.Line };
        chart.SeriesFormats.Add(new ChartSeriesFormat(0, FillAlpha: 0.6, StrokeAlpha: 0.8));
        chart.PointMarkerFormats.Add(new ChartPointMarkerFormat(0, 1, ChartMarkerStyle.Circle)
            { FillAlpha = 0.4, BorderAlpha = 0.25 });
        var series = new[] { new SeriesLayout { SeriesIndex = 0, Kind = SeriesGeometryKind.Line } };
        var key = ChartDataLabelLegendKeyPlanner.Resolve(chart, 0, 1, series, WorkbookTheme.Office,
            ChartStylePlanner.BuildExcelSeriesPalette(WorkbookTheme.Office));
        key.MarkerFillOpacity.Should().Be(0.4);
        key.MarkerStrokeOpacity.Should().Be(0.25);
        key.StrokeOpacity.Should().Be(0.8);
    }

    [Fact]
    public void BubbleKeyUsesDefaultBubbleOpacityAndInheritedStrokeOpacity()
    {
        var chart = new ChartModel { Type = ChartType.Bubble };
        chart.SeriesFormats.Add(new ChartSeriesFormat(0, FillColor: new CellColor(20, 40, 60), FillAlpha: 0.3));
        var series = new[] { new SeriesLayout { SeriesIndex = 0, Kind = SeriesGeometryKind.Bubbles } };
        var palette = ChartStylePlanner.BuildExcelSeriesPalette(WorkbookTheme.Office);
        var key = ChartDataLabelLegendKeyPlanner.Resolve(chart, 0, -1, series, WorkbookTheme.Office, palette);
        key.MarkerFillOpacity.Should().Be(0.3);
        key.MarkerStrokeOpacity.Should().Be(0.3);
        chart.SeriesFormats.Clear();
        key = ChartDataLabelLegendKeyPlanner.Resolve(chart, 0, -1, series, WorkbookTheme.Office, palette);
        key.MarkerFillOpacity.Should().Be(0.6);
        key.MarkerStrokeOpacity.Should().Be(1);
    }

    [Fact]
    public void ScatterKeyDoesNotConnectMarkersWithoutAnAuthoredLine()
    {
        var chart = new ChartModel { Type = ChartType.Scatter };
        var series = new[] { new SeriesLayout { SeriesIndex = 0, Kind = SeriesGeometryKind.ScatterPoints } };
        var key = ChartDataLabelLegendKeyPlanner.Resolve(chart, 0, 0, series, WorkbookTheme.Office,
            ChartStylePlanner.BuildExcelSeriesPalette(WorkbookTheme.Office));
        key.IsSymbol.Should().BeTrue();
        key.DrawLine.Should().BeFalse();
        key.Marker.Should().Be(ChartMarkerStyle.Circle);
    }
}
