using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellTextSourceBoundaryTests
{
    [Fact]
    public void WrappedFieldFragmentsKeepTheirOwnerWithoutCreatingInteriorOffsets()
    {
        CellTextSourceBoundary.ForCaret(10, -1, 10).Should().Be((10, 10));
        CellTextSourceBoundary.ForCaret(-1, -1, 10).Should().Be((10, 10));
        CellTextSourceBoundary.ForCaret(-1, 14, 10).Should().Be((10, 14));
        CellTextSourceBoundary.ForCaret(-1, -1, -1).Should().Be((-1, -1));
    }

    [Theory]
    [InlineData(2, 8)]
    [InlineData(8, 2)]
    public void FieldDisplayHasOnlyAuthoredEndpoints(int sourceLength, int displayLength)
    {
        for (var index = 0; index < displayLength; index++)
        {
            var boundary = CellTextSourceBoundary.Map(10, sourceLength, displayLength, index, index + 1, index, true);
            boundary.Start.Should().Be(index == 0 ? 10 : -1);
            boundary.End.Should().Be(index == displayLength - 1 ? 10 + sourceLength : -1);
        }
    }

    [Fact]
    public void OrdinaryTextExposesOnlyGraphemeBoundaries()
    {
        const string text = "A\U0001F600e\u0301B";
        var starts = CellTextSourceBoundary.GraphemeStarts(text);
        starts.Should().Equal(0, 1, 3, 5);
        for (var element = 0; element < starts.Length; element++)
        {
            var start = starts[element];
            var end = element + 1 < starts.Length ? starts[element + 1] : text.Length;
            for (var index = start; index < end; index++)
            {
                var boundary = CellTextSourceBoundary.Map(4, text.Length, text.Length, start, end, index, false);
                boundary.Start.Should().Be(index == start ? 4 + start : -1);
                boundary.End.Should().Be(index == end - 1 ? 4 + end : -1);
            }
        }
    }
}
