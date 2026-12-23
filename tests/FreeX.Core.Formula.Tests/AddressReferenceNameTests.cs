using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class AddressReferenceNameTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Data");

    [Theory]
    [InlineData("R0C0", "R0C0!$A$1")]
    [InlineData("R0C1", "R0C1!$A$1")]
    [InlineData("R1048577C1", "R1048577C1!$A$1")]
    [InlineData("RC0", "RC0!$A$1")]
    [InlineData("R1C0", "'R1C0'!$A$1")]
    [InlineData("R1048576C0", "'R1048576C0'!$A$1")]
    [InlineData("R01C01", "'R01C01'!$A$1")]
    [InlineData("RC1", "'RC1'!$A$1")]
    [InlineData("R1foo", "'R1foo'!$A$1")]
    [InlineData("C1foo", "'C1foo'!$A$1")]
    [InlineData("RC1foo", "'RC1foo'!$A$1")]
    [InlineData("R1Cfoo", "'R1Cfoo'!$A$1")]
    [InlineData("R0foo", "R0foo!$A$1")]
    [InlineData("C16385foo", "C16385foo!$A$1")]
    [InlineData("R1.abc", "R1.abc!$A$1")]
    [InlineData("A1.B2", "'A1.B2'!$A$1")]
    [InlineData("R1.C1", "'R1.C1'!$A$1")]
    [InlineData("A1..B2", "'A1..B2'!$A$1")]
    [InlineData("R1.C0", "R1.C0!$A$1")]
    public void ReferenceLikeSheetNamesMatchExcel(string name, string expected)
    {
        var formula = $"=ADDRESS(1,1,1,TRUE,\"{name}\")";
        Assert.Equal(new TextValue(expected), _evaluator.Evaluate(formula, _sheet));
    }
}
