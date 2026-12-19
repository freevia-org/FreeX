using FluentAssertions;
using FreeX.App.Presentation.Editing;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Editing;

/// <summary>
/// Insert Cut Cells within the cut cells' own columns (shift down) or rows (shift right) reorders
/// them and closes the gap, as Excel 365 does. Expected grids come from Excel (Range.Cut then
/// Range.Insert through COM) on a 4x4 grid seeded with each cell's own address.
/// </summary>
public sealed class InsertCutCellsReorderExcelTests
{
    [Theory]
    [InlineData("A4:D4", "A2", KeyboardInsertDeleteDialogChoice.ShiftDown, "A1 B1 C1 D1 | A4 B4 C4 D4 | A2 B2 C2 D2 | A3 B3 C3 D3")]
    [InlineData("A1:B1", "A4", KeyboardInsertDeleteDialogChoice.ShiftDown, "A2 B2 C1 D1 | A3 B3 C2 D2 | A1 B1 C3 D3 | A4 B4 C4 D4")]
    [InlineData("A1:A3", "C1", KeyboardInsertDeleteDialogChoice.ShiftRight, "B1 A1 C1 D1 | B2 A2 C2 D2 | B3 A3 C3 D3 | A4 B4 C4 D4")]
    [InlineData("A4:B4", "C2", KeyboardInsertDeleteDialogChoice.ShiftDown, "A1 B1 C1 D1 | A2 B2 A4 B4 | A3 B3 C2 D2 | . . C3 D3")]
    public void MatchesExcel(string sourceA1, string destinationA1, KeyboardInsertDeleteDialogChoice choice, string expected)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var ctx = new TestCommandContext(workbook);
        for (uint row = 1; row <= 4; row++)
            for (uint col = 1; col <= 4; col++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), Cell.FromValue(new TextValue(CellAddress.NumberToColumnName(col) + row)));

        var source = Parse(sheet.Id, sourceA1);
        var destination = Parse(sheet.Id, destinationA1);
        var cells = source.AllCells().Select(address => (address, sheet.GetCell(address)!.Clone())).ToArray();

        InsertCopiedCellsPlanner.CreateCommand(workbook, sheet.Id, source, cells, destination, choice, isCut: true)
            .Apply(ctx).Success.Should().BeTrue();

        var grid = string.Join(" | ", Enumerable.Range(1, 4).Select(row => string.Join(" ", Enumerable.Range(1, 4).Select(col =>
            sheet.GetValue(new CellAddress(sheet.Id, (uint)row, (uint)col)) is TextValue text ? text.Value : "."))));
        grid.Should().Be(expected);
    }

    private static GridRange Parse(SheetId sheetId, string a1)
    {
        var parts = a1.Split(':');
        var start = CellAddress.Parse(parts[0], sheetId);
        return new GridRange(start, parts.Length > 1 ? CellAddress.Parse(parts[1], sheetId) : start);
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
