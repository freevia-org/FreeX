using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class SurfaceLayoutTests
{
    // ── IsSupported ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(ChartType.Surface)]
    [InlineData(ChartType.ThreeDSurface)]
    public void IsSupported_ReturnsTrue_ForSurfaceTypes(ChartType type)
    {
        ChartLayoutEngine.IsSupported(type).Should().BeTrue();
    }

    // ── Contour and fallback geometry ────────────────────────────────────────

    [Fact]
    public void LayoutSurface_UsesContourBandsForDenseMatrices()
    {
        // 3 series (rows) × 4 categories (columns) = 12 sampled values
        var request = Request(
            Chart(ChartType.Surface),
            ["A", "B", "C", "D"],
            [
                Series(0, "S1", 1.0, 2.0, 3.0, 4.0),
                Series(1, "S2", 5.0, 6.0, 7.0, 8.0),
                Series(2, "S3", 9.0, 10.0, 11.0, 12.0),
            ]);

        var layout = ChartLayoutEngine.Layout(request);

        layout.Series.Should().HaveCount(1);
        layout.Series[0].Kind.Should().Be(SeriesGeometryKind.SurfaceCells);
        layout.Series[0].SurfaceCells.Should().BeEmpty("dense contour charts render facets instead of fallback rectangles");
        layout.Series[0].SurfaceFacets.Should().HaveCountGreaterThan(12, "3 series × 4 categories are split at value bands");
    }

    [Fact]
    public void ThreeDSurface_ProducesProjectedMesh_InsteadOfHeatmapCells()
    {
        var request = Request(
            Chart(ChartType.ThreeDSurface),
            ["X", "Y"],
            [
                Series(0, "A", 1.0, 5.0),
                Series(1, "B", 3.0, 7.0),
            ]);

        var layout = ChartLayoutEngine.Layout(request);

        layout.Series[0].Kind.Should().Be(SeriesGeometryKind.SurfaceCells);
        layout.Series[0].SurfaceCells.Should().BeEmpty("3-D surfaces are rendered as projected facets");
        layout.Series[0].SurfaceFacets.Should().HaveCountGreaterThan(1,
            "Excel splits a mesh cell at each value-band contour");
        layout.Series[0].SurfaceFacets.Should().OnlyContain(facet => facet.Vertices.Count >= 3);
        layout.Series[0].SurfaceFacets.Select(facet => facet.FillColor).Distinct().Should().HaveCountGreaterThan(1,
            "the 3-D mesh crosses multiple Excel value bands");
        var projectedPoints = layout.Series[0].SurfaceFacets.SelectMany(facet => facet.Vertices).ToArray();
        projectedPoints.Should().OnlyContain(point => double.IsFinite(point.X) && double.IsFinite(point.Y));
        projectedPoints.Max(point => point.X).Should().BeGreaterThan(projectedPoints.Min(point => point.X));
        layout.SurfaceCategoryAxisLabels.Select(label => label.Text).Should().Equal("X", "Y");
        layout.SurfaceSeriesAxisLabels.Select(label => label.Text).Should().Equal("A", "B");
        layout.SurfaceCategoryAxisLabels[1].Position.Y.Should().BeLessThan(layout.SurfaceCategoryAxisLabels[0].Position.Y,
            "categories run away from the front edge into chart depth");
        layout.SurfaceSeriesAxisLabels[1].Position.X.Should().BeGreaterThan(layout.SurfaceSeriesAxisLabels[0].Position.X,
            "series names follow the chart's front horizontal axis");
    }

    [Fact]
    public void ThreeDSurface_UsesExcelValueBandsAndReservesColorLegendGutter()
    {
        var chart = Chart(ChartType.ThreeDSurface, model =>
        {
            model.ShowLegend = true;
            model.LegendPosition = ChartLegendPosition.Right;
        });
        var request = Request(
            chart,
            ["Q1", "Q2"],
            [
                Series(0, "North", 0.0, 40.0),
                Series(1, "South", 0.0, 40.0),
            ]);

        var layout = ChartLayoutEngine.Layout(request);

        layout.Legend.Entries.Should().BeEmpty("3-D surfaces use a value legend instead of a series legend");
        layout.SurfaceColorLegend.Entries.Should().HaveCount(8);
        layout.SurfaceColorLegend.Entries.Select(entry => entry.Band.Label)
            .Should().Equal("35-40", "30-35", "25-30", "20-25", "15-20", "10-15", "5-10", "0-5");
        layout.SurfaceColorLegend.Entries.Last().Band.Color.Should().Be(new CellColor(0x11, 0x54, 0x72));
        layout.SurfaceColorLegend.Entries.First().Band.Color.Should().Be(new CellColor(0xEE, 0xA1, 0x8A));
        layout.PlotArea.Width.Should().BeLessThan(request.PlotArea.Width);
    }

    [Fact]
    public void ThreeDSurface_OneSeries_StillLabelsTheDepthAxis()
    {
        var request = Request(
            Chart(ChartType.ThreeDSurface),
            ["X", "Y"],
            [Series(0, "Only series", 1.0, 5.0)]);

        var layout = ChartLayoutEngine.Layout(request);

        layout.SurfaceSeriesAxisLabels.Should().ContainSingle();
        layout.SurfaceSeriesAxisLabels[0].Text.Should().Be("Only series");
        layout.SurfaceSeriesAxisLabels[0].Position.Should().Be(
            SurfaceMeshPlanner.ProjectSeriesAxisLabel(0.5, request.Chart.ThreeDView));
    }

    // ── Color gradient ───────────────────────────────────────────────────────

    [Fact]
    public void MinimumCell_HasBlueColor_And_MaximumCell_HasYellowColor()
    {
        // Two series, two categories: values 0 (min) and 100 (max)
        var request = Request(
            Chart(ChartType.Surface),
            ["Low", "High"],
            [
                Series(0, "S1", 0.0, 100.0),
            ]);

        var layout = ChartLayoutEngine.Layout(request);
        var cells = layout.Series[0].SurfaceCells;

        // Cell at col=0 (value=0) should be blue (68, 114, 196)
        var minCell = cells.First(c => c.Col == 0);
        minCell.FillColor.R.Should().Be(68);
        minCell.FillColor.G.Should().Be(114);
        minCell.FillColor.B.Should().Be(196);

        // Cell at col=1 (value=100) should be yellow (255, 192, 0)
        var maxCell = cells.First(c => c.Col == 1);
        maxCell.FillColor.R.Should().Be(255);
        maxCell.FillColor.G.Should().Be(192);
        maxCell.FillColor.B.Should().Be(0);
    }

    [Fact]
    public void MinCell_And_MaxCell_HaveDifferentColors()
    {
        var request = Request(
            Chart(ChartType.Surface),
            ["A", "B", "C"],
            [
                Series(0, "S1", 10.0, 50.0, 90.0),
            ]);

        var layout = ChartLayoutEngine.Layout(request);
        var cells = layout.Series[0].SurfaceCells;

        var minCell = cells.OrderBy(c => c.Value).First();
        var maxCell = cells.OrderByDescending(c => c.Value).First();

        minCell.FillColor.Should().NotBe(maxCell.FillColor,
            "minimum and maximum values should map to different colors");
    }

    [Fact]
    public void DenseContourBands_HaveValidFillColors()
    {
        var request = Request(
            Chart(ChartType.Surface),
            ["A", "B", "C", "D"],
            [
                Series(0, "S1", -100.0, 0.0, 50.0, 200.0),
                Series(1, "S2", 10.0, 30.0, 80.0, 150.0),
            ]);

        var layout = ChartLayoutEngine.Layout(request);
        var facets = layout.Series[0].SurfaceFacets;
        facets.Should().NotBeEmpty();
        facets.Select(facet => facet.FillColor).Should().OnlyContain(color => color != default);
    }

    // ── Filled contour geometry ───────────────────────────────────────────────

    [Fact]
    public void ContourBands_CoverPlotAreaWithoutGaps()
    {
        var plot = new PlotRect(0, 0, 400, 300);
        var request = Request(
            Chart(ChartType.Surface),
            ["A", "B", "C", "D"],
            [
                Series(0, "S1", 1.0, 2.0, 3.0, 4.0),
                Series(1, "S2", 5.0, 6.0, 7.0, 8.0),
                Series(2, "S3", 9.0, 10.0, 11.0, 12.0),
            ],
            plot);

        var layout = ChartLayoutEngine.Layout(request);
        var facets = layout.Series[0].SurfaceFacets;
        var normalizedArea = facets.Sum(facet => PolygonArea(facet.Vertices));
        normalizedArea.Should().BeApproximately(1, 1e-6,
            "the filled contour bands partition the normalized surface domain");
    }

    [Fact]
    public void SparseSurface_UsesFallbackCellsWhenContoursCannotBeFormed()
    {
        var plot = new PlotRect(10, 20, 200, 150);
        var request = Request(
            Chart(ChartType.Surface),
            ["A", "B"],
            [Series(0, "S1", 5.0, 10.0)],
            plot);

        var layout = ChartLayoutEngine.Layout(request);
        var cells = layout.Series[0].SurfaceCells;

        layout.Series[0].SurfaceFacets.Should().BeEmpty();
        // Sparse data with no complete 2×2 mesh keeps the visible cell fallback.
        cells.Should().HaveCount(2);
        var totalArea = cells.Sum(c => c.Rect.Width * c.Rect.Height);
        var plotArea = 200.0 * 150.0;
        totalArea.Should().BeApproximately(plotArea, 1e-6);
    }

    [Fact]
    public void Surface_EmptySeriesOrCategories_ReturnsEmptyLayout()
    {
        var request = Request(Chart(ChartType.Surface), [], []);
        var layout = ChartLayoutEngine.Layout(request);

        layout.Series.Should().BeEmpty();
    }

    // ── Gradient helper ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(0.0, 0.0, 100.0, 68, 114, 196)]   // min → blue
    [InlineData(100.0, 0.0, 100.0, 255, 192, 0)]  // max → yellow
    [InlineData(50.0, 0.0, 100.0, 162, 153, 98)]  // midpoint → blended
    public void GetSurfaceCellColor_ProducesExpectedChannels(
        double value, double min, double max,
        byte expectedR, byte expectedG, byte expectedB)
    {
        var color = ChartLayoutEngine.GetSurfaceCellColor(value, min, max);

        color.R.Should().Be(expectedR);
        color.G.Should().Be(expectedG);
        color.B.Should().Be(expectedB);
    }

    [Fact]
    public void GetSurfaceCellColor_WhenMinEqualsMax_ReturnsMidpointColor()
    {
        // t = 0.5 when min == max
        var color = ChartLayoutEngine.GetSurfaceCellColor(5.0, 5.0, 5.0);

        color.R.Should().Be((byte)Math.Round(68  + (255 - 68)  * 0.5));
        color.G.Should().Be((byte)Math.Round(114 + (192 - 114) * 0.5));
        color.B.Should().Be((byte)Math.Round(196 + (0   - 196) * 0.5));
    }

    private static double PolygonArea(IReadOnlyList<LayoutPoint> points)
    {
        var twiceArea = 0d;
        for (var index = 0; index < points.Count; index++)
        {
            var next = (index + 1) % points.Count;
            twiceArea += points[index].X * points[next].Y - points[next].X * points[index].Y;
        }

        return Math.Abs(twiceArea) / 2;
    }
}
