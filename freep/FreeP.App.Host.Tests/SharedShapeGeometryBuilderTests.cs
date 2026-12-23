namespace FreeP.App.Host.Tests;

/// <summary>
/// Tests that verify the shared <see cref="ShapeGeometryBuilder"/> produces correct geometry
/// for the Cylinder shape and the improved CurvedConnector S-curve (Wave 4 sync).
/// Also covers the <see cref="PptxShapeKindMap"/> Cylinder ↔ "can" preset mapping.
/// These tests guard against drift between the FreeX-private copy and the shared copy
/// consumed by FreeP.
/// </summary>
public sealed class SharedShapeGeometryBuilderTests
{
    [StaFact]
    public void AdjustedPolygonPresets_WpfUsesAuthoredGuides()
    {
        foreach (var (kind, adjustment, inside, outside) in new[]
        {
            (DrawingShapeKind.Hexagon, 10000d, new System.Windows.Point(20, 2), new System.Windows.Point(2, 2)),
            (DrawingShapeKind.Octagon, 40000d, new System.Windows.Point(30, 12), new System.Windows.Point(10, 10))
        })
        {
            var geometry = ShapeGeometryBuilder.Build(kind, new LayoutRect(0, 0, 200, 100),
                new Dictionary<string, double> { ["adj"] = adjustment });
            var native = Free.Shared.Drawing.Wpf.WpfShapeGeometryAdapter.ToGeometry(geometry);
            native.FillContains(inside).Should().BeTrue();
            native.FillContains(outside).Should().BeFalse();
        }
    }

    [StaFact]
    public void CustomPathEffectCoverage_UnionsOppositeWinding()
    {
        static Free.Shared.Drawing.ShapeGeometry Rectangle(bool reverse)
        {
            var path = new CustomGeometryPath { PathW = 100, PathH = 100 };
            path.Segments.Add(new(CustomSegmentKind.MoveTo, X: 0, Y: 0));
            path.Segments.Add(new(CustomSegmentKind.LineTo, X: reverse ? 0 : 100, Y: reverse ? 100 : 0));
            path.Segments.Add(new(CustomSegmentKind.LineTo, X: 100, Y: 100));
            path.Segments.Add(new(CustomSegmentKind.LineTo, X: reverse ? 100 : 0, Y: reverse ? 0 : 100));
            path.Segments.Add(new(CustomSegmentKind.Close));
            return FreeP.App.Compositor.CustomGeometryBuilder.BuildCustom([path], new LayoutRect(0, 0, 100, 100));
        }
        var a = Rectangle(false);
        var b = Rectangle(true);
        var shape = new FreeP.App.Compositor.DrawOp.Shape
        {
            Fill = new FreeP.App.Compositor.ResolvedFill.Solid(new SrgbColor(0, 0, 0)),
            PathPaints = [new(a, true, false), new(b, true, false)]
        };
        var coverage = FreeP.App.Rendering.Wpf.SlideCanvas.BuildPaintedCoverage(shape);
        coverage.FillContains(new System.Windows.Point(50, 50)).Should().BeTrue();
    }

    private static readonly LayoutRect Bounds = new(100, 200, 80, 60);

    [StaFact]
    public void CustomFullTurnArc_ProducesVisibleWpfEllipse()
    {
        foreach (var sweep in new[] { 540d, -540d, 720d, -720d })
        {
        var path = new CustomGeometryPath { PathW = 100, PathH = 100 };
        path.Segments.Add(new(CustomSegmentKind.MoveTo, X: 80, Y: 50));
        path.Segments.Add(new(CustomSegmentKind.ArcTo, WR: 30, HR: 20, SwAng: sweep));
        path.Segments.Add(new(CustomSegmentKind.Close));
        var portable = FreeP.App.Compositor.CustomGeometryBuilder.BuildCustom([path], new LayoutRect(10, 20, 200, 100));
        var native = Free.Shared.Drawing.Wpf.WpfShapeGeometryAdapter.ToGeometry(portable);
        native.Bounds.Width.Should().BeApproximately(120, 0.01);
        native.Bounds.Height.Should().BeApproximately(40, 0.01);
        native.FillContains(new System.Windows.Point(110, sweep > 0 ? 75 : 65)).Should().BeTrue();
        }
    }

