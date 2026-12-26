using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class DatedifDateTextParityTests
{
    [Theory]
    [InlineData("=DATEDIF(\"1/1/2020\",\"1/1/2021\",\"Y\")", 1)]
    [InlineData("=DATEDIF(\"2020-01-01\",\"2021-01-01\",\"D\")", 366)]
    [InlineData("=DATEDIF(\"45000\",\"46000\",\"D\")", 1000)]
    [InlineData("=DATEDIF(\"2020-01-01\",DATE(2020,1,3),\"D\")", 2)]
    [InlineData("=DATEDIF(DATE(2020,1,1),\"2020-01-03\",\"D\")", 2)]
    public void DateTextIsCoercedBeforeCalculating(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void TextFromCellsAndInvalidDatesFollowExcelCoercion()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("2020-01-01"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("2020-01-03"));
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate("=DATEDIF(A1,A2,\"D\")", sheet, workbook).Should().Be(new NumberValue(2));
        evaluator.Evaluate("=DATEDIF(A2,A1,\"D\")", sheet, workbook).Should().Be(ErrorValue.Num);
        evaluator.Evaluate("=DATEDIF(\"bad\",A2,\"D\")", sheet, workbook).Should().Be(ErrorValue.Value);
        evaluator.Evaluate("=DATEDIF(A1,\"\",\"D\")", sheet, workbook).Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void DateTextUsesTheWorkbookDateSystem()
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate("=DATEVALUE(\"1904-01-01\")", sheet, workbook).Should().Be(new NumberValue(0));
        evaluator.Evaluate("=DATEDIF(0,0,\"D\")", sheet, workbook).Should().Be(new NumberValue(0));
        evaluator.Evaluate("=DATEDIF(\"1904-01-01\",0,\"D\")", sheet, workbook).Should().Be(new NumberValue(0));
        evaluator.Evaluate("=DATEDIF(\"2020-01-01\",\"2021-01-01\",\"D\")", sheet, workbook).Should().Be(new NumberValue(366));
    }
}
