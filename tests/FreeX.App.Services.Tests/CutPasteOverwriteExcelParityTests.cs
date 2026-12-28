using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Cut and paste writes over the destination cells. Excel (COM-verified) turns every formula
/// reference to an overwritten cell into #REF!, shrinks a range that loses a whole edge strip,
/// and leaves a range that holds the whole destination block alone.
/// </summary>
public sealed class CutPasteOverwriteExcelParityTests
{
    [Theory]
    [InlineData("A2:A3", "C2", "C2", "#REF!")]
    [InlineData("A2:A3", "C2", "SUM(C2:C3)", "SUM(#REF!)")]
    [InlineData("A2:A3", "C2", "SUM(C1:C2)", "SUM(C1:C1)")]
    [InlineData("A2:A3", "C2", "SUM(C3:C8)", "SUM(C4:C8)")]
    [InlineData("A2:A3", "C2", "SUM(C1:C3)", "SUM(C1:C3)")]
    [InlineData("A2:A3", "C2", "SUM(C1:C8)", "SUM(C1:C8)")]
    [InlineData("A2:A3", "C5", "SUM(C1:C5)", "SUM(C1:C4)")]
    [InlineData("A2:A3", "C2", "SUM(B2:D3)", "SUM(B2:D3)")]
    [InlineData("A2:A3", "A5", "SUM(A1:A5)", "SUM(A1:A4)")]
    [InlineData("A2:A3", "A5", "SUM(A6:A8)", "SUM(A7:A8)")]
    [InlineData("A2:A3", "A5", "A2", "A5")]
    [InlineData("A2:A3", "A3", "A4", "#REF!")]
    [InlineData("A2:A3", "A3", "SUM(A4:A6)", "SUM(A5:A6)")]
    [InlineData("A2:A3", "A3", "SUM(A1:A4)", "SUM(A1:A4)")]
    [InlineData("A1:B1", "A3", "SUM(A3:D3)", "SUM(A3:D3)")]
    [InlineData("A1:B1", "C3", "SUM(D3:F3)", "SUM(E3:F3)")]
    [InlineData("A1:B1", "C3", "SUM(A3:C3)", "SUM(A3:B3)")]
    [InlineData("A1:B1", "C3", "D3", "#REF!")]
    [InlineData("A2:B3", "C2", "SUM(C3:D8)", "SUM(C4:D8)")]
    public void FormulasThatPointedAtTheDestinationMatchExcel(string cut, string paste, string formula, string expected)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        for (uint row = 1; row <= 12; row++)
            for (uint col = 1; col <= 10; col++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 100 + col));

        Type(session, sheet, "L1", "=" + formula);
        CutPaste(session, sheet, cut, sheet, paste);

        sheet.GetCell(CellAddress.Parse("L1", sheet.Id))!.FormulaText.Should().Be(expected);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(CellAddress.Parse("L1", sheet.Id))!.FormulaText.Should().Be(formula);
    }

    /// <summary>
    /// A range with one corner in a block that moves straight along one axis, where the range is no
    /// wider than the block across that axis. All results are Excel's (COM).
    /// </summary>
    [Theory]
    [InlineData("A2:A3", "A5", "SUM(A2:A7)", "SUM(A4:A7)")]
    [InlineData("A2:A3", "A5", "SUM(A3:A7)", "SUM(A6:A7)")]
    [InlineData("A2:A3", "A5", "SUM(A2:A5)", "SUM(A4:A6)")]
    [InlineData("A2:A3", "A5", "SUM(A3:A4)", "SUM(A3:A4)")]
    [InlineData("A2:A3", "A5", "SUM(A1:A2)", "SUM(A1:A5)")]
    [InlineData("A2:A3", "A3", "SUM(A2:A4)", "SUM(A3:A4)")]
    [InlineData("A2:A3", "A4", "SUM(A3:A5)", "SUM(A4:A5)")]
    [InlineData("A2:A3", "A1", "SUM(A1:A3)", "SUM(A1:A2)")]
    [InlineData("A3:A5", "A1", "SUM(A2:A6)", "SUM(A4:A6)")]
    [InlineData("A1:A2", "A7", "SUM(A1:A7)", "SUM(A3:A8)")]
    [InlineData("A4:A5", "A2", "SUM(A3:A6)", "SUM(A4:A6)")]
    [InlineData("A4:A5", "A6", "SUM(A1:A6)", "SUM(A1:A5)")]
    [InlineData("A2", "A6", "SUM(A2:A7)", "SUM(A3:A7)")]
    [InlineData("B4:C5", "B7", "SUM(B4:C9)", "SUM(B6:C9)")]
    [InlineData("B4:C5", "B7", "SUM(B4:B9)", "SUM(B6:B9)")]
    [InlineData("B4:C5", "B7", "SUM(A4:C9)", "SUM(A4:C9)")]
    [InlineData("B4:C5", "B7", "SUM(B1:C4)", "SUM(B1:C7)")]
    [InlineData("B4:C5", "B6", "SUM(B4:C7)", "SUM(B6:C7)")]
    [InlineData("B4", "B7", "SUM(B4:C9)", "SUM(B4:C9)")]
    [InlineData("D2:E2", "G2", "SUM(D2:J2)", "SUM(F2:J2)")]
    [InlineData("D2:E2", "G2", "SUM(E2:G2)", "SUM(F2:H2)")]
    [InlineData("D2:E2", "G2", "SUM(A2:D2)", "SUM(A2:G2)")]
    [InlineData("D2:E3", "G2", "SUM(D2:J2)", "SUM(F2:J2)")]
    public void RangesPartlyInABlockMovedAlongItsOwnColumnOrRowMatchExcel(string cut, string paste, string formula, string expected) =>
        FormulasThatPointedAtTheDestinationMatchExcel(cut, paste, formula, expected);

    [Fact]
    public void CutToAnotherSheetMakesReferencesToTheOverwrittenCellsRef()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var sheetId = sheet.Id;
        session.AddSheet().Success.Should().BeTrue();
        var sheet2 = session.Workbook.Sheets.First(candidate => candidate.Id != sheetId);
        sheet2.SetCell(new CellAddress(sheet2.Id, 1, 1), new NumberValue(100));
        session.SelectSheet(sheetId);
        Type(session, sheet, "A1", "1");
        Type(session, sheet, "G1", "=Sheet2!A1");
        Type(session, sheet, "G2", "=A1");

        CutPaste(session, sheet, "A1", sheet2, "A1");

        sheet.GetCell(CellAddress.Parse("G1", sheetId))!.FormulaText.Should().Be("Sheet2!#REF!");
        sheet.GetCell(CellAddress.Parse("G2", sheetId))!.FormulaText.Should().Be("Sheet2!A1");
    }

    private static void CutPaste(WorkbookSession session, Sheet from, string cut, Sheet to, string paste)
    {
        session.SelectSheet(from.Id);
        session.SelectRange(GridRange.Parse(cut.Contains(':') ? cut : cut + ":" + cut, from.Id));
        var clipboard = session.TryCutSelectedRangeText();
        session.SelectSheet(to.Id);
        session.SelectCell(CellAddress.Parse(paste, to.Id));
        session.PasteClipboardTextAtActiveCell(clipboard.Text, clipboardMarker: session.OwnedCellClipboardMarker).Success.Should().BeTrue();
        session.SelectSheet(from.Id);
    }

    private static void Type(WorkbookSession session, Sheet sheet, string cell, string text)
    {
        session.SelectCell(CellAddress.Parse(cell, sheet.Id));
        session.CommitCellText(text).Success.Should().BeTrue();
    }
}
