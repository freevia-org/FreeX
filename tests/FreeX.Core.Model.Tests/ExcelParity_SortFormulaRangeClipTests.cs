using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

// Recorded from Excel over COM: a sort moves a row's formula like a paste, but a range whose start
// would land above row 1 while its end stays on the sheet is clipped to row 1 rather than #REF!.
//   =SUM(B2:B4) in row 5 sorted to row 2  -> =SUM(B1:B1)
//   =SUM(B2:B4) in row 6 sorted to row 2  -> =SUM(#REF!) (the whole range leaves the sheet)
public sealed class ExcelParity_SortFormulaRangeClipTests
{
    [Theory]
    [InlineData(5u, "SUM(B1:B1)")]
    [InlineData(6u, "SUM(#REF!)")]
    public void Sort_FormulaRowMovedAboveItsRange_ClipsLikeExcel(uint formulaRow, string expected)
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        for (var row = 2u; row < formulaRow; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue("z" + row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
        }

        sheet.SetCell(new CellAddress(sheet.Id, formulaRow, 1), new TextValue("a"));
        sheet.SetCell(new CellAddress(sheet.Id, formulaRow, 2), Cell.FromFormula("SUM(B2:B4)"));

        var range = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, formulaRow, 2));
        new SortCommand(sheet.Id, range, sortByColOffset: 0, ascending: true).Apply(ctx).Success.Should().BeTrue();

        sheet.GetCell(2, 2)!.FormulaText.Should().Be(expected);
    }
}
