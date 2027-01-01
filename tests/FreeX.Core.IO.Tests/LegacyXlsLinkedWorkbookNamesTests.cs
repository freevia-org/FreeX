using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An .xlsx workbook whose formulas use a name in another workbook ('Book.xlsx'!Total) is saved
/// as .xls with an EXTERNNAME record for each of that workbook's names, as Excel writes them, so
/// the formulas stay formulas. They used to be saved as their values, and a chart over a range in
/// the other workbook made the whole save fail with "No external workbook with name '1'".
/// </summary>
public sealed class LegacyXlsLinkedWorkbookNamesTests
{
    [Fact]
    public void FormulasUsingNamesInALinkedWorkbook_StayFormulas()
    {
        var (file, warnings) = Save(LinkedWorkbook());

        warnings.Should().BeEmpty();
        var sheet = Load(file).Sheets[0];
        Formula(sheet, 1).Should().EndWith("!Total");
        Formula(sheet, 2).Should().EndWith("Data2'!Local");
        Formula(sheet, 3).Should().StartWith("SUM(").And.EndWith("!Vals)");
        Formula(sheet, 4).Should().EndWith("!Rate*2");
    }

    [Fact]
    public void NameRecords_AreWrittenAsExcelWritesThem()
    {
        var (file, _) = Save(LinkedWorkbook());
        var records = new HSSFWorkbook(new MemoryStream(file)).Workbook.Records.Cast<NPOI.HSSF.Record.Record>().ToList();

        // After the linked workbook's SUPBOOK, one EXTERNNAME for each of its names. The bytes of
        // Total, Local and Vals are those of Excel 365's own .xls save of a workbook linking to
        // such names; Local belongs to the second sheet, so it gives that sheet (1-based).
        var book = records.FindIndex(record => record is NPOI.HSSF.Record.SupBookRecord { IsExternalReferences: true });
        var names = records.Skip(book + 1).TakeWhile(record => record is NPOI.HSSF.Record.ExternalNameRecord)
            .Select(record => Convert.ToHexString(record.Serialize())).ToList();
        names.Should().Equal(
            "230011000000000000000500546F74616C02001C17",
            "2300180000000200000005004C6F63616C09003A0100010000000000",
            "23001B00000000000000040056616C730D003B000000000000030000000000",
            "23001700000000000000040052617465" + "0900" + "1F" + Convert.ToHexString(BitConverter.GetBytes(0.08)));

        // The formulas name them through the EXTERNSHEET entry for the whole workbook.
        var hssf = new HSSFWorkbook(new MemoryStream(file));
        var tokens = ((HSSFCell)hssf.GetSheetAt(0).GetRow(0).GetCell(0)).CellValueRecord as NPOI.HSSF.Record.Aggregates.FormulaRecordAggregate;
        var nameX = tokens!.FormulaTokens.OfType<NPOI.SS.Formula.PTG.NameXPtg>().Single();
        hssf.Workbook.GetFirstSheetIndexFromExternSheetIndex(nameX.SheetRefIndex).Should().Be(-2);
    }

    [Fact]
    public void ChartOverARangeInALinkedWorkbook_DoesNotStopTheSave()
    {
        var workbook = LinkedWorkbook();
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Item"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Amount"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("a"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new TextValue("b"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new NumberValue(2));
        // The series is the linked workbook's range, as a chart over one is read from an .xlsx file.
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 2), new CellAddress(sheet.Id, 3, 3)),
            VerbatimSeriesFormulas = [new ChartSeriesVerbatimFormulas(0, "[1]Data!$A$1:$A$2", null, null)],
        });

        var (file, _) = Save(workbook);

        var reloaded = Load(file).Sheets[0];
        Formula(reloaded, 1).Should().EndWith("!Total");
        reloaded.GetCell(new CellAddress(reloaded.Id, 2, 3))!.Value.Should().Be(new NumberValue(1));
    }

    private static string Formula(Sheet sheet, uint row) =>
        sheet.GetCell(new CellAddress(sheet.Id, row, 1))!.FormulaText!;

    private static Workbook LinkedWorkbook()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Main");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = "[1]!Total", Value = new NumberValue(50) });
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new Cell { FormulaText = "[1]Data2!Local", Value = new NumberValue(5) });
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new Cell { FormulaText = "SUM([1]!Vals)", Value = new NumberValue(50) });
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new Cell { FormulaText = "[1]!Rate*2", Value = new NumberValue(0.16) });
        var link = new ExternalLinkModel
        {
            PackagePart = "xl/externalLinks/externalLink1.xml",
            TargetUri = new Uri(@"C:\Data\Reports\Source.xlsx").AbsoluteUri,
            TargetMode = "External",
        };
        link.SheetNames.Add("Data");
        link.SheetNames.Add("Data2");
        link.DefinedNames.Add(new ExternalDefinedNameModel { Name = "Total", RefersTo = "#REF!" });
        link.DefinedNames.Add(new ExternalDefinedNameModel { Name = "Local", RefersTo = "='Data2'!$A$1", SheetId = 1 });
        link.DefinedNames.Add(new ExternalDefinedNameModel { Name = "Vals", RefersTo = "='Data'!$A$1:$A$4" });
        link.DefinedNames.Add(new ExternalDefinedNameModel { Name = "Rate", RefersTo = "=0.08" });
        var cached = new ExternalCachedSheetModel { SheetId = 0 };
        cached.Values[(1, 1)] = new NumberValue(42);
        cached.Values[(2, 1)] = new NumberValue(8);
        link.CachedSheetData.Add(cached);
        workbook.ExternalLinks.Add(link);
        return workbook;
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static (byte[] File, IReadOnlyList<string> Warnings) Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);
        return (stream.ToArray(), result.Warnings);
    }
}
