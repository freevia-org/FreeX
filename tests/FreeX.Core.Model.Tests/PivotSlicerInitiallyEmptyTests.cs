using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class PivotSlicerInitiallyEmptyTests
{
    [Fact]
    public void RefreshAfterFirstSourceValues_SeedsSlicerAndPreservesSubsequentSelection()
    {
        var workbook = new Workbook("EmptyPivotField");
        var sheet = workbook.AddSheet("Data");
        CellAddress Address(string address) => CellAddress.Parse(address, sheet.Id);
        GridRange Range(string start, string end) => new(Address(start), Address(end));
        sheet.SetCell(Address("A1"), new TextValue("Category"));
        sheet.SetCell(Address("B1"), new TextValue("Amount"));
        sheet.SetCell(Address("B2"), new NumberValue(10));
        var context = new TestCommandContext(workbook);

        new AddPivotTableCommand(sheet.Id, Range("A1", "B4"), Range("D3", "E6"), "PivotTable1",
            rowFieldIndexes: [0], dataFieldIndexes: [1]).Apply(context).Success.Should().BeTrue();
        new AddSlicerCommand("Category Slicer", "PivotTable1", "Category").Apply(context).Success.Should().BeTrue();
        var slicer = workbook.Slicers.Should().ContainSingle().Subject;
        slicer.CacheItems.Should().BeEmpty();

        sheet.SetCell(Address("A2"), new TextValue("A"));
        sheet.SetCell(Address("A3"), new TextValue("B"));
        sheet.SetCell(Address("B3"), new NumberValue(20));
        new RefreshPivotTableCommand(sheet.Id, "PivotTable1").Apply(context).Success.Should().BeTrue();

        slicer.CacheItems.Select(item => (item.Index, item.IsSelected)).Should().Equal((0, true), (1, true));
        SlicerItemResolver.ResolveAvailableItems(slicer, workbook).Should().Equal("A", "B");
        new SetSlicerSelectionCommand("Category Slicer", ["B"]).Apply(context).Success.Should().BeTrue();
        new RefreshPivotTableCommand(sheet.Id, "PivotTable1").Apply(context).Success.Should().BeTrue();
        slicer.SelectedItems.Should().Equal("B");
    }
}
