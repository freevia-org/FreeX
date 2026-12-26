using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public class LogicalTextCoercionTests
{
    private readonly FormulaEvaluator _evaluator = new();

    private ScalarValue Eval(string formula)
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");
        return _evaluator.Evaluate(formula, sheet, wb);
    }

    [Theory]
    [InlineData("=AND(\"0\",1)", true)]
    [InlineData("=AND(\"FALSE\",TRUE)", false)]
    [InlineData("=AND(\"true\",TRUE)", true)]
    [InlineData("=OR(\"FALSE\",0)", false)]
    [InlineData("=OR(\"TrUe\",0)", true)]
    [InlineData("=OR(\"1\",0)", false)]
    [InlineData("=XOR(\"1\",1)", true)]
    [InlineData("=XOR(\"TRUE\",1)", false)]
    [InlineData("=AND(TRUE,,TRUE)", false)]
    [InlineData("=OR(FALSE,)", false)]
    [InlineData("=XOR(TRUE,,TRUE)", false)]
    public void Logical_UsesLogicalTextAndIgnoresOtherText(string formula, bool expected) =>
        Eval(formula).Should().Be(new BoolValue(expected));

    [Theory]
    [InlineData("=AND(\"1\",\"1\")")]
    [InlineData("=OR(\"abc\")")]
    [InlineData("=XOR(\"1\")")]
    [InlineData("=NOT(\"1\")")]
    [InlineData("=NOT(\"0\")")]
    [InlineData("=NOT(\"abc\")")]
    public void Logical_WithoutUsableValueOrWithInvalidNotText_ReturnsValueError(string formula) =>
        Eval(formula).Should().Be(ErrorValue.Value);

    [Theory]
    [InlineData("=NOT(\"TRUE\")", false)]
    [InlineData("=NOT(\"false\")", true)]
    [InlineData("=NOT(TRUE)", false)]
    [InlineData("=NOT(FALSE)", true)]
    [InlineData("=NOT(1)", false)]
    [InlineData("=NOT(0)", true)]
    [InlineData("=NOT(A1)", true)]
    public void Not_LogicalValuesAndBlank(string formula, bool expected) =>
        Eval(formula).Should().Be(new BoolValue(expected));

    [Fact]
    public void ReferencedText_IsIgnoredByAggregatesAndValidatedByNot()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("0"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("TRUE"));
        _evaluator.Evaluate("=NOT(A1)", sheet, wb).Should().Be(ErrorValue.Value);
        _evaluator.Evaluate("=NOT(A2)", sheet, wb).Should().Be(new BoolValue(false));
        _evaluator.Evaluate("=AND(A1:A2,TRUE)", sheet, wb).Should().Be(new BoolValue(true));
        _evaluator.Evaluate("=OR(A1:A2,FALSE)", sheet, wb).Should().Be(new BoolValue(false));
        _evaluator.Evaluate("=XOR(A1:A2,TRUE)", sheet, wb).Should().Be(new BoolValue(true));
        _evaluator.Evaluate("=AND(A1:A2)", sheet, wb).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=AND(FALSE,NA())")]
    [InlineData("=OR(TRUE,NA())")]
    [InlineData("=XOR(\"abc\",NA())")]
    [InlineData("=NOT(NA())")]
    public void Logical_PropagatesErrors(string formula) => Eval(formula).Should().Be(ErrorValue.NA);
}
