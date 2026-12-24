using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class RankLogicalOrderTests
{
    [Theory]
    [InlineData("=RANK(1,A1:A3,\"TRUE\")", 1)]
    [InlineData("=RANK(1,A1:A3,\"FALSE\")", 3)]
    [InlineData("=RANK(1,A1:A3,0.1)", 1)]
    [InlineData("=RANK.AVG(2,A1:A3,\"FALSE\")", 1.5)]
    [InlineData("=RANK.EQ(2,A1:A3,\"true\")", 2)]
    public void LogicalOrder_MatchesExcel(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new NumberValue(1)));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Cell.FromValue(new NumberValue(2)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), Cell.FromValue(new NumberValue(2)));
        new FormulaEvaluator().Evaluate(formula, sheet, workbook)
            .Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(expected, 1e-12);
    }

    [Theory]
    [InlineData("=RANK(1,A1:A3,\"0\")")]
    [InlineData("=RANK.EQ(1,A1:A3,\"1\")")]
    [InlineData("=RANK.AVG(1,A1:A3,\"\")")]
    [InlineData("=RANK.AVG(1,A1:A3,\" TRUE\")")]
    public void OrderTextMustBeLogical(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new NumberValue(1)));
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Value);
    }
}
