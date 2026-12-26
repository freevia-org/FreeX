using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class RankReferenceArgumentTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Data");

    public RankReferenceArgumentTests()
    {
        double[] values = [10, 20, 20, 30];
        for (var i = 0; i < values.Length; i++)
            _sheet.SetCell(new CellAddress(_sheet.Id, (uint)i + 1, 1), new NumberValue(values[i]));
    }

    [Theory]
    [InlineData("=RANK(20,20)")]
    [InlineData("=RANK.EQ(20,\"20\")")]
    [InlineData("=RANK.AVG(20,TRUE)")]
    [InlineData("=RANK(20,10+10)")]
    [InlineData("=RANK.EQ(20,{10,20,20,30})")]
    [InlineData("=RANK.AVG(20,A1:A4+0)")]
    public void RefRequiresWorksheetReference(string formula) =>
        Assert.Equal(ErrorValue.Value, _evaluator.Evaluate(formula, _sheet));

    [Theory]
    [InlineData("=RANK(20,A2)", 1)]
    [InlineData("=RANK.EQ(20,A1:A4)", 2)]
    [InlineData("=RANK.AVG(20,A1:A4)", 2.5)]
    [InlineData("=RANK(20,INDEX(A1:A4,2))", 1)]
    [InlineData("=RANK(20,IF(TRUE,A1:A4))", 2)]
    [InlineData("=RANK(20,CHOOSE(1,A1:A4))", 2)]
    [InlineData("=RANK(20,OFFSET(A1,0,0,4,1))", 2)]
    [InlineData("=RANK(20,INDIRECT(\"A1:A4\"))", 2)]
    public void WorksheetReferencesRetainTheirValues(string formula, double expected) =>
        Assert.Equal(new NumberValue(expected), _evaluator.Evaluate(formula, _sheet));
}