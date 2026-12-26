using FluentAssertions;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=TOROW(A1:E1)", false)]
    [InlineData("=TOCOL(A1:E1)", true)]
    public void ReshapeDefaultsToZeroForBlankCells(string formula, bool column)
    {
        var sheet = MakeSheet((1, 1, new NumberValue(1)), (1, 3, new TextValue("")),
            (1, 4, ErrorValue.NA), (1, 5, new NumberValue(2)));
        var result = _eval.Evaluate(formula, sheet).Should().BeOfType<RangeValue>().Subject;
        ScalarValue[] expected = [new NumberValue(1), new NumberValue(0), new TextValue(""), ErrorValue.NA, new NumberValue(2)];
        result.RowCount.Should().Be(column ? 5 : 1);
        result.ColCount.Should().Be(column ? 1 : 5);
        for (int i = 0; i < expected.Length; i++)
            result.Cells[column ? i : 0, column ? 0 : i].Should().Be(expected[i]);
    }

    [Theory]
    [InlineData("=TOROW(A1:E1,2)")]
    [InlineData("=TOCOL(A1:E1,2)")]
    public void IgnoringErrorsStillMaterializesBlanks(string formula)
    {
        var sheet = MakeSheet((1, 1, new NumberValue(1)), (1, 3, new TextValue("")),
            (1, 4, ErrorValue.NA), (1, 5, new NumberValue(2)));
        var result = _eval.Evaluate(formula, sheet).Should().BeOfType<RangeValue>().Subject;
        var values = result.Cells.Cast<ScalarValue>().ToArray();
        values.Should().Equal(new NumberValue(1), new NumberValue(0), new TextValue(""), new NumberValue(2));
    }
}
