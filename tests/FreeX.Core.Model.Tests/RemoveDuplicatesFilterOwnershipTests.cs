using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class RemoveDuplicatesFilterOwnershipTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook => workbook;
        public Sheet GetSheet(SheetId id) => workbook.GetSheet(id) ?? throw new KeyNotFoundException();
    }

    [Fact]
    public void CompactionMovesEachFilterOwnerAndUndoRestoresIt()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        foreach (var (row, value) in new (uint, string)[] { (2, "A"), (3, "A"), (4, "B"), (5, "C"), (8, "D") })
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(value));
        sheet.ColumnFilterOwnedRows[1] = [3, 4, 8];
        sheet.ColumnFilterOwnedRows[2] = [5];
        sheet.FilterHiddenRows.UnionWith([3, 4, 5, 8]);
        var range = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 5, 2));
        var command = new RemoveDuplicateRowsCommand(sheet.Id, range, [0]);
        var context = new Context(workbook);

        Assert.True(command.Apply(context).Success);
        Assert.Equal(new uint[] { 3, 8 }, sheet.ColumnFilterOwnedRows[1].Order());
        Assert.Equal(new uint[] { 4 }, sheet.ColumnFilterOwnedRows[2].Order());
        Assert.Equal(new uint[] { 3, 4, 8 }, sheet.FilterHiddenRows.Order());

        command.Revert(context);
        Assert.Equal(new uint[] { 3, 4, 8 }, sheet.ColumnFilterOwnedRows[1].Order());
        Assert.Equal(new uint[] { 5 }, sheet.ColumnFilterOwnedRows[2].Order());
        Assert.Equal(new uint[] { 3, 4, 5, 8 }, sheet.FilterHiddenRows.Order());
    }
}
