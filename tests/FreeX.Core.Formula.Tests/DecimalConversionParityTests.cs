using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class DecimalConversionParityTests
{
    [Theory]
    [InlineData("=DECIMAL(\"\",10)", 0)]
    [InlineData("=DECIMAL(\"  10\",2)", 2)]
    [InlineData("=DECIMAL(\" 0xF\",16)", 15)]
    [InlineData("=DECIMAL(\"0x10\",36)", 42804)]
    [InlineData("=DECIMAL(\"20000000000000\",16)", 9007199254740992d)]
    [InlineData("=DECIMAL(REPT(\"1\",40),2)", 1099511627775d)]
    [InlineData("=DECIMAL(TRUE,36)", 1389110)]
    public void Decimal_MatchesExcelNumericConversion(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook)
            .Should().BeOfType<NumberValue>().Which.Value.Should().Be(expected);
    }

    [Theory]
    [InlineData("=DECIMAL(\"10 \",2)", "#NUM!")]
    [InlineData("=DECIMAL(\"0x10\",10)", "#NUM!")]
    [InlineData("=DECIMAL(REPT(\"0\",256),2)", "#VALUE!")]
    [InlineData("=DECIMAL(REPT(\"0\",256),NA())", "#VALUE!")]
    [InlineData("=DECIMAL(REPT(\"Z\",200),36)", "#NUM!")]
    public void Decimal_ReportsExcelErrors(string formula, string expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new ErrorValue(expected));
    }
}
