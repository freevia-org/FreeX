using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An .xls keeps the values it last read from linked workbooks (CRN records). Saved as .xlsx,
/// they were left out, and Excel showed #REF! for every linked formula until the links were updated.
/// Editing such an .xls also saved every formula that used a link as its value.
/// </summary>
public sealed class XlsExternalLinkCacheTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void LinksReadFromAnXls_KeepTheirAddressSheetsAndValues()
    {
        var loaded = Load(SaveXls(LinkedWorkbook()));

        var link = loaded.ExternalLinks.Should().ContainSingle().Subject;
        link.TargetUri.Should().Be(@"C:\Data\Budget 2.xlsx");
        link.SheetNames.Should().Equal("Sheet1", "Totals");
        link.TryGetCachedValue("Sheet1", 1, 1, out var number).Should().BeTrue();
        number.Should().Be(new NumberValue(42));
        link.TryGetCachedValue("Sheet1", 2, 1, out var text).Should().BeTrue();
        text.Should().Be(new TextValue("txt"));
    }

    [Fact]
    public void AnXlsSavedAsXlsx_KeepsTheLinkedValues()
    {
        var loaded = Load(SaveXls(LinkedWorkbook()));
        loaded.Sheets[0].GetCell(new CellAddress(loaded.Sheets[0].Id, 1, 1))!.FormulaText.Should().Be(@"'[C:\Data\Budget 2.xlsx]Sheet1'!$A$1");

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(loaded, stream);
        using var archive = new ZipArchive(new MemoryStream(stream.ToArray()));
        var externalLink = XDocument.Load(archive.GetEntry("xl/externalLinks/externalLink1.xml")!.Open());

        externalLink.Descendants(Main + "sheetName").Select(name => name.Attribute("val")!.Value).Should().Equal("Sheet1", "Totals");
        var cells = externalLink.Descendants(Main + "cell").ToDictionary(cell => cell.Attribute("r")!.Value, cell => cell.Element(Main + "v")!.Value);
        cells.Should().Contain("A1", "42").And.Contain("A2", "txt");
        var worksheet = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        worksheet.Descendants(Main + "f").First().Value.Should().Be("'[1]Sheet1'!$A$1");
    }

    [Fact]
    public void AnXlsSavedAgain_KeepsOneLinkRecord()
    {
        var saved = SaveXls(Load(SaveXls(LinkedWorkbook())));

        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        hssf.Workbook.Records.Cast<NPOI.HSSF.Record.Record>().OfType<SupBookRecord>().Count(record => record.IsExternalReferences).Should().Be(1);
        Load(saved).ExternalLinks.Should().ContainSingle();
    }

    [Theory]
    [InlineData(@"C:\Data\Budget 2.xlsx")]
    [InlineData(@"O'Brien\Bob's data.xlsx")]
    [InlineData("https://example.com/files/Data v2.xlsx")]
    public void LinkedFormulasInAnEditedXls_StayFormulas(string path)
    {
        var target = path.Contains("://", StringComparison.Ordinal) ? path.Replace(" ", "%20") : path;
        var workbook = LinkedWorkbook(target);
        var loaded = Load(SaveXls(workbook));
        var sheet = loaded.Sheets[0];
        var first = sheet.GetCell(new CellAddress(sheet.Id, 1, 1))!.FormulaText!;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new Cell { FormulaText = first + "+1", Value = new NumberValue(43) });

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(loaded, stream);
        var reloaded = Load(stream.ToArray()).Sheets[0];

        result.Warnings.Should().BeEmpty();
        var quoted = path.Replace("'", "''");
        reloaded.GetCell(new CellAddress(reloaded.Id, 1, 1))!.FormulaText.Should().Be($"'[{quoted}]Sheet1'!$A$1");
        reloaded.GetCell(new CellAddress(reloaded.Id, 1, 2))!.FormulaText.Should().Be($"'[{quoted}]Sheet1'!$A$1+1");
    }

    [Fact]
    public void ABookWithAnApostrophe_AndASheetWithASpace_StaysAFormulaWhenEdited()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Data");
        var link = new ExternalLinkModel { TargetUri = @"\\server\share\O'Brien v2.xlsx", TargetMode = "External" };
        link.SheetNames.Add("Data Sheet");
        workbook.ExternalLinks.Add(link);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = "'[1]Data Sheet'!$A$1", Value = new NumberValue(42) });
        var loaded = Load(SaveXls(workbook));
        var edited = loaded.Sheets[0];
        edited.SetCell(new CellAddress(edited.Id, 5, 5), new Cell { Value = new NumberValue(1) });

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(loaded, stream);
        var reloaded = Load(stream.ToArray()).Sheets[0];

        result.Warnings.Should().BeEmpty();
        reloaded.GetCell(new CellAddress(reloaded.Id, 1, 1))!.FormulaText.Should().EndWith("O''Brien v2.xlsx]Data Sheet'!$A$1");
    }

    [Fact]
    public void ALinkWithMoreThan65535CachedValues_KeepsThemAll_InRecordsExcelCanRead()
    {
        var workbook = LinkedWorkbook();
        var cached = workbook.ExternalLinks[0].CachedSheetData[0];
        for (uint row = 1; row <= 7_000; row++)
            for (uint col = 1; col <= 10; col++)
                cached.Values[(row, col)] = new NumberValue(row * 100 + col);

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        // One record for each run of neighbouring cells in a row, as Excel writes them; one for
        // each cell overflowed the 16-bit count and left the rest of the file unreadable.
        result.Warnings.Should().BeEmpty();
        using var hssf = new HSSFWorkbook(new MemoryStream(stream.ToArray()));
        var records = hssf.Workbook.Records.Cast<NPOI.HSSF.Record.Record>().ToList();
        var count = records.OfType<CRNCountRecord>().Should().ContainSingle().Subject;
        count.NumberOfCRNs.Should().Be(7_000);
        records.OfType<CRNRecord>().Should().HaveCount(7_000);
        var link = Load(stream.ToArray()).ExternalLinks.Should().ContainSingle().Subject;
        link.CachedSheetData[0].Values.Should().HaveCount(70_000);
        link.TryGetCachedValue("Sheet1", 6_543, 7, out var value).Should().BeTrue();
        value.Should().Be(new NumberValue(654_307));
    }

    [Fact]
    public void CachedValuesBeyondWhatTheFormatHolds_AreNamedInAWarning()
    {
        var workbook = LinkedWorkbook();
        var cached = workbook.ExternalLinks[0].CachedSheetData[0];
        cached.Values.Clear();
        // Cells apart from each other need a record each: 65,536 rows of two make 131,072.
        for (uint row = 1; row <= 65_536; row++)
        {
            cached.Values[(row, 1)] = new NumberValue(row);
            cached.Values[(row, 3)] = new NumberValue(row);
        }

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Should().ContainSingle().Which.Should()
            .StartWith("[xls-limits]: 98,305 values kept from a linked workbook could not be saved");
        Load(stream.ToArray()).ExternalLinks[0].CachedSheetData[0].Values.Should().HaveCount(32_767);
    }

    private static Workbook LinkedWorkbook(string target = "file:///C:\\Data\\Budget%202.xlsx")
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Data");
        var link = new ExternalLinkModel { TargetUri = target, TargetMode = "External" };
        link.SheetNames.Add("Sheet1");
        link.SheetNames.Add("Totals");
        var cached = new ExternalCachedSheetModel { SheetId = 0 };
        cached.Values[(1, 1)] = new NumberValue(42);
        cached.Values[(2, 1)] = new TextValue("txt");
        link.CachedSheetData.Add(cached);
        workbook.ExternalLinks.Add(link);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = "[1]Sheet1!$A$1", Value = new NumberValue(42) });
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new Cell { FormulaText = "[1]Sheet1!$A$2", Value = new TextValue("txt") });
        return workbook;
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] SaveXls(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }
}
