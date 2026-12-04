using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// Regression test for R32-commands-datavalidation-enforce-3: DataValidationService's
/// Between/NotBetween/GreaterThan/LessThan/GreaterOrEqual/LessOrEqual bound comparisons used raw,
/// untolerant double comparisons, while the WholeNumber "is this an integer" pre-check
/// (IsEffectivelyWholeNumber) already tolerates ordinary floating-point noise (e.g. a formula
/// result of 10.000000000000002 is accepted as "effectively" 10). That mismatch meant a value
/// already accepted as effectively whole could still be rejected at the bound itself, because
/// 10.000000000000002 &lt;= 10 is false under a raw comparison. The fix routes these operators
/// through CompareTolerant, which shares IsEffectivelyEqual's tolerance, so an effectively-in-range
/// value passes while a genuinely out-of-range value is still rejected.
/// </summary>
public sealed class R32_DataValidationBoundToleranceTests
{
    // Excel compares a bound at 15 significant digits for every numeric rule, but its Whole number rule first
    // requires an exactly-integral value (measured with Range.Validation.Value), so the "effectively at the
    // bound" cases are expressed with Decimal rules.
    private static DataValidation MakeDecimalBetweenRule(string formula1, string formula2) => new()
    {
        Type = DvType.Decimal,
        Operator = DvOperator.Between,
        Formula1 = formula1,
        Formula2 = formula2,
    };

    private static DataValidation MakeWholeNumberBetweenRule(string formula1, string formula2) => new()
    {
        Type = DvType.WholeNumber,
        Operator = DvOperator.Between,
        Formula1 = formula1,
        Formula2 = formula2,
    };

    [Fact]
    public void Validate_DecimalBetween_AcceptsValueEffectivelyAtUpperBound()
    {
        var dv = MakeDecimalBetweenRule("1", "10");

        // 10.000000000000002 is "effectively" 10 (within IsEffectivelyWholeNumber's tolerance), so
        // it must not be rejected by a raw <= 10 comparison at the bound itself.
        DataValidationService.Validate(dv, new NumberValue(10.000000000000002))
            .Should().BeNull("10.000000000000002 is effectively the upper bound 10");
    }

    [Fact]
    public void Validate_WholeNumberBetween_RejectsGenuinelyOutOfRangeValue()
    {
        var dv = MakeWholeNumberBetweenRule("1", "10");

        // Sibling already-working case: a genuinely out-of-range value (11, nowhere near the
        // tolerance band around 10) must still be rejected.
        DataValidationService.Validate(dv, new NumberValue(11))
            .Should().NotBeNull("11 is genuinely above the upper bound 10");
    }

    [Fact]
    public void Validate_DecimalBetween_AcceptsValueEffectivelyAtLowerBound()
    {
        var dv = MakeDecimalBetweenRule("1", "10");

        // 0.9999999999999999 has 16 significant digits, so at Excel's 15 digits it is the bound 1 itself.
        DataValidationService.Validate(dv, new NumberValue(0.9999999999999999))
            .Should().BeNull("0.9999999999999999 is the lower bound 1 at 15 significant digits");

        // One digit fewer (0.999999999999999) is a genuinely different value to Excel.
        DataValidationService.Validate(dv, new NumberValue(0.999999999999999))
            .Should().NotBeNull("0.999999999999999 differs from 1 at the 15th digit");
    }

    [Fact]
    public void Validate_WholeNumberBetween_RejectsGenuinelyBelowLowerBound()
    {
        var dv = MakeWholeNumberBetweenRule("1", "10");

        DataValidationService.Validate(dv, new NumberValue(0))
            .Should().NotBeNull("0 is genuinely below the lower bound 1");
    }

    [Fact]
    public void Validate_DecimalGreaterThanOrEqual_AcceptsValueEffectivelyAtBound()
    {
        var dv = new DataValidation
        {
            Type = DvType.Decimal,
            Operator = DvOperator.GreaterThanOrEqual,
            Formula1 = "10",
        };

        DataValidationService.Validate(dv, new NumberValue(10.000000000000002))
            .Should().BeNull("10.000000000000002 is effectively >= 10");

        // Sibling already-working case.
        DataValidationService.Validate(dv, new NumberValue(9))
            .Should().NotBeNull("9 is genuinely below 10");
    }

    [Fact]
    public void Validate_WholeNumberLessThan_StillRejectsValueEffectivelyAtBound()
    {
        var dv = new DataValidation
        {
            Type = DvType.WholeNumber,
            Operator = DvOperator.LessThan,
            Formula1 = "10",
        };

        // A value effectively equal to the strict bound is not "less than" it.
        DataValidationService.Validate(dv, new NumberValue(10.000000000000002))
            .Should().NotBeNull("10.000000000000002 is effectively equal to 10, not less than it");

        // Sibling already-working case: genuinely below the bound still passes.
        DataValidationService.Validate(dv, new NumberValue(9))
            .Should().BeNull("9 is genuinely less than 10");
    }
}
