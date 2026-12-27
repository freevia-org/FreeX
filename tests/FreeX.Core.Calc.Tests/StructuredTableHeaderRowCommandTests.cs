using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class StructuredTableHeaderRowCommandTests
{
    [Fact]
    public void HideHeaderRow_ClearsHeaderCellsAndStartsTableOnFirstDataRow()
    {
        var (wb, sheet, table) = CreateTable(startRow: 1);
        var ctx = new TestCommandContext(wb);

        var hide = new SetStructuredTableHeaderRowCommand(sheet.Id, table.Id, showHeaderRow: false);
        hide.Apply(ctx).Success.Should().BeTrue();

        var hidden = sheet.StructuredTables.Single();
        hidden.Range.Should().Be(Range(sheet, 2, 1, 3, 2));
        hidden.HeaderRowCount.Should().Be(0);
        hidden.HasAutoFilter.Should().BeFalse();
        hidden.Columns.Select(c => c.Name).Should().Equal("Item", "Qty");
        sheet.GetValue(1, 1).Should().Be(BlankValue.Instance);
        sheet.GetValue(1, 2).Should().Be(BlankValue.Instance);
        sheet.GetValue(2, 1).Should().Be(new TextValue("Pear"));

        hide.Revert(ctx);
        sheet.StructuredTables.Single().Range.Should().Be(Range(sheet, 1, 1, 3, 2));
        sheet.StructuredTables.Single().HeaderRowCount.Should().BeNull();
        sheet.GetValue(1, 1).Should().Be(new TextValue("Item"));
    }

    [Fact]
    public void ShowHeaderRow_WritesColumnNamesIntoTheEmptyRowAbove()
    {
        var (wb, sheet, table) = CreateTable(startRow: 1);
        var ctx = new TestCommandContext(wb);
        new SetStructuredTableHeaderRowCommand(sheet.Id, table.Id, false).Apply(ctx).Success.Should().BeTrue();

        var show = new SetStructuredTableHeaderRowCommand(sheet.Id, table.Id, showHeaderRow: true);
        show.Apply(ctx).Success.Should().BeTrue();

        var shown = sheet.StructuredTables.Single();
        shown.Range.Should().Be(Range(sheet, 1, 1, 3, 2));
        shown.HeaderRowCount.Should().BeNull();
        shown.HasAutoFilter.Should().BeTrue();
        sheet.GetValue(1, 1).Should().Be(new TextValue("Item"));
        sheet.GetValue(1, 2).Should().Be(new TextValue("Qty"));
        sheet.GetValue(2, 1).Should().Be(new TextValue("Pear"));

        show.Revert(ctx);
        sheet.StructuredTables.Single().HeaderRowCount.Should().Be(0);
        sheet.GetValue(1, 1).Should().Be(BlankValue.Instance);
    }

    [Fact]
    public void ShowHeaderRow_InsertsCellsWhenTheRowAboveHoldsData()
    {
        var (wb, sheet, table) = CreateTable(startRow: 1);
        var ctx = new TestCommandContext(wb);
        new SetStructuredTableHeaderRowCommand(sheet.Id, table.Id, false).Apply(ctx).Success.Should().BeTrue();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("note"));

        new SetStructuredTableHeaderRowCommand(sheet.Id, table.Id, true).Apply(ctx).Success.Should().BeTrue();

        var shown = sheet.StructuredTables.Single();
        shown.Range.Should().Be(Range(sheet, 2, 1, 4, 2));
        sheet.GetValue(1, 1).Should().Be(new TextValue("note"));
        sheet.GetValue(2, 1).Should().Be(new TextValue("Item"));
        sheet.GetValue(3, 1).Should().Be(new TextValue("Pear"));
        sheet.GetValue(4, 2).Should().Be(new NumberValue(12));
    }

    [Fact]
    public void HideHeaderRow_IsANoOpWhenAlreadyHidden()
    {
        var (wb, sheet, table) = CreateTable(startRow: 1);
        var ctx = new TestCommandContext(wb);
        new SetStructuredTableHeaderRowCommand(sheet.Id, table.Id, false).Apply(ctx);

        new SetStructuredTableHeaderRowCommand(sheet.Id, table.Id, false).Apply(ctx).IsNoOp.Should().BeTrue();
    }

    private static (Workbook, Sheet, StructuredTableModel) CreateTable(uint startRow)
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Table1",
            DisplayName = "Table1",
            Range = Range(sheet, startRow, 1, startRow + 2, 2),
            HasAutoFilter = true,
            Columns =
            {
                new StructuredTableColumnModel(1, "Item"),
                new StructuredTableColumnModel(2, "Qty")
            }
        };
        sheet.SetCell(new CellAddress(sheet.Id, startRow, 1), new TextValue("Item"));
        sheet.SetCell(new CellAddress(sheet.Id, startRow, 2), new TextValue("Qty"));
        sheet.SetCell(new CellAddress(sheet.Id, startRow + 1, 1), new TextValue("Pear"));
        sheet.SetCell(new CellAddress(sheet.Id, startRow + 1, 2), new NumberValue(3));
        sheet.SetCell(new CellAddress(sheet.Id, startRow + 2, 1), new TextValue("Apple"));
        sheet.SetCell(new CellAddress(sheet.Id, startRow + 2, 2), new NumberValue(12));
        sheet.StructuredTables.Add(table);
        return (wb, sheet, table);
    }

    private static GridRange Range(Sheet sheet, uint r1, uint c1, uint r2, uint c2) =>
        new(new CellAddress(sheet.Id, r1, c1), new CellAddress(sheet.Id, r2, c2));
}
