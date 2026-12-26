using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class AddressSheetQualifierTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Data");

    [Theory]
    [InlineData("R", "'R'!$A$1")]
    [InlineData("c", "'c'!$A$1")]
    [InlineData("RC", "'RC'!$A$1")]
    [InlineData("A1", "'A1'!$A$1")]
    [InlineData("XFE1", "XFE1!$A$1")]
    [InlineData("[Book]A1", "[Book]A1!$A$1")]
    [InlineData("[Book]R1C1", "[Book]R1C1!$A$1")]
    [InlineData("[Book]TRUE", "[Book]TRUE!$A$1")]
    [InlineData("[Book]", "[Book]!$A$1")]
    [InlineData("[Book One]Sheet1", "'[Book One]Sheet1'!$A$1")]
    [InlineData("[Book]1abc", "'[Book]1abc'!$A$1")]
    [InlineData("[Book].abc", "'[Book].abc'!$A$1")]
    [InlineData("[Book]O'Brien", "'[Book]O''Brien'!$A$1")]
    [InlineData("[]Sheet", "'[]Sheet'!$A$1")]
    [InlineData("[1]A", "[1]A!$A$1")]
    [InlineData("[Book]école", "[Book]école!$A$1")]
    public void SheetQualifierMatchesExcel(string sheetName, string expected)
    {
        var formula = $"=ADDRESS(1,1,1,TRUE,\"{sheetName}\")";
        Assert.Equal(new TextValue(expected), _evaluator.Evaluate(formula, _sheet));
    }
}
