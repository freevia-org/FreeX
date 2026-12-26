using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class EngineeringPlacesBoundaryTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=DEC2HEX(10,11)")]
    [InlineData("=DEC2BIN(10,11)")]
    [InlineData("=DEC2OCT(10,11)")]
    [InlineData("=BIN2HEX(\"101\",11)")]
    [InlineData("=HEX2BIN(\"A\",-0.5)")]
    [InlineData("=DEC2HEX(-1,0.5)")]
    [InlineData("=DEC2HEX(-1,11)")]
    [InlineData("=BIN2HEX(\"1111111111\",0)")]
    public void InvalidPlaces_ReturnsNumEvenForNegativeValues(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=DEC2HEX(10,10.99)", "000000000A")]
    [InlineData("=DEC2HEX(-1,1)", "FFFFFFFFFF")]
    [InlineData("=DEC2HEX(-1,10.9)", "FFFFFFFFFF")]
    [InlineData("=BIN2HEX(\"1111111111\",1)", "FFFFFFFFFF")]
    [InlineData("=DEC2BIN(10,10)", "0000001010")]
    public void ValidPlaces_PadPositiveOrKeepNegativeWidth(string formula, string expected)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(new TextValue(expected));
    }

    private static Sheet MakeSheet() => new Sheet(SheetId.New(), "S");
}
