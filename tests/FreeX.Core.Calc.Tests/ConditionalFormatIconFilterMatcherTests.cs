using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class ConditionalFormatIconFilterMatcherTests
{
    [Theory]
    [InlineData("3TrafficLights1", 1, "3trafficlights1", 1, true)]
    [InlineData("3TrafficLights1", 1, "3TrafficLights1", 0, false)]
    [InlineData("3TrafficLights1", 1, "4TrafficLights", 1, false)]
    public void Matches_UsesIconSetAndDisplayedIndex(
        string filterSet,
        int filterIndex,
        string actualSet,
        int actualIndex,
        bool expected)
    {
        var result = ConditionalFormatIconFilterMatcher.Matches(
            new ConditionalFormatIcon(actualSet, actualIndex, 3, true),
            new WorksheetAutoFilterIconFilterModel(filterSet, filterIndex));

        result.Should().Be(expected);
    }

    [Fact]
    public void Matches_NoIconsSelectsOnlyCellsWithoutAnEffectiveIcon()
    {
        var filter = new WorksheetAutoFilterIconFilterModel("noicons", null);

        ConditionalFormatIconFilterMatcher.Matches(null, filter).Should().BeTrue();
        ConditionalFormatIconFilterMatcher.Matches(
            new ConditionalFormatIcon("3TrafficLights1", 0, 3, true), filter).Should().BeFalse();
    }

    [Fact]
    public void Matches_RejectsMissingSetOrIndexForIconCriteria()
    {
        ConditionalFormatIconFilterMatcher.Matches(
            new ConditionalFormatIcon("3TrafficLights1", 0, 3, true),
            new WorksheetAutoFilterIconFilterModel(null, 0)).Should().BeFalse();
        ConditionalFormatIconFilterMatcher.Matches(
            new ConditionalFormatIcon("3TrafficLights1", 0, 3, true),
            new WorksheetAutoFilterIconFilterModel("3TrafficLights1", null)).Should().BeFalse();
        ConditionalFormatIconFilterMatcher.Matches(
            null,
            new WorksheetAutoFilterIconFilterModel("3TrafficLights1", 0)).Should().BeFalse();
    }
}
