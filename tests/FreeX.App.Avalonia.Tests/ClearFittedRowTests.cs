using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class ClearFittedRowTests
{
    [Fact]
    public void ClearingKeepsManualHeightAndFitsToRemainingCells()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        sheet.DefaultRowHeight = 20;
        sheet.DefaultColumnWidth = 8;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var a = new CellAddress(sheet.Id, 1, 1);
        var b = new CellAddress(sheet.Id, 1, 2);
        session.SelectRange(new GridRange(b, b));
        Assert.True(session.SetSelectedRangeWrapText(true).Success);
        Assert.True(session.CommitCellText("short wrapped text").Success);
        var remainingHeight = sheet.RowHeights[1];
        session.SelectRange(new GridRange(a, a));
        Assert.True(session.SetSelectedRangeWrapText(true).Success);
        Assert.True(session.CommitCellText(string.Join(" ", Enumerable.Repeat("long text", 12))).Success);
        Assert.True(sheet.RowHeights[1] > remainingHeight);
        Assert.True(session.ClearSelectedRangeContents().Success);
        Assert.Equal(remainingHeight, sheet.RowHeights[1]);

        sheet.RowHeights[1] = 60;
        sheet.AutoFitRowHeights.Remove(1);
        session.SelectRange(new GridRange(b, b));
        Assert.True(session.ClearSelectedRangeContents().Success);
        Assert.Equal(60, sheet.RowHeights[1]);
    }

    [Theory]
    [InlineData("contents")]
    [InlineData("active")]
    [InlineData("all")]
    [InlineData("formats")]
    public void ClearingRefitsRowsInTheSameUndoStep(string operation)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        sheet.DefaultRowHeight = 20;
        sheet.DefaultColumnWidth = 8;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var address = new CellAddress(sheet.Id, 1, 1);
        session.SelectRange(new GridRange(address, address));
        Assert.True(session.SetSelectedRangeWrapText(true).Success);
        Assert.True(session.CommitCellText(string.Join(" ", Enumerable.Repeat("wrapped text", 12))).Success);
        var fitted = sheet.RowHeights[1];
        Assert.True(fitted > sheet.DefaultRowHeight);

        var result = operation switch
        {
            "contents" => session.ClearSelectedRangeContents(),
            "active" => session.ClearActiveCellContents(),
            "all" => session.ClearSelectedRangeAll(),
            _ => session.ClearSelectedRangeFormats()
        };
        Assert.True(result.Success);
        Assert.Equal(sheet.DefaultRowHeight, sheet.RowHeights.GetValueOrDefault(1u, sheet.DefaultRowHeight));
        Assert.True(session.UndoLastEdit().Success);
        Assert.Equal(fitted, sheet.RowHeights[1]);
        Assert.True(session.RedoLastEdit().Success);
        Assert.Equal(sheet.DefaultRowHeight, sheet.RowHeights.GetValueOrDefault(1u, sheet.DefaultRowHeight));
    }
}
