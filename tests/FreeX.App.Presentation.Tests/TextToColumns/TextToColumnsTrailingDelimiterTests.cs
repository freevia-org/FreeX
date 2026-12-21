using FluentAssertions;
using FreeX.App.Presentation.TextToColumns;

namespace FreeX.App.Presentation.Tests.TextToColumns;

public sealed class TextToColumnsTrailingDelimiterTests
{
    [Theory]
    [InlineData("a,", true, "a")]
    [InlineData("a,,,", true, "a")]
    [InlineData(",,,", true, "")]
    [InlineData(",a,,b,", true, "|a|b")]
    [InlineData("a,,", false, "a||")]
    [InlineData("\"a,b\",,", true, "a,b")]
    [InlineData("a,\"\",", true, "a|")]
    [InlineData("a,\"b,\",c", true, "a|b,|c")]
    public void SplitDelimited_RespectsExcelTrailingCollapsedDelimiter(string input, bool collapse, string expected)
    {
        var fields = TextToColumnsSplitter.SplitDelimited(input, ",", '"', collapse);
        fields.Should().Equal(expected.Split('|'));
    }

    [Theory]
    [InlineData("a,", true, 1)]
    [InlineData("a,,,", true, 1)]
    [InlineData(",,,", true, 1)]
    [InlineData("a,,", false, 3)]
    public void SplitDelimited_WithoutQualifier_DoesNotAddTrailingCollapsedField(string input, bool collapse, int count)
    {
        TextToColumnsSplitter.SplitDelimited(input, ",", null, collapse).Should().HaveCount(count);
    }
}
