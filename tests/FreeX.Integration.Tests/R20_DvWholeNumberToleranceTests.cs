using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Integration.Tests;

public class R20_dv_wholenumber_epsilon_Tests
{
    [Fact]
    public void WholeNumberDv_RawFractionalResult_IsRejected()
    {
        double noisyOne = 0.1;
        for (var i = 0; i < 9; i++) noisyOne += 0.1;
        noisyOne.Should().NotBe(1.0);
        DataValidationService.Validate(new DataValidation { Type = DvType.WholeNumber }, new NumberValue(noisyOne))
            .Should().NotBeNull("Excel rejects the stored fractional value for whole-number validation");
    }

    [Fact]
    public void WholeNumberDv_EvaluatedNoiseProneFormula_IsRejected()
    {
        var sheet = new Sheet(SheetId.New(), "S");
        var result = new FormulaEvaluator().Evaluate("=0.1+0.1+0.1+0.1+0.1+0.1+0.1+0.1+0.1+0.1", sheet);
        result.Should().BeOfType<NumberValue>();
        ((NumberValue)result).Value.Should().Be(0.9999999999999999);
        DataValidationService.Validate(new DataValidation { Type = DvType.WholeNumber }, result)
            .Should().NotBeNull();
    }

    [Theory]
    [InlineData(5.5, false)]
    [InlineData(5.0, true)]
    public void WholeNumberDv_RequiresAnInteger(double value, bool valid) =>
        (DataValidationService.Validate(new DataValidation { Type = DvType.WholeNumber }, new NumberValue(value)) is null)
            .Should().Be(valid);
}