    [Fact]
    public void Heart_UsesClosedFilledBezierContour()
    {
        var geometry = ShapeGeometryBuilder.Build(DrawingShapeKind.Heart, Bounds);

        geometry.Contours.Should().ContainSingle();
        geometry.Contours[0].Closed.Should().BeTrue();
        geometry.Contours[0].Filled.Should().BeTrue();
        geometry.Contours[0].Segments.Should().OnlyContain(segment =>
          segment.Kind == ShapeSegmentKind.CubicBezier);
    }

    private static IEnumerable<LayoutPoint> AllPoints(ShapeContour contour)
    {
        yield return contour.Start;
        foreach (var segment in contour.Segments)
            yield return segment.End;
    }

    // ── Cylinder geometry ────────────────────────────────────────────────────

    [Fact]
    public void Cylinder_HasTwoContours_BodyAndTopEllipse()
    {
        var geometry = ShapeGeometryBuilder.Build(DrawingShapeKind.Cylinder, Bounds);

        geometry.Contours.Should().HaveCount(2,
            "Cylinder must emit two contours: body outline + top ellipse cap");
    }

    [Fact]
    public void Cylinder_DoesNotFallBackToRectangle()
    {
        // A rectangle fallback is a single closed 4-vertex contour.
        // Cylinder must have 2 contours — this is the key regression guard.
        var geometry = ShapeGeometryBuilder.Build(DrawingShapeKind.Cylinder, Bounds);

        geometry.Contours.Should().HaveCount(2,
            "Cylinder must not silently fall through to the Rectangle default branch");
    }

    [Fact]
    public void Cylinder_BodyContour_IsClosedAndFilled()
    {
        var body = ShapeGeometryBuilder.Build(DrawingShapeKind.Cylinder, Bounds).Contours[0];

        body.Closed.Should().BeTrue();
        body.Filled.Should().BeTrue();
    }

    [Fact]
    public void Cylinder_BodyContour_HasTwoStraightSidesAndTwoArcs()
    {
        var body = ShapeGeometryBuilder.Build(DrawingShapeKind.Cylinder, Bounds).Contours[0];

        body.Segments.Count(s => s.Kind == ShapeSegmentKind.Line).Should().Be(2,
            "body must have left-side and right-side straight lines");
        body.Segments.Count(s => s.Kind == ShapeSegmentKind.Arc).Should().Be(2,
            "body must have bottom (convex) and top (concave) arc segments");
    }

    [Fact]
    public void Cylinder_TopCap_IsFullEllipse_TwoArcs()
    {
        var cap = ShapeGeometryBuilder.Build(DrawingShapeKind.Cylinder, Bounds).Contours[1];

        cap.Segments.Should().HaveCount(2);
        cap.Segments.Should().OnlyContain(s => s.Kind == ShapeSegmentKind.Arc,
            "top cap must be a full ellipse (two half-arc segments)");
    }

    [Fact]
    public void Cylinder_UsesAuthoredCapHeightAdjustment()
    {
        var geometry = ShapeGeometryBuilder.Build(
            DrawingShapeKind.Cylinder,
            Bounds,
            new Dictionary<string, double> { ["adj"] = 40000 });

        var cap = geometry.Contours[1];
        cap.Start.Y.Should().Be(Bounds.Top + Bounds.Height * .2);
        cap.Segments[0].End.Y.Should().Be(Bounds.Top + Bounds.Height * .2);
    }

    [Fact]
    public void Cylinder_IsRenderable()
    {
        DrawingShapeKindSupport.IsRenderable(DrawingShapeKind.Cylinder).Should().BeTrue();
    }

    [Fact]
    public void Cylinder_IsNotLineLike()
    {
        DrawingShapeKindSupport.IsLineLike(DrawingShapeKind.Cylinder).Should().BeFalse();
    }

