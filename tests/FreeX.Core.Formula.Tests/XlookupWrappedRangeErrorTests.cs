using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class XlookupWrappedRangeErrorTests
{
    private static Sheet MakeSheet()
    {
        var sheet = new Sheet(SheetId.New(), "S");
        void Set(uint row, uint col, ScalarValue value) => sheet.SetCell(new CellAddress(sheet.Id, row, col), value);
        Set(1, 1, ErrorValue.DivByZero);
        Set(2, 1, new TextValue("Beta"));
        Set(3, 1, ErrorValue.NA);
        Set(1, 2, new NumberValue(10));
        Set(2, 2, new NumberValue(20));
        Set(3, 2, new NumberValue(30));
        Set(2, 3, new NumberValue(200));
        return sheet;
    }

    [Theory]
    [InlineData("=XLOOKUP(\"Beta\",IF(TRUE,A1:A3),B1:B3)")]
    [InlineData("=XLOOKUP(\"Beta\",IF(TRUE,A1:A3),B1:B3,,0,-1)")]
    [InlineData("=XLOOKUP(\"B*\",IF(TRUE,A1:A3),B1:B3,,2,1)")]
    [InlineData("=XLOOKUP(\"B*\",IF(TRUE,A1:A3),B1:B3,,2,-1)")]
    [InlineData("=XLOOKUP(\"B*\",IF(TRUE,A1:A3),B1:B3,,2,2)")]
    public void ExactAndWildcardSearchSkipErrorsInWrappedLookupArrays(string formula)
    {
        // Excel's exact lookup skips error cells in the lookup vector. Wrapping the vector
        // exercises the general path instead of the direct-range optimization.
        new FormulaEvaluator().Evaluate(formula, MakeSheet()).Should().Be(new NumberValue(20));
    }

    [Fact]
    public void ExactSearchSkipsErrorsWhenReturningMultipleColumns()
    {
        var result = new FormulaEvaluator().Evaluate("=XLOOKUP(\"Beta\",A1:A3,B1:C3)", MakeSheet())
            .Should().BeOfType<RangeValue>().Subject;
        result.At(1, 1).Should().Be(new NumberValue(20));
        result.At(1, 2).Should().Be(new NumberValue(200));
    }

    [Fact]
    public void MissingExactAndApproximateMatchesUseFallbackWhenOnlyErrorsOrLargerValuesExist()
    {
        var evaluator = new FormulaEvaluator();
        var sheet = MakeSheet();
        evaluator.Evaluate("=XLOOKUP(\"missing\",IF(TRUE,A1:A3),B1:B3,\"fallback\")", sheet)
            .Should().Be(new TextValue("fallback"));
        evaluator.Evaluate("=XLOOKUP(5,IF(TRUE,A1:A3),B1:B3,\"fallback\",-1)", sheet)
            .Should().Be(new TextValue("fallback"));
    }
}
