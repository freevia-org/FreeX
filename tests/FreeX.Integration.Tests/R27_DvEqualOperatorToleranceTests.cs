using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Integration.Tests;

public class R27_DvEqualOperatorToleranceTests
{
    [Fact]
    public void WholeNumberDv_RejectsStoredFractionalResult()
    {
        double value = 0.1;
        for (var i = 0; i < 9; i++) value += 0.1;
        value.Should().NotBe(1.0);
        foreach (var op in new[] { DvOperator.Equal, DvOperator.NotEqual })
        {
            var rule = new DataValidation { Type = DvType.WholeNumber, Operator = op, Formula1 = "1" };
            DataValidationService.Validate(rule, new NumberValue(value)).Should().NotBeNull();
        }
    }

    [Fact]
    public void DecimalDv_Equal_AcceptsOrdinaryFloatingPointNoise()
    {
        var value = 0.1 + 0.2;
        value.Should().NotBe(0.3);
        var rule = new DataValidation { Type = DvType.Decimal, Operator = DvOperator.Equal, Formula1 = "0.3" };
        DataValidationService.Validate(rule, new NumberValue(value)).Should().BeNull();
    }

    [Fact]
    public void DecimalAddition_EvaluatedValuePassesValidation()
    {
        var sheet = new Sheet(SheetId.New(), "S");
        var result = new FormulaEvaluator().Evaluate("=0.1+0.2", sheet);
        var rule = new DataValidation { Type = DvType.Decimal, Operator = DvOperator.Equal, Formula1 = "0.3" };
        DataValidationService.Validate(rule, result).Should().BeNull();
    }

    [Fact]
    public void WholeNumberDv_Equal_RejectsDifferentInteger()
    {
        var rule = new DataValidation { Type = DvType.WholeNumber, Operator = DvOperator.Equal, Formula1 = "1" };
        DataValidationService.Validate(rule, new NumberValue(2)).Should().NotBeNull();
    }
}
