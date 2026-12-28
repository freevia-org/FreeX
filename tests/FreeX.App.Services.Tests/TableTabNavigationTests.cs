using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Tab inside a table, as in Excel: the last column wraps to the next row's first column, and the
/// table's last cell adds a table row. FreeX used to move past the table, so the next value typed
/// widened the table sideways instead of adding a row.
/// </summary>
public sealed class TableTabNavigationTests
{
    [Fact]
    public void Tab_InLastColumn_WrapsToNextRow()
    {
        var (session, sheet) = CreateSessionWithTable(totalsRow: false);

        session.TryPlanTableTab(At(sheet, 2, 3), forward: true, out var target).Should().BeTrue();

        target.Should().Be(At(sheet, 3, 1));
        sheet.StructuredTables.Single().Range.End.Row.Should().Be(4u);
    }

    [Fact]
    public void Tab_InTheTablesLastCell_AddsARow_AndUndoRemovesIt()
    {
        var (session, sheet) = CreateSessionWithTable(totalsRow: false);

        session.TryPlanTableTab(At(sheet, 4, 3), forward: true, out var target).Should().BeTrue();

        target.Should().Be(At(sheet, 5, 1));
        sheet.StructuredTables.Single().Range.Should().Be(new GridRange(At(sheet, 1, 1), At(sheet, 5, 3)));
        sheet.GetCell(5, 3).Should().BeNull("the table style draws the new row; no cell formatting is written");
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.StructuredTables.Single().Range.End.Row.Should().Be(4u);
    }

    [Fact]
    public void ShiftTab_InFirstColumn_GoesToTheRowAbovesLastColumn()
    {
        var (session, sheet) = CreateSessionWithTable(totalsRow: false);

        session.TryPlanTableTab(At(sheet, 3, 1), forward: false, out var target).Should().BeTrue();

        target.Should().Be(At(sheet, 2, 3));
        session.TryPlanTableTab(At(sheet, 1, 1), forward: false, out _).Should().BeFalse();
    }

    [Fact]
    public void Tab_InMiddleColumns_OrWithATotalRow_MovesAsUsual()
    {
        var (session, sheet) = CreateSessionWithTable(totalsRow: true);

        session.TryPlanTableTab(At(sheet, 2, 2), forward: true, out _).Should().BeFalse();
        session.TryPlanTableTab(At(sheet, 4, 3), forward: true, out _).Should().BeFalse();
        sheet.StructuredTables.Single().Range.End.Row.Should().Be(4u);
    }

    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    private static (WorkbookSession Session, Sheet Sheet) CreateSessionWithTable(bool totalsRow)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        string[] headers = ["Item", "Qty", "Price"];
        for (uint col = 1; col <= 3; col++)
        {
            sheet.SetCell(At(sheet, 1, col), new TextValue(headers[col - 1]));
            for (uint row = 2; row <= 4; row++)
                sheet.SetCell(At(sheet, row, col), new NumberValue(row * col));
        }
        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Table1",
            DisplayName = "Table1",
            Range = new GridRange(At(sheet, 1, 1), At(sheet, 4, 3)),
            HeaderRowCount = 1,
            StyleName = "TableStyleMedium2",
            TotalsRowShown = totalsRow,
            TotalsRowCount = totalsRow ? 1 : null,
        };
        for (var index = 0; index < headers.Length; index++)
            table.Columns.Add(new StructuredTableColumnModel(index + 1, headers[index]));
        sheet.StructuredTables.Add(table);
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        return (session, sheet);
    }
}
