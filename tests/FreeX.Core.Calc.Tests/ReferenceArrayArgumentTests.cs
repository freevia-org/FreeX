using System.Globalization;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

// OFFSET and INDIRECT given an array give an array of references, and a function that takes a
// reference there (N, T, SUBTOTAL, the *IF(S) family, COUNTBLANK) is called once for each. FreeX
// gave #VALUE! (OFFSET) or #REF! (INDIRECT). Every expected value was measured in Excel 365 with
// the same data: S1!A1:A5 = 10..50 with row 2 hidden, S1!B1:B5 = a,b,a,a,b, S1!D1:D2 = S2,S3,
// S2!A1:B3 = 1,50 / 7,150 / 9,5 and S3!A1:B3 = 6,1 / -2,2 / 8,300.
public class ReferenceArrayArgumentTests
{
    [Theory]
    // Counting and totalling the visible rows of a list.
    [InlineData("SUMPRODUCT(SUBTOTAL(3,OFFSET(A1,ROW(A1:A5)-ROW(A1),0)))", "5")]
    [InlineData("SUMPRODUCT(SUBTOTAL(103,OFFSET(A1,ROW(A1:A5)-ROW(A1),0)))", "4")]
    [InlineData("SUMPRODUCT(SUBTOTAL(109,OFFSET(A1,ROW(A1:A5)-ROW(A1),0)))", "130")]
    [InlineData("SUMPRODUCT((B1:B5=\"a\")*SUBTOTAL(103,OFFSET(A1,ROW(A1:A5)-1,0)))", "3")]
    [InlineData("SUMPRODUCT(SUBTOTAL(7,OFFSET(A1,{0;1},0,3)))", "20")]
    [InlineData("SUMPRODUCT(SUBTOTAL(4,INDIRECT({\"A1:A3\";\"A3:A5\"})))", "80")]
    [InlineData("SUMPRODUCT(SUBTOTAL(3,INDIRECT(\"A\"&ROW(A1:A5))))", "5")]
    // N and T of each reference.
    [InlineData("SUMPRODUCT(N(OFFSET(A1,{0;1;2},0)))", "60")]
    [InlineData("SUM(N(OFFSET(A1,{0;1;2},0)))", "60")]
    [InlineData("SUMPRODUCT(N(OFFSET(A1,0,0,{1;2})))", "20")]
    [InlineData("SUMPRODUCT(N(OFFSET(A1:A2,{0;1},0)))", "30")]
    [InlineData("SUMPRODUCT(N(OFFSET(A1,A1:A2/10,0)))", "50")]
    [InlineData("SUMPRODUCT(N(OFFSET(INDIRECT(\"A1\"),{0;1},0)))", "30")]
    [InlineData("SUMPRODUCT(N(INDIRECT({\"A1\";\"A3\"})))", "40")]
    [InlineData("SUMPRODUCT(N(INDIRECT(\"A\"&{1;2;3})))", "60")]
    [InlineData("SUMPRODUCT(N(INDIRECT({\"R1C1\";\"R3C1\"},FALSE)))", "40")]
    [InlineData("SUMPRODUCT(N(INDIRECT(\"S2!A\"&{1;2})))", "8")]
    // The *IF(S) family over a list of sheets.
    [InlineData("SUMPRODUCT(SUMIF(INDIRECT(\"'\"&{\"S2\";\"S3\"}&\"'!A1:A3\"),\">0\"))", "31")]
    [InlineData("SUMPRODUCT(COUNTIF(INDIRECT({\"S2\";\"S3\"}&\"!A1:A3\"),\">5\"))", "4")]
    [InlineData("SUMPRODUCT(SUMIF(INDIRECT(D1:D2&\"!A1:A3\"),\">0\",INDIRECT(D1:D2&\"!B1:B3\")))", "506")]
    [InlineData("SUMPRODUCT(COUNTIFS(INDIRECT({\"S2\";\"S3\"}&\"!A1:A3\"),\">5\",INDIRECT({\"S2\";\"S3\"}&\"!B1:B3\"),\"<100\"))", "2")]
    [InlineData("SUMPRODUCT(SUMIFS(INDIRECT({\"S2\";\"S3\"}&\"!B1:B3\"),INDIRECT({\"S2\";\"S3\"}&\"!A1:A3\"),\">5\"))", "456")]
    [InlineData("SUMPRODUCT(AVERAGEIFS(INDIRECT({\"S2\";\"S3\"}&\"!B1:B3\"),INDIRECT({\"S2\";\"S3\"}&\"!A1:A3\"),\">0\"))", "218.8333")]
    [InlineData("SUMPRODUCT(AVERAGEIF(INDIRECT({\"S2\";\"S3\"}&\"!A1:A3\"),\">0\"))", "12.6667")]
    [InlineData("SUMPRODUCT(MAXIFS(INDIRECT({\"S2\";\"S3\"}&\"!B1:B3\"),INDIRECT({\"S2\";\"S3\"}&\"!A1:A3\"),\">0\"))", "450")]
    [InlineData("SUMPRODUCT(MINIFS(INDIRECT({\"S2\";\"S3\"}&\"!B1:B3\"),INDIRECT({\"S2\";\"S3\"}&\"!A1:A3\"),\">0\"))", "6")]
    [InlineData("SUMPRODUCT(SUMIF(OFFSET(A1,{0;1},0,2),\">15\"))", "70")]
    [InlineData("SUMPRODUCT(SUMIF(INDIRECT({\"S2\";\"S3\"}&\"!A1:A3\"),{\">0\";\">5\"}))", "31")]
    [InlineData("SUMPRODUCT(COUNTBLANK(OFFSET(A1,{0;1},0,6)))", "3")]
    // Errors: an offset off the sheet, a name that isn't a reference, an item that isn't a
    // number, and arrays of different lengths.
    [InlineData("SUMPRODUCT(N(OFFSET(A1,{0;-1},0)))", "#REF!")]
    [InlineData("SUMPRODUCT(N(INDIRECT({\"A1\";\"nope\"})))", "#REF!")]
    [InlineData("SUMPRODUCT(N(OFFSET(A1,{0;\"x\"},0)))", "#VALUE!")]
    [InlineData("SUMPRODUCT(SUMIF(INDIRECT({\"S2\";\"S3\";\"S2\"}&\"!A1:A3\"),\">0\",INDIRECT({\"S2\";\"S3\"}&\"!B1:B3\")))", "#N/A")]
    public void ACallForEachReference_GivesExcelsResult(string formula, string expected)
    {
        var (sheet, at) = Evaluate(formula);

        Text(sheet.GetValue(at(1, 8))).Should().Be(expected);
    }

