using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;
using NPOI.POIFS.FileSystem;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An Excel 5 module is a sheet of its own in an .xls file (a BOF of type VBModule), which Excel
/// keeps when it saves the file. NPOI skipped it but kept its place in the sheet list, so every
/// later sheet was read under the name of the sheet before it, the last sheet was lost, and a save
/// wrote a file Excel could not open.
/// </summary>
public sealed class XlsModuleSheetTests
{
    [Fact]
    public void EverySheetIsReadUnderItsOwnName_AndTheModuleIsHidden()
    {
        var result = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(WorkbookWithAModule()));

        var sheets = result.Workbook.Sheets;
        result.Warnings.Should().BeEmpty();
        sheets.Select(sheet => sheet.Name).Should().Equal("First", "Module1", "Last");
        sheets[1].IsVeryHidden.Should().BeTrue();
        sheets[1].CellCount.Should().Be(0);
        sheets[2].GetValue(1, 1).Should().Be(new NumberValue(7));
        sheets[0].GetCell(new CellAddress(sheets[0].Id, 1, 2))!.FormulaText.Should().Be("Last!A1");
    }

    [Fact]
    public void ASave_KeepsTheModuleAsTheFileHasIt()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(WorkbookWithAModule()));
        var first = workbook.Sheets[0];
        first.SetCell(new CellAddress(first.Id, 2, 1), new NumberValue(5));

        using var saved = new MemoryStream();
        var save = adapter.SaveWithWarnings(workbook, saved);
        var reloaded = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(saved.ToArray()));

        save.Warnings.Should().BeEmpty();
        reloaded.Warnings.Should().BeEmpty();
        reloaded.Workbook.Sheets.Select(sheet => sheet.Name).Should().Equal("First", "Module1", "Last");
        reloaded.Workbook.Sheets[0].GetValue(2, 1).Should().Be(new NumberValue(5));
        reloaded.Workbook.Sheets[2].GetValue(1, 1).Should().Be(new NumberValue(7));
        // Excel does not open a module with a cell table (DIMENSIONS, INDEX).
        ModuleRecords(saved.ToArray()).Should().Equal(BOFRecord.sid, HeaderRecord.sid, FooterRecord.sid,
            HCenterRecord.sid, VCenterRecord.sid, PrintSetupRecord.sid, WindowTwoRecord.sid, EOFRecord.sid);
    }

    [Fact]
    public void ASaveAfterASave_KeepsTheModule()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(WorkbookWithAModule()));
        var first = workbook.Sheets[0];
        using var once = new MemoryStream();
        first.SetCell(new CellAddress(first.Id, 2, 1), new NumberValue(5));
        adapter.SaveWithWarnings(workbook, once);
        using var twice = new MemoryStream();
        first.SetCell(new CellAddress(first.Id, 3, 1), new NumberValue(6));
        adapter.SaveWithWarnings(workbook, twice);

        var reloaded = new LegacyXlsFileAdapter().Load(new MemoryStream(twice.ToArray()));

        reloaded.Sheets.Select(sheet => sheet.Name).Should().Equal("First", "Module1", "Last");
        reloaded.Sheets[0].GetValue(3, 1).Should().Be(new NumberValue(6));
        ModuleRecords(twice.ToArray()).Should().HaveCount(8);
    }

    // A workbook as Excel 97 and later save one with an Excel 5 module: First, the module, Last.
    // The module's substream is written the way FreeX writes one, which is the way Excel does.
    private static byte[] WorkbookWithAModule()
    {
        using var hssf = new HSSFWorkbook();
        var first = hssf.CreateSheet("First");
        var module = (HSSFSheet)hssf.CreateSheet("Module1");
        var last = hssf.CreateSheet("Last");
        last.CreateRow(0).CreateCell(0).SetCellValue(7);
        first.CreateRow(0).CreateCell(1).SetCellFormula("Last!A1");
        hssf.SetSheetVisibility(1, NPOI.SS.UserModel.SheetVisibility.VeryHidden);
        module.Sheet.Records.RemoveAll(record => record is not (BOFRecord or HeaderRecord or FooterRecord or HCenterRecord or VCenterRecord or PrintSetupRecord or WindowTwoRecord or EOFRecord
            or DimensionsRecord or NPOI.HSSF.Record.Aggregates.RowRecordsAggregate or NPOI.HSSF.Record.Aggregates.PageSettingsBlock));
        LegacyXlsFileAdapter.WriteModuleSheetsAsModules([module]).Should().BeTrue();
        using var file = new MemoryStream();
        hssf.Write(file);
        ModuleRecords(file.ToArray()).Should().HaveCount(8, "the fixture's module is written as Excel writes one");
        return file.ToArray();
    }

    // The record ids of the file's module substream, read from the BOF of type VBModule.
    private static List<int> ModuleRecords(byte[] file)
    {
        var fileSystem = new POIFSFileSystem(new MemoryStream(file));
        using var input = fileSystem.CreateDocumentInputStream("Workbook");
        using var copy = new MemoryStream();
        input.CopyTo(copy);
        var stream = copy.ToArray();
        var records = new List<int>();
        var inModule = false;
        for (var offset = 0; offset + 4 <= stream.Length;)
        {
            var sid = BitConverter.ToUInt16(stream, offset);
            var length = BitConverter.ToUInt16(stream, offset + 2);
            if (sid == BOFRecord.sid && BitConverter.ToUInt16(stream, offset + 6) == 0x0006)
                inModule = true;
            if (inModule)
            {
                records.Add(sid);
                if (sid == EOFRecord.sid)
                    break;
            }

            offset += 4 + length;
        }

        return records;
    }
}
