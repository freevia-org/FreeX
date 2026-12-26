using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class PivotSlicerRenameRefreshTests
{
    [Fact]
    public void RefreshAfterHeaderRename_ExposesNewItemsBeforeTheNextSlicerClick()
    {
        var workbook = new Workbook("RenamedPivotField");
        var sheet = workbook.AddSheet("Data");
        CellAddress Address(string address) => CellAddress.Parse(address, sheet.Id);
        GridRange Range(string start, string end) => new(Address(start), Address(end));
        sheet.SetCell(Address("A1"), new TextValue("Category"));
        sheet.SetCell(Address("B1"), new TextValue("Amount"));
        sheet.SetCell(Address("A2"), new TextValue("A"));
        sheet.SetCell(Address("B2"), new NumberValue(10));
        sheet.SetCell(Address("A3"), new TextValue("B"));
        sheet.SetCell(Address("B3"), new NumberValue(20));
        var context = new TestCommandContext(workbook);
        new AddPivotTableCommand(sheet.Id, Range("A1", "B4"), Range("D3", "E6"), "PivotTable1",
            rowFieldIndexes: [0], dataFieldIndexes: [1]).Apply(context).Success.Should().BeTrue();
        new AddSlicerCommand("Category Slicer", "PivotTable1", "Category").Apply(context).Success.Should().BeTrue();
        var slicer = workbook.Slicers.Should().ContainSingle().Subject;

        sheet.SetCell(Address("A1"), new TextValue("Territory"));
        sheet.SetCell(Address("A4"), new TextValue("C"));
        sheet.SetCell(Address("B4"), new NumberValue(30));
        new RefreshPivotTableCommand(sheet.Id, "PivotTable1").Apply(context).Success.Should().BeTrue();

        SlicerItemResolver.ResolveAvailableItems(slicer, workbook).Should().Equal("A", "B", "C");
        slicer.CacheItems.Select(item => (item.Index, item.IsSelected)).Should().Equal((0, true), (1, true), (2, true));
        new SetSlicerSelectionCommand("Category Slicer", ["C"]).Apply(context).Success.Should().BeTrue();
        slicer.SourceFieldName.Should().Be("Territory");
        slicer.SelectedItems.Should().Equal("C");
    }
}
