using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Links to other workbooks whose address is a web address, a folder path or a name with an
/// apostrophe. Saved as .xls, a web address became the formulas' values; an .xls with such links
/// saved as .xlsx kept the path inside the formulas, and Excel would not open the file.
/// </summary>
public sealed class ExternalLinkPathTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace PackageRels = "http://schemas.openxmlformats.org/package/2006/relationships";

    [Fact]
    public void AWebAddress_IsKeptInAnXls()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var link = new ExternalLinkModel { TargetUri = "https://example.com/files/Data%20v2.xlsx", TargetMode = "External" };
        link.SheetNames.Add("Sheet1");
        workbook.ExternalLinks.Add(link);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = "[1]Sheet1!$A$1", Value = new NumberValue(42) });

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);
        var loaded = new LegacyXlsFileAdapter().Load(new MemoryStream(stream.ToArray()));

        result.Warnings.Should().BeEmpty();
        var cell = loaded.Sheets[0].GetCell(new CellAddress(loaded.Sheets[0].Id, 1, 1))!;
        cell.FormulaText.Should().Be("'[https://example.com/files/Data v2.xlsx]Sheet1'!$A$1");
        cell.Value.Should().Be(new NumberValue(42));
    }

    [Theory]
    [InlineData("'[Budget.xlsx]Sheet1'!$A$1", "Budget.xlsx")]
    [InlineData("'[O''Brien\\Bob''s data.xlsx]Sheet1'!$A$1", "O'Brien/Bob's%20data.xlsx")]
    [InlineData("'[C:\\Data\\Budget 2.xlsx]Sheet1'!$A$1", "file:///C:\\Data\\Budget%202.xlsx")]
    [InlineData("'[\\\\server\\share\\Budget.xlsx]Sheet1'!$A$1", "file:///\\\\server\\share\\Budget.xlsx")]
    [InlineData("'[https://example.com/files/Budget.xlsx]Sheet1'!$A$1", "https://example.com/files/Budget.xlsx")]
    [InlineData("'[My Budget.xlsx]Sheet1'!$A$1", "My%20Budget.xlsx")]
    [InlineData("'[Data/My Budget.xlsx]Sheet1'!$A$1", "Data/My%20Budget.xlsx")]
    // Paths as an opened .xls gives them: from the root of the drive, with forward slashes.
    [InlineData("'[C:Data/O''Brien x.xlsx]Sheet1'!$A$1", "file:///C:\\Data\\O'Brien%20x.xlsx")]
    [InlineData("'[\\\\server/share/Budget.xlsx]Sheet1'!$A$1", "file:///\\\\server\\share\\Budget.xlsx")]
    public void ALinkedWorkbook_IsWrittenAsAnExternalReference(string formula, string target)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Data");
        sheet.SetFormula(new CellAddress(sheet.Id, 1, 1), formula);

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        using var archive = new ZipArchive(new MemoryStream(stream.ToArray()));

        var worksheet = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        worksheet.Descendants(Main + "f").Single().Value.Should().Be("'[1]Sheet1'!$A$1");
        var rels = XDocument.Load(archive.GetEntry("xl/externalLinks/_rels/externalLink1.xml.rels")!.Open());
        rels.Descendants(PackageRels + "Relationship").Single().Attribute("Target")!.Value.Should().Be(target);
    }
}
