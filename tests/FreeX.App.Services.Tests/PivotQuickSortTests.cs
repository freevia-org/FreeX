using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Data &gt; Sort A to Z / Z to A with the active cell in a pivot report sorts the pivot, as Excel
/// does: the field of the label under the cell, or the row items by the value under the cell. It
/// used to sort the report's cells as plain rows, which moved header and total rows into the body.
/// </summary>
public sealed class PivotQuickSortTests
{
    [Fact]
    public void SortZtoA_OnARowLabel_SortsTheRowFieldAndKeepsTheReport()
    {
        using var session = CreateSessionWithPivot(out var sheet, out var pivot);
        session.SelectCell(Find(sheet, pivot, "East"));

        session.SortSelectedRange(ascending: false).Success.Should().BeTrue();

        RowLabels(sheet, pivot).Should().Equal("Row Labels", "West", "North", "East", "Grand Total");
        pivot.Sorts.Should().ContainSingle().Which.Should().Be(
            new PivotSortModel(PivotSortTarget.Label, PivotSortDirection.Descending, FieldIndex: 0));

        session.UndoLastEdit().Success.Should().BeTrue();
        RowLabels(sheet, pivot).Should().Equal("Row Labels", "East", "North", "West", "Grand Total");
    }

    [Fact]
    public void SortAtoZ_OnAValue_SortsTheRowsByThatValue()
    {
        using var session = CreateSessionWithPivot(out var sheet, out var pivot);
        var east = Find(sheet, pivot, "East");
        session.SelectCell(new CellAddress(sheet.Id, east.Row, east.Col + 1));

        session.SortSelectedRange(ascending: true).Success.Should().BeTrue();

        // Units: East 30, North 5, West 12.
        RowLabels(sheet, pivot).Should().Equal("Row Labels", "North", "West", "East", "Grand Total");
    }

    [Fact]
    public void SortOnTheFilterArea_IsRefusedAndLeavesTheReport()
    {
        using var session = CreateSessionWithPivot(out var sheet, out var pivot);
        session.SelectCell(Find(sheet, pivot, "Row Labels") with { Row = PivotHeaderLayout.BodyStartRow(pivot) - 2 });

        // The filter cell is outside the rendered body, so it isn't a sort the pivot can take.
        var before = RowLabels(sheet, pivot);
        session.SortSelectedRange(ascending: false);
        RowLabels(sheet, pivot).Should().Equal(before);
    }

    private static WorkbookSession CreateSessionWithPivot(out Sheet sheet, out PivotTableModel pivot)
    {
        var session = new WorkbookSessionFactory().CreateNew(240, 320);
        sheet = session.ActiveSheet;
        var id = sheet.Id;
        CellAddress At(string a1) => CellAddress.Parse(a1, id);
        string[] regions = ["Region", "East", "West", "North", "East"];
        object[] products = ["Product", "Apples", "Pears", "Apples", "Pears"];
        double[] units = [0, 10, 12, 5, 20];
        for (var row = 0; row < regions.Length; row++)
        {
            sheet.SetCell(At($"A{row + 1}"), new TextValue(regions[row]));
            sheet.SetCell(At($"B{row + 1}"), new TextValue((string)products[row]));
            sheet.SetCell(At($"C{row + 1}"), row == 0 ? new TextValue("Units") : new NumberValue(units[row]));
        }

        session.ExecuteCommandPreservingSelection(new AddPivotTableCommand(
            id,
            GridRange.Parse("A1:C5", id),
            GridRange.Parse("F1:H6", id),
            "PivotTable1",
            rowFieldIndexes: [0],
            dataFieldIndexes: [2])).Success.Should().BeTrue();
        pivot = sheet.PivotTables.Single();
        pivot.PageFields.Add(new PivotFieldModel(1));
        session.ExecuteCommandPreservingSelection(new RefreshPivotTableCommand(id, pivot.Name)).Success.Should().BeTrue();
        return session;
    }

    private static CellAddress Find(Sheet sheet, PivotTableModel pivot, string text)
    {
        var rendered = pivot.LastRenderedRange!.Value;
        return rendered.AllCells().First(cell => sheet.GetValue(cell.Row, cell.Col) is TextValue { Value: var value } && value == text);
    }

    private static List<string> RowLabels(Sheet sheet, PivotTableModel pivot)
    {
        var rendered = pivot.LastRenderedRange!.Value;
        var labels = new List<string>();
        for (var row = PivotHeaderLayout.BodyStartRow(pivot); row <= rendered.End.Row; row++)
        {
            if (sheet.GetValue(row, rendered.Start.Col) is TextValue { Value: var text })
                labels.Add(text);
        }

        return labels;
    }
}