    [Fact]
    public void Chord_UsesPresetAnglesAndClosesBackToTheStart()
    {
        var geometry = ShapeGeometryBuilder.Build(
            DrawingShapeKind.Chord,
            new LayoutRect(0, 0, 100, 100),
            new Dictionary<string, double>
            {
                ["adj1"] = 1168272,
                ["adj2"] = 9631728
            });

        var contour = geometry.Contours.Should().ContainSingle().Subject;
        contour.Closed.Should().BeTrue();
        contour.Filled.Should().BeTrue();
        contour.Segments.Should().HaveCount(11);
        contour.Segments.Should().OnlyContain(segment => segment.Kind == ShapeSegmentKind.Line);
        contour.Segments[0].End.X.Should().BeApproximately(91.657, 0.001);
        contour.Segments[0].End.Y.Should().BeApproximately(77.653, 0.001);
        contour.Segments[^1].End.Should().Be(contour.Start);
    }

    [Fact]
    public void Chord_EqualAnglesProduceFullEllipse()
    {
        var geometry = ShapeGeometryBuilder.Build(
            DrawingShapeKind.Chord,
            new LayoutRect(0, 0, 100, 100),
            new Dictionary<string, double>
            {
                ["adj1"] = 16200000,
                ["adj2"] = 16200000
            });

        geometry.Contours.Should().ContainSingle();
        geometry.Contours[0].Segments.Should().OnlyContain(segment => segment.Kind == ShapeSegmentKind.Arc);
        geometry.Contours[0].Segments.Should().HaveCount(2);
    }

    [Fact]
    public void RoundedRectangle_UsesAuthoredAdjustmentWhenPresent()
    {
        var geometry = ShapeGeometryBuilder.Build(
            DrawingShapeKind.RoundedRectangle,
            Bounds,
            new Dictionary<string, double> { ["adj"] = 50000 });

        geometry.Contours.Should().ContainSingle();
        geometry.Contours[0].Start.Should().Be(new LayoutPoint(Bounds.Left + Bounds.Height / 2, Bounds.Top));
    }

    [Fact]
    public void RoundedRectangle_ClampsAuthoredAdjustmentToHalfDimension()
    {
        var geometry = ShapeGeometryBuilder.Build(
            DrawingShapeKind.RoundedRectangle,
            Bounds,
            new Dictionary<string, double> { ["adj"] = 90000 });

        geometry.Contours[0].Start.Should().Be(new LayoutPoint(Bounds.Left + Bounds.Height / 2, Bounds.Top));
    }

    [Fact]
    public void Triangle_UsesAuthoredApexAdjustmentWhenPresent()
    {
        var geometry = ShapeGeometryBuilder.Build(
            DrawingShapeKind.Triangle,
            Bounds,
            new Dictionary<string, double> { ["adj"] = 25000 });

        geometry.Contours.Should().ContainSingle();
        geometry.Contours[0].Start.Should().Be(new LayoutPoint(Bounds.Left + Bounds.Width / 4, Bounds.Top));
    }

    [Fact]
    public void Star5_UsesAuthoredPointDepthAdjustmentWhenPresent()
    {
        var defaultGeometry = ShapeGeometryBuilder.Build(DrawingShapeKind.Star5, Bounds);
        var adjustedGeometry = ShapeGeometryBuilder.Build(
            DrawingShapeKind.Star5,
            Bounds,
            new Dictionary<string, double> { ["adj"] = 72000 });

        defaultGeometry.Contours.Should().ContainSingle();
        adjustedGeometry.Contours.Should().ContainSingle();
        adjustedGeometry.Contours[0].Segments[0].End.Should().NotBe(defaultGeometry.Contours[0].Segments[0].End);
        adjustedGeometry.Contours[0].Segments[0].End.Y.Should().BeLessThan(
            defaultGeometry.Contours[0].Segments[0].End.Y);
    }

