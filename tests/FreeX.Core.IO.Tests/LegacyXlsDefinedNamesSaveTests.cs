using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The .xls writer wrote only new workbook-scoped range names: formula names, sheet-scoped names,
/// edits to names already in the file, print areas and print titles were dropped. Checked in
/// Excel: it opens the saved files with every name below, as written, and a hidden name and a
/// name's comment in an Excel-made file survive an edited save.
/// </summary>
public sealed class LegacyXlsDefinedNamesSaveTests
{
    [Fact]
    public void FormulaAndSheetScopedNames_AreWritten()
    {
        var workbook = new Workbook("names");
        var main = workbook.AddSheet("Main");
        var data = workbook.AddSheet("My Data");
        main.SetCell(new CellAddress(main.Id, 1, 1), new NumberValue(1));
        workbook.NamedFormulas["Gone"] = "#REF!";
        workbook.NamedFormulas["Mixed"] = "Main!$C$1+#REF!";
        workbook.NamedFormulas["Twice"] = "SUM(Main!$A$1:$A$3)*2";
        workbook.DefineNamedRange("Loc", Range(main, 3, 3, 3, 3));
        workbook.DefineNamedRange("Loc", Range(data, 2, 2, 2, 2), null, data.Id);
        workbook.DefineNamedFormula("LocF", "1+1", data.Id);

        var result = SaveAndLoad(workbook, out var warnings);

        warnings.Should().BeEmpty();
        result.NamedFormulas.Should().Contain("Gone", "#REF!")
            .And.Contain("Mixed", "Main!$C$1+#REF!")
            .And.Contain("Twice", "SUM(Main!$A$1:$A$3)*2");
        var reopenedData = result.GetSheet("My Data")!;
        result.NamedRanges["Loc"].Should().Be(Range(result.GetSheet("Main")!, 3, 3, 3, 3));
        result.ScopedNamedRanges[("Loc", reopenedData.Id)].Should().Be(Range(reopenedData, 2, 2, 2, 2));
        result.ScopedNamedFormulas[("LocF", reopenedData.Id)].Should().Be("1+1");
    }

    [Fact]
    public void NamesEditedAfterOpeningAnXls_KeepTheirEdits()
    {
        var workbook = new Workbook("names");
        var main = workbook.AddSheet("Main");
        main.SetCell(new CellAddress(main.Id, 1, 1), new NumberValue(1));
        workbook.DefineNamedRange("Moved", Range(main, 3, 3, 3, 3));
        workbook.DefineNamedRange("Deleted", Range(main, 5, 1, 6, 1));
        workbook.NamedFormulas["Twice"] = "SUM(Main!$A$1:$A$3)*2";
        workbook.DefineNamedRange("Kept", Range(main, 8, 8, 8, 8));
        var opened = SaveAndLoad(workbook, out _);
        var openedMain = opened.GetSheet("Main")!;

        // Only names change: a range moved, a range turned into #REF!, a formula edited.
        opened.DefineNamedRange("Moved", Range(openedMain, 5, 3, 5, 3));
        opened.NamedRanges.Remove("Deleted");
        opened.NamedFormulas["Deleted"] = "#REF!";
        opened.NamedFormulas["Twice"] = "SUM(Main!$A$1:$A$9)*3";

        var result = SaveAndLoad(opened, out var warnings);

        warnings.Should().BeEmpty();
        var resultMain = result.GetSheet("Main")!;
        result.NamedRanges["Moved"].Should().Be(Range(resultMain, 5, 3, 5, 3));
        result.NamedRanges.Should().NotContainKey("Deleted");
        result.NamedFormulas.Should().Contain("Deleted", "#REF!")
            .And.Contain("Twice", "SUM(Main!$A$1:$A$9)*3");
        result.NamedRanges["Kept"].Should().Be(Range(resultMain, 8, 8, 8, 8));
    }

    [Fact]
    public void ANameBiffCannotHold_IsReported_AndTheOthersAreWritten()
    {
        var workbook = new Workbook("names");
        var main = workbook.AddSheet("Main");
        main.SetCell(new CellAddress(main.Id, 1, 1), new NumberValue(1));
        workbook.NamedFormulas["Broken"] = "SUM(";
        workbook.NamedFormulas["Fine"] = "1+1";

        var result = SaveAndLoad(workbook, out var warnings);

        warnings.Should().ContainSingle().Which.Should().Contain("\"Broken\"");
        result.NamedFormulas.Should().NotContainKey("Broken");
        result.NamedFormulas.Should().Contain("Fine", "1+1");
    }

