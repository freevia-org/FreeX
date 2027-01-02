using System.Globalization;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

// LOOKUP's vector form with a two-dimensional lookup vector searches its first row when it is
// wider than tall, otherwise its first column, and a two-dimensional result vector is #N/A.
// FreeX searched the cells row by row instead. Every expected value was measured in Excel 365
// with A1:A5 = 10..50 and B1:B5 = letters.
public class LookupTwoDimensionalVectorTests
{
    [Theory]
    [InlineData("LOOKUP(\"Alpha\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40},{10;20;30;40})", "10")]
    [InlineData("LOOKUP(\"Alpha\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40})", "10")]
    [InlineData("LOOKUP(\"Alpha\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30},{1,2,3})", "1")]
    [InlineData("LOOKUP(\"Alpha\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30})", "10")]
    [InlineData("LOOKUP(\"Alpha\",A1:B5,A1:A5)", "#N/A")]
    [InlineData("LOOKUP(\"Alpha\",{1,\"Beta\";20,\"Gamma\";30,\"x\"},{1;2;3})", "#N/A")]
    [InlineData("LOOKUP(\"Beta\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40},{10;20;30;40})", "20")]
    [InlineData("LOOKUP(\"Beta\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40})", "20")]
    [InlineData("LOOKUP(\"Beta\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30},{1,2,3})", "2")]
    [InlineData("LOOKUP(\"Beta\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30})", "20")]
    [InlineData("LOOKUP(\"Beta\",A1:B5,A1:A5)", "#N/A")]
    [InlineData("LOOKUP(\"Beta\",{1,\"Beta\";20,\"Gamma\";30,\"x\"},{1;2;3})", "#N/A")]
    [InlineData("LOOKUP(\"Gamma\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40},{10;20;30;40})", "30")]
    [InlineData("LOOKUP(\"Gamma\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40})", "30")]
    [InlineData("LOOKUP(\"Gamma\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30},{1,2,3})", "3")]
    [InlineData("LOOKUP(\"Gamma\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30})", "30")]
    [InlineData("LOOKUP(\"Gamma\",A1:B5,A1:A5)", "#N/A")]
    [InlineData("LOOKUP(\"Gamma\",{1,\"Beta\";20,\"Gamma\";30,\"x\"},{1;2;3})", "#N/A")]
    [InlineData("LOOKUP(\"Delta\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40},{10;20;30;40})", "20")]
    [InlineData("LOOKUP(\"Delta\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40})", "20")]
    [InlineData("LOOKUP(\"Delta\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30},{1,2,3})", "2")]
    [InlineData("LOOKUP(\"Delta\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30})", "20")]
    [InlineData("LOOKUP(\"Delta\",A1:B5,A1:A5)", "#N/A")]
    [InlineData("LOOKUP(\"Delta\",{1,\"Beta\";20,\"Gamma\";30,\"x\"},{1;2;3})", "#N/A")]
    [InlineData("LOOKUP(\"Missing\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40},{10;20;30;40})", "40")]
    [InlineData("LOOKUP(\"Missing\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40})", "40")]
    [InlineData("LOOKUP(\"Missing\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30},{1,2,3})", "3")]
    [InlineData("LOOKUP(\"Missing\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30})", "30")]
    [InlineData("LOOKUP(\"Missing\",A1:B5,A1:A5)", "#N/A")]
    [InlineData("LOOKUP(\"Missing\",{1,\"Beta\";20,\"Gamma\";30,\"x\"},{1;2;3})", "#N/A")]
    [InlineData("LOOKUP(\"A\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40},{10;20;30;40})", "#N/A")]
    [InlineData("LOOKUP(\"A\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40})", "#N/A")]
    [InlineData("LOOKUP(\"A\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30},{1,2,3})", "#N/A")]
    [InlineData("LOOKUP(\"A\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30})", "#N/A")]
    [InlineData("LOOKUP(\"A\",A1:B5,A1:A5)", "#N/A")]
    [InlineData("LOOKUP(\"A\",{1,\"Beta\";20,\"Gamma\";30,\"x\"},{1;2;3})", "#N/A")]
    [InlineData("LOOKUP(\"Zed\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40},{10;20;30;40})", "40")]
    [InlineData("LOOKUP(\"Zed\",{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40})", "40")]
    [InlineData("LOOKUP(\"Zed\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30},{1,2,3})", "3")]
    [InlineData("LOOKUP(\"Zed\",{\"Alpha\",\"Beta\",\"Gamma\";10,20,30})", "30")]
    [InlineData("LOOKUP(\"Zed\",A1:B5,A1:A5)", "#N/A")]
    [InlineData("LOOKUP(\"Zed\",{1,\"Beta\";20,\"Gamma\";30,\"x\"},{1;2;3})", "#N/A")]
    [InlineData("LOOKUP(15,{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40},{10;20;30;40})", "#N/A")]
    [InlineData("LOOKUP(15,{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40})", "#N/A")]
    [InlineData("LOOKUP(15,{\"Alpha\",\"Beta\",\"Gamma\";10,20,30},{1,2,3})", "#N/A")]
    [InlineData("LOOKUP(15,{\"Alpha\",\"Beta\",\"Gamma\";10,20,30})", "#N/A")]
    [InlineData("LOOKUP(15,A1:B5,A1:A5)", "10")]
    [InlineData("LOOKUP(15,{1,\"Beta\";20,\"Gamma\";30,\"x\"},{1;2;3})", "1")]
    [InlineData("LOOKUP(25,{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40},{10;20;30;40})", "#N/A")]
    [InlineData("LOOKUP(25,{\"Alpha\",10;\"Beta\",20;\"Gamma\",30;\"Delta\",40})", "#N/A")]
    [InlineData("LOOKUP(25,{\"Alpha\",\"Beta\",\"Gamma\";10,20,30},{1,2,3})", "#N/A")]
    [InlineData("LOOKUP(25,{\"Alpha\",\"Beta\",\"Gamma\";10,20,30})", "#N/A")]
    [InlineData("LOOKUP(25,A1:B5,A1:A5)", "20")]
    [InlineData("LOOKUP(25,{1,\"Beta\";20,\"Gamma\";30,\"x\"},{1;2;3})", "2")]
    [InlineData("LOOKUP(5,{1,2,3;4,5,6;7,8,9},{10;20;30})", "20")]
    [InlineData("LOOKUP(5,{1,2,3;4,5,6;7,8,9},{10,20,30})", "20")]
    [InlineData("LOOKUP(2.5,{1,2,3;4,5,6;7,8,9},{10;20;30})", "10")]
    [InlineData("LOOKUP(3,{1,2;3,4},{10;20})", "20")]
    [InlineData("LOOKUP(2,{1,2;3,4},{10;20})", "10")]
    [InlineData("LOOKUP(6,{1,5,9,13;2,6,10,14},{10;20;30;40})", "20")]
    [InlineData("LOOKUP(6,{1,5,9,13;2,6,10,14},{10,20,30,40})", "20")]
    [InlineData("LOOKUP(1.5,{1,5,9,13;2,6,10,14},{10;20;30;40})", "10")]
    [InlineData("LOOKUP(6,{1,2;5,6;9,10;13,14},{10;20;30;40})", "20")]
    [InlineData("LOOKUP(2,{1,2;5,6;9,10;13,14},{10;20;30;40})", "10")]
    [InlineData("LOOKUP(100,{1,2;5,6;9,10;13,14},{10;20;30;40})", "40")]
    [InlineData("LOOKUP(5,{1;4;7},{10,11;20,21;30,31})", "#N/A")]
    [InlineData("LOOKUP(5,{1,4,7},{10,11,12;20,21,22})", "#N/A")]
    [InlineData("LOOKUP(5,{1;4;7},{10,11,12;20,21,22;30,31,32})", "#N/A")]
    [InlineData("LOOKUP(6,{1,5,9,13;2,6,10,14},{10;20})", "20")]
    [InlineData("LOOKUP(13,{1,5,9,13;2,6,10,14},{10;20;30})", "#N/A")]
    [InlineData("LOOKUP(9,{1,2;5,6;9,10;13,14},{10;20})", "#N/A")]
    [InlineData("LOOKUP(25,A1:B5,B1:B5)", "b")]
    [InlineData("LOOKUP(45,A1:B5)", "a")]
    public void Lookup_MatchesExcel(string formula, string expected) =>
        Evaluate(formula).Should().Be(expected);

    private static string Evaluate(string formula)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S1");
        var letters = new[] { "a", "b", "a", "a", "b" };
        for (uint row = 1; row <= 5; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), Cell.FromValue(new NumberValue(row * 10)));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), Cell.FromValue(new TextValue(letters[row - 1])));
        }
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
