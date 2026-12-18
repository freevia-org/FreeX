using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class CreateNamedRangesFromSelectionCommandTests
{
    [Fact]
    public void CreateFromTopRow_UsesSpilledLabels()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Region"));
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,] { { new TextValue("Region"), new TextValue("Net Sales") } }, 1, 1));
        var selection = new GridRange(anchor, new CellAddress(sheet.Id, 3, 2));

        new CreateNamedRangesFromSelectionCommand(selection, true, false, false, false)
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        workbook.NamedRanges["Net_Sales"].Should().Be(new GridRange(
            new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 3, 2)));
    }

    [Fact]
    public void CreateFromTopRowAndLeftColumn_NamesTheBodyAfterTheCornerLabelLikeExcel()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        Set(sheet, 1, 1, "Item");
        Set(sheet, 1, 2, "Qty");
        Set(sheet, 2, 1, "Pear");
        Set(sheet, 2, 2, 5);

        new CreateNamedRangesFromSelectionCommand(
            new GridRange(Addr(sheet, 1, 1), Addr(sheet, 2, 2)),
            UseTopRow: true,
            UseLeftColumn: true,
            UseBottomRow: false,
            UseRightColumn: false).Apply(ctx).Success.Should().BeTrue();

        wb.NamedRanges.Keys.Should().BeEquivalentTo(["Item", "Qty", "Pear"]);
        wb.NamedRanges["Item"].Should().Be(new GridRange(Addr(sheet, 2, 2), Addr(sheet, 2, 2)));
        wb.NamedRanges["Qty"].Should().Be(new GridRange(Addr(sheet, 2, 2), Addr(sheet, 2, 2)));
        wb.NamedRanges["Pear"].Should().Be(new GridRange(Addr(sheet, 2, 2), Addr(sheet, 2, 2)));
    }

    [Fact]
    public void CreateFromTopRow_DefinesEachColumnNameOverRowsBelowLabels()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        Set(sheet, 1, 1, "Region");
        Set(sheet, 1, 2, "Net Sales");
        Set(sheet, 2, 1, "East");
        Set(sheet, 3, 1, "West");
        Set(sheet, 2, 2, 10);
        Set(sheet, 3, 2, 20);

        var command = new CreateNamedRangesFromSelectionCommand(
            new GridRange(Addr(sheet, 1, 1), Addr(sheet, 3, 2)),
            UseTopRow: true,
            UseLeftColumn: false,
            UseBottomRow: false,
            UseRightColumn: false);

        command.Apply(ctx).Success.Should().BeTrue();

        wb.NamedRanges.Should().ContainKey("Region");
        wb.NamedRanges["Region"].Should().Be(new GridRange(Addr(sheet, 2, 1), Addr(sheet, 3, 1)));
        wb.NamedRanges.Should().ContainKey("Net_Sales");
        wb.NamedRanges["Net_Sales"].Should().Be(new GridRange(Addr(sheet, 2, 2), Addr(sheet, 3, 2)));
    }

    [Fact]
    public void CreateFromLeftColumn_DefinesEachRowNameOverCellsToRightOfLabels()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        Set(sheet, 1, 1, "North");
        Set(sheet, 2, 1, "South");
        Set(sheet, 1, 2, 10);
        Set(sheet, 1, 3, 12);
        Set(sheet, 2, 2, 20);
        Set(sheet, 2, 3, 24);

        var command = new CreateNamedRangesFromSelectionCommand(
            new GridRange(Addr(sheet, 1, 1), Addr(sheet, 2, 3)),
            UseTopRow: false,
            UseLeftColumn: true,
            UseBottomRow: false,
            UseRightColumn: false);

        command.Apply(ctx).Success.Should().BeTrue();

        wb.NamedRanges["North"].Should().Be(new GridRange(Addr(sheet, 1, 2), Addr(sheet, 1, 3)));
        wb.NamedRanges["South"].Should().Be(new GridRange(Addr(sheet, 2, 2), Addr(sheet, 2, 3)));
    }

    [Fact]
    public void CreateFromSelection_CleansInvalidLabelsAndMakesDuplicatesUnique()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        Set(sheet, 1, 1, "2026 Sales");
        Set(sheet, 1, 2, "2026 Sales");
        Set(sheet, 1, 3, "A1");
        Set(sheet, 2, 1, 1);
        Set(sheet, 2, 2, 2);
        Set(sheet, 2, 3, 3);

        var command = new CreateNamedRangesFromSelectionCommand(
            new GridRange(Addr(sheet, 1, 1), Addr(sheet, 2, 3)),
            UseTopRow: true,
            UseLeftColumn: false,
            UseBottomRow: false,
            UseRightColumn: false);

        command.Apply(ctx).Success.Should().BeTrue();

        wb.NamedRanges.Keys.Should().Contain(["_2026_Sales", "_2026_Sales_2", "_A1"]);
    }

    [Fact]
    public void CreateFromSelection_ReplacesExistingNamesAndUndoRestoresPreviousCatalog()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var original = new GridRange(Addr(sheet, 10, 1), Addr(sheet, 10, 1));
        wb.DefineNamedRange("Sales", original, new NamedRangeMetadata("Sheet1", "Manual override"));
        Set(sheet, 1, 1, "Sales");
        Set(sheet, 2, 1, 99);

        var command = new CreateNamedRangesFromSelectionCommand(
            new GridRange(Addr(sheet, 1, 1), Addr(sheet, 2, 1)),
            UseTopRow: true,
            UseLeftColumn: false,
            UseBottomRow: false,
            UseRightColumn: false);

        command.Apply(ctx).Success.Should().BeTrue();
        wb.NamedRanges["Sales"].Should().Be(new GridRange(Addr(sheet, 2, 1), Addr(sheet, 2, 1)));

        command.Revert(ctx);

        wb.NamedRanges.Should().ContainSingle();
        wb.NamedRanges["Sales"].Should().Be(original);
        wb.NamedRangeMetadataByName["Sales"].Should().Be(new NamedRangeMetadata("Sheet1", "Manual override"));
    }

    [Fact]
    public void CreateFromSelection_RejectsWhenNoLabelPositionIsSelected()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);

        var command = new CreateNamedRangesFromSelectionCommand(
            new GridRange(Addr(sheet, 1, 1), Addr(sheet, 2, 2)),
            UseTopRow: false,
            UseLeftColumn: false,
            UseBottomRow: false,
            UseRightColumn: false);

        command.Apply(ctx).Success.Should().BeFalse();
    }

    private static CellAddress Addr(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);
    private static void Set(Sheet sheet, uint row, uint col, string text) => sheet.SetCell(Addr(sheet, row, col), new TextValue(text));
    private static void Set(Sheet sheet, uint row, uint col, double number) => sheet.SetCell(Addr(sheet, row, col), new NumberValue(number));

}
