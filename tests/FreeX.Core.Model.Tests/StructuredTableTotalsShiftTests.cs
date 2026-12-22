using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class StructuredTableTotalsShiftTests
{
    [Fact]
    public void ShowAndHideTotals_ShiftsOnlyTableColumns_AndPreservesNeighborTable()
    {
        var workbook = new Workbook("Totals shift");
        var sheet = workbook.AddSheet("Data");
        CellAddress At(uint row, uint col) => new(sheet.Id, row, col);
        sheet.SetCell(At(2, 2), new TextValue("Item"));
        sheet.SetCell(At(2, 3), new TextValue("Amount"));
        sheet.SetCell(At(3, 2), new TextValue("A"));
        sheet.SetCell(At(3, 3), new NumberValue(10));
        sheet.SetCell(At(4, 2), new TextValue("Below"));
        sheet.SetCell(At(4, 3), new TextValue("Below amount"));
        sheet.SetCell(At(4, 4), new TextValue("Side"));
        sheet.SetCell(At(5, 4), new TextValue("Side 2"));
        sheet.SetCell(At(6, 2), new TextValue("Far"));
        sheet.SetCell(At(8, 2), new TextValue("Lower header"));
        sheet.SetCell(At(9, 2), new TextValue("Lower data"));

        var table = new StructuredTableModel
        {
            Id = 1, Name = "Sales", DisplayName = "Sales",
            Range = new GridRange(At(2, 2), At(3, 3)),
            Columns = { new(1, "Item"), new(2, "Amount") }
        };
        var neighbor = new StructuredTableModel
        {
            Id = 2, Name = "Other", DisplayName = "Other",
            Range = new GridRange(At(4, 5), At(5, 6)),
            Columns = { new(1, "One"), new(2, "Two") }
        };
        var lower = new StructuredTableModel
        {
            Id = 3, Name = "Lower", DisplayName = "Lower",
            Range = new GridRange(At(8, 2), At(9, 3)),
            Columns = { new(1, "One"), new(2, "Two") }
        };
        sheet.StructuredTables.Add(table);
        sheet.StructuredTables.Add(neighbor);
        sheet.StructuredTables.Add(lower);
        var context = new TestCommandContext(workbook);

        var show = new SetStructuredTableTotalsRowCommand(sheet.Id, table.Id, true);
        show.Apply(context).Success.Should().BeTrue();
        sheet.GetValue(4, 2).Should().Be(new TextValue("Total"));
        sheet.GetCell(At(4, 3))!.FormulaText.Should().Be("SUBTOTAL(109,[Amount])");
        sheet.GetValue(5, 2).Should().Be(new TextValue("Below"));
        sheet.GetValue(5, 3).Should().Be(new TextValue("Below amount"));
        sheet.GetValue(7, 2).Should().Be(new TextValue("Far"));
        sheet.GetValue(4, 4).Should().Be(new TextValue("Side"));
        sheet.GetValue(5, 4).Should().Be(new TextValue("Side 2"));
        sheet.StructuredTables.Single(t => t.Id == 2).Range.Should().Be(neighbor.Range);
        sheet.StructuredTables.Single(t => t.Id == 3).Range.Should().Be(new GridRange(At(9, 2), At(10, 3)));
        sheet.GetValue(9, 2).Should().Be(new TextValue("Lower header"));

        var hide = new SetStructuredTableTotalsRowCommand(sheet.Id, table.Id, false);
        hide.Apply(context).Success.Should().BeTrue();
        sheet.GetValue(4, 2).Should().Be(new TextValue("Below"));
        sheet.GetValue(4, 3).Should().Be(new TextValue("Below amount"));
        sheet.GetValue(6, 2).Should().Be(new TextValue("Far"));
        sheet.GetValue(4, 4).Should().Be(new TextValue("Side"));
        sheet.GetValue(5, 4).Should().Be(new TextValue("Side 2"));
        sheet.StructuredTables.Single(t => t.Id == 2).Range.Should().Be(neighbor.Range);
        sheet.StructuredTables.Single(t => t.Id == 3).Range.Should().Be(lower.Range);
        sheet.GetValue(8, 2).Should().Be(new TextValue("Lower header"));

        hide.Revert(context);
        sheet.GetValue(5, 2).Should().Be(new TextValue("Below"));
        sheet.GetValue(4, 4).Should().Be(new TextValue("Side"));
        show.Revert(context);
        sheet.GetValue(4, 2).Should().Be(new TextValue("Below"));
        sheet.GetValue(6, 2).Should().Be(new TextValue("Far"));
    }
}
