using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class RecursiveLambdaMachineTests
{
    private readonly FormulaEvaluator _evaluator = new();

    [Fact]
    public void NamedRecursiveLambda_ComputesExcelSupportedDepthWithoutRaisingAstLimit()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.NamedFormulas["RecursionSum"] = "LAMBDA(n,IF(n=0,0,n+RecursionSum(n-1)))";

        var result = _evaluator.Evaluate("=RecursionSum(150)", sheet, workbook);

        result.Should().Be(new NumberValue(150 * 151 / 2d));
    }

    [Theory]
    [InlineData(15, 610)]
    [InlineData(20, 6765)]
    public void NamedTreeRecursiveLambda_BeyondMachineStepBudget_StillComputes(int n, double expected)
    {
        // Fib(20) makes ~22,000 calls but is only 20 deep: past the machine's step budget, well
        // within what Excel (and the existing evaluator) compute.
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.NamedFormulas["Fib"] = "LAMBDA(n,IF(n<2,n,Fib(n-1)+Fib(n-2)))";

        var result = _evaluator.Evaluate($"=Fib({n})", sheet, workbook);

        result.Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void NamedRecursiveLambda_UsesLiteralCellValueAsRootArgument()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(150));
        workbook.NamedFormulas["RecursionSum"] = "LAMBDA(n,IF(n=0,0,n+RecursionSum(n-1)))";

        var result = _evaluator.Evaluate("=RecursionSum('Sheet1'!A1)", sheet, workbook);

        result.Should().Be(new NumberValue(150 * 151 / 2d));
    }

    [Fact]
    public void NamedRecursiveLambda_UsesLiteralCellValueFromBody()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(2));
        workbook.NamedFormulas["RecursionSum"] = "LAMBDA(n,IF(n=0,A1,n+RecursionSum(n-1)))";

        var result = _evaluator.Evaluate("=RecursionSum(150)", sheet, workbook);

        result.Should().Be(new NumberValue(150 * 151 / 2d + 2));
    }

    [Fact]
    public void NamedRecursiveLambda_DoesNotEvaluateUntakenIfBranch()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.NamedFormulas["Loop"] = "LAMBDA(n,IF(n=0,0,Loop(n)))";

        var result = _evaluator.Evaluate("=Loop(0)", sheet, workbook);

        result.Should().Be(new NumberValue(0));
    }

    [Fact]
    public void NamedRecursiveLambda_InfiniteSelfCallReturnsNumWithoutClrRecursion()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.NamedFormulas["Loop"] = "LAMBDA(n,IF(n=0,0,Loop(n)))";

        var result = _evaluator.Evaluate("=Loop(1)", sheet, workbook);

        result.Should().Be(ErrorValue.Num);
    }

    [Fact]
    public void UnsupportedNamedRecursiveLambdaBody_UsesExistingEvaluator()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.NamedFormulas["SumAbs"] = "LAMBDA(n,IF(n=0,0,ABS(n)+SumAbs(n-1)))";

        var result = _evaluator.Evaluate("=SumAbs(3)", sheet, workbook);

        result.Should().Be(new NumberValue(6));
    }

    [Fact]
    public void LambdaParameterShadowingItsName_DoesNotEnterSelfCallMachine()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.NamedFormulas["Shadow"] = "LAMBDA(Shadow,Shadow(1))";

        var result = _evaluator.Evaluate("=Shadow(7)", sheet, workbook);

        result.Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void FormulaBackedCellArgument_FallsBackToExistingEvaluator()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        var formulaCell = Cell.FromFormula("3");
        formulaCell.Value = new NumberValue(3);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), formulaCell);
        workbook.NamedFormulas["RecursionSum"] = "LAMBDA(n,IF(n=0,0,n+RecursionSum(n-1)))";

        var result = _evaluator.Evaluate("=RecursionSum(A1)", sheet, workbook);

        result.Should().Be(new NumberValue(6));
    }
}
