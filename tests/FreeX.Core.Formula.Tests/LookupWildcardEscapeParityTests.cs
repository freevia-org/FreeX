using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class LookupWildcardEscapeParityTests
{
    private readonly FormulaEvaluator _evaluator = new();

    private static Sheet MakeSheet()
    {
        var sheet = new Sheet(SheetId.New(), "S");
        void Set(uint row, uint col, string text) =>
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue(text));

        Set(1, 1, "a");
        Set(2, 1, "~a");
        Set(3, 1, "*");
        Set(4, 1, "~*");
        Set(5, 1, "a\n");
        Set(6, 1, "");
        return sheet;
    }

    // Checked against desktop Excel 16.0. The tilde quotes any next character,
    // and a final unpaired tilde contributes no character to the pattern.
    [Theory]
    [InlineData("=XMATCH(\"~a\",A1:A6,2)", 1)]
    [InlineData("=XMATCH(\"~a\",IF(TRUE,A1:A6),2)", 1)]
    [InlineData("=MATCH(\"~a\",A1:A6,0)", 1)]
    [InlineData("=XLOOKUP(\"~a\",A1:A6,ROW(A1:A6),\"NF\",2)", 1)]
    [InlineData("=XLOOKUP(\"~a\",A1:A6,ROW(A1:A6),\"NF\",0)", 2)]
    [InlineData("=XMATCH(\"~*\",A1:A6,2)", 3)]
    [InlineData("=XMATCH(\"a~\",A1:A6,2)", 1)]
    [InlineData("=COUNTIF(A1:A6,\"~a\")", 1)]
    [InlineData("=SEARCH(\"~\",A1)", 1)]
    [InlineData("=SEARCH(\"~a\",A2)", 2)]
    public void WildcardEscapesMatchExcel(string formula, double expected) =>
        _evaluator.Evaluate(formula, MakeSheet()).Should().Be(new NumberValue(expected));

    [Fact]
    public void WildcardMatchRequiresTheEntireCellIncludingFinalNewline()
    {
        _evaluator.Evaluate("=XMATCH(\"a\",A5:A5,2)", MakeSheet()).Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void FinalTildeMatchesEmptyText()
    {
        var sheet = MakeSheet();
        _evaluator.Evaluate("=XMATCH(\"~\",A6:A6,2)", sheet).Should().Be(new NumberValue(1));
    }
}
