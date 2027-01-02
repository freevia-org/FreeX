using System.Globalization;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

// WORKDAY.INTL and NETWORKDAYS.INTL take a weekend argument with several values item by item in
// Excel, together with the date and day arguments: =WORKDAY.INTL(45000,5,{1;11}) spills two dates,
// where FreeX gave #VALUE!. An error as the weekend is #VALUE! in NETWORKDAYS.INTL and #NUM! in
// WORKDAY.INTL. Every expected value was measured in Excel 365 with A1:A5 = 10..50.
public class IntlWeekendArrayTests
{
    [Theory]
    [InlineData("ROWS(WORKDAY.INTL(45000,5,{1;2}))", "2")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{1;2}),1)", "45007")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{1;2}),2)", "45007")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{1,11}),2)", "45006")]
    [InlineData("INDEX(NETWORKDAYS.INTL(45000,45030,{1;2;\"0000011\"}),3)", "23")]
    [InlineData("ROWS(NETWORKDAYS.INTL(45000,45030,{1;2;\"0000011\"}))", "3")]
    [InlineData("WORKDAY.INTL(45000,5,A1:A2)", "#NUM!")]
    [InlineData("NETWORKDAYS.INTL(45000,45030,A1:A2)", "#NUM!")]
    [InlineData("WORKDAY.INTL(45000,5,A1)", "#NUM!")]
    [InlineData("WORKDAY.INTL(45000,5,1)", "45007")]
    [InlineData("INDEX(WORKDAY.INTL(45000,{5;10},{1;2}),2)", "45014")]
    [InlineData("ROWS(WORKDAY.INTL(45000,{5;10;15},{1;2}))", "3")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{1;2},{45001;45002}),2)", "45009")]
    [InlineData("SUM(NETWORKDAYS.INTL(45000,45030,{1,2,3,4,5,6,7}))", "155")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{1;\"x\"}),2)", "#VALUE!")]
    [InlineData("INDEX(WORKDAY.INTL(45000,-5,{1;7}),2)", "44993")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{\"0000011\";\"1000001\"}),2)", "45007")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{\"0000011\";\"111111\"}),2)", "#VALUE!")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{\"0000011\";\"1111111\"}),2)", "#VALUE!")]
    [InlineData("INDEX(WORKDAY.INTL(45000,0,{\"0000011\";\"1111111\"}),2)", "45000")]
    [InlineData("INDEX(NETWORKDAYS.INTL(45000,45010,{11;12;13},{45003;45004}),2)", "8")]
    [InlineData("INDEX(NETWORKDAYS.INTL(45030,45000,{1;17}),2)", "-27")]
    [InlineData("INDEX(WORKDAY.INTL({45000;45010},5,{1,2}),2,2)", "45017")]
    [InlineData("ROWS(WORKDAY.INTL({45000;45010},5,{1,2}))", "2")]
    [InlineData("COLUMNS(WORKDAY.INTL({45000;45010},5,{1,2}))", "2")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{1;2;TRUE}),3)", "45007")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{1;2;\"\"}),3)", "#VALUE!")]
    [InlineData("INDEX(NETWORKDAYS.INTL(45000,45030,{1;#N/A}),2)", "#VALUE!")]
    [InlineData("INDEX(WORKDAY.INTL(#N/A,5,{1;2}),2)", "#N/A")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{1;2},\"x\"),2)", "#VALUE!")]
    [InlineData("NETWORKDAYS.INTL(45000,45030,NA())", "#VALUE!")]
    [InlineData("WORKDAY.INTL(45000,5,NA())", "#NUM!")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,{1;#DIV/0!}),2)", "#NUM!")]
    [InlineData("INDEX(WORKDAY.INTL(45000,5,IF({1;0},1,NA())),2)", "#NUM!")]
    [InlineData("WORKDAY.INTL(45000,5,{#N/A})", "#NUM!")]
    [InlineData("ERROR.TYPE(WORKDAY.INTL(-1,1,NA()))", "6")]
    [InlineData("ERROR.TYPE(NETWORKDAYS.INTL(-1,1,NA()))", "3")]
    [InlineData("ERROR.TYPE(WORKDAY.INTL(1,1,NA()))", "6")]
    [InlineData("ERROR.TYPE(WORKDAY.INTL(-1,1,1))", "6")]
    [InlineData("ERROR.TYPE(NETWORKDAYS.INTL(1,2,NA()))", "3")]
    [InlineData("ERROR.TYPE(WORKDAY.INTL(NA(),1,NA()))", "7")]
    [InlineData("ERROR.TYPE(WORKDAY.INTL(1,NA(),NA()))", "7")]
    [InlineData("ERROR.TYPE(NETWORKDAYS.INTL(NA(),1,NA()))", "3")]
    [InlineData("ERROR.TYPE(WORKDAY.INTL(1,1,\"x\"))", "3")]
    [InlineData("ERROR.TYPE(WORKDAY.INTL(-1,1,\"x\"))", "6")]
    [InlineData("ERROR.TYPE(WORKDAY.INTL(-1,1,99))", "6")]
    public void IntlWeekend_MatchesExcel(string formula, string expected) =>
        Evaluate(formula).Should().Be(expected);

    private static string Evaluate(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S1");
        for (uint row = 1; row <= 5; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), Cell.FromValue(new NumberValue(row * 10)));
        var cell = Cell.FromFormula(formula);
        cell.ArrayMode = FormulaArrayMode.Dynamic;
        var at = new CellAddress(sheet.Id, 1, 8);
        sheet.SetCell(at, cell);

        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

        return sheet.GetValue(at) switch
        {
            BoolValue boolean => boolean.Value ? "TRUE" : "FALSE",
            NumberValue number => Math.Round(number.Value, 4).ToString(CultureInfo.InvariantCulture),
            TextValue text => text.Value,
            ErrorValue error => error.Code,
            var other => other?.ToString() ?? "",
        };
    }
}