    [Fact]
    public void PrintAreasAndTitles_AreWritten_MovedAndCleared()
    {
        // Checked in Excel: Print_Area = Main!$A$2:$C$9,Main!$A$12:$B$14 and
        // Print_Titles = Main!$A:$B,Main!$1:$1; once cleared, the sheet has neither.
        var workbook = new Workbook("print");
        var main = workbook.AddSheet("Main");
        workbook.AddSheet("Other");
        main.SetCell(new CellAddress(main.Id, 1, 1), new NumberValue(1));
        main.SetPrintAreas([Range(main, 2, 1, 9, 3), Range(main, 12, 1, 14, 2)]);
        main.PrintTitleRows = new WorksheetRepeatRange(1, 1);
        main.PrintTitleColumns = new WorksheetRepeatRange(1, 2);

        var written = SaveAndLoad(workbook, out var warnings);
        warnings.Should().BeEmpty();
        var writtenMain = written.GetSheet("Main")!;
        writtenMain.PrintAreas.Should().Equal(Range(writtenMain, 2, 1, 9, 3), Range(writtenMain, 12, 1, 14, 2));
        writtenMain.PrintTitleRows.Should().Be(new WorksheetRepeatRange(1, 1));
        writtenMain.PrintTitleColumns.Should().Be(new WorksheetRepeatRange(1, 2));

        // As an insert above them moves them.
        writtenMain.SetPrintAreas([Range(writtenMain, 3, 1, 10, 3)]);
        writtenMain.PrintTitleRows = new WorksheetRepeatRange(2, 3);
        writtenMain.PrintTitleColumns = null;
        var moved = SaveAndLoad(written, out warnings);
        warnings.Should().BeEmpty();
        var movedMain = moved.GetSheet("Main")!;
        movedMain.PrintAreas.Should().Equal(Range(movedMain, 3, 1, 10, 3));
        movedMain.PrintTitleRows.Should().Be(new WorksheetRepeatRange(2, 3));
        movedMain.PrintTitleColumns.Should().BeNull();

        movedMain.SetPrintAreas([]);
        movedMain.PrintTitleRows = null;
        var cleared = SaveAndLoad(moved, out warnings);
        warnings.Should().BeEmpty();
        var clearedMain = cleared.GetSheet("Main")!;
        clearedMain.PrintAreas.Should().BeEmpty();
        clearedMain.PrintTitleRows.Should().BeNull();
        clearedMain.PrintTitleColumns.Should().BeNull();
    }

    [Fact]
    public void ClearingAPrintAreaBeforeOtherNames_KeepsTheirIndexes()
    {
        // Removing a NAME record would move every later name: =Later read as =Last. Checked in
        // Excel on a file it saved (Print_Area and Print_Titles before Zlist, a validation list on
        // =Zlist and a conditional format on =Later): after FreeX cleared both, Excel shows no
        // print area or titles and every formula, list and format on the same names.
        var workbook = new Workbook("print");
        var main = workbook.AddSheet("Main");
        main.SetCell(new CellAddress(main.Id, 1, 1), new NumberValue(1));
        main.SetPrintAreas([Range(main, 1, 1, 20, 6)]);
        main.PrintTitleRows = new WorksheetRepeatRange(1, 2);
        var withPrintNames = SaveAndLoad(workbook, out _);
        var sheet = withPrintNames.GetSheet("Main")!;
        withPrintNames.NamedFormulas["Early"] = "10";
        withPrintNames.NamedFormulas["Later"] = "20";
        withPrintNames.NamedFormulas["Last"] = "30";
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromFormula("Later"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Cell.FromFormula("Last*2"));
        var namesAfter = SaveAndLoad(withPrintNames, out _);
        var namesAfterSheet = namesAfter.GetSheet("Main")!;

        namesAfterSheet.SetPrintAreas([]);
        namesAfterSheet.PrintTitleRows = null;
        namesAfterSheet.SetCell(new CellAddress(namesAfterSheet.Id, 3, 1), Cell.FromFormula("Early+1"));
        var result = SaveAndLoad(namesAfter, out var warnings);

        warnings.Should().BeEmpty();
        var resultSheet = result.GetSheet("Main")!;
        resultSheet.PrintAreas.Should().BeEmpty();
        resultSheet.PrintTitleRows.Should().BeNull();
        result.NamedFormulas.Should().Contain("Early", "10").And.Contain("Later", "20").And.Contain("Last", "30");
        resultSheet.GetCell(new CellAddress(resultSheet.Id, 1, 1))!.FormulaText.Should().Be("Later");
        resultSheet.GetCell(new CellAddress(resultSheet.Id, 2, 1))!.FormulaText.Should().Be("Last*2");
        resultSheet.GetCell(new CellAddress(resultSheet.Id, 3, 1))!.FormulaText.Should().Be("Early+1");
    }

