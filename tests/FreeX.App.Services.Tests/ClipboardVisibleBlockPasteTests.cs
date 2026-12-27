using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Excel pastes a copied filtered range, or a multiple selection such as Go To Special > Visible
/// cells only, as one solid block, and pastes a multiple selection's formulas as values.
/// </summary>
public sealed class ClipboardVisibleBlockPasteTests
{
    [Fact]
    public void VisibleCellsOnlySelection_AroundAHiddenRow_PastesAsOneBlockOfValues()
    {
        var (session, sheet) = CreateSession();
        object[,] data = { { "Item", "Qty" }, { "Pear", 3 }, { "Apple", 12 }, { "Fig", 7 } };
        for (uint row = 1; row <= 4; row++)
        for (uint col = 1; col <= 2; col++)
            Set(sheet, row, col, data[row - 1, col - 1]);
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new TextValue("Total"));
        sheet.SetCell(new CellAddress(sheet.Id, 5, 2), Cell.FromFormula("SUM(B2:B4)"));
        sheet.GetCell(5, 2)!.Value = new NumberValue(22);
        sheet.HiddenRows.Add(3);

        session.SelectRanges(
            Range(sheet, "A4:B5"),
            [Range(sheet, "A1:B2"), Range(sheet, "A4:B5")]);
        var text = session.CopySelectedRangeText();
        session.SelectCell(new CellAddress(sheet.Id, 1, 9));
        session.PasteClipboardTextAtActiveCell(text).Success.Should().BeTrue();

        sheet.GetValue(2, 9).Should().Be(new TextValue("Pear"));
        sheet.GetValue(3, 9).Should().Be(new TextValue("Fig"));
        sheet.GetValue(4, 9).Should().Be(new TextValue("Total"));
        sheet.GetCell(5, 9).Should().BeNull();
        sheet.GetCell(4, 10)!.HasFormula.Should().BeFalse("a multiple-selection copy pastes formulas as values");
        sheet.GetValue(4, 10).Should().Be(new NumberValue(22));
    }

    [Fact]
    public void FilteredCopy_RebasesFormulasToTheirPastedPosition()
    {
        var (session, sheet) = CreateSession();
        for (uint row = 1; row <= 3; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), Cell.FromFormula($"A{row}*2"));
        }
        sheet.FilterHiddenRows.Add(2);

        session.SelectRange(Range(sheet, "A1:B3"));
        var text = session.CopySelectedRangeText();
        session.SelectCell(new CellAddress(sheet.Id, 1, 4));
        session.PasteClipboardTextAtActiveCell(text).Success.Should().BeTrue();

        sheet.GetValue(2, 4).Should().Be(new NumberValue(3));
        sheet.GetCell(2, 5)!.FormulaText.Should().Be("D2*2", "the formula follows the row it was pasted into");
    }

    private static void Set(Sheet sheet, uint row, uint col, object value) =>
        sheet.SetCell(new CellAddress(sheet.Id, row, col), value is string text ? new TextValue(text) : new NumberValue(Convert.ToDouble(value)));

    private static GridRange Range(Sheet sheet, string a1) => GridRange.Parse(a1, sheet.Id);

    private static (WorkbookSession Session, Sheet Sheet) CreateSession()
    {
        var workbook = new Workbook("Book");
        workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        return (session, workbook.Sheets.Single());
    }
}
