using FluentAssertions;
using FreeX.App.Presentation.QuickAnalysis;

namespace FreeX.App.Presentation.Tests.QuickAnalysis;

public sealed class QuickAnalysisAffordancePlannerTests
{
    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    public void Calculate_ReturnsNullWhenAffordanceShouldNotBeShown(
        bool enabled,
        bool selectionEligible,
        bool hasVisibleRightEdge,
        bool hasVisibleBottomEdge)
    {
        var result = QuickAnalysisAffordancePlanner.Calculate(
            enabled,
            selectionEligible,
            hasVisibleRightEdge,
            hasVisibleBottomEdge,
            new QuickAnalysisAffordanceRect(20, 30, 100, 60),
            new QuickAnalysisAffordanceRect(0, 0, 300, 200),
            buttonSize: 20);

        result.Should().BeNull();
    }

    [Fact]
    public void Calculate_PlacesButtonBesideSelectionLowerRightCorner()
    {
        var result = QuickAnalysisAffordancePlanner.Calculate(
            enabled: true,
            selectionEligible: true,
            hasVisibleRightEdge: true,
            hasVisibleBottomEdge: true,
            selectionBounds: new QuickAnalysisAffordanceRect(50, 40, 100, 80),
            viewportBounds: new QuickAnalysisAffordanceRect(0, 0, 300, 200),
            buttonSize: 20,
            gap: 4);

        result.Should().Be(new QuickAnalysisAffordanceRect(154, 124, 20, 20));
    }

    [Fact]
    public void Calculate_FlipsLeftAndAboveWhenThereIsNoRoomToTheRightOrBelow()
    {
        var result = QuickAnalysisAffordancePlanner.Calculate(
            enabled: true,
            selectionEligible: true,
            hasVisibleRightEdge: true,
            hasVisibleBottomEdge: true,
            selectionBounds: new QuickAnalysisAffordanceRect(260, 160, 30, 30),
            viewportBounds: new QuickAnalysisAffordanceRect(0, 0, 300, 200),
            buttonSize: 20,
            gap: 4);

        result.Should().Be(new QuickAnalysisAffordanceRect(236, 136, 20, 20));
    }

    [Fact]
    public void Calculate_ClampsButtonInsideViewportWhenSelectionFillsAvailableSpace()
    {
        var result = QuickAnalysisAffordancePlanner.Calculate(
            enabled: true,
            selectionEligible: true,
            hasVisibleRightEdge: true,
            hasVisibleBottomEdge: true,
            selectionBounds: new QuickAnalysisAffordanceRect(5, 5, 290, 190),
            viewportBounds: new QuickAnalysisAffordanceRect(0, 0, 300, 200),
            buttonSize: 20,
            gap: 4);

        result.Should().Be(new QuickAnalysisAffordanceRect(280, 180, 20, 20));
    }

    [Fact]
    public void Calculate_ReturnsNullWhenButtonCannotFitInViewport()
    {
        var result = QuickAnalysisAffordancePlanner.Calculate(
            enabled: true,
            selectionEligible: true,
            hasVisibleRightEdge: true,
            hasVisibleBottomEdge: true,
            selectionBounds: new QuickAnalysisAffordanceRect(5, 5, 40, 40),
            viewportBounds: new QuickAnalysisAffordanceRect(0, 0, 15, 15),
            buttonSize: 20);

        result.Should().BeNull();
    }

    [Fact]
    public void Calculate_ReturnsNullForNonFiniteGeometry()
    {
        var result = QuickAnalysisAffordancePlanner.Calculate(
            enabled: true,
            selectionEligible: true,
            hasVisibleRightEdge: true,
            hasVisibleBottomEdge: true,
            selectionBounds: new QuickAnalysisAffordanceRect(double.NaN, 5, 40, 40),
            viewportBounds: new QuickAnalysisAffordanceRect(0, 0, 300, 200),
            buttonSize: 20);

        result.Should().BeNull();
    }
}