    [Fact]
    public void ACellFormula_CanUseANameCreatedInFreeX()
    {
        // The names were written after the cells, so =Fresh*2 was saved with no formula.
        var workbook = new Workbook("names");
        var main = workbook.AddSheet("Main");
        workbook.NamedFormulas["Fresh"] = "7";
        main.SetCell(new CellAddress(main.Id, 1, 1), Cell.FromFormula("Fresh*2"));

        var result = SaveAndLoad(workbook, out var warnings);

        warnings.Should().BeEmpty();
        var sheet = result.GetSheet("Main")!;
        sheet.GetCell(new CellAddress(sheet.Id, 1, 1))!.FormulaText.Should().Be("Fresh*2");
    }

    [Fact]
    public void ANameThatCannotBeWritten_LeavesNoRecordBehind()
    {
        // NPOI adds a function-name record for LET before it gives up on the formula.
        var workbook = new Workbook("names");
        var main = workbook.AddSheet("Main");
        main.SetCell(new CellAddress(main.Id, 1, 1), new NumberValue(1));
        workbook.NamedFormulas["Letty"] = "LET(x,1,x+1)";
        workbook.NamedFormulas["Fine"] = "1+1";

        var adapter = new LegacyXlsFileAdapter();
        using var saved = new MemoryStream();
        adapter.SaveWithWarnings(workbook, saved).Warnings.Should().ContainSingle().Which.Should().Contain("\"Letty\"");

        var biff = new NPOI.HSSF.UserModel.HSSFWorkbook(new MemoryStream(saved.ToArray()));
        Enumerable.Range(0, biff.NumberOfNames).Select(index => biff.GetNameAt(index).NameName)
            .Should().Equal("Fine");
    }

    [Fact]
    public void AnXlsSavedWithNoEdits_IsWrittenBackByteForByte()
    {
        var workbook = new Workbook("names");
        var main = workbook.AddSheet("Main");
        main.SetCell(new CellAddress(main.Id, 1, 1), new NumberValue(1));
        workbook.NamedFormulas["Twice"] = "SUM(Main!$A$1:$A$3)*2";
        workbook.DefineNamedFormula("LocF", "1+1", main.Id);
        main.SetPrintAreas([Range(main, 1, 1, 5, 5)]);
        main.PrintTitleRows = new WorksheetRepeatRange(1, 1);
        var adapter = new LegacyXlsFileAdapter();
        using var first = new MemoryStream();
        adapter.Save(workbook, first);
        first.Position = 0;
        var opened = adapter.Load(first);

        using var second = new MemoryStream();
        adapter.Save(opened, second);

        second.ToArray().Should().Equal(first.ToArray());
    }

    private static GridRange Range(Sheet sheet, uint row1, uint col1, uint row2, uint col2) =>
        new(new CellAddress(sheet.Id, row1, col1), new CellAddress(sheet.Id, row2, col2));

    [Fact]
    public void ANameThatUsesANameWrittenAfterIt_IsWritten()
    {
        var workbook = new Workbook("names");
        var main = workbook.AddSheet("Main");
        main.SetCell(new CellAddress(main.Id, 1, 1), new NumberValue(4));
        workbook.NamedFormulas["Zfirst"] = "Ysecond*2";
        workbook.NamedFormulas["Ysecond"] = "Main!$A$1+1";
        main.SetCell(new CellAddress(main.Id, 2, 1), Cell.FromFormula("Zfirst"));

        var result = SaveAndLoad(workbook, out var warnings);

        warnings.Should().BeEmpty();
        result.NamedFormulas.Should().Contain("Zfirst", "Ysecond*2").And.Contain("Ysecond", "Main!$A$1+1");
        var reopened = result.GetSheet("Main")!;
        reopened.GetCell(new CellAddress(reopened.Id, 2, 1))!.FormulaText.Should().Be("Zfirst");
    }

    private static Workbook SaveAndLoad(Workbook workbook, out IReadOnlyList<string> warnings)
    {
        var adapter = new LegacyXlsFileAdapter();
        using var saved = new MemoryStream();
        warnings = adapter.SaveWithWarnings(workbook, saved).Warnings.ToList();
        saved.Position = 0;
        return adapter.Load(saved);
    }
}
