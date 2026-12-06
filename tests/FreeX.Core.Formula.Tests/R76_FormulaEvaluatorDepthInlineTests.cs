using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;
using Xunit;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// R76 inlines the per-call evaluation-depth reset into each public evaluation entry point. The
/// later Excel LET/LAMBDA parity correction means local self-references now return #NAME? before
/// recursion; these tests keep that error from affecting a subsequent evaluation on the same thread.
/// Named recursive LAMBDA safety is covered by RecursiveLambdaMachineTests.
/// </summary>
public sealed class R76_FormulaEvaluatorDepthInlineTests
{
    private readonly FormulaEvaluator _eval = new();

    [Fact]
    public void Evaluate_StringOverload_NormalFormula_StillComputesCorrectly()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));

        _eval.Evaluate("=A1*2+1", sheet, wb).Should().Be(new NumberValue(21));
    }

    [Fact]
    public void Evaluate_StringOverload_LocalLetSelfReference_ReturnsNameError()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");

        // Excel does not bind this local self-reference; it must fail with #NAME? without
        // entering recursive evaluation.
        var result = _eval.Evaluate("=LET(f, LAMBDA(n, IF(n=0,0,n+f(n-1))), f(150))", sheet, wb);

        result.Should().Be(ErrorValue.Name);
    }

    [Fact]
    public void Evaluate_AstOverload_NormalFormula_StillComputesCorrectly()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");
        var ast = FormulaEvaluator.ParseFormula("=3+4*2");

        _eval.Evaluate(ast, sheet, wb).Should().Be(new NumberValue(11));
    }

    [Fact]
    public void EvaluateSpilling_BareRange_StillSpillsWholeRange()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(2));
        var ast = FormulaEvaluator.ParseFormula("=A1:A2");

        var result = _eval.EvaluateSpilling(ast, sheet, wb);

        var rv = result.Should().BeOfType<RangeValue>().Subject;
        rv.RowCount.Should().Be(2);
        rv.Cells[0, 0].Should().Be(new NumberValue(1));
        rv.Cells[1, 0].Should().Be(new NumberValue(2));
    }

    [Fact]
    public void Evaluate_SecondCallOnSameThread_DepthCounterResetsCorrectly()
    {
        // Sibling no-regression: since _evalDepth is now reset inline at the top of every
        // Evaluate() call (rather than inside a closure handed to a helper), a formula that
        // previously tripped the depth guard must not leave stale state that affects the
        // NEXT, unrelated, shallow evaluation on the same thread.
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");

        var unresolved = _eval.Evaluate("=LET(f, LAMBDA(n, IF(n=0,0,n+f(n-1))), f(150))", sheet, wb);
        unresolved.Should().Be(ErrorValue.Name);

        var shallow = _eval.Evaluate("=1+1", sheet, wb);
        shallow.Should().Be(new NumberValue(2));
    }
}
