using FreeX.Core.Commands;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Calc.Tests;

public sealed class DataValidationNumericPrecisionTests
{
    [Theory]
    [InlineData(10, true)]
    [InlineData(10.00000000000001, false)]
    [InlineData(1000000000.5, false)]
    [InlineData(1000000000.000001, false)]
    [InlineData(-1000000000.5, false)]
    public void WholeNumber_RejectsStoredFractionalParts(double value, bool valid)
    {
        var rule = new DataValidation
        {
            Type = DvType.WholeNumber,
            Operator = DvOperator.Between,
            Formula1 = "-10000000000",
            Formula2 = "10000000000"
        };
        Assert.Equal(valid, DataValidationService.Validate(rule, new NumberValue(value)) is null);
    }

    [Theory]
    [InlineData("10", 10.00000000000001, true)]
    [InlineData("10", 10.0000000000001, false)]
    [InlineData("1000000000", 1000000000.5, false)]
    [InlineData("1000000000", 1000000000.000001, true)]
    [InlineData("1000000000", 1000000000.00001, false)]
    [InlineData("0.3", 0.30000000000000004, true)]
    [InlineData("0", 1e-16, false)]
    [InlineData("0", 1e-20, false)]
    public void DecimalEquality_UsesExcelPrecisionWithoutAnAbsoluteFloor(string bound, double value, bool valid)
    {
        var rule = new DataValidation { Type = DvType.Decimal, Operator = DvOperator.Equal, Formula1 = bound };
        Assert.Equal(valid, DataValidationService.Validate(rule, new NumberValue(value)) is null);
        rule.Operator = DvOperator.NotEqual;
        Assert.Equal(!valid, DataValidationService.Validate(rule, new NumberValue(value)) is null);
    }

    [Theory]
    [InlineData(DvOperator.GreaterThan, true)]
    [InlineData(DvOperator.GreaterThanOrEqual, true)]
    [InlineData(DvOperator.LessThan, false)]
    [InlineData(DvOperator.LessThanOrEqual, false)]
    public void DecimalComparison_DoesNotCollapseDistinctBounds(DvOperator op, bool valid)
    {
        var rule = new DataValidation { Type = DvType.Decimal, Operator = op, Formula1 = "10" };
        Assert.Equal(valid, DataValidationService.Validate(rule, new NumberValue(10.000000001)) is null);
    }
}
