using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class DateFunctionTextParityTests
{
    [Theory]
    [InlineData("=DAYS(\"2021-01-01\",\"2020-01-01\")", 366)]
    [InlineData("=DAYS(\"46000\",\"45000\")", 1000)]
    [InlineData("=DAYS360(\"2020-01-01\",\"2021-01-01\")", 360)]
    [InlineData("=DAYS360(\"45000\",\"46000\",TRUE)", 984)]
    [InlineData("=YEARFRAC(\"2020-01-01\",\"2021-01-01\",1)", 1)]
    [InlineData("=YEARFRAC(\"45000\",\"46000\",3)", 1000.0 / 365)]
    public void TextDatesAreCoerced(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=DAYS(A2,A1)", 366)]
    [InlineData("=DAYS360(A1,A2)", 360)]
    [InlineData("=YEARFRAC(A1,A2,1)", 1)]
    public void TextDatesFromCellsAreCoerced(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("2020-01-01"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("2021-01-01"));
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=DAYS(\"bad\",1)")]
    [InlineData("=DAYS(\"\",1)")]
    [InlineData("=DAYS360(\"bad\",1)")]
    [InlineData("=DAYS360(\"\",1)")]
    [InlineData("=YEARFRAC(\"bad\",1,1)")]
    [InlineData("=YEARFRAC(\"\",1,1)")]
    public void InvalidDateTextReturnsValueError(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=DAYS(1,\"1904-01-01\")", 1)]
    [InlineData("=DAYS360(\"1904-01-01\",\"1904-02-01\")", 30)]
    [InlineData("=YEARFRAC(\"1904-01-01\",1,3)", 1.0 / 365)]
    public void TextDatesUseTheWorkbookDateSystem(string formula, double expected)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }
}
