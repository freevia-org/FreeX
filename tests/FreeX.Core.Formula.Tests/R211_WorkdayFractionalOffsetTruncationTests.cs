using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Excel truncates WORKDAY and WORKDAY.INTL day offsets toward zero. In particular, negative
/// fractional offsets must not be rounded down to an additional prior workday.
/// </summary>
public sealed class R211_WorkdayFractionalOffsetTruncationTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("WORKDAY", "=WORKDAY(DATE(2024,1,8),-1.5)", 2024, 1, 5)]
    [InlineData("WORKDAY with zero truncated offset", "=WORKDAY(DATE(2024,1,8),-0.5)", 2024, 1, 8)]
    [InlineData("WORKDAY.INTL", "=WORKDAY.INTL(DATE(2024,1,8),-1.5,\"0000011\")", 2024, 1, 5)]
    [InlineData("WORKDAY.INTL with zero truncated offset", "=WORKDAY.INTL(DATE(2024,1,8),-0.5,\"0000011\")", 2024, 1, 8)]
    public void NegativeFractionalOffsets_TruncateTowardZero(
        string scenario, string formula, int year, int month, int day)
    {
        var result = _eval.Evaluate(formula, new Sheet(SheetId.New(), "S"));
        var expected = DateTimeValue.FromDateTime(new DateTime(year, month, day));

        result.Should().BeOfType<NumberValue>()
            .Which.Value.Should().Be(expected.Value, because: scenario);
    }

    [Theory]
    [InlineData("=WORKDAY(DATE(2024,1,8),1.5)", 2024, 1, 9)]
    [InlineData("=WORKDAY.INTL(DATE(2024,1,8),1.5,\"0000011\")", 2024, 1, 9)]
    public void PositiveFractionalOffsets_KeepTheirExistingTruncationBehavior(
        string formula, int year, int month, int day)
    {
        var result = _eval.Evaluate(formula, new Sheet(SheetId.New(), "S"));
        var expected = DateTimeValue.FromDateTime(new DateTime(year, month, day));

        result.Should().BeOfType<NumberValue>().Which.Value.Should().Be(expected.Value);
    }
}
