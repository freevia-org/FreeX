using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A workbook whose formulas use another workbook ([1]Sheet1!A1, as an .xlsx file holds them) is
/// saved as .xls with a SUPBOOK record for that workbook, as Excel writes it. The save used to throw
/// "No external workbook with name '1'".
/// </summary>
public sealed class XlsExternalLinkSaveTests
{
    private const string SourcePath = @"C:\Data\Reports\Source.xlsx";

    [Fact]
    public void FormulasUsingAnotherWorkbook_AreSavedWithItsLink()
    {
        var saved = Save(LinkedWorkbook());

        // How the loader shows the folder of a linked workbook is a separate matter; Excel shows
        // C:\Data\Reports\[Source.xlsx]Sheet1 for this file.
        var reloaded = Load(saved).Sheets[0];
        reloaded.GetCell(new CellAddress(reloaded.Id, 1, 1))!.FormulaText.Should().EndWith("Source.xlsx]Sheet1'!$A$1");
        reloaded.GetCell(new CellAddress(reloaded.Id, 2, 1))!.FormulaText.Should().StartWith("SUM(").And.EndWith("Source.xlsx]Sheet1'!$A$1:$A$3)");
    }

    [Fact]
    public void LinkRecords_AreWrittenAsExcelWritesThem()
    {
        var hssf = new HSSFWorkbook(new MemoryStream(Save(LinkedWorkbook())));
        var records = hssf.Workbook.Records.Cast<NPOI.HSSF.Record.Record>().ToList();

        // The path is encoded (0x01 marks an encoded path, 0x01 plus C the volume, 0x03 a folder
        // separator), with no leading NUL: Excel refuses a file whose SUPBOOK path has one.
        var external = records.OfType<NPOI.HSSF.Record.SupBookRecord>().Single(record => record.IsExternalReferences);
        var bytes = external.Serialize();
        var length = bytes[6] | bytes[7] << 8;
        System.Text.Encoding.Latin1.GetString(bytes, 9, length)
            .Should().Be("\u0001\u0001CData\u0003Reports\u0003Source.xlsx");

        // The internal SUPBOOK counts the workbook's sheets.
        records.OfType<NPOI.HSSF.Record.SupBookRecord>().Single(record => record.IsInternalReferences)
            .NumberOfSheets.Should().Be(2);

        // The cached value follows the link, so Excel keeps showing it without the other workbook.
        var index = records.IndexOf(external);
        records[index + 1].Should().BeOfType<NPOI.HSSF.Record.CRNCountRecord>();
        var crn = records[index + 2].Should().BeOfType<NPOI.HSSF.Record.CRNRecord>().Subject.Serialize();
        BitConverter.ToDouble(crn, 9).Should().Be(42);
    }

    private static Workbook LinkedWorkbook()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Links");
        workbook.AddSheet("Other");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = "[1]Sheet1!$A$1", Value = new NumberValue(42) });
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new Cell { FormulaText = "SUM([1]Sheet1!$A$1:$A$3)", Value = new NumberValue(42) });
        var link = new ExternalLinkModel
        {
            PackagePart = "xl/externalLinks/externalLink1.xml",
            TargetUri = new Uri(SourcePath).AbsoluteUri,
            TargetMode = "External",
        };
        link.SheetNames.Add("Sheet1");
        var cached = new ExternalCachedSheetModel { SheetId = 0 };
        cached.Values[(1, 1)] = new NumberValue(42);
        link.CachedSheetData.Add(cached);
        workbook.ExternalLinks.Add(link);
        return workbook;
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }
}
