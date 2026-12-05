using FreeX.Core.Formula;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class LetLambdaClosureCaptureTests
{
    private readonly FormulaEvaluator _evaluator = new();

    [Fact]
    public void LambdaDefinedBeforeLaterLetBinding_CannotResolveThatBinding()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");

        var result = _evaluator.Evaluate(
            "=LET(f,LAMBDA(x,g(x)),g,LAMBDA(x,x+1),f(5))",
            sheet,
            workbook);

        Assert.Equal(ErrorValue.Name, result);
    }

    [Fact]
    public void NestedLambdaClosure_DoesNotSeeLaterOuterLetBinding()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");

        // The inner closure must snapshot both its own LET scope and the outer scope. If it
        // retains the outer scope's live dictionary, it incorrectly sees a after that pair is
        // evaluated and returns 6 instead of Excel's #NAME?.
        var result = _evaluator.Evaluate(
            "=LET(g,LET(b,2,LAMBDA(x,a+b+x)),a,1,g(3))",
            sheet,
            workbook);

        Assert.Equal(ErrorValue.Name, result);
    }

    [Fact]
    public void NestedLambdaClosure_PreservesBindingsAlreadyDefinedInOuterAndInnerLets()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");

        var result = _evaluator.Evaluate(
            "=LET(a,1,g,LET(b,2,LAMBDA(x,a+b+x)),LET(a,9,g(3)))",
            sheet,
            workbook);

        Assert.Equal(new NumberValue(6), result);
    }
}
