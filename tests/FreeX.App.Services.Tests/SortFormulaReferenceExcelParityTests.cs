using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Sort and Remove Duplicates move rows that hold formulas. Excel (COM-verified) shifts each
/// moved formula's unqualified relative references by the distance it moved, but leaves every
/// reference that names a sheet, even the formula's own sheet, where it is.
/// </summary>
public sealed class SortFormulaReferenceExcelParityTests
{
    [Fact]
    public void Sort_LeavesSheetQualifiedReferencesWhereTheyAre()
    {
        using var session = CreateSession(out var sheet);
        Type(session, sheet, ("A2", "3"), ("B2", "=G2"), ("A3", "1"), ("B3", "=Sheet1!G3"), ("A4", "2"), ("B4", "=Sheet2!A4"),
            ("A5", "4"), ("B5", "=SUM(Sheet2!A1:A5)"), ("A6", "5"), ("B6", "=G$6+Sheet2!$A6"));

        session.ExecuteCommandPreservingSelection(new SortCommand(sheet.Id, GridRange.Parse("A2:B6", sheet.Id), 0, true)).Success.Should().BeTrue();

        Formulas(sheet, 2, 6).Should().Equal("Sheet1!G3", "Sheet2!A4", "G4", "SUM(Sheet2!A1:A5)", "G$6+Sheet2!$A6");
    }

    [Fact]
    public void Sort_StillShiftsUnqualifiedRelativeReferences()
    {
        using var session = CreateSession(out var sheet);
        Type(session, sheet, ("A2", "2"), ("B2", "=G2*2"), ("A3", "1"), ("B3", "=G3*2"));

        session.ExecuteCommandPreservingSelection(new SortCommand(sheet.Id, GridRange.Parse("A2:B3", sheet.Id), 0, true)).Success.Should().BeTrue();

        Formulas(sheet, 2, 3).Should().Equal("G2*2", "G3*2");
    }

    [Fact]
    public void RemoveDuplicates_LeavesSheetQualifiedReferencesWhereTheyAre()
    {
        using var session = CreateSession(out var sheet);
        Type(session, sheet, ("A2", "1"), ("B2", "=G2"), ("A3", "1"), ("B3", "=G3"), ("A4", "2"), ("B4", "=G4+Sheet2!A4"),
            ("A5", "3"), ("B5", "=Sheet1!G5&B4"));

        session.ExecuteCommandPreservingSelection(new RemoveDuplicateRowsCommand(sheet.Id, GridRange.Parse("A2:B5", sheet.Id), [0])).Success.Should().BeTrue();

        Formulas(sheet, 2, 4).Should().Equal("G2", "G3+Sheet2!A4", "Sheet1!G5&B3");
    }

    private static IEnumerable<string?> Formulas(Sheet sheet, uint first, uint last) =>
        Enumerable.Range((int)first, (int)(last - first + 1))
            .Select(row => sheet.GetCell(new CellAddress(sheet.Id, (uint)row, 2))?.FormulaText);

    private static void Type(WorkbookSession session, Sheet sheet, params (string Cell, string Text)[] entries)
    {
        foreach (var (cell, text) in entries)
        {
            session.SelectCell(CellAddress.Parse(cell, sheet.Id));
            session.CommitCellText(text).Success.Should().BeTrue();
        }
    }

    private static WorkbookSession CreateSession(out Sheet sheet)
    {
        var session = new WorkbookSessionFactory().CreateNew(240, 320);
        sheet = session.ActiveSheet;
        var sheetId = sheet.Id;
        session.AddSheet().Success.Should().BeTrue();
        var sheet2 = session.Workbook.Sheets.First(candidate => candidate.Id != sheetId);
        sheet2.Name.Should().Be("Sheet2");
        for (uint row = 1; row <= 6; row++)
        {
            sheet2.SetCell(new CellAddress(sheet2.Id, row, 1), new NumberValue(row * 100));
            sheet.SetCell(new CellAddress(sheetId, row, 7), new TextValue("g" + row));
        }

        session.SelectSheet(sheetId);
        return session;
    }
}
