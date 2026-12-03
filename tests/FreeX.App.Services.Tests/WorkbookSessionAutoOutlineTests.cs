using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionAutoOutlineTests
{
    private static (WorkbookSession Session, Sheet Sheet) Create()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        for (uint r = 1; r <= 3; r++)
            sheet.SetCell(new CellAddress(sheet.Id, r, 1), new NumberValue(r));
        sheet.SetFormula(new CellAddress(sheet.Id, 4, 1), "SUM(A1:A3)");
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        return (session, sheet);
    }

    [Fact]
    public void AutoOutlineSelection_OutlinesWholeSheetFromSingleCellAndIsUndoable()
    {
        var (session, sheet) = Create();
        session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 3), new CellAddress(sheet.Id, 1, 3)));

        var result = session.AutoOutlineSelection();

        result.Success.Should().BeTrue();
        sheet.RowOutlineLevels.Keys.Should().BeEquivalentTo([1u, 2u, 3u]);
        session.CanUndo.Should().BeTrue();

        session.UndoLastEdit();
        sheet.RowOutlineLevels.Should().BeEmpty();
    }

    [Fact]
    public void AutoOutlineSelection_ReportsExcelMessageWhenNothingToOutline()
    {
        var (session, sheet) = Create();
        sheet.ClearCell(new CellAddress(sheet.Id, 4, 1));

        var result = session.AutoOutlineSelection();

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("Cannot create an outline.");
    }
}
