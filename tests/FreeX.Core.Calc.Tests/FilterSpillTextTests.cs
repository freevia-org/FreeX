using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

// Measured in Excel 365: =FILTER(A2:A4,B2:B4>5) over Pear/3, Apple/12, Fig/7 spills Apple, Fig.
public class FilterSpillTextTests
{
    [Fact]
    public void FilterWithAComparisonSpillsEveryMatch()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");
        var rows = new (string Item, double Qty)[] { ("Pear", 3), ("Apple", 12), ("Fig", 7) };
        for (var i = 0; i < rows.Length; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(i + 2), 1), Cell.FromValue(new TextValue(rows[i].Item)));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(i + 2), 2), Cell.FromValue(new NumberValue(rows[i].Qty)));
        }

        var cell = Cell.FromFormula("FILTER(A2:A4,B2:B4>5)");
        cell.ArrayMode = FormulaArrayMode.Dynamic;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 11), cell);
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(wb);

        sheet.GetValue(new CellAddress(sheet.Id, 1, 11)).Should().Be(new TextValue("Apple"));
        sheet.GetValue(new CellAddress(sheet.Id, 2, 11)).Should().Be(new TextValue("Fig"));
    }
}
