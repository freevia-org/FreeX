using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class DescriptiveStatisticsCoercionTests
{
    [Theory]
    [InlineData("AVERAGEA")]
    [InlineData("MINA")]
    [InlineData("MAXA")]
    [InlineData("VARA")]
    [InlineData("VARPA")]
    [InlineData("STDEVA")]
    [InlineData("STDEVPA")]
    public void AStatistics_RejectDirectNonNumericTextButCountReferencedText(string function)
    {
        var (workbook, sheet) = CreateWorkbook();
        var evaluator = new FormulaEvaluator();
        foreach (var argument in new[] { "\"\"", "\"abc\"", "IF(TRUE,\"\",\"x\")", "IF(TRUE,\"abc\",\"x\")" })
            evaluator.Evaluate($"={function}(2,4,8,{argument})", sheet, workbook).Should().Be(ErrorValue.Value);

        var referenced = evaluator.Evaluate($"={function}(2,4,8,A7)", sheet, workbook);
        var zero = evaluator.Evaluate($"={function}(2,4,8,0)", sheet, workbook);
        referenced.Should().Be(zero);
    }

    [Theory]
    [InlineData("=DEVSQ(A1:A7)", 14.75)]
    [InlineData("=DEVSQ(A1,A2,A3,A5,A6,A7)", 8)]
    [InlineData("=DEVSQ(2,4,8,\"5\")", 18.75)]
    [InlineData("=DEVSQ(2,4,8,IF(TRUE,\"5\",\"x\"))", 18.75)]
    public void Devsq_SeparatesReferencedValuesFromDirectArguments(string formula, double expected)
    {
        var (workbook, sheet) = CreateWorkbook();
        new FormulaEvaluator().Evaluate(formula, sheet, workbook)
            .Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(expected, 1e-12);
    }

    [Theory]
    [InlineData("=DEVSQ(A5,A6,A7)")]
    [InlineData("=DEVSQ(2,4,8,IF(TRUE,\"abc\",\"x\"))")]
    public void Devsq_HandlesNonNumericReferencesAndDirectText(string formula)
    {
        var (workbook, sheet) = CreateWorkbook();
        var expected = formula.StartsWith("=DEVSQ(A", StringComparison.Ordinal) ? ErrorValue.Num : ErrorValue.Value;
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(expected);
    }

    [Theory]
    [InlineData("=SKEW(A1:A7)", 0.48156304844927)]
    [InlineData("=SKEW.P(A1:A7)", 0.278030555653963)]
    [InlineData("=KURT(A1:A7)", -1.69951163458776)]
    [InlineData("=SKEW(\"5\",2,4)", -0.935219529582824)]
    [InlineData("=SKEW.P(\"5\",2,4)", -0.381801774160606)]
    [InlineData("=KURT(\"5\",2,4,1)", -3.3)]
    [InlineData("=SKEW(TRUE,2,4)", 0.935219529582824)]
    [InlineData("=KURT(TRUE,2,4,1)", 1.5)]
    public void Statistics_UseDirectArgumentsAndIgnoreNonNumericCells(string formula, double expected)
    {
        var (workbook, sheet) = CreateWorkbook();
        var result = new FormulaEvaluator().Evaluate(formula, sheet, workbook);

        result.Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(expected, 1e-12);
    }

    [Theory]
    [InlineData("=SKEW(A5,A6,2,4)")]
    [InlineData("=SKEW.P(A5,A6,2,4)")]
    [InlineData("=KURT(A5,A6,2,4,1)")]
    public void Statistics_IgnoreLogicalAndTextSingleCellReferences(string formula)
    {
        var (workbook, sheet) = CreateWorkbook();
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.DivByZero);
    }

    [Theory]
    [InlineData("=SKEW(\"abc\",2,4,1)")]
    [InlineData("=SKEW.P(\"abc\",2,4,1)")]
    [InlineData("=KURT(\"abc\",2,4,1,3)")]
    public void Statistics_RejectDirectNonNumericText(string formula)
    {
        var (workbook, sheet) = CreateWorkbook();
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Value);
    }

    private static (Workbook Workbook, Sheet Sheet) CreateWorkbook()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        ScalarValue[] values = [
            new NumberValue(2), new NumberValue(4), new NumberValue(0), new NumberValue(-1),
            new BoolValue(true), new TextValue("5"), new TextValue("abc")
        ];
        for (var i = 0; i < values.Length; i++)
            sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 1, 1), Cell.FromValue(values[i]));
        return (workbook, sheet);
    }
}
