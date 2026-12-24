using FreeX.Core.Commands;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Model.Tests;

public sealed class InternalPasteSelectionSizeTests
{
    [Theory]
    [InlineData(3, 3, 4)]
    [InlineData(1, 3, 4)]
    [InlineData(3, 2, 4)]
    [InlineData(1, 1, 4)]
    [InlineData(4, 4, 16)]
    public void InternalPasteUsesOneBlockUnlessSelectionIsWholeMultiple(int rows, int cols, int expected)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        CellAddress At(uint row, uint col) => new(sheet.Id, row, col);
        var source = new GridRange(At(1, 1), At(2, 2));
        var cells = new[]
        {
            (At(1, 1), Cell.FromValue(new TextValue("a"))), (At(1, 2), Cell.FromValue(new TextValue("b"))),
            (At(2, 1), Cell.FromValue(new TextValue("c"))), (At(2, 2), Cell.FromValue(new TextValue("d")))
        };
        var selection = new GridRange(At(5, 5), At((uint)(4 + rows), (uint)(4 + cols)));
        var command = PasteCommandFactory.CreateInternalPasteCommand(workbook, sheet.Id, source, cells,
            selection, PasteCellsMode.All, default);
        var context = new TestCommandContext(workbook);
        Assert.True(command.Apply(context).Success);
        var written = 0;
        for (uint row = 5; row <= 8; row++)
        for (uint col = 5; col <= 8; col++)
            if (sheet.GetCell(At(row, col)) is not null) written++;
        Assert.Equal(expected, written);
        Assert.Equal(new TextValue("d"), sheet.GetValue(At(6, 6)));
        if (expected == 4) Assert.Null(sheet.GetCell(At(7, 5)));
        else Assert.Equal(new TextValue("d"), sheet.GetValue(At(8, 8)));
        command.Revert(context);
        Assert.Null(sheet.GetCell(At(5, 5)));
    }

    [Theory]
    [InlineData(3, 1, 1, 1)]
    [InlineData(4, 2, 4, 2)]
    [InlineData(3, 2, 1, 1)]
    public void TransposedSelectionUsesTransposedDimensions(int rows, int cols, int normalizedRows, int normalizedCols)
    {
        var id = SheetId.New();
        var source = new GridRange(new CellAddress(id, 1, 1), new CellAddress(id, 1, 2));
        var selection = new GridRange(new CellAddress(id, 4, 4), new CellAddress(id, (uint)(3 + rows), (uint)(3 + cols)));
        var result = PastePlacementPolicy.NormalizePasteSelection(source, selection, true);
        Assert.Equal((uint)normalizedRows, result.RowCount);
        Assert.Equal((uint)normalizedCols, result.ColCount);
    }
}
