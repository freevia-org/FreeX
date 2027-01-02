using System.Globalization;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

// The *IF(S) family takes a reference in its range arguments, and Excel accepts there a single
// cell that OFFSET, INDIRECT, INDEX, CHOOSE or IF selects: =SUMIF(OFFSET(A1,2,0),">25") is 30.
// FreeX gave #VALUE! for every one of these (a range of two or more cells already worked), so
// SUMPRODUCT(COUNTIF(OFFSET(A1,ROW(A1:A5)-1,0),...)) failed too. Every expected value was measured
// in Excel 365 with the same data: S1!A1:A5 = 10..50 with row 2 hidden, S1!B1:B5 = a,b,a,a,b,
// S1!D1:D2 = S2,S3, S2!A1:B3 = 1,50 / 7,150 / 9,5 and S3!A1:B3 = 6,1 / -2,2 / 8,300.
public class SingleCellReferenceRangeArgumentTests
{
    [Theory]
    [InlineData("SUMIF(OFFSET(A1,2,0),\">25\")", "30")]
    [InlineData("COUNTIF(OFFSET(A1,2,0),\">25\")", "1")]
    [InlineData("SUMIF(OFFSET(A1,2,0,1,1),\">25\")", "30")]
    [InlineData("SUMIF(INDIRECT(\"A3\"),\">25\")", "30")]
    [InlineData("COUNTIF(INDIRECT(\"A3\"),\">25\")", "1")]
    [InlineData("SUMIF(INDIRECT(\"S2!A3\"),\">5\",INDIRECT(\"S2!B3\"))", "5")]
    [InlineData("SUMIFS(OFFSET(A1,2,0),OFFSET(A1,2,0),\">25\")", "30")]
    [InlineData("COUNTIFS(INDIRECT(\"A3\"),\">25\")", "1")]
    [InlineData("COUNTIFS(OFFSET(A1,2,0),\">25\",OFFSET(B1,2,0),\"a\")", "1")]
    [InlineData("AVERAGEIF(OFFSET(A1,2,0),\">25\")", "30")]
    [InlineData("AVERAGEIFS(INDIRECT(\"A3\"),INDIRECT(\"A3\"),\">25\")", "30")]
    [InlineData("MAXIFS(OFFSET(A1,2,0),OFFSET(A1,2,0),\">25\")", "30")]
    [InlineData("MINIFS(INDIRECT(\"A3\"),INDIRECT(\"A3\"),\">25\")", "30")]
    [InlineData("SUMIF(INDEX(A1:A5,3),\">25\")", "30")]
    [InlineData("COUNTIF(INDEX(A1:A5,3),\">25\")", "1")]
    [InlineData("SUMIFS(INDEX(A1:A5,3),INDEX(A1:A5,3),\">25\")", "30")]
    [InlineData("SUMIF(CHOOSE(1,A3,A4),\">25\")", "30")]
    [InlineData("COUNTIF(CHOOSE(2,A3,A4),\">35\")", "1")]
    [InlineData("SUMIF(IF(TRUE,A3,A4),\">25\")", "30")]
    [InlineData("COUNTIF(IF(FALSE,A3,A4),\">35\")", "1")]
    [InlineData("SUMIF(OFFSET(A1,-1,0),\">0\")", "#REF!")]
    [InlineData("SUMIF(INDIRECT(\"nope\"),\">0\")", "#REF!")]
    [InlineData("COUNTIF(INDIRECT(\"S9!A1\"),\">0\")", "#REF!")]
    [InlineData("SUMIF(IF(TRUE,5,A1),\">0\")", "#VALUE!")]
    [InlineData("SUMIF(IF(A1>5,A3,A4),\">25\")", "30")]
    [InlineData("SUMIF(IF(FALSE,A3),\">0\")", "#VALUE!")]
    [InlineData("SUMIF(IF(\"x\",A3,A4),\">0\")", "#VALUE!")]
    [InlineData("COUNTIF(INDEX(A1:B5,3,2),\"a\")", "1")]
    [InlineData("SUMIF(INDEX(A1:B5,3,2),\"a\",INDEX(A1:A5,3))", "30")]
    [InlineData("SUMIF(B3,\"a\",OFFSET(A1,2,0))", "30")]
    [InlineData("SUMIF(OFFSET(B1,2,0),\"a\",OFFSET(A1,2,0))", "30")]
    [InlineData("COUNTIF(CHOOSE(3,A1,A2,A3),30)", "1")]
    [InlineData("COUNTIFS(OFFSET(A1,2,0),30,INDEX(B1:B5,3),\"a\")", "1")]
    [InlineData("AVERAGEIF(INDEX(A1:A5,4),\">0\",OFFSET(A1,0,0))", "10")]
    [InlineData("SUMIF(IF(TRUE,INDEX(A1:A5,3),A4),\">25\")", "30")]
    [InlineData("SUMIF(IF(TRUE,IF(FALSE,A1,A3),A4),\">25\")", "30")]
    public void ASingleCellReference_IsARange(string formula, string expected)
    {
        var (sheet, at) = Evaluate(formula);

        Text(sheet.GetValue(at(1, 8))).Should().Be(expected);
    }

