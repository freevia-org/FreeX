using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class SumDirectArgumentErrorPrecedenceTests
{
    [Fact]
    public void Sum_ValidatesDirectArgumentsBeforeErrorsHeldInArraysOrReferences()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), ErrorValue.NA);
        var evaluator = new FormulaEvaluator();

        // Excel 16.0.20527.20088: SUM({1,#REF!},"a") and SUM(A1:A2,"a")
        // return #VALUE!, while held errors retain their order without a direct error.
        evaluator.Evaluate("=SUM({1,#REF!},\"a\")", sheet, workbook).Should().Be(ErrorValue.Value);
        evaluator.Evaluate("=SUM(A1:A2,\"a\")", sheet, workbook).Should().Be(ErrorValue.Value);
        evaluator.Evaluate("=SUM(A1:A2,{1,#REF!})", sheet, workbook).Should().Be(ErrorValue.NA);
        evaluator.Evaluate("=SUM(A1,NA(),\"a\")", sheet, workbook).Should().Be(ErrorValue.NA);
        evaluator.Evaluate("=SUM(A1,\"a\",NA())", sheet, workbook).Should().Be(ErrorValue.Value);
        evaluator.Evaluate("=SUM({1,TRUE,\"2\"},TRUE,\"2\")", sheet, workbook).Should().Be(new NumberValue(4));
    }
}
