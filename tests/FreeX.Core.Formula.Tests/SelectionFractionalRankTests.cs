using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class SelectionFractionalRankTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Data");

    public SelectionFractionalRankTests()
    {
        for (uint row = 1; row <= 3; row++)
            _sheet.SetCell(new CellAddress(_sheet.Id, row, 1), new NumberValue(row * 10));
    }

    [Theory]
    [InlineData("LARGE", "1.1", 20)]
    [InlineData("LARGE", "1.9", 20)]
    [InlineData("LARGE", "2.9", 10)]
    [InlineData("SMALL", "1.1", 10)]
    [InlineData("SMALL", "1.9", 10)]
    [InlineData("SMALL", "2.9", 20)]
    public void FractionalRanksMatchExcelInAllEvaluationPaths(string function, string rank, double expected)
    {
        foreach (var values in new[] { "A1:A3", "{10,20,30}" })
        {
            var formula = $"{function}({values},{rank})";
            Assert.Equal(new NumberValue(expected), _evaluator.Evaluate("=" + formula, _sheet));
            Assert.Equal(new NumberValue(expected + 1), _evaluator.Evaluate("=1+" + formula, _sheet));
        }
    }

    [Theory]
    [InlineData("LARGE", "0.9")]
    [InlineData("LARGE", "3.1")]
    [InlineData("LARGE", "1E20")]
    [InlineData("SMALL", "0.9")]
    [InlineData("SMALL", "3.1")]
    [InlineData("SMALL", "1E20")]
    public void InvalidRanksReturnNum(string function, string rank)
    {
        foreach (var values in new[] { "A1:A3", "{10,20,30}" })
        {
            var formula = $"{function}({values},{rank})";
            Assert.Equal(ErrorValue.Num, _evaluator.Evaluate("=" + formula, _sheet));
            Assert.Equal(ErrorValue.Num, _evaluator.Evaluate("=1+" + formula, _sheet));
        }
    }
}
