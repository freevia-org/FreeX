using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Typing into a pivot report renames the caption under the cursor, as Excel does, and is undone in
/// one step; typing over a value is refused with Excel's message.
/// </summary>
public sealed class PivotCaptionTypingTests
{
    [Fact]
    public void TypingOverRowLabels_RenamesTheCaption_AndUndoPutsItBack()
    {
        using var session = CreateSessionWithPivot(out var sheet, out var pivot);
        var cell = Find(sheet, pivot, "Row Labels");
        session.SelectCell(cell);

        session.CommitCellText("Regions").Success.Should().BeTrue();

        sheet.GetValue(cell.Row, cell.Col).Should().Be(new TextValue("Regions"));
        pivot.RowHeaderCaption.Should().Be("Regions");

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(cell.Row, cell.Col).Should().Be(new TextValue("Row Labels"));
        pivot.RowHeaderCaption.Should().BeNull();
    }

    [Fact]
    public void TypingOverTheValueCaption_RenamesTheValueField()
    {
        using var session = CreateSessionWithPivot(out var sheet, out var pivot);
        session.SelectCell(Find(sheet, pivot, "Sum of Units"));

        session.CommitCellText("Units sold").Success.Should().BeTrue();

        pivot.DataFields.Single().Name.Should().Be("Units sold");
    }

    [Fact]
    public void TypingOverAValue_IsRefused()
    {
        using var session = CreateSessionWithPivot(out var sheet, out var pivot);
        var east = Find(sheet, pivot, "East");
        var value = new CellAddress(sheet.Id, east.Row, east.Col + 1);
        var before = sheet.GetValue(value.Row, value.Col);
        session.SelectCell(value);

        var result = session.CommitCellText("99");

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("We can't change this part of the PivotTable.");
        sheet.GetValue(value.Row, value.Col).Should().Be(before);
    }

    private static WorkbookSession CreateSessionWithPivot(out Sheet sheet, out PivotTableModel pivot)
    {
        var session = new WorkbookSessionFactory().CreateNew(240, 320);
        sheet = session.ActiveSheet;
        var id = sheet.Id;
        CellAddress At(string a1) => CellAddress.Parse(a1, id);
        string[] regions = ["Region", "East", "West", "North"];
        double[] units = [0, 10, 12, 5];
        for (var row = 0; row < regions.Length; row++)
        {
            sheet.SetCell(At($"A{row + 1}"), new TextValue(regions[row]));
            sheet.SetCell(At($"B{row + 1}"), row == 0 ? new TextValue("Units") : new NumberValue(units[row]));
        }

        session.ExecuteCommandPreservingSelection(new AddPivotTableCommand(
            id,
            GridRange.Parse("A1:B4", id),
            GridRange.Parse("E1:F5", id),
            "PivotTable1",
            rowFieldIndexes: [0],
            dataFieldIndexes: [1])).Success.Should().BeTrue();
        pivot = sheet.PivotTables.Single();
        return session;
    }

    private static CellAddress Find(Sheet sheet, PivotTableModel pivot, string text)
    {
        var rendered = pivot.LastRenderedRange!.Value;
        return rendered.AllCells().First(cell => sheet.GetValue(cell.Row, cell.Col) is TextValue { Value: var value } && value == text);
    }
}
