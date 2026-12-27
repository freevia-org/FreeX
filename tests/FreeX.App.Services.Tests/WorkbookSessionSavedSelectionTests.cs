using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionSavedSelectionTests
{
    [Fact]
    public void OpeningAWorkbook_RestoresTheSavedAreasOfEverySheet()
    {
        var workbook = CreateWorkbook();
        var first = workbook.GetSheetAt(0);
        var second = workbook.GetSheetAt(1);
        SaveSelection(first, "D4", "A1:B2", "D4:E5");
        SaveSelection(second, "C3", "C3:C9");

        var session = Open(workbook);

        session.ActiveCell.Should().Be(CellAddress.Parse("D4", first.Id));
        session.SelectedRange.Should().Be(Area(first, "D4:E5"));
        session.SelectedRanges.Should().Equal(Area(first, "A1:B2"), Area(first, "D4:E5"));

        session.SelectSheet(second.Id);
        session.ActiveCell.Should().Be(CellAddress.Parse("C3", second.Id));
        session.SelectedRanges.Should().Equal(Area(second, "C3:C9"));
    }

    [Fact]
    public void OpeningAWorkbook_IgnoresSavedAreasWithoutTheActiveCell()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.GetSheetAt(0);
        SaveSelection(sheet, "H8", "A1:B2", "D4:E5");

        var session = Open(workbook);

        session.ActiveCell.Should().Be(CellAddress.Parse("H8", sheet.Id));
        session.SelectedRanges.Should().Equal(Area(sheet, "H8:H8"));
    }

    [Fact]
    public void ReconcileViewStateForSave_StoresEverySelectedArea()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.GetSheetAt(0);
        var session = Open(workbook);
        GridRange[] areas = [Area(sheet, "A1:B2"), Area(sheet, "D4:E5")];

        session.SelectRanges(areas[1], areas);
        session.ReconcileViewStateForSave();

        sheet.SavedSelectionRanges.Should().Equal(areas);
        sheet.SavedSelectionRanges.Should().Contain(range =>
            range.Contains(new CellAddress(sheet.Id, sheet.ActiveRow!.Value, sheet.ActiveCol!.Value)));

        session.SelectCell(CellAddress.Parse("G7", sheet.Id));
        session.ReconcileViewStateForSave();
        sheet.SavedSelectionRanges.Should().Equal(Area(sheet, "G7:G7"));
    }

    private static Workbook CreateWorkbook()
    {
        var workbook = new Workbook("Book");
        workbook.AddSheet("Sheet1");
        workbook.AddSheet("Sheet2");
        workbook.ActiveSheetIndex = 0;
        return workbook;
    }

    private static WorkbookSession Open(Workbook workbook) =>
        new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.xlsx", "Opened .xlsx.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);

    private static void SaveSelection(Sheet sheet, string activeCell, params string[] areas)
    {
        var active = CellAddress.Parse(activeCell, sheet.Id);
        sheet.ActiveRow = active.Row;
        sheet.ActiveCol = active.Col;
        sheet.SavedSelectionRanges = areas.Select(area => Area(sheet, area)).ToArray();
    }

    private static GridRange Area(Sheet sheet, string reference)
    {
        var parts = reference.Split(':');
        return new GridRange(CellAddress.Parse(parts[0], sheet.Id), CellAddress.Parse(parts[1], sheet.Id));
    }
}
