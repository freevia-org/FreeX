using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartBarShapeGeometryTests
{
    // A 40 x 100 px column standing on y = 200, inside a plot whose top is y = 0.
    private static readonly LayoutRect Column = new(100, 100, 40, 100);
    private static readonly LayoutRect Plot = new(0, 0, 400, 300);

    [Theory]
    [InlineData(ChartBarShape.Box, 50, 100, 1)]
    [InlineData(ChartBarShape.Cylinder, 50, 100, 1)]
    [InlineData(ChartBarShape.Cone, 50, 100, 0)]
    [InlineData(ChartBarShape.Pyramid, 50, 100, 0)]
    [InlineData(ChartBarShape.ConeToMax, 50, 100, 0.5)]
    [InlineData(ChartBarShape.PyramidToMax, 25, 100, 0.75)]
    [InlineData(ChartBarShape.ConeToMax, 100, 100, 0)]
    public void TipScale_MatchesExcelShapes(ChartBarShape shape, double length, double full, double expected) =>
        ChartBarShapeGeometry.ResolveTipScale(shape, length, full).Should().BeApproximately(expected, 1e-9);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ChartDepth_FollowsCategoryAndValueAxes(bool horizontal, bool reversed)
    {
        var plot = new PlotRect(0, 0, 400, 200);
        var category = AxisScale.CreateIndexAxis(-0.5, 3.5, plot, horizontal ? AxisSide.Left : AxisSide.Bottom, reversed);
        var value = AxisScale.CreateValueAxis(-10, 10, plot, horizontal ? AxisSide.Bottom : AxisSide.Left,
            explicitMin: -10, explicitMax: 10, reverseOrder: reversed);
        var layout = new ChartLayout
        {
            Type = horizontal ? ChartType.ThreeDBar : ChartType.ThreeDColumn,
            PlotArea = new LayoutRect(0, 0, 400, 200),
            CategoryAxis = new AxisLayout { Side = horizontal ? AxisSide.Left : AxisSide.Bottom, Scale = category, Ticks = [] },
            ValueAxis = new AxisLayout { Side = horizontal ? AxisSide.Bottom : AxisSide.Left, Scale = value, Ticks = [] },
            Series = [new SeriesLayout { SeriesIndex = 0, Kind = horizontal ? SeriesGeometryKind.Bars : SeriesGeometryKind.Columns,
                Bars = [new SeriesBar(0, -10, new LayoutRect(10, 20, 30, 40))] }]
        };
        var depth = ChartBarShapeGeometry.ResolveChartDepth(layout, horizontal)!.Value;
        var doubled = ChartBarShapeGeometry.ResolveChartDepth(layout, horizontal,
            new Chart3DViewModel { DepthPercent = 200 })!.Value;
        doubled.X.Should().BeApproximately(depth.X * 2, 1e-6);
        doubled.Y.Should().BeApproximately(depth.Y * 2, 1e-6);
        var flat = ChartBarShapeGeometry.ResolveChartDepth(layout, horizontal,
            new Chart3DViewModel { RotationX = 0, RotationY = 0 })!.Value;
        flat.X.Should().Be(0);
        flat.Y.Should().Be(0);
        var inverted = ChartBarShapeGeometry.ResolveChartDepth(layout, horizontal,
            new Chart3DViewModel { RotationX = -15, RotationY = 20 })!.Value;
        inverted.X.Should().BeApproximately(depth.X, 1e-6);
        inverted.Y.Should().BeApproximately(-depth.Y, 1e-6);
        var sign = reversed ? -1 : 1;
        depth.X.Should().BeApproximately(horizontal ? 4.4 * sign : 8 * sign, 1e-6);
        depth.Y.Should().BeApproximately(horizontal ? 7 * sign : -4.5 * sign, 1e-6);
        var negative = ChartBarShapeGeometry.ResolveBarDepth(depth, horizontal, -10)!.Value;
        negative.X.Should().BeApproximately(horizontal ? -depth.X : depth.X, 1e-6);
        var facets = ChartBarShapeGeometry.BuildBoxPixelFacets(new LayoutRect(10, 20, 30, 40), negative);
        facets.Side[0].X.Should().Be(negative.X < 0 ? 10 : 40);
        facets.Top[0].Y.Should().Be(negative.Y > 0 ? 60 : 20);
    }

    [Fact]
    public void Cylinder_ShowsItsFrontSide_AndTheTopEllipse_NotTheBase()
    {
        var faces = ChartBarShapeGeometry.BuildPixelFaces(ChartBarShape.Cylinder, horizontal: false, Column, value: 10, Plot);

        var caps = faces.Where(f => f.Points.Count > 4).ToList();
        caps.Should().ContainSingle("only the top ellipse is turned towards the viewer");
        caps[0].Points.Max(p => p.Y).Should().BeLessThan(Column.Top + 15, "the visible cap is at the column top");
        faces.Count(f => f.Points.Count == 4).Should().BeInRange(18, 22, "about half of the 40 side strips face the viewer");
        AllPoints(faces).Should().OnlyContain(p => p.X >= Column.Left - 1e-6 && p.X <= Column.Right + 12 && p.Y <= Column.Bottom + 1e-6);
    }

    [Fact]
    public void NegativeCylinder_ShowsTheCapAtTheZeroLine()
    {
        var hanging = new LayoutRect(100, 200, 40, 60);
        var faces = ChartBarShapeGeometry.BuildPixelFaces(ChartBarShape.Cylinder, horizontal: false, hanging, value: -6, Plot);

        var cap = faces.Single(f => f.Points.Count > 4);
        cap.Points.Max(p => p.Y).Should().BeLessThan(hanging.Top + 15, "a hanging column is seen from above at its base");
    }

    [Fact]
    public void Cone_EndsInAnApexAtTheColumnTop_WithNoCap()
    {
        var faces = ChartBarShapeGeometry.BuildPixelFaces(ChartBarShape.Cone, horizontal: false, Column, value: 10, Plot);

        faces.Should().NotContain(f => f.Points.Count > 4);
        faces.Should().OnlyContain(f => f.Points.Count == 3);
        var apex = AllPoints(faces).MinBy(p => p.Y);
        apex.X.Should().BeApproximately(Column.Left + (Column.Width / 2) + 5, 1e-6, "the apex sits over the centre of the base");
        apex.Y.Should().BeApproximately(Column.Top - 4, 1e-6);
    }

    [Fact]
    public void Pyramid_ShowsTheFrontAndRightFaces()
    {
        var faces = ChartBarShapeGeometry.BuildPixelFaces(ChartBarShape.Pyramid, horizontal: false, Column, value: 10, Plot);

        faces.Should().HaveCount(2);
        faces.Should().OnlyContain(f => f.Points.Count == 3);
        faces.Select(f => f.Shade).Should().BeEquivalentTo([1.0, 0.66]);
    }

    [Fact]
    public void PyramidToMax_IsTruncated_AndShowsItsTop()
    {
        // The column reaches half way to the plot top, so the top square is half the base.
        var half = new LayoutRect(100, 100, 40, 100);
        var plot = new LayoutRect(0, 0, 400, 200);
        var faces = ChartBarShapeGeometry.BuildPixelFaces(ChartBarShape.PyramidToMax, horizontal: false, half, value: 5, plot);

        faces.Should().HaveCount(3);
        var top = faces.Single(f => f.Shade == 0.82);
        (top.Points.Max(p => p.X) - top.Points.Min(p => p.X)).Should().BeApproximately((40 + 10) / 2.0, 1e-6);
    }

    [Fact]
    public void Box_ShowsFrontTopAndRightFaces()
    {
        var faces = ChartBarShapeGeometry.BuildFaces(
            ChartBarShape.Box,
            new LayoutPoint(0, 100),
            new LayoutPoint(40, 0),
            new LayoutPoint(0, -100),
            new LayoutPoint(10, -8),
            1);

        faces.Should().HaveCount(3);
    }

    [Fact]
    public void HorizontalCylinder_ShowsTheEndCapAtTheValueEnd()
    {
        var bar = new LayoutRect(50, 100, 120, 30);
        var faces = ChartBarShapeGeometry.BuildPixelFaces(ChartBarShape.Cylinder, horizontal: true, bar, value: 12, Plot);

        var cap = faces.Single(f => f.Points.Count > 4);
        cap.Points.Min(p => p.X).Should().BeGreaterThan(bar.Right - 15, "the cap sits at the bar's end, facing the viewer");
    }

    private static IEnumerable<LayoutPoint> AllPoints(IEnumerable<ChartShapeFace> faces) => faces.SelectMany(f => f.Points);
}
