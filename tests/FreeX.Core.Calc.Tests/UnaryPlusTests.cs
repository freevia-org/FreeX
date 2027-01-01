using System.Globalization;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

// Excel's unary + gives its operand's value unchanged, but never a reference: N(+A1:A3) takes the
// three values one by one, and ISREF(+A1) is FALSE. FreeX's parser dropped the +. Every expected
// value was measured in Excel 365 with A1:A3 = 10, 20, 30 and B1 = "a".
public class UnaryPlusTests
{
    [Theory]
    [InlineData("SUM(N(+A1:A3))", "60")]
    [InlineData("ISREF(+A1)", "FALSE")]
    [InlineData("ISREF(+A1:A3)", "FALSE")]
    [InlineData("N(+A1:A3)", "10")]
    [InlineData("ROWS(+A1:A3)", "3")]
    [InlineData("TYPE(+A1:A3)", "64")]
    [InlineData("SUM(+A1:A3)", "60")]
    [InlineData("INDEX(+A1:A3,2)", "20")]
    [InlineData("+A1", "10")]
    [InlineData("-+A1", "-10")]
    [InlineData("+B1", "a")]
    [InlineData("TYPE(+\"5\")", "2")]
    [InlineData("+\"5\"+1", "6")]
    [InlineData("+TRUE", "TRUE")]
    [InlineData("IF(+A1>5,1,0)", "1")]
    [InlineData("SUMIF(+A1:A3,\">15\")", "#VALUE!")]
    public void UnaryPlus_GivesExcelsResult(string formula, string expected)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        for (uint row = 1; row <= 3; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), Cell.FromValue(new NumberValue(row * 10)));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), Cell.FromValue(new TextValue("a")));
        var cell = Cell.FromFormula(formula);
        cell.ArrayMode = FormulaArrayMode.Dynamic;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 8), cell);

        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

        Text(sheet.GetValue(new CellAddress(sheet.Id, 1, 8))).Should().Be(expected);
    }

    private static string Text(ScalarValue? value) =>
        value switch
        {
            BoolValue boolean => boolean.Value ? "TRUE" : "FALSE",
            NumberValue number => number.Value.ToString(CultureInfo.InvariantCulture),
            TextValue text => text.Value,
            ErrorValue error => error.Code,
            _ => "",
        };
}
