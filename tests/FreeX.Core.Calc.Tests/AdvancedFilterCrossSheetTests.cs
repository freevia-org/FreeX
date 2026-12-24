using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class AdvancedFilterCrossSheetTests
{
    [Fact]
    public void CopyToAnotherSheet_UsesDestinationHeadersAndUndoRestoresOnlyDestination()
    {
        var (workbook, source, context) = TestWorkbookFixture.CreateContext("Source");
        var destination = workbook.AddSheet("Results");
        static void Set(Sheet sheet, uint row, uint col, string text) =>
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue(text));

        Set(source, 1, 1, "Name");
        Set(source, 1, 2, "Region");
        Set(source, 2, 1, "Apple");
        Set(source, 2, 2, "East");
        Set(source, 3, 1, "Pear");
        Set(source, 3, 2, "West");
        Set(source, 4, 1, "Plum");
        Set(source, 4, 2, "East");
        Set(destination, 1, 1, "Region");
        Set(destination, 1, 2, "Name");
        Set(destination, 2, 1, "old");
        Set(destination, 1, 5, "Region");
        Set(destination, 2, 5, "East");
        var list = new GridRange(new CellAddress(source.Id, 1, 1), new CellAddress(source.Id, 4, 2));
        var criteria = new GridRange(new CellAddress(destination.Id, 1, 5), new CellAddress(destination.Id, 2, 5));
        var output = new GridRange(new CellAddress(destination.Id, 1, 1), new CellAddress(destination.Id, 1, 2));
        var command = new AdvancedFilterCommand(list, criteria, output.Start, false, output);

        Assert.Equal(new GridRange(output.Start, new CellAddress(destination.Id, 3, 2)), command.GetCopyDestinationRange(workbook));
        Assert.True(command.Apply(context).Success);
        Assert.Equal(new TextValue("East"), destination.GetValue(2, 1));
        Assert.Equal(new TextValue("Apple"), destination.GetValue(2, 2));
        Assert.Equal(new TextValue("Plum"), destination.GetValue(3, 2));
        Assert.Equal(new TextValue("Pear"), source.GetValue(3, 1));
        command.Revert(context);
        Assert.Equal(new TextValue("old"), destination.GetValue(2, 1));
        Assert.IsType<BlankValue>(destination.GetValue(3, 2));
        Assert.Equal(new TextValue("Apple"), source.GetValue(2, 1));
    }

    [Fact]
    public void CopyToOverlappingList_PreservesSourceValuesBeforeWritingAndUndoRestoresThem()
    {
        var (_, sheet, context) = TestWorkbookFixture.CreateContext("Data");
        void Set(uint row, uint col, string text) =>
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue(text));
        Set(1, 1, "Name");
        Set(2, 1, "Apple");
        Set(3, 1, "Pear");
        Set(1, 3, "Name");
        Set(2, 3, "a");
        var list = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1));
        var criteria = new GridRange(new CellAddress(sheet.Id, 1, 3), new CellAddress(sheet.Id, 2, 3));
        var command = new AdvancedFilterCommand(list, criteria, new CellAddress(sheet.Id, 2, 1), false);

        Assert.True(command.Apply(context).Success);
        Assert.Equal(new TextValue("Name"), sheet.GetValue(2, 1));
        Assert.Equal(new TextValue("Apple"), sheet.GetValue(3, 1));
        command.Revert(context);
        Assert.Equal(new TextValue("Apple"), sheet.GetValue(2, 1));
        Assert.Equal(new TextValue("Pear"), sheet.GetValue(3, 1));
    }

    [Fact]
    public void CopyToAnotherSheet_RejectsMissingDestinationWithoutChangingSource()
    {
        var (_, source, context) = TestWorkbookFixture.CreateContext("Source");
        source.SetCell(new CellAddress(source.Id, 1, 1), new TextValue("Name"));
        source.SetCell(new CellAddress(source.Id, 2, 1), new TextValue("Apple"));
        source.SetCell(new CellAddress(source.Id, 1, 3), new TextValue("Name"));
        source.SetCell(new CellAddress(source.Id, 2, 3), new TextValue("Apple"));
        var list = new GridRange(new CellAddress(source.Id, 1, 1), new CellAddress(source.Id, 2, 1));
        var criteria = new GridRange(new CellAddress(source.Id, 1, 3), new CellAddress(source.Id, 2, 3));
        var command = new AdvancedFilterCommand(list, criteria, new CellAddress(SheetId.New(), 1, 1), false);

        Assert.False(command.Apply(context).Success);
        Assert.Equal(new TextValue("Apple"), source.GetValue(2, 1));
    }
}
