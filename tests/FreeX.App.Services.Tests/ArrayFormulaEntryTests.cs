using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Ctrl+Shift+Enter enters a legacy array formula over the selection, as in Excel. FreeX used to
/// ignore the key, so the typed formula was lost.
/// </summary>
public sealed class ArrayFormulaEntryTests
{
    [Fact]
    public void CtrlShiftEnter_OverARange_EntersOneArrayFormula_ThatFillsTheRange_AndSavesAsAnArray()
    {
        var (session, sheet) = CreateSession();
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(10));
        }
        sheet.SetCell(new CellAddress(sheet.Id, 3, 6), new TextValue("old"));
        session.SelectRange(new GridRange(new CellAddress(sheet.Id, 2, 6), new CellAddress(sheet.Id, 4, 6)));

        session.CommitArrayFormulaAcrossSelection("=B2:B4*C2:C4").Success.Should().BeTrue();

        var anchor = sheet.GetCell(2, 6)!;
        anchor.FormulaText.Should().Be("B2:B4*C2:C4");
        anchor.LegacyArrayRows.Should().Be(3);
        anchor.LegacyArrayCols.Should().Be(1);
        sheet.GetValue(2, 6).Should().Be(new NumberValue(20));
        sheet.GetValue(3, 6).Should().Be(new NumberValue(30));
        sheet.GetValue(4, 6).Should().Be(new NumberValue(40));

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(3, 6).Should().Be(new TextValue("old"));
        sheet.GetCell(2, 6).Should().BeNull();
        session.RedoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(3, 6).Should().Be(new NumberValue(30));

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(session.Workbook, stream);
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        using var reader = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var ns = XNamespace.Get("http://schemas.openxmlformats.org/spreadsheetml/2006/main");
        var formula = XDocument.Load(reader).Descendants(ns + "c")
            .Single(c => (string?)c.Attribute("r") == "F2").Element(ns + "f")!;
        ((string?)formula.Attribute("t")).Should().Be("array");
        ((string?)formula.Attribute("ref")).Should().Be("F2:F4");
    }

    [Fact]
    public void CtrlShiftEnter_InOneCell_EntersASingleCellArrayFormula()
    {
        var (session, sheet) = CreateSession();
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(10));
        }
        session.SelectCell(new CellAddress(sheet.Id, 2, 7));

        session.CommitArrayFormulaAcrossSelection("=SUM(B2:B4*C2:C4)").Success.Should().BeTrue();

        sheet.GetCell(2, 7)!.LegacyArrayRows.Should().Be(1);
        sheet.GetValue(2, 7).Should().Be(new NumberValue(90));
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(2, 7).Should().BeNull();
    }

    [Theory]
    [InlineData(2u, 3u)]
    [InlineData(3u, 5u)]
    public void CtrlShiftEnter_OverPartOfAnExistingArray_RejectsWithoutChangingIt(uint firstRow, uint lastRow)
    {
        var (session, sheet) = CreateSession();
        for (uint row = 2; row <= 4; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));

        var originalRange = new GridRange(new CellAddress(sheet.Id, 2, 6), new CellAddress(sheet.Id, 4, 6));
        session.SelectRange(originalRange);
        session.CommitArrayFormulaAcrossSelection("=B2:B4*2").Success.Should().BeTrue();

        session.SelectRange(new GridRange(new CellAddress(sheet.Id, firstRow, 6), new CellAddress(sheet.Id, lastRow, 6)));
        session.CommitArrayFormulaAcrossSelection("=B2:B3*3").Success.Should().BeFalse();

        sheet.GetCell(2, 6)!.FormulaText.Should().Be("B2:B4*2");
        sheet.GetValue(2, 6).Should().Be(new NumberValue(4));
        sheet.GetValue(3, 6).Should().Be(new NumberValue(6));
        sheet.GetValue(4, 6).Should().Be(new NumberValue(8));
        sheet.GetCell(3, 6).Should().BeNull();
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(2, 6).Should().BeNull();
    }

    [Fact]
    public void CtrlShiftEnter_ReplacingAnEntireArray_PreservesMemberStyle_AndSupportsUndoRedo()
    {
        var (session, sheet) = CreateSession();
        for (uint row = 2; row <= 4; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));

        var range = new GridRange(new CellAddress(sheet.Id, 2, 6), new CellAddress(sheet.Id, 4, 6));
        session.SelectRange(range);
        session.CommitArrayFormulaAcrossSelection("=B2:B4*2").Success.Should().BeTrue();
        var style = session.Workbook.RegisterStyle(new CellStyle { Bold = true });
        sheet.SetStyleOnly(3, 6, style);

        session.CommitArrayFormulaAcrossSelection("=B2:B4*3").Success.Should().BeTrue();
        sheet.GetValue(3, 6).Should().Be(new NumberValue(9));
        sheet.GetCell(3, 6).Should().BeNull();
        sheet.GetStyleOnly(3, 6).Should().Be(style);

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(2, 6)!.FormulaText.Should().Be("B2:B4*2");
        sheet.GetValue(3, 6).Should().Be(new NumberValue(6));
        sheet.GetStyleOnly(3, 6).Should().Be(style);

        session.RedoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(2, 6)!.FormulaText.Should().Be("B2:B4*3");
        sheet.GetValue(3, 6).Should().Be(new NumberValue(9));
        sheet.GetStyleOnly(3, 6).Should().Be(style);
    }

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
