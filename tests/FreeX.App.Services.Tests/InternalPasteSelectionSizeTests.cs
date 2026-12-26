using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.App.Services.Tests;

public sealed class InternalPasteSelectionSizeTests
{
    [Theory]
    [InlineData(3, 3, 2)]
    [InlineData(1, 3, 2)]
    [InlineData(4, 4, 4)]
    public void PasteSelectsOnlyTheWrittenFootprint(int rows, int cols, int pastedSize)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        CellAddress At(uint row, uint col) => new(sheet.Id, row, col);
        sheet.SetCell(At(1, 1), new TextValue("a"));
        sheet.SetCell(At(2, 2), new TextValue("d"));
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, workbook.Name, "Opened.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        session.SelectRange(new GridRange(At(1, 1), At(2, 2)));
        var clipboard = session.CopySelectedRangeText();
        session.SelectRange(new GridRange(At(5, 5), At((uint)(4 + rows), (uint)(4 + cols))));
        var result = session.PasteSpecialClipboardAtActiveCell(clipboard, PasteCellsMode.All, default);
        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(new GridRange(At(5, 5), At((uint)(4 + pastedSize), (uint)(4 + pastedSize))), session.SelectedRange);
        Assert.Equal(new TextValue("d"), sheet.GetValue(At(6, 6)));
        if (pastedSize == 2) Assert.Null(sheet.GetCell(At(7, 5)));
        Assert.True(session.UndoLastEdit().Success);
        Assert.Null(sheet.GetCell(At(5, 5)));
    }
}
