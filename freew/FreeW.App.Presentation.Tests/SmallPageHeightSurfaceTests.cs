using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class SmallPageHeightSurfaceTests
{
    [Theory]
    [InlineData(240, false)]
    [InlineData(240, true)]
    [InlineData(299, false)]
    [InlineData(299, true)]
    [InlineData(300, false)]
    [InlineData(300, true)]
    [InlineData(301, false)]
    [InlineData(301, true)]
    [InlineData(360, false)]
    [InlineData(360, true)]
    [InlineData(792, false)]
    [InlineData(792, true)]
    public void DefaultPrintCapacityUsesTheAuthoredPositiveHeight(double heightPt, bool collapsed)
    {
        var page = new PageSettings { HeightPt = heightPt, MarginTopPt = 36, MarginBottomPt = 36 };
        var plan = DocumentViewLayoutPlanner.BuildSurfacePlan(page, DocumentViewLayoutKind.PrintLayout, 900,
            collapsePageBoundaries: collapsed);
        var expectedCapacity = (heightPt - 72) * 4 / 3;

        plan.TextAreaHeightDip.Should().BeApproximately(expectedCapacity, 0.000001);
        plan.PageHeightDip.Should().BeApproximately(collapsed ? expectedCapacity : heightPt * 4 / 3, 0.000001);
        plan.MarginTopDip.Should().Be(collapsed ? 0 : 48);
        page.HeightPt.Should().Be(heightPt);
        page.MarginBottomPt.Should().Be(36);
    }

    [Theory]
    [InlineData(0, 320)]
    [InlineData(400, 400)]
    [InlineData(500, 500)]
    public void ExplicitCustomMinimumHeightRemainsAnOptInContract(double minimumDip, double expectedDip)
    {
        var plan = DocumentViewLayoutPlanner.BuildSurfacePlan(
            new PageSettings { HeightPt = 240, MarginTopPt = 36, MarginBottomPt = 36 },
            DocumentViewLayoutKind.PrintLayout, 900,
            DocumentViewLayoutOptions.AvaloniaDefault with { MinPrintPageHeightDip = minimumDip });

        plan.PageHeightDip.Should().Be(expectedDip);
        plan.TextAreaHeightDip.Should().Be(expectedDip - 96);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void NonpositiveHeightRetainsTheExistingDefaultFallback(double heightPt)
    {
        var plan = DocumentViewLayoutPlanner.BuildSurfacePlan(
            new PageSettings { HeightPt = heightPt, MarginTopPt = 36, MarginBottomPt = 36 },
            DocumentViewLayoutKind.PrintLayout, 900);
        plan.PageHeightDip.Should().Be(DocumentViewLayoutOptions.AvaloniaDefault.MinPrintPageHeightDip);
    }
}
