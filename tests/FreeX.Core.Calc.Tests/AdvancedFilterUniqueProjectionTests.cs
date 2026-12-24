using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class AdvancedFilterUniqueProjectionTests
{
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    public void CopyUnique_UsesOnlyTheSelectedOutputColumns(bool includeRegion, uint expectedLastRow)
    {
        var (workbook, source, context) = TestWorkbookFixture.CreateContext("Source");
        var destination = workbook.AddSheet("Results");
        static void Set(Sheet sheet, uint row, uint col, string text) =>
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue(text));

        Set(source, 1, 1, "Name");
        Set(source, 1, 2, "Region");
        Set(source, 2, 1, "Apple");
        Set(source, 2, 2, "East");
        Set(source, 3, 1, "Apple");
        Set(source, 3, 2, "West");
        Set(source, 4, 1, "Pear");
        Set(source, 4, 2, "East");
        Set(source, 5, 1, "Apple");
        Set(source, 5, 2, "East");
        Set(destination, 1, 8, "Name");
        Set(destination, 1, 11, "Name");
        if (includeRegion)
            Set(destination, 1, 9, "Region");

        var list = new GridRange(new CellAddress(source.Id, 1, 1), new CellAddress(source.Id, 5, 2));
        var criteria = new GridRange(new CellAddress(destination.Id, 1, 11), new CellAddress(destination.Id, 2, 11));
        var output = new GridRange(new CellAddress(destination.Id, 1, 8),
            new CellAddress(destination.Id, 1, includeRegion ? 9u : 8u));
        var command = new AdvancedFilterCommand(list, criteria, output.Start, true, output);

        Assert.Equal(expectedLastRow, command.GetCopyDestinationRange(workbook)!.Value.End.Row);
        Assert.True(command.Apply(context).Success);
        Assert.Equal(new TextValue("Apple"), destination.GetValue(2, 8));
        Assert.Equal(new TextValue(includeRegion ? "Apple" : "Pear"), destination.GetValue(3, 8));
        if (includeRegion)
            Assert.Equal(new TextValue("Pear"), destination.GetValue(4, 8));
        command.Revert(context);
        Assert.IsType<BlankValue>(destination.GetValue(2, 8));
        Assert.Equal(new TextValue("Name"), destination.GetValue(1, 8));
    }
}