    [Fact]
    public void Cross_UsesAuthoredBarInsetAndRetainsLegacyFallback()
    {
        var defaultGeometry = ShapeGeometryBuilder.Build(DrawingShapeKind.Cross, Bounds);
        var adjustedGeometry = ShapeGeometryBuilder.Build(
            DrawingShapeKind.Cross,
            Bounds,
            new Dictionary<string, double> { ["adj"] = 50000 });

        defaultGeometry.Contours.Should().ContainSingle();
        adjustedGeometry.Contours.Should().ContainSingle();
        defaultGeometry.Contours[0].Start.Should().Be(new LayoutPoint(128, Bounds.Top));
        adjustedGeometry.Contours[0].Start.Should().Be(new LayoutPoint(140, Bounds.Top));
        adjustedGeometry.Contours[0].Segments[1].End.Should().Be(new LayoutPoint(140, Bounds.Top + 30));
    }

    [Fact]
    public void Star8_UsesAuthoredPointDepthAdjustmentWhenPresent()
    {
        var defaultGeometry = ShapeGeometryBuilder.Build(DrawingShapeKind.Star8, Bounds);
        var adjustedGeometry = ShapeGeometryBuilder.Build(
            DrawingShapeKind.Star8,
            Bounds,
            new Dictionary<string, double> { ["adj"] = 72000 });

        defaultGeometry.Contours.Should().ContainSingle();
        adjustedGeometry.Contours.Should().ContainSingle();
        adjustedGeometry.Contours[0].Segments[0].End.Should().NotBe(defaultGeometry.Contours[0].Segments[0].End);
        adjustedGeometry.Contours[0].Segments[0].End.Y.Should().BeLessThan(
            defaultGeometry.Contours[0].Segments[0].End.Y);
    }

    [Fact]
    public void Explosion_UsesAuthoredSpikeDepthAdjustmentWhenPresent()
    {
        var defaultGeometry = ShapeGeometryBuilder.Build(DrawingShapeKind.Explosion, Bounds);
        var adjustedGeometry = ShapeGeometryBuilder.Build(
            DrawingShapeKind.Explosion,
            Bounds,
            new Dictionary<string, double> { ["adj"] = 82000 });

        defaultGeometry.Contours.Should().ContainSingle();
        adjustedGeometry.Contours.Should().ContainSingle();
        adjustedGeometry.Contours[0].Segments[0].End.Should().NotBe(defaultGeometry.Contours[0].Segments[0].End);
        adjustedGeometry.Contours[0].Segments[0].End.Y.Should().BeLessThan(
            defaultGeometry.Contours[0].Segments[0].End.Y);
    }

    [Fact]
    public void RightArrow_UsesAuthoredShaftAndHeadAdjustmentsWhenPresent()
    {
        var geometry = ShapeGeometryBuilder.Build(
            DrawingShapeKind.RightArrow,
            Bounds,
            new Dictionary<string, double>
            {
                ["adj1"] = 25000,
                ["adj2"] = 70000,
            });

        geometry.Contours.Should().ContainSingle();
        var contour = geometry.Contours[0];
        contour.Start.Should().Be(new LayoutPoint(Bounds.Left, Bounds.Top + Bounds.Height * .375));
        contour.Segments[1].End.Should().Be(new LayoutPoint(Bounds.Left + Bounds.Width * .3, Bounds.Top));
    }

    [Fact]
    public void DirectionalArrows_UseAuthoredGuidesForTheirTips()
    {
        var expectedTips = new Dictionary<DrawingShapeKind, LayoutPoint>
        {
            [DrawingShapeKind.RightArrow] = new(Bounds.Right, Bounds.Top + Bounds.Height / 2),
            [DrawingShapeKind.LeftArrow] = new(Bounds.Left, Bounds.Top + Bounds.Height / 2),
            [DrawingShapeKind.UpArrow] = new(Bounds.Left + Bounds.Width / 2, Bounds.Top),
            [DrawingShapeKind.DownArrow] = new(Bounds.Left + Bounds.Width / 2, Bounds.Bottom),
        };

        foreach (var (kind, expectedTip) in expectedTips)
        {
            var geometry = ShapeGeometryBuilder.Build(
                kind,
                Bounds,
                new Dictionary<string, double> { ["adj1"] = 25000, ["adj2"] = 70000 });

            geometry.Contours.Should().ContainSingle(kind.ToString());
            geometry.Contours[0].Segments[2].End.Should().Be(expectedTip, kind.ToString());
        }
    }

