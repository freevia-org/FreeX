using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class WrapPolygonSpacingTests
{
    [Theory]
    [InlineData(ImageWrapping.Tight)]
    [InlineData(ImageWrapping.Through)]
    public void AuthoredDistances_ExpandTheContourRatherThanTheDrawingBounds(ImageWrapping wrapping)
    {
        var spacing = new FloatingWrapSpacing(
            new FloatingWrapDistances(10 * 9525, 5 * 9525, 20 * 9525, 7 * 9525),
            new FloatingWrapDistances(15 * 9525));
        var polygon = new FloatingWrapPolygon([new(0, 0), new(21600, 0), new(0, 21600)], true);
        var snapshot = new DocumentFloatingObjectSnapshot(DocumentFloatingObjectKind.Image, 0, 0,
            new DocumentFloatRect(100, 50, 100, 100), false, 0, wrapping,
            WrapPolygon: polygon, WrapSpacing: spacing);
        var zone = DocumentViewLayoutPlanner.BuildFloatingWrapExclusionZones([snapshot]).Single();
        zone.Rect.Should().Be(new DocumentFloatRect(85, 45, 135, 112));

        var plan = DocumentViewLayoutPlanner.BuildBothSidesSplitLinePlan([zone], 125, 10, 0, 300, 9)!;
        plan.FirstWidthDip.Should().BeApproximately(85, 0.001);
        // The bottom of the expanded line band is y=140 in the original triangle.
        plan.SecondStartDeltaDip.Should().BeApproximately(152, 0.001);
        DocumentViewLayoutPlanner.BuildBothSidesSplitLinePlan([zone], 40, 4, 0, 300, 9).Should().BeNull();
    }

    [Fact]
    public void ThroughOpening_ShrinksByIndependentLeftAndRightDistances()
    {
        var polygon = new FloatingWrapPolygon(
            [new(0, 0), new(21600, 0), new(21600, 21600), new(14400, 21600),
             new(14400, 5400), new(7200, 5400), new(7200, 21600), new(0, 21600)], true);
        var snapshot = new DocumentFloatingObjectSnapshot(DocumentFloatingObjectKind.Image, 0, 0,
            new DocumentFloatRect(100, 0, 180, 100), false, 0, ImageWrapping.Through,
            WrapPolygon: polygon, WrapSpacing: new(new FloatingWrapDistances(10 * 9525, Right: 20 * 9525)));
        var zone = DocumentViewLayoutPlanner.BuildFloatingWrapExclusionZones([snapshot]).Single();
        var fragments = DocumentViewLayoutPlanner.BuildThroughTextFragments([zone], 60, 10, 0, 400, 9, 20)!;
        fragments.Select(f => (f.LeftDip, f.RightDip)).Should().Equal((0d, 90d), (180d, 210d), (300d, 400d));
    }

    [Fact]
    public void ParagraphReservation_UsesTransformedContourEnvelopeAndDistances()
    {
        var image = new InlineImage([], 75, 75)
        {
            Wrapping = ImageWrapping.Tight,
            HorizontalOffsetPt = 30,
            VerticalOffsetPt = 45,
            WrapPolygon = new FloatingWrapPolygon([new(5400, 0), new(16200, 0), new(10800, 21600)], true),
            WrapSpacing = new(new FloatingWrapDistances(10 * 9525, 5 * 9525, 20 * 9525, 7 * 9525))
        };
        var plan = DocumentViewLayoutPlanner.BuildParagraphAnchoredWrapPlan(Run.FromImage(image), new PageSettings())!;
        plan.ColumnOffsetDip.Should().BeApproximately(55, 0.001);
        plan.ParagraphOffsetDip.Should().BeApproximately(55, 0.001);
        plan.WidthDip.Should().BeApproximately(80, 0.001);
        plan.HeightDip.Should().BeApproximately(112, 0.001);
    }

    [Theory]
    [InlineData(ImageWrapping.Tight)]
    [InlineData(ImageWrapping.Through)]
    public void ParagraphBands_ProjectConcaveContourAndAuthoredSpacing(ImageWrapping wrapping)
    {
        var image = new InlineImage([], 75, 75)
        {
            Wrapping = wrapping, HorizontalOffsetPt = 30, VerticalOffsetPt = 45,
            WrapPolygon = new FloatingWrapPolygon([
                new(0, 0), new(21600, 0), new(21600, 5400), new(10800, 5400),
                new(10800, 21600), new(0, 21600), new(0, 0)], true),
            WrapSpacing = new(new FloatingWrapDistances(10 * 9525, 5 * 9525, 20 * 9525, 7 * 9525))
        };
        var plan = DocumentViewLayoutPlanner.BuildParagraphAnchoredWrapPlan(Run.FromImage(image), new PageSettings())!;
        var bands = plan.Bands!;
        bands.Count.Should().BeGreaterThan(1);
        bands[0].LeftDip.Should().BeApproximately(30, 0.01);
        bands[0].TopDip.Should().BeApproximately(55, 0.01);
        bands[0].WidthDip.Should().BeApproximately(130, 0.01);
        bands[^1].WidthDip.Should().BeApproximately(80, 0.01);
        bands.Zip(bands.Skip(1)).Should().OnlyContain(pair => pair.First.BottomDip <= pair.Second.TopDip + 0.01);
    }

    [Fact]
    public void ParagraphThroughOpening_UsesEnvelopeWhenNativeFiguresCannotRepresentTheOpening()
    {
        var image = new InlineImage([], 75, 75)
        {
            Wrapping = ImageWrapping.Through,
            WrapPolygon = new FloatingWrapPolygon([
                new(0, 0), new(21600, 0), new(21600, 21600), new(14400, 21600),
                new(14400, 5400), new(7200, 5400), new(7200, 21600), new(0, 21600)], true)
        };
        var plan = DocumentViewLayoutPlanner.BuildParagraphAnchoredWrapPlan(Run.FromImage(image), new PageSettings())!;
        plan.Bands.Should().BeNull();
        plan.WidthDip.Should().BeApproximately(100, 0.01);
    }

    [Fact]
    public void ParagraphSelfIntersectingContour_FallsBackToEnvelope()
    {
        var image = new InlineImage([], 75, 75)
        {
            Wrapping = ImageWrapping.Tight,
            WrapPolygon = new FloatingWrapPolygon([new(0, 0), new(21600, 21600), new(0, 21600), new(21600, 0)], true)
        };
        DocumentViewLayoutPlanner.BuildParagraphAnchoredWrapPlan(Run.FromImage(image), new PageSettings())!
            .Bands.Should().BeNull();
    }
}
