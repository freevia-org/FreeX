using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>Typing over a pivot's row item renames it, as Excel does, and is undone in one step.</summary>
public sealed class PivotItemTypingTests
{
    [Fact]
    public void TypingOverARowItem_RenamesIt_AndUndoPutsItBack()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var id = sheet.Id;
        string[] regions = ["Region", "East", "West"];
        for (var row = 0; row < regions.Length; row++)
        {
            sheet.SetCell(CellAddress.Parse($"A{row + 1}", id), new TextValue(regions[row]));
            sheet.SetCell(CellAddress.Parse($"B{row + 1}", id), row == 0 ? new TextValue("Units") : new NumberValue(row));
        }

        session.ExecuteCommandPreservingSelection(new AddPivotTableCommand(
            id, GridRange.Parse("A1:B3", id), GridRange.Parse("E1:F4", id), "PivotTable1",
            rowFieldIndexes: [0], dataFieldIndexes: [1])).Success.Should().BeTrue();
        var pivot = sheet.PivotTables.Single();
        var east = pivot.LastRenderedRange!.Value.AllCells()
            .First(cell => sheet.GetValue(cell.Row, cell.Col) is TextValue { Value: "East" });
        session.SelectCell(east);

        session.CommitCellText("Oriente").Success.Should().BeTrue();
        sheet.GetValue(east.Row, east.Col).Should().Be(new TextValue("Oriente"));

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(east.Row, east.Col).Should().Be(new TextValue("East"));
        pivot.RowFields.Single().ItemStates.Should().BeNull();
    }
}
