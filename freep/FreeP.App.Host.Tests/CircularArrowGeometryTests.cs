using Free.Shared.Drawing;
using FluentAssertions;

namespace FreeP.App.Host.Tests;

public sealed class CircularArrowGeometryTests
{
    [Theory]
    [InlineData(320, 180, 15000, 18000000)]
    [InlineData(100, 240, 25000, 1)]
    [InlineData(200, 100, 0, 21599999)]
    public void HeadInversionMatchesFullGuideSearch(double width, double height, double thickness, double angle)
    {
        var bounds = new LayoutRect(12, 24, width, height);
        var values = new Dictionary<string, double>
        {
            ["adj1"] = 18000, ["adj2"] = 1800000, ["adj3"] = angle,
            ["adj4"] = 5400000, ["adj5"] = thickness
        };
        var handle = CircularArrowGeometry.GetHandles(bounds, values).Single(h => h.Name == "adj1");
        var pointer = new LayoutPoint(12 + width * 0.7, 24 + height * 0.1);
        var actual = CircularArrowGeometry.FindHeadHandleValues(bounds, values, handle, pointer);
        var candidate = new Dictionary<string, double>(values);
        double radius = handle.Value, a = angle;
        double Error()
        {
            candidate["adj1"] = radius;
            candidate["adj3"] = a;
            var p = CircularArrowGeometry.GetHandles(bounds, candidate).Single(h => h.Name == "adj1").Position;
            var dx = p.X - pointer.X;
            var dy = p.Y - pointer.Y;
            return dx * dx + dy * dy;
        }
        for (var i = 0; i < 3; i++)
        {
            radius = ReferenceSearch(radius, handle.Minimum, handle.Maximum, v => { radius = v; return Error(); });
            a = ReferenceSearch(a, 1, 21600000 - 1, v => { a = v; return Error(); });
        }
        actual.Radius.Should().Be(radius);
        actual.Angle.Should().Be(a);
    }

    private static double ReferenceSearch(double current, double min, double max, Func<double, double> error)
    {
        var step = (max - min) / 48;
        var best = Math.Clamp(current, min, max);
        var bestError = error(best);
        for (var i = 0; i <= 48; i++)
        {
            var v = min + i * step;
            var e = error(v);
            if (e < bestError) (best, bestError) = (v, e);
        }
        var lo = Math.Max(min, best - step);
        var hi = Math.Min(max, best + step);
        for (var i = 0; i < 32; i++)
        {
            var a = lo + (hi - lo) / 3;
            var b = hi - (hi - lo) / 3;
            if (error(a) < error(b)) hi = b; else lo = a;
        }
        var refined = (lo + hi) / 2;
        return error(refined) < bestError ? refined : best;
    }

    [Theory]
    [InlineData("adj2")]
    [InlineData("adj4")]
    [InlineData("adj5")]
    public void SingleHandleSearchMatchesFullGuides(string name)
    {
        var bounds = new LayoutRect(12, 24, 317, 143);
        var values = new Dictionary<string, double> { ["adj1"] = 18000, ["adj3"] = 19000000 };
        var handle = CircularArrowGeometry.GetHandles(bounds, values).Single(h => h.Name == name);
        var pointer = new LayoutPoint(173, 41);
        var candidate = new Dictionary<string, double>(values);
        var expected = ReferenceSearch(handle.Value, handle.Minimum, handle.Maximum, v =>
        {
            candidate[name] = v;
            var p = CircularArrowGeometry.GetHandles(bounds, candidate).Single(h => h.Name == name).Position;
            var dx = p.X - pointer.X;
            var dy = p.Y - pointer.Y;
            return dx * dx + dy * dy;
        });
        CircularArrowGeometry.FindHandleValue(bounds, values, handle, pointer).Should().Be(expected);
    }

