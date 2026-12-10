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

    // ── Value bands ──────────────────────────────────────────────────────────

    [Fact]
    public void Bands_FollowTheExplicitValueAxisScale_AndNameEachRange()
    {
        var chart = Chart(ChartType.ThreeDSurface, c =>
        {
            c.YAxisMinimum = 0;
            c.YAxisMaximum = 30;
            c.YAxisMajorUnit = 10;
        });

        var bands = SurfaceChartPlanner.BuildBands(chart, [Series(0, "S1", 1, 12, 25), Series(1, "S2", 4, 18, 29)]);

        bands.Select(b => b.Label).Should().Equal("0-10", "10-20", "20-30");
        bands[0].Lower.Should().Be(0);
        bands[^1].Upper.Should().Be(30);
    }

    [Fact]
    public void Bands_AreContiguous_AndCoverTheData_WithAnAutomaticScale()
    {
        var bands = SurfaceChartPlanner.BuildBands(
            Chart(ChartType.Surface),
            [Series(0, "S1", 3, 47, 18), Series(1, "S2", 9, 33, 51)]);

        bands.Should().HaveCountGreaterThan(1);
        bands[0].Lower.Should().BeLessThanOrEqualTo(3);
        bands[^1].Upper.Should().BeGreaterThanOrEqualTo(51);
        for (var i = 1; i < bands.Count; i++)
            bands[i].Lower.Should().BeApproximately(bands[i - 1].Upper, 1e-9);
    }

    [Fact]
    public void SurfacePaint_UsesIndexedBandFormatsAndWorkbookThemeColors()
    {
        var explicitBorder = new CellColor(12, 34, 56);
        var chart = Chart(ChartType.ThreeDSurface, c =>
            c.SurfaceBandFormats =
            [
                new ChartSurfaceBandFormatModel(1, new ChartSurfaceFormatModel
                {
                    FillThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent3),
                    BorderColor = explicitBorder,
                    BorderThickness = 2.25
                }),
                new ChartSurfaceBandFormatModel(2, new ChartSurfaceFormatModel
                {
                    NoFill = true
                })
            ]);
        var palette = new[] { new CellColor(1, 2, 3), new CellColor(4, 5, 6), new CellColor(7, 8, 9) };

        var paint = SurfaceChartPlanner.ResolvePaint(
            new SurfacePrimitive(SurfacePrimitiveRole.BandFill, [new LayoutPoint(0, 0), new LayoutPoint(1, 0), new LayoutPoint(1, 1)], 1),
            palette,
            chart,
            WorkbookTheme.Office);

        paint.Fill.Should().Be(WorkbookTheme.Office.GetColor(WorkbookThemeColorSlot.Accent3));
        paint.Stroke.Should().Be(explicitBorder);
        paint.StrokeThickness.Should().Be(2.25);

        SurfaceChartPlanner.ResolvePaint(
            new SurfacePrimitive(SurfacePrimitiveRole.BandFill, [], 2),
            palette,
            chart,
            WorkbookTheme.Office).Fill.Should().BeNull();
    }

    [Fact]
    public void Legend_ListsTheValueBands_NotTheSeries()
    {
        var chart = Chart(ChartType.ThreeDSurface, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
            c.YAxisMinimum = 0;
            c.YAxisMaximum = 40;
            c.YAxisMajorUnit = 10;
        });

        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"], [Series(0, "S1", 1, 39), Series(1, "S2", 12, 22)]));

        layout.Legend.Entries.Select(e => e.Label).Should().Equal("0-10", "10-20", "20-30", "30-40");
        layout.Legend.Entries.Should().OnlyContain(e => e.IsSurfaceBand);
        layout.Legend.Entries.Select(e => e.SeriesIndex).Should().Equal(0, 1, 2, 3);
        layout.SurfaceBands.Should().HaveCount(4);
    }

    // ── Contour (2-D surface) ────────────────────────────────────────────────

    [Fact]
    public void Contour_BandPieces_TileTheWholePlotSquare()
    {
        var request = Request(
            Chart(ChartType.Surface),
            ["A", "B", "C", "D"],
            [
                Series(0, "S1", 1.0, 2.0, 3.0, 4.0),
                Series(1, "S2", 5.0, 6.0, 7.0, 8.0),
                Series(2, "S3", 9.0, 10.0, 11.0, 12.0),
            ]);

        var layout = ChartLayoutEngine.Layout(request);

        layout.Series.Should().ContainSingle();
        var primitives = layout.Series[0].SurfacePrimitives;
        layout.Series[0].Kind.Should().Be(SeriesGeometryKind.SurfacePolygons);
        var border = primitives.Single(p => p.Role == SurfacePrimitiveRole.Wall);
        var fills = primitives.Where(p => p.Role == SurfacePrimitiveRole.BandFill).ToList();
        fills.Should().NotBeEmpty();
        fills.Select(f => f.BandIndex).Distinct().Count().Should().BeGreaterThan(1, "the values span several bands");
        fills.Sum(f => Math.Abs(Area(f.Points))).Should().BeApproximately(Math.Abs(Area(border.Points)), 1e-6);
        primitives.SelectMany(p => p.Points).Should().OnlyContain(p => Inside(p, StandardPlot));
    }

    [Fact]
    public void Contour_FlatSurface_FallsInOneBand()
    {
        var layout = ChartLayoutEngine.Layout(Request(
            Chart(ChartType.Surface, c => { c.YAxisMinimum = 0; c.YAxisMaximum = 10; c.YAxisMajorUnit = 2; }),
            ["A", "B", "C"],
            [Series(0, "S1", 5, 5, 5), Series(1, "S2", 5, 5, 5)]));

        layout.Series[0].SurfacePrimitives
            .Where(p => p.Role == SurfacePrimitiveRole.BandFill)
            .Select(p => p.BandIndex)
            .Distinct()
            .Should().Equal(2);
    }

    [Fact]
    public void Contour_LabelsCategoriesUnderThePlot_AndSeriesOnTheLeft()
    {
        var layout = ChartLayoutEngine.Layout(Request(
            Chart(ChartType.Surface),
            ["Jan", "Feb", "Mar"],
            [Series(0, "North", 1, 2, 3), Series(1, "South", 4, 5, 6)]));

        var border = layout.Series[0].SurfacePrimitives.Single(p => p.Role == SurfacePrimitiveRole.Wall).Points;
        var bottom = border.Max(p => p.Y);
        var left = border.Min(p => p.X);
        layout.FreeLabels.Where(l => l.Text is "Jan" or "Feb" or "Mar").Should().HaveCount(3)
            .And.OnlyContain(l => l.Anchor.Y > bottom);
        var north = layout.FreeLabels.Single(l => l.Text == "North");
        var south = layout.FreeLabels.Single(l => l.Text == "South");
        north.Anchor.X.Should().BeLessThan(left);
        north.Anchor.Y.Should().BeGreaterThan(south.Anchor.Y, "the first series sits at the bottom of the depth axis");
    }

    [Fact]
    public void WireframeContour_DrawsBandColouredContourLines_WithoutFills()
    {
        var layout = ChartLayoutEngine.Layout(Request(
            Chart(ChartType.Surface, c => c.SurfaceWireframe = true),
            ["A", "B", "C"],
            [Series(0, "S1", 0, 50, 100), Series(1, "S2", 20, 70, 90)]));

        var primitives = layout.Series[0].SurfacePrimitives;
        primitives.Should().NotContain(p => p.Role == SurfacePrimitiveRole.BandFill);
        primitives.Where(p => p.Role == SurfacePrimitiveRole.BandLine).Should().NotBeEmpty()
            .And.OnlyContain(p => p.Points.Count == 2 && p.BandIndex >= 0);
    }

    // ── 3-D surface ──────────────────────────────────────────────────────────

    [Fact]
    public void ThreeDSurface_ProjectsABox_WithGriddedBackWalls_InsideThePlot()
    {
        var chart = Chart(ChartType.ThreeDSurface, c => { c.YAxisMinimum = 0; c.YAxisMaximum = 30; c.YAxisMajorUnit = 10; });
        var layout = ChartLayoutEngine.Layout(Request(
            chart,
            ["A", "B", "C", "D"],
            [Series(0, "S1", 1, 12, 25, 8), Series(1, "S2", 4, 18, 29, 3), Series(2, "S3", 7, 9, 14, 21)]));

        var primitives = layout.Series[0].SurfacePrimitives;
        // Default view (X 15°, Y 20°): the floor plus the back and left walls are behind the surface.
        primitives.Count(p => p.Role == SurfacePrimitiveRole.Wall).Should().Be(3);
        primitives.Count(p => p.Role == SurfacePrimitiveRole.Gridline).Should().Be(4, "two inner band boundaries on two back walls");
        primitives.Should().Contain(p => p.Role == SurfacePrimitiveRole.BandFill);
        primitives.Should().Contain(p => p.Role == SurfacePrimitiveRole.MeshLine);
        primitives.SelectMany(p => p.Points).Should().OnlyContain(p => Inside(p, StandardPlot));
        var firstFill = primitives.ToList().FindIndex(p => p.Role == SurfacePrimitiveRole.BandFill);
        primitives.Take(firstFill).Should().OnlyContain(p => p.Role == SurfacePrimitiveRole.Wall || p.Role == SurfacePrimitiveRole.Gridline,
            "walls are painted behind the surface");

        layout.FreeLabels.Select(l => l.Text).Should().Contain(["0", "10", "20", "30", "A", "D", "S1", "S3"]);
        layout.CategoryAxis.Should().BeNull();
        layout.ValueAxis.Should().BeNull();
    }

    [Fact]
    public void ThreeDSurface_HigherValues_ProjectHigherOnScreen()
    {
        var chart = Chart(ChartType.ThreeDSurface, c => { c.YAxisMinimum = 0; c.YAxisMaximum = 20; c.YAxisMajorUnit = 10; });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"], [Series(0, "S1", 0, 20), Series(1, "S2", 0, 20)]));

        var fills = layout.Series[0].SurfacePrimitives.Where(p => p.Role == SurfacePrimitiveRole.BandFill).ToList();
        var low = fills.Where(f => f.BandIndex == 0).SelectMany(f => f.Points).Average(p => p.Y);
        var high = fills.Where(f => f.BandIndex == 1).SelectMany(f => f.Points).Average(p => p.Y);
        high.Should().BeLessThan(low);
    }

    [Fact]
    public void ThreeDSurface_PerspectiveChangesProjectedGeometry()
    {
        var parallel = ThreeDSurfacePoints(new Chart3DViewModel { Perspective = 0 });
        var perspective = ThreeDSurfacePoints(new Chart3DViewModel { Perspective = 100 });

        perspective.Should().HaveCount(parallel.Length);
        perspective.Zip(parallel).Any(pair =>
                Math.Abs(pair.First.X - pair.Second.X) > 1e-6 || Math.Abs(pair.First.Y - pair.Second.Y) > 1e-6)
            .Should().BeTrue("a nonzero perspective should distort the normalized surface mesh");
    }

    [Fact]
    public void ThreeDSurface_OmittedPerspectiveUsesTheSchemaDefault()
    {
        var omitted = ThreeDSurfacePoints(new Chart3DViewModel());
        var explicitDefault = ThreeDSurfacePoints(new Chart3DViewModel { Perspective = 30 });

        omitted.Should().Equal(explicitDefault);
    }

    [Fact]
    public void ThreeDSurface_LegacyDoubledPerspectiveMapsToTheChartRange()
    {
        var standardMaximum = ThreeDSurfacePoints(new Chart3DViewModel { Perspective = 100 });
        var legacyMaximum = ThreeDSurfacePoints(new Chart3DViewModel { Perspective = 200 });

        legacyMaximum.Should().Equal(standardMaximum);
    }

    [Fact]
    public void ThreeDSurface_RightAngleAxesIgnoresPerspective()
    {
        var noPerspective = ThreeDSurfacePoints(new Chart3DViewModel { RightAngleAxes = true, Perspective = 0 });
        var maximumPerspective = ThreeDSurfacePoints(new Chart3DViewModel { RightAngleAxes = true, Perspective = 100 });

        maximumPerspective.Should().Equal(noPerspective);
    }

    [Theory]
    [InlineData(-90, 0)]
    [InlineData(90, 359)]
    public void ThreeDSurface_MaximumPerspectiveRemainsFiniteAndInsidePlot(int rotationX, int rotationY)
    {
        var chart = Chart(ChartType.ThreeDSurface, c => c.ThreeDView = new Chart3DViewModel
        {
            RotationX = rotationX,
            RotationY = rotationY,
            HeightPercent = 500,
            DepthPercent = 2000,
            Perspective = 100,
            RightAngleAxes = false
        });
        var layout = ChartLayoutEngine.Layout(Request(
            chart,
            ["A", "B", "C"],
            [Series(0, "S1", 3, 9, 4), Series(1, "S2", 8, 2, 6), Series(2, "S3", 5, 7, 1)]));
        var points = layout.Series[0].SurfacePrimitives.SelectMany(p => p.Points).ToArray();

        points.Should().NotBeEmpty();
        points.Should().OnlyContain(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && Inside(p, StandardPlot));
    }

    [Fact]
    public void WireframeThreeDSurface_DrawsBandColouredMeshLines_WithoutFills()
    {
        var layout = ChartLayoutEngine.Layout(Request(
            Chart(ChartType.ThreeDSurface, c => c.SurfaceWireframe = true),
            ["A", "B", "C"],
            [Series(0, "S1", 0, 50, 100), Series(1, "S2", 20, 70, 90)]));

        var primitives = layout.Series[0].SurfacePrimitives;
        primitives.Should().NotContain(p => p.Role == SurfacePrimitiveRole.BandFill || p.Role == SurfacePrimitiveRole.MeshLine);
        primitives.Where(p => p.Role == SurfacePrimitiveRole.BandLine).Select(p => p.BandIndex).Distinct().Count()
            .Should().BeGreaterThan(1);
    }

    [Theory]
    [InlineData(15, 20)]
    [InlineData(30, 200)]
    [InlineData(60, 320)]
    [InlineData(90, 0)]
    public void ThreeDSurface_StaysInsideThePlot_ForAnyRotation(int rotX, int rotY)
    {
        var chart = Chart(ChartType.ThreeDSurface, c => c.ThreeDView = new Chart3DViewModel { RotationX = rotX, RotationY = rotY });
        var layout = ChartLayoutEngine.Layout(Request(
            chart,
            ["A", "B", "C"],
            [Series(0, "S1", 3, 9, 4), Series(1, "S2", 8, 2, 6), Series(2, "S3", 5, 7, 1)]));

        layout.Series[0].SurfacePrimitives.Should().Contain(p => p.Role == SurfacePrimitiveRole.BandFill);
        layout.Series[0].SurfacePrimitives.SelectMany(p => p.Points).Should().OnlyContain(p => Inside(p, StandardPlot));
    }

    [Fact]
    public void SingleSeriesSurface_StillSpansTheBox()
    {
        var layout = ChartLayoutEngine.Layout(Request(
            Chart(ChartType.ThreeDSurface),
            ["A", "B", "C"],
            [Series(0, "Only", 2, 6, 4)]));

        layout.Series[0].SurfacePrimitives.Should().Contain(p => p.Role == SurfacePrimitiveRole.BandFill);
    }

    private static double Area(IReadOnlyList<LayoutPoint> points)
    {
        var sum = 0.0;
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            var q = points[(i + 1) % points.Count];
            sum += (p.X * q.Y) - (q.X * p.Y);
        }

        return sum / 2;
    }

    private static bool Inside(LayoutPoint p, PlotRect plot) =>
        p.X >= plot.X - 1e-6 && p.X <= plot.X + plot.Width + 1e-6 &&
        p.Y >= plot.Y - 1e-6 && p.Y <= plot.Y + plot.Height + 1e-6;

    private static LayoutPoint[] ThreeDSurfacePoints(Chart3DViewModel view)
    {
        var chart = Chart(ChartType.ThreeDSurface, c =>
        {
            c.YAxisMinimum = 0;
            c.YAxisMaximum = 10;
            c.YAxisMajorUnit = 5;
            c.ThreeDView = view;
        });
        return ChartLayoutEngine.Layout(Request(
            chart,
            ["A", "B", "C"],
            [Series(0, "S1", 0, 9, 3), Series(1, "S2", 7, 2, 10), Series(2, "S3", 4, 8, 1)]))
            .Series[0].SurfacePrimitives.SelectMany(p => p.Points).ToArray();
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
}
