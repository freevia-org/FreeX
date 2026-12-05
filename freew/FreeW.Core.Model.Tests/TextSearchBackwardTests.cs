namespace FreeW.Core.Model.Tests;

public sealed class TextSearchBackwardTests
{
    [Theory]
    [InlineData(5, 2)]
    [InlineData(3, 0)]
    [InlineData(2, -1)]
    public void BackwardLiteralAppliesTheEndBoundBeforeChoosingAnOverlappingOccurrence(int end, int expected)
    {
        var matches = TextSearch.FindAllBackward("ababa", "aba", new(), end).ToArray();
        if (expected < 0) matches.Should().BeEmpty(); else matches.Should().Equal((expected, 3));
    }

    [Fact]
    public void WholeWordsAndCaseUseTheSameDocumentBoundariesInReverse()
    {
        TextSearch.FindAllBackward("CAT scat cat", "cat", new(false, true, false)).Should().Equal((9, 3), (0, 3));
        TextSearch.FindAllBackward("CAT scat cat", "cat", new(true, true, false)).Should().Equal((9, 3));
    }

    [Theory]
    [InlineData("cat1 dog cat2", "cat[0-9]", 9, 4)]
    [InlineData("a1 b2", "^#", 4, 1)]
    [InlineData("one\ttwo", "^t", 3, 1)]
    public void BackwardPatternsHonorTheSameWildcardAndSpecialCodeSyntax(string text, string pattern, int start, int length)
    {
        TextSearch.FindAllBackward(text, pattern, new(false, false, pattern.Contains('['))).First().Should().Be((start, length));
    }

    [Fact]
    public void RejectedFormattingCandidateDoesNotHideAnEarlierOverlappingMatch()
    {
        var segments = new FindTextSegment[]
        {
            new("aba", RunFormatting.Default with { Bold = true }, "Normal"), new("ba", RunFormatting.Default, "Normal")
        };
        FormattedTextSearch.FindAllBackward(segments, new("aba", new(), new FindFormat { Bold = true })).Should().Equal((0, 3));
    }

    [Fact]
    public void FormattingOnlyRangeIsBoundedWithoutChangingItsSourceSegments()
    {
        var segments = new[] { new FindTextSegment("abcdef", RunFormatting.Default with { Bold = true }, "Normal") };
        FormattedTextSearch.FindAllBackward(segments, new("", new(), new FindFormat { Bold = true }), 3).Should().Equal((0, 3));
        segments[0].Text.Should().Be("abcdef");
    }

    [Fact]
    public void EmptyAndMalformedPatternSearchesTerminateWithoutMatches()
    {
        TextSearch.FindAllBackward("abc", "", new()).Should().BeEmpty();
        TextSearch.FindAllBackward("abc", "[z-a]", new(false, false, true)).Should().BeEmpty();
        TextSearch.FindAllBackward("abc", "*", new(false, false, true)).Should().BeEmpty();
    }
}
