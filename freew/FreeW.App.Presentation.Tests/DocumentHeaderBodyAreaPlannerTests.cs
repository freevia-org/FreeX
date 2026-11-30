using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentHeaderBodyAreaPlannerTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    [InlineData(96)]
    public void HeaderWithinAuthoredMarginLeavesBodyUnchanged(double end)
    {
        var plan = DocumentHeaderBodyAreaPlanner.Build(0, 96, 864, end);
        plan.Status.Should().Be(DocumentHeaderBodyAreaStatus.Unchanged);
        plan.TopInsetDip.Should().Be(0);
        plan.AvailableBodyHeightDip.Should().Be(864);
    }

    [Fact]
    public void MeasuredHeaderExtentReservesOnlyItsExcessBeyondTheAuthoredMargin()
    {
        var page = new PageSettings { MarginTopPt = 72, MarginBottomPt = 72 };
        var plan = DocumentHeaderBodyAreaPlanner.Build(2, 96, 864, 133.25);
        plan.Status.Should().Be(DocumentHeaderBodyAreaStatus.Reserved);
        plan.LogicalPageIndex.Should().Be(2);
        plan.TopInsetDip.Should().Be(37.25);
        plan.AvailableBodyHeightDip.Should().Be(826.75);
        page.MarginTopPt.Should().Be(72);
        page.MarginBottomPt.Should().Be(72);
    }

    [Theory]
    [InlineData(true, 130, DocumentHeaderBodyAreaStatus.FloatingHeaderUnsupported)]
    [InlineData(false, 1000, DocumentHeaderBodyAreaStatus.InsufficientBodyArea)]
    public void UnsupportedHeaderRetainsTheOriginalBoundedBodyArea(bool floating, double end,
        DocumentHeaderBodyAreaStatus expected)
    {
        var plan = DocumentHeaderBodyAreaPlanner.Build(0, 96, 864, end, floating);
        plan.Status.Should().Be(expected);
        plan.TopInsetDip.Should().Be(0);
        plan.AvailableBodyHeightDip.Should().Be(864);
    }

    [Theory]
    [InlineData(0, 0, 1, 20)]
    [InlineData(1, 0, 1, 37)]
    [InlineData(0, 1, 2, 18)]
    [InlineData(1, 1, 2, 44)]
    public void ForwardAndInverseUseTheSamePageSpecificInsetAndKeepLogicalSlotStride(
        int page, int column, int columns, double offset)
    {
        var surface = Surface() with { HeaderBodyAreas =
        [
            new(0, 126, 30, 834, DocumentHeaderBodyAreaStatus.Reserved),
            new(1, 146, 50, 814, DocumentHeaderBodyAreaStatus.Reserved),
        ] };
        var contentY = (page * columns + column) * surface.TextAreaHeightDip + offset;
        var pageY = surface.ContentYToPageSpaceY(contentY, columns);
        pageY.Should().Be(surface.PageTopDip(page) + 96 + (page == 0 ? 30 : 50) + offset);
        surface.PageSpaceYToContentY(pageY, column, columns).Should().BeApproximately(contentY, .000001);
        surface.TextAreaHeightDip.Should().Be(864, "logical slot stride remains the authored text area");
    }

    [Fact]
    public void HeaderAndFootnoteReservationsAreSubtractedExactlyOnce()
    {
        var surface = Surface() with { HeaderBodyAreas =
            [new(0, 126, 30, 834, DocumentHeaderBodyAreaStatus.Reserved)] };
        surface.AvailableBodyHeightDip(0, 100).Should().Be(734);
        surface.AvailableBodyHeightDip(1, 100).Should().Be(764);
        surface.AvailableBodyHeightDip(0, 900).Should().Be(0);
    }

    [Fact]
    public void UnsupportedPlansDoNotMoveBodyCoordinates()
    {
        var surface = Surface() with { HeaderBodyAreas =
            [new(0, 126, 30, 834, DocumentHeaderBodyAreaStatus.NonConvergent)] };
        surface.BodyTopInsetDip(0).Should().Be(0);
        surface.ContentYToPageSpaceY(10, 1).Should().Be(126);
    }

    [Fact]
    public void EmptyPlanAndContinuousViewsRetainTheirOriginalCoordinates()
    {
        var surface = Surface();
        surface.ContentYToPageSpaceY(42, 1).Should().Be(158);
        surface.PageSpaceYToContentY(158, 0, 1).Should().Be(42);
        var draft = surface with { Kind = DocumentViewLayoutKind.Draft,
            HeaderBodyAreas = [new(0, 126, 30, 834, DocumentHeaderBodyAreaStatus.Reserved)] };
        draft.ContentYToPageSpaceY(42, 1).Should().Be(138);
        draft.PageSpaceYToContentY(138, 0, 1).Should().Be(42);
    }

    [Theory]
    [InlineData(-1, 96, 864, 120)]
    [InlineData(0, -1, 864, 120)]
    [InlineData(0, 96, 0, 120)]
    [InlineData(0, 96, 864, -1)]
    public void InvalidGeometryIsRejected(int page, double top, double height, double end)
    {
        var action = () => DocumentHeaderBodyAreaPlanner.Build(page, top, height, end);
        action.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void NonfiniteGeometryIsRejected()
    {
        foreach (var value in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var action = () => DocumentHeaderBodyAreaPlanner.Build(0, 96, 864, value);
            action.Should().Throw<ArgumentOutOfRangeException>();
        }
    }

    [Theory]
    [InlineData(VerticalAnchor.Page, 0)]
    [InlineData(VerticalAnchor.Margin, 0)]
    [InlineData(VerticalAnchor.Paragraph, 30)]
    public void BodyAnchoredFloatsFollowTheReservationButPageAndMarginAnchorsDoNot(VerticalAnchor anchor, double shift)
    {
        var surface = Surface();
        var withHeader = surface with { HeaderBodyAreas =
            [new(0, 126, 30, 834, DocumentHeaderBodyAreaStatus.Reserved)] };
        var original = DocumentViewLayoutPlanner.BuildFloatingObjectPlacement(surface, 10, 1,
            HorizontalAnchor.Margin, 8, anchor, 6);
        var reserved = DocumentViewLayoutPlanner.BuildFloatingObjectPlacement(withHeader, 10, 1,
            HorizontalAnchor.Margin, 8, anchor, 6);
        reserved.YDip.Should().Be(original.YDip + shift);
        reserved.XDip.Should().Be(original.XDip);
        reserved.AnchorPageIndex.Should().Be(original.AnchorPageIndex);
    }

    [Fact]
    public void FullWidthWrapInverseRemovesTheHeaderInsetBeforeReturningToContentSpace()
    {
        var surface = Surface() with { HeaderBodyAreas =
            [new(0, 126, 30, 834, DocumentHeaderBodyAreaStatus.Reserved)] };
        var actual = DocumentViewLayoutPlanner.BuildContentYAfterTopAndBottomWrapExclusion(
            surface, 5, 5, surface.PageTopDip(0) + surface.MarginTopDip + 30 + 80, 1);
        actual.Should().Be(80);
    }

    [Fact]
    public void TableSegmentsUseTheirActualPerPageBodyCapacity()
    {
        var table = Table.Create(8, 1);
        foreach (var row in table.Rows)
        {
            row.HeightPt = 30;
            row.HeightRule = TableRowHeightRule.Exact;
        }
        var page = new PageSettings { WidthPt = 612, HeightPt = 792,
            MarginTopPt = 72, MarginBottomPt = 72 };
        var actual = DocumentViewLayoutPlanner.BuildTablePaginationPlan(table, page,
            availableBodyHeightForRelativePage: index => index == 1 ? 80 : 120);
        actual.Pages[0].AvailableBodyHeightDip.Should().Be(80);
        actual.Pages.Skip(1).Should().OnlyContain(segment => segment.AvailableBodyHeightDip == 120);
        actual.Pages[0].SourceRowIndexes.Should().Equal(0, 1);
        actual.Pages[1].SourceRowIndexes.Should().Equal(2, 3, 4);
    }

    private static DocumentViewSurfacePlan Surface() => new(DocumentViewLayoutKind.PrintLayout,
        816, 1056, 96, 96, 96, 96, 20, 116, 624, 864, 20, 24);
}