    [Fact]
    public void ChevronAndHomePlate_UseAuthoredPointDepth()
    {
        var chevron = ShapeGeometryBuilder.Build(
            DrawingShapeKind.Chevron,
            Bounds,
            new Dictionary<string, double> { ["adj"] = 50000 });
        var homePlate = ShapeGeometryBuilder.Build(
            DrawingShapeKind.HomePlate,
            Bounds,
            new Dictionary<string, double> { ["adj"] = 50000 });

        chevron.Contours.Should().ContainSingle();
        var insetX = Bounds.Right - Bounds.Height / 2;
        chevron.Contours[0].Segments[0].End.Should().Be(new LayoutPoint(insetX, Bounds.Top));
        chevron.Contours[0].Segments[4].End.Should().Be(new LayoutPoint(Bounds.Left + Bounds.Height / 2, Bounds.Top + Bounds.Height / 2));
        homePlate.Contours.Should().ContainSingle();
        homePlate.Contours[0].Segments[0].End.Should().Be(new LayoutPoint(insetX, Bounds.Top));
    }

    [Fact]
    public void TrapezoidAndParallelogram_UseAuthoredSlantGuide()
    {
        var adjustments = new Dictionary<string, double> { ["adj"] = 50000 };

        var trapezoid = ShapeGeometryBuilder.Build(
            DrawingShapeKind.Trapezoid, Bounds, adjustments).Contours.Single();
        var parallelogram = ShapeGeometryBuilder.Build(
            DrawingShapeKind.Parallelogram, Bounds, adjustments).Contours.Single();

        trapezoid.Start.Should().Be(new LayoutPoint(130, Bounds.Top));
        trapezoid.Segments[0].End.Should().Be(new LayoutPoint(150, Bounds.Top));
        parallelogram.Start.Should().Be(new LayoutPoint(130, Bounds.Top));
        parallelogram.Segments[0].End.Should().Be(new LayoutPoint(Bounds.Right, Bounds.Top));
        parallelogram.Segments[1].End.Should().Be(new LayoutPoint(150, Bounds.Bottom));
    }

    [Fact]
    public void CompoundArrows_UseAuthoredShaftAndSymmetricHeadGuides()
    {
        var adjustments = new Dictionary<string, double>
        {
            ["adj1"] = 25000,
            ["adj2"] = 25000,
        };

        var horizontal = ShapeGeometryBuilder.Build(
            DrawingShapeKind.LeftRightArrow, Bounds, adjustments).Contours.Single();
        horizontal.Start.Should().Be(new LayoutPoint(100, 230));
        horizontal.Segments[0].End.Should().Be(new LayoutPoint(115, 200));
        horizontal.Segments[2].End.Should().Be(new LayoutPoint(165, 222.5));
        horizontal.Segments[4].End.Should().Be(new LayoutPoint(180, 230));

        var vertical = ShapeGeometryBuilder.Build(
            DrawingShapeKind.UpDownArrow, Bounds, adjustments).Contours.Single();
        vertical.Start.Should().Be(new LayoutPoint(140, 200));
        vertical.Segments[0].End.Should().Be(new LayoutPoint(180, 215));
        vertical.Segments[2].End.Should().Be(new LayoutPoint(147.5, 245));
        vertical.Segments[4].End.Should().Be(new LayoutPoint(140, 260));
    }

    [Fact]
    public void Cylinder_EnumValue_Is44_NoRenumbering()
    {
        // Appended after HomePlate=43 — verify no renumbering occurred.
        ((int)DrawingShapeKind.Cylinder).Should().Be(44);
        ((int)DrawingShapeKind.HomePlate).Should().Be(43);
    }

    // ── CurvedConnector S-curve (Wave 4 improvement) ─────────────────────────