    [Theory]
    // One cell for each item of an array, as OFFSET and INDIRECT give them.
    [InlineData("SUMPRODUCT(SUMIF(OFFSET(A1,{0;1;2},0),\">15\"))", "50")]
    [InlineData("SUMPRODUCT(COUNTIF(OFFSET(A1,{0;1;2},0),\">15\"))", "2")]
    [InlineData("SUMPRODUCT(SUMIF(INDIRECT({\"A1\";\"A2\";\"A3\"}),\">15\"))", "50")]
    [InlineData("SUMPRODUCT(SUMIFS(OFFSET(A1,{0;1;2},0),OFFSET(A1,{0;1;2},0),\">15\"))", "50")]
    [InlineData("SUMPRODUCT(COUNTIFS(OFFSET(A1,{0;1;2},0),\">15\"))", "2")]
    [InlineData("SUMPRODUCT(AVERAGEIF(OFFSET(A1,{1;2},0),\">15\"))", "50")]
    [InlineData("SUMPRODUCT(MAXIFS(INDIRECT({\"A2\";\"A3\"}),INDIRECT({\"A2\";\"A3\"}),\">15\"))", "50")]
    [InlineData("SUMPRODUCT(SUMIF(OFFSET(A1,ROW(A1:A5)-1,0),\">25\"))", "120")]
    [InlineData("SUMPRODUCT(COUNTIF(OFFSET(B1,ROW(B1:B5)-1,0),\"a\"))", "3")]
    public void ACellForEachItem_GivesExcelsResult(string formula, string expected)
    {
        var (sheet, at) = Evaluate(formula);

        Text(sheet.GetValue(at(1, 8))).Should().Be(expected);
    }

    private static string Text(ScalarValue? value) =>
        value switch
        {
            NumberValue number => Math.Round(number.Value, 4).ToString(CultureInfo.InvariantCulture),
            TextValue text => text.Value,
            ErrorValue error => error.Code,
            _ => "",
        };

    private static (Sheet Sheet, Func<uint, uint, CellAddress> At) Evaluate(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S1");
        var s2 = workbook.AddSheet("S2");
        var s3 = workbook.AddSheet("S3");
        CellAddress At(uint row, uint column) => new(sheet.Id, row, column);
        void Put(Sheet target, uint row, uint column, ScalarValue value) =>
            target.SetCell(new CellAddress(target.Id, row, column), Cell.FromValue(value));

        string[] letters = ["a", "b", "a", "a", "b"];
        for (uint row = 1; row <= 5; row++)
        {
            Put(sheet, row, 1, new NumberValue(row * 10));
            Put(sheet, row, 2, new TextValue(letters[row - 1]));
        }
        Put(sheet, 1, 4, new TextValue("S2"));
        Put(sheet, 2, 4, new TextValue("S3"));
        double[,] second = { { 1, 50 }, { 7, 150 }, { 9, 5 } };
        double[,] third = { { 6, 1 }, { -2, 2 }, { 8, 300 } };
        for (uint row = 1; row <= 3; row++)
        {
            for (uint column = 1; column <= 2; column++)
            {
                Put(s2, row, column, new NumberValue(second[row - 1, column - 1]));
                Put(s3, row, column, new NumberValue(third[row - 1, column - 1]));
            }
        }
        sheet.HiddenRows.Add(2);

        var cell = Cell.FromFormula(formula);
        cell.ArrayMode = FormulaArrayMode.Dynamic;
        sheet.SetCell(At(1, 8), cell);
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);
        return (sheet, At);
    }
}
