using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class NumbervalueDateSystemTests
{
    [Theory]
    [InlineData(false, "=NUMBERVALUE(\"1/1/2020\")", 43831)]
    [InlineData(true, "=NUMBERVALUE(\"1/1/2020\")", 42369)]
    [InlineData(false, "=NUMBERVALUE(\"1/1/2020\",\",\",\".\")", 43831)]
    [InlineData(true, "=NUMBERVALUE(\"1/1/2020\",\",\",\".\")", 42369)]
    [InlineData(true, "=NUMBERVALUE(\"1/1/1904\")", 0)]
    [InlineData(false, "=NUMBERVALUE(\"2/29/1900\")", 60)]
    [InlineData(true, "=NUMBERVALUE(\"12:30\",\"x\",\"y\")", 0.5208333333333334)]
    [InlineData(true, "=NUMBERVALUE(\"1/1/2020\",\".\",\"/\")", 112020)]
    [InlineData(true, "=NUMBERVALUE(\"1/2\",\"/\",\",\")", 1.2)]
    public void DateAndNumericTextFollowExcel(bool uses1904, string formula, double expected)
    {
        var workbook = new Workbook { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("S");
        var result = new FormulaEvaluator().Evaluate(formula, sheet, workbook);
        Assert.Equal(expected, Assert.IsType<NumberValue>(result).Value, 12);
    }

    [Theory]
    [InlineData("=NUMBERVALUE(\"1/1/1903\")")]
    [InlineData("=NUMBERVALUE(\"2/29/1900\")")]
    [InlineData("=NUMBERVALUE(\"1/1/2020\",\"/\",\",\")")]
    [InlineData("=NUMBERVALUE(\"1.1.2020\",\"x\",\"y\")")]
    public void InvalidDateOrSeparatorTextReturnsValueError(string formula)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        Assert.Equal(ErrorValue.Value, new FormulaEvaluator().Evaluate(formula, sheet, workbook));
    }

    [Fact]
    public void RangeCoercionUsesWorkbookDateSystem()
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("1/1/2020"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("1/2/2020"));
        var result = new FormulaEvaluator().Evaluate("=SUM(NUMBERVALUE(A1:A2))", sheet, workbook);
        Assert.Equal(84739, Assert.IsType<NumberValue>(result).Value);
    }
}