    [Theory]
    [InlineData("N(OFFSET(A1,{0;1;2},0))", "10", "20", "30")]
    [InlineData("N(INDIRECT({\"A1\";\"A2\"}))", "10", "20", "")]
    [InlineData("T(INDIRECT({\"B1\";\"B2\"}))", "a", "b", "")]
    [InlineData("SUMIF(INDIRECT({\"S2\";\"S3\"}&\"!A1:A3\"),\">0\")", "17", "14", "")]
    [InlineData("SUMIF(INDIRECT({\"S2\";\"S3\"}&\"!A1:A3\"),{\">0\";\">5\"})", "17", "14", "")]
    public void TheResultsSpillAsAColumn(string formula, string first, string second, string third)
    {
        var (sheet, at) = Evaluate(formula);

        Text(sheet.GetValue(at(1, 8))).Should().Be(first);
        Text(sheet.GetValue(at(2, 8))).Should().Be(second);
        Text(sheet.GetValue(at(3, 8))).Should().Be(third);
        Text(sheet.GetValue(at(1, 9))).Should().BeEmpty();
    }

    [Theory]
    // A column of references and a row of offsets (or criteria) make a table.
    [InlineData("N(OFFSET(A1,{0;1},{0,1}))", "10", "0", "20", "0")]
    [InlineData("SUMIF(INDIRECT({\"S2\";\"S3\"}&\"!A1:A3\"),{\">0\",\">5\"})", "17", "16", "14", "14")]
    public void AColumnAndARow_SpillATable(string formula, string topLeft, string topRight, string bottomLeft, string bottomRight)
    {
        var (sheet, at) = Evaluate(formula);

        Text(sheet.GetValue(at(1, 8))).Should().Be(topLeft);
        Text(sheet.GetValue(at(1, 9))).Should().Be(topRight);
        Text(sheet.GetValue(at(2, 8))).Should().Be(bottomLeft);
        Text(sheet.GetValue(at(2, 9))).Should().Be(bottomRight);
        Text(sheet.GetValue(at(3, 8))).Should().BeEmpty();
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
