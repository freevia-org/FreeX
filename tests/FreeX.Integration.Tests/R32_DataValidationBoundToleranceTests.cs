using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

public sealed class R32_DataValidationBoundToleranceTests
{
    [Theory]
    [InlineData(0.999999999999999)]
    [InlineData(10.000000000000002)]
    [InlineData(0)]
    [InlineData(11)]
    public void WholeNumberBetween_RejectsFractionalOrOutOfRangeValues(double value)
    {
        var rule = new DataValidation { Type = DvType.WholeNumber, Operator = DvOperator.Between, Formula1 = "1", Formula2 = "10" };
        DataValidationService.Validate(rule, new NumberValue(value)).Should().NotBeNull();
    }

    [Theory]
    [InlineData(0.999999999999999)]
    [InlineData(10.000000000000002)]
    [InlineData(1)]
    [InlineData(10)]
    public void DecimalBetween_AcceptsValuesAtExcelPrecision(double value)
    {
        var rule = new DataValidation { Type = DvType.Decimal, Operator = DvOperator.Between, Formula1 = "1", Formula2 = "10" };
        DataValidationService.Validate(rule, new NumberValue(value)).Should().BeNull();
    }

    [Fact]
    public void DecimalStrictBound_RejectsEffectivelyEqualValue()
    {
        var rule = new DataValidation { Type = DvType.Decimal, Operator = DvOperator.LessThan, Formula1 = "10" };
        DataValidationService.Validate(rule, new NumberValue(10.000000000000002)).Should().NotBeNull();
        DataValidationService.Validate(rule, new NumberValue(9)).Should().BeNull();
    }
}