    [Fact]
    public void ConcurrentInversionsMatchSequentialResults()
    {
        var bounds = new LayoutRect(12, 24, 317, 143);
        (double Radius, double Angle) Invert(int index)
        {
            var values = new Dictionary<string, double>
            {
                ["adj1"] = 10000 + index * 100, ["adj3"] = 17000000 + index * 10000
            };
            var handle = CircularArrowGeometry.GetHandles(bounds, values).Single(h => h.Name == "adj1");
            return CircularArrowGeometry.FindHeadHandleValues(bounds, values, handle, new LayoutPoint(100 + index, 41));
        }
        var expected = Enumerable.Range(0, 12).Select(Invert).ToArray();
        var actual = new (double Radius, double Angle)[expected.Length];
        Parallel.For(0, actual.Length, i => actual[i] = Invert(i));
        actual.Should().Equal(expected);
    }

    [Theory]
    [InlineData("adj2")]
    [InlineData("adj4")]
    [InlineData("adj5")]
    public void SingleHandleInversionReachesFullGuidePosition(string name)
    {
        var bounds = new LayoutRect(10, 20, 200, 100);
        var values = new Dictionary<string, double>();
        var handle = CircularArrowGeometry.GetHandles(bounds, values).Single(h => h.Name == name);
        var target = new Dictionary<string, double> { [name] = handle.Minimum + (handle.Maximum - handle.Minimum) * 0.37 };
        var pointer = CircularArrowGeometry.GetHandles(bounds, target).Single(h => h.Name == name).Position;
        values[name] = CircularArrowGeometry.FindHandleValue(bounds, values, handle, pointer);
        var result = CircularArrowGeometry.GetHandles(bounds, values).Single(h => h.Name == name).Position;
        result.X.Should().BeApproximately(pointer.X, 0.001);
        result.Y.Should().BeApproximately(pointer.Y, 0.001);
    }

    [Theory]
    [InlineData(100, 100, false, 6.25, 50, 87.5, 50, 92.005036, 37.767279)]
    [InlineData(200, 100, true, 100, 95, 149.355363, 21.504668, 133.589140, 7.906635)]
    [InlineData(80, 160, false, 5, 80, 70, 80, 74.672172, 69.758921)]
    public void OutlineAndHandlesFollowPresetGuides(double width, double height, bool adjusted,
        double startX, double startY, double tipX, double tipY, double headX, double headY)
    {
        var bounds = new LayoutRect(0, 0, width, height);
        var guides = adjusted ? new Dictionary<string, double>
        {
            ["adj1"] = 20000, ["adj2"] = 1800000, ["adj3"] = 18000000,
            ["adj4"] = 5400000, ["adj5"] = 15000
        } : null;

        var contour = ShapeGeometryBuilder.Build(DrawingShapeKind.CircularArrow, bounds, guides)
            .Contours.Should().ContainSingle().Subject;
        contour.Closed.Should().BeTrue();
        contour.Filled.Should().BeTrue();
        contour.Start.X.Should().BeApproximately(startX, 0.00001);
        contour.Start.Y.Should().BeApproximately(startY, 0.00001);
        var handles = CircularArrowGeometry.GetHandles(bounds, guides);
        var tip = handles.Single(h => h.Name == "adj2").Position;
        var head = handles.Single(h => h.Name == "adj1").Position;
        tip.X.Should().BeApproximately(tipX, 0.00001);
        tip.Y.Should().BeApproximately(tipY, 0.00001);
        head.X.Should().BeApproximately(headX, 0.00001);
        head.Y.Should().BeApproximately(headY, 0.00001);
        contour.Segments.Where(s => s.Kind == ShapeSegmentKind.Line)
            .Should().Contain(s => Math.Abs(s.End.X - tip.X) < 0.00001 && Math.Abs(s.End.Y - tip.Y) < 0.00001);
    }

    [Fact]
    public void CircularArrow_RoundTripsPresetName()
    {
        DrawingMlPresetGeometryMap.TryGetShapeKind("circularArrow", out var kind).Should().BeTrue();
        kind.Should().Be(DrawingShapeKind.CircularArrow);
        DrawingMlPresetGeometryMap.GetPreset(kind).Should().Be("circularArrow");
    }