    [Fact]
    public void CurvedConnector_StartsAtTopLeft_EndsAtBottomRight()
    {
        var contour = ShapeGeometryBuilder.Build(DrawingShapeKind.CurvedConnector, Bounds).Contours.Single();

        // Improved S-curve: start at top-left (0,0), end at bottom-right (1,1).
        contour.Start.Should().Be(new LayoutPoint(Bounds.Left, Bounds.Top),
            "CurvedConnector must start at the top-left corner of the bounding box");
        contour.Segments.Single().End.Should().Be(new LayoutPoint(Bounds.Right, Bounds.Bottom),
            "CurvedConnector must end at the bottom-right corner of the bounding box");
    }

    [Fact]
    public void CurvedConnector_IsOpenUnfilledSingleBezier()
    {
        var contour = ShapeGeometryBuilder.Build(DrawingShapeKind.CurvedConnector, Bounds).Contours.Single();

        contour.Closed.Should().BeFalse();
        contour.Filled.Should().BeFalse();
        contour.Segments.Should().ContainSingle();
        contour.Segments[0].Kind.Should().Be(ShapeSegmentKind.CubicBezier);
    }

    [Fact]
    public void CurvedConnector_StartAndEnd_AreExactCorners_NotOffset()
    {
        // Guard against the OLD stale control points: start=(0.05,0.18) end=(0.95,0.82).
        // The corrected version uses exact corners: start=(0,0) end=(1,1).
        var contour = ShapeGeometryBuilder.Build(DrawingShapeKind.CurvedConnector, Bounds).Contours.Single();

        contour.Start.X.Should().BeApproximately(Bounds.Left, 1e-9,
            "start X must be exactly rect.Left (0 fraction), not offset");
        contour.Start.Y.Should().BeApproximately(Bounds.Top, 1e-9,
            "start Y must be exactly rect.Top (0 fraction), not offset");

        var bezier = contour.Segments.Single();
        bezier.End.X.Should().BeApproximately(Bounds.Right, 1e-9,
            "end X must be exactly rect.Right (1 fraction), not offset");
        bezier.End.Y.Should().BeApproximately(Bounds.Bottom, 1e-9,
            "end Y must be exactly rect.Bottom (1 fraction), not offset");
    }

    // ── PptxShapeKindMap: Cylinder ↔ "can" preset ───────────────────────────

    [Fact]
    public void PptxShapeKindMap_FromPreset_Can_ReturnsCylinder()
    {
        // OOXML DrawingML preset for the cylinder (database) shape is "can".
        PptxShapeKindMap.FromPreset("can").Should().Be(DrawingShapeKind.Cylinder,
            "OOXML 'can' preset must map to DrawingShapeKind.Cylinder");
    }

    [Fact]
    public void PptxShapeKindMap_ToPreset_Cylinder_ReturnsCan()
    {
        PptxShapeKindMap.ToPreset(DrawingShapeKind.Cylinder).Should().Be("can",
            "DrawingShapeKind.Cylinder must round-trip back to OOXML preset 'can'");
    }

    [Fact]
    public void PptxShapeKindMap_Cylinder_RoundTrip_IsStable()
    {
        var kind = PptxShapeKindMap.FromPreset(PptxShapeKindMap.ToPreset(DrawingShapeKind.Cylinder));
        kind.Should().Be(DrawingShapeKind.Cylinder,
            "Cylinder prst→kind→prst→kind round-trip must be stable");
    }

    [Fact]
    public void PptxShapeKindMap_DelegatesPresetMappingToSharedDrawing()
    {
        var source = TestWorkspaceFileLocator.ReadAllText("freep", "FreeP.Core.IO", "PptxShapeKindMap.cs");

        source.Should().Contain("DrawingMlPresetGeometryMap.GetShapeKindOrDefault");
        source.Should().Contain("DrawingMlPresetGeometryMap.GetPreset");
        source.Should().NotContain("prst?.ToLowerInvariant() switch");
        source.Should().NotContain("DrawingShapeKind.Cylinder => \"can\"");
    }
}
