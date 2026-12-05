using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Excel treats a reference to a LET/LAMBDA name from inside that same lambda as an unresolved
/// name, including when the recursive call would be shallow. Named recursive LAMBDAs remain a
/// separate supported feature and are covered by RecursiveLambdaMachineTests.
/// </summary>
public sealed class R72_LambdaRecursionDepthTests
{
    private readonly FormulaEvaluator _evaluator = new();

    [Fact]
    public void ShallowLocalRecursiveLambda_ReturnsNameErrorLikeExcel()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");

        // Excel 16 returns #NAME? for this exact local self-reference even at depth 40.
        var result = _evaluator.Evaluate(
            "=LET(f, LAMBDA(n, IF(n=0,0,n+f(n-1))), f(40))",
            sheet, wb);

        result.Should().Be(ErrorValue.Name);
    }

    [Fact]
    public void DeepLocalRecursiveLambda_ReturnsNameErrorLikeExcel()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");

        // Excel 16 returns #NAME? here too; the error is the unresolved self-reference, not a
        // recursion-depth limit.
        var result = _evaluator.Evaluate(
            "=LET(f, LAMBDA(n, IF(n=0,0,n+f(n-1))), f(150))",
            sheet, wb);

        result.Should().Be(ErrorValue.Name);
    }

    [Fact]
    public void InfiniteLocalRecursiveLambda_ReturnsNameErrorLikeExcel()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");

        // A local LET lambda cannot bind its own name in Excel, so the self-reference fails before
        // recursion begins. Named infinite recursion safety is tested separately.
        var result = _evaluator.Evaluate(
            "=LET(f, LAMBDA(n, f(n)), f(1))",
            sheet, wb);

        result.Should().Be(ErrorValue.Name);
    }

    [Fact]
    public void NonRecursive_DeepArithmeticFormula_StillEvaluatesNormally()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");

        // Sibling no-regression check: an ordinary (non-recursive) formula is unaffected.
        var result = _evaluator.Evaluate("=1+2*3-4/2+5", sheet, wb);

        result.Should().Be(new NumberValue(1 + 2 * 3 - 4 / 2d + 5));
    }
}