    [Fact]
    public void CircularArrow_ClampsThicknessToTwiceArrowheadRadius()
    {
        var handles = CircularArrowGeometry.GetHandles(new LayoutRect(0, 0, 200, 100),
            new Dictionary<string, double> { ["adj1"] = 90000, ["adj5"] = 10000 });
        handles.Single(h => h.Name == "adj1").Value.Should().Be(20000);
        handles.Single(h => h.Name == "adj1").Maximum.Should().Be(20000);
    }

    [Theory]
    [InlineData(21600000)]
    [InlineData(-21600000)]
    public void FullTurnRetainsDirectionAndAllQuadrants(double sweep)
    {
        var segments = new List<ShapeSegment>();
        var addArc = typeof(CircularArrowGeometry).GetMethod("AddArc",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        addArc.Invoke(null, [segments, new LayoutPoint(0, 0), 100.0, 50.0, 1234567.0, sweep]);

        segments.Should().HaveCount(4);
        var first = segments[0];
        var last = segments[^1];
        var startAngle = 1234567.0 * 2 * Math.PI / 21600000;
        var parameter = Math.Atan2(100 * Math.Sin(startAngle), 50 * Math.Cos(startAngle));
        last.End.X.Should().BeApproximately(100 * Math.Cos(parameter), 0.00001);
        last.End.Y.Should().BeApproximately(50 * Math.Sin(parameter), 0.00001);
        Math.Sign(last.End.X * first.End.Y - last.End.Y * first.End.X).Should().Be(Math.Sign(sweep));
    }

    [Fact]
    public void CollapsedInnerRadiusRetainsArcAfterArrowhead()
    {
        var contour = ShapeGeometryBuilder.Build(DrawingShapeKind.CircularArrow,
            new LayoutRect(0, 0, 200, 100),
            new Dictionary<string, double> { ["adj5"] = 25000, ["adj1"] = 50000 })
            .Contours.Single();
        var lastLine = contour.Segments.ToList().FindLastIndex(s => s.Kind == ShapeSegmentKind.Line);
        lastLine.Should().BeGreaterThanOrEqualTo(0);
        contour.Segments.Skip(lastLine + 1).Should().NotBeEmpty();
        contour.Segments.Skip(lastLine + 1).Should().OnlyContain(s => s.Kind == ShapeSegmentKind.CubicBezier);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CollapsedArcRetainsLimitingSweepAndExtremum(bool collapsedWidth)
    {
        var segments = new List<ShapeSegment>();
        var addArc = typeof(CircularArrowGeometry).GetMethod("AddArc",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        // Transposition maps 260 -> 280 degrees to 190 -> 170 degrees.
        addArc.Invoke(null, [segments, new LayoutPoint(0, 0), collapsedWidth ? 0.0 : 100.0,
            collapsedWidth ? 50.0 : 0.0, collapsedWidth ? 260.0 * 60000 : 190.0 * 60000,
            collapsedWidth ? 20.0 * 60000 : -20.0 * 60000]);

        segments.Should().HaveCount(2);
        var extremum = segments[0].End;
        var end = segments[^1].End;
        extremum.X.Should().BeApproximately(collapsedWidth ? 0 : -100, 0.00001);
        extremum.Y.Should().BeApproximately(collapsedWidth ? -50 : 0, 0.00001);
        end.X.Should().BeApproximately(0, 0.00001);
        end.Y.Should().BeApproximately(0, 0.00001);

        var reverse = new List<ShapeSegment>();
        addArc.Invoke(null, [reverse, new LayoutPoint(0, 0), collapsedWidth ? 0.0 : 100.0,
            collapsedWidth ? 50.0 : 0.0, collapsedWidth ? 280.0 * 60000 : 170.0 * 60000,
            collapsedWidth ? -20.0 * 60000 : 20.0 * 60000]);
        reverse[0].End.X.Should().BeApproximately(extremum.X, 0.00001);
        reverse[0].End.Y.Should().BeApproximately(extremum.Y, 0.00001);
        reverse[^1].End.X.Should().BeApproximately(0, 0.00001);
        reverse[^1].End.Y.Should().BeApproximately(0, 0.00001);
    }
}
