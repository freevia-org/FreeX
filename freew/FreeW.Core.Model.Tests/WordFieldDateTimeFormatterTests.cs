using System.Globalization;

namespace FreeW.Core.Model.Tests;

public sealed class WordFieldDateTimeFormatterTests
{
    private static readonly DateTime Moment = new(2026, 8, 6, 14, 5, 9);

    [Theory]
    [InlineData(" DATE \\@ \"MMMM d, yyyy\" ", "August 6, 2026")]
    [InlineData(" TIME \\@ \"h:mm AM/PM\" ", "2:05 PM")]
    [InlineData(" TIME \\@ \"m\" ", "5")]
    public void TryFormat_AppliesCalibratedWordPicture(string instruction, string expected)
    {
        WordFieldDateTimeFormatter.TryFormat(
                Moment,
                instruction,
                CultureInfo.GetCultureInfo("en-US"),
                out var result)
            .Should().BeTrue();
        result.Should().Be(expected);
    }

    [Theory]
    [InlineData(0, "h:mm A/P", "12:05 A")]
    [InlineData(12, "h:mm A/P", "12:05 P")]
    [InlineData(14, "h:mm A/P", "2:05 P")]
    [InlineData(0, "h:mm a/p", "12:05 a")]
    [InlineData(12, "h:mm a/p", "12:05 p")]
    [InlineData(14, "h:mm a/p", "2:05 p")]
    [InlineData(14, "h:mm 'A/P' a/p", "2:05 A/P p")]
    [InlineData(14, "h:mm 'a/p' AM/PM", "2:05 a/p PM")]
    [InlineData(0, "h:mm AM/PM", "12:05 AM")]
    [InlineData(14, "h:mm AM/PM", "2:05 PM")]
    [InlineData(0, "h:mm am/pm", "12:05 am")]
    [InlineData(14, "h:mm am/pm", "2:05 pm")]
    [InlineData(14, "h:mm 'am/pm' am/pm", "2:05 am/pm pm")]
    public void TryFormat_AppliesMeridiemPicturesWithoutChangingQuotedLiterals(int hour, string picture, string expected)
    {
        WordFieldDateTimeFormatter.TryFormat(
                new DateTime(2026, 8, 6, hour, 5, 0),
                $" TIME \\@ \"{picture}\" ",
                CultureInfo.GetCultureInfo("en-US"),
                out var result)
            .Should().BeTrue();
        result.Should().Be(expected);
    }

    [Fact]
    public void TryParseAndFormat_UsesRequestedCultureForParsingAndNames()
    {
        WordFieldDateTimeFormatter.TryParseAndFormat(
                "06.08.2026",
                " DATE \\@ \"dddd, d. MMMM yyyy\" ",
                CultureInfo.GetCultureInfo("de-DE"),
                out var result)
            .Should().BeTrue();
        result.Should().Be("Donnerstag, 6. August 2026");
    }

    [Theory]
    [InlineData(" DATE ")]
    [InlineData(" DATE \\@ \"broken token\" ")]
    public void TryFormat_MissingOrMalformedPictureDoesNotInventResult(string instruction)
    {
        WordFieldDateTimeFormatter.TryFormat(
                Moment,
                instruction,
                CultureInfo.InvariantCulture,
                out var result)
            .Should().BeFalse();
        result.Should().BeEmpty();
    }
}
