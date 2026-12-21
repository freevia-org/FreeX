using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class ThroughWrapPolygonTests
{
    private static DocumentFloatingWrapExclusionZone Zone(ImageWrapping wrapping)
    {
        var polygon = new FloatingWrapPolygon(
            [new(0, 0), new(21600, 0), new(21600, 21600), new(14400, 21600),
             new(14400, 5400), new(7200, 5400), new(7200, 21600), new(0, 21600)], true);
        var snapshot = new DocumentFloatingObjectSnapshot(
            DocumentFloatingObjectKind.Image, 0, 0, new DocumentFloatRect(100, 0, 180, 100),
            false, 0, wrapping, WrapPolygon: polygon);
        return DocumentViewLayoutPlanner.BuildFloatingWrapExclusionZones([snapshot]).Single();
    }

    [Fact]
    public void Through_UsesConcaveOpeningButTightDoesNot()
    {
        var fragments = DocumentViewLayoutPlanner.BuildThroughTextFragments([Zone(ImageWrapping.Through)],
            60, 10, 0, 400, 0, 20)!;
        fragments.Select(f => (f.LeftDip, f.RightDip)).Should().Equal((0d, 100d), (160d, 220d), (280d, 400d));
        DocumentViewLayoutPlanner.BuildThroughTextFragments([Zone(ImageWrapping.Tight)],
            60, 10, 0, 400, 0, 20).Should().BeNull();
    }

    [Fact]
    public void OpeningMustRemainClearForEntireLineBand()
    {
        var fragments = DocumentViewLayoutPlanner.BuildThroughTextFragments([Zone(ImageWrapping.Through)],
            20, 10, 0, 400, 0, 20)!;
        fragments.Select(f => (f.LeftDip, f.RightDip)).Should().Equal((0d, 100d), (280d, 400d));
    }

    [Fact]
    public void SidePolicy_DoesNotUseInteriorOpening()
    {
        var zone = Zone(ImageWrapping.Through) with { WrapTextSide = FloatingWrapTextSide.Left };
        var fragments = DocumentViewLayoutPlanner.BuildThroughTextFragments([zone], 60, 10, 0, 400, 0, 20)!;
        fragments.Select(f => (f.LeftDip, f.RightDip)).Should().Equal((0d, 100d));
    }
}
