using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class TightWrapPolygonTests
{
    private static DocumentFloatingWrapExclusionZone Zone(bool flipH = false, double rotation = 0)
    {
        var polygon = new FloatingWrapPolygon(
            [new(0, 0), new(21600, 0), new(0, 21600)], true);
        var snapshot = new DocumentFloatingObjectSnapshot(
            DocumentFloatingObjectKind.Image, 2, 0, new DocumentFloatRect(100, 0, 100, 100),
            false, 0, ImageWrapping.Tight, rotation, flipH, false, WrapPolygon: polygon);
        return DocumentViewLayoutPlanner.BuildFloatingWrapExclusionZones([snapshot]).Single();
    }

    [Fact]
    public void TightContour_UsesLineBandEnvelopeForBothSides()
    {
        var zone = Zone();
        var top = DocumentViewLayoutPlanner.BuildBothSidesSplitLinePlan([zone], 0, 10, 0, 300, 0)!;
        var bottom = DocumentViewLayoutPlanner.BuildBothSidesSplitLinePlan([zone], 80, 10, 0, 300, 0)!;
        top.SecondStartDeltaDip.Should().BeApproximately(200, 0.001);
        bottom.SecondStartDeltaDip.Should().BeApproximately(120, 0.001);
        bottom.FirstWidthDip.Should().BeApproximately(100, 0.001);
    }

    [Fact]
    public void TightContour_TransformsWithDrawing()
    {
        var flipped = DocumentViewLayoutPlanner.BuildBothSidesSplitLinePlan([Zone(true)], 80, 10, 0, 300, 0)!;
        flipped.FirstWidthDip.Should().BeApproximately(180, 0.001);
        flipped.SecondStartDeltaDip.Should().BeApproximately(200, 0.001);
        var rotated = Zone(rotation: 90);
        rotated.Polygon.Should().NotBeNull();
        var plan = DocumentViewLayoutPlanner.BuildSquareTightWrapExclusion(
            [rotated with { WrapTextSide = FloatingWrapTextSide.Left }], 80, 10, 0, 300, 0);
        plan.RightShrinkDip.Should().BeApproximately(120, 0.001);
    }

    [Fact]
    public void MissingContour_KeepsRectangularExclusion()
    {
        var zone = DocumentViewLayoutPlanner.BuildWrapExclusionZone(
            new DocumentFloatRect(100, 0, 100, 100), ImageWrapping.Tight)!;
        var plan = DocumentViewLayoutPlanner.BuildBothSidesSplitLinePlan([zone], 80, 10, 0, 300, 0)!;
        plan.SecondStartDeltaDip.Should().BeApproximately(200, 0.001);
    }

    [Fact]
    public void BlockedLine_AdvancesToObjectBottom()
    {
        var zone = Zone() with { Polygon = null };
        var bottom = DocumentViewLayoutPlanner.BuildTopAndBottomWrapExclusionBottom(
            [zone], 0, 10, 100, 1, 100, 0);
        bottom.Should().Be(100);
        var topAndBottom = DocumentViewLayoutPlanner.BuildTopAndBottomWrapExclusionBottom(
            [zone with { Wrapping = ImageWrapping.TopAndBottom }], 0, 10, 100, 1, 100, 0);
        topAndBottom.Should().Be(100);
    }
}
