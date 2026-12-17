using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxFormulaPrefixLiteralTests
{
    [Theory]
    [InlineData("\"_xlfn.TEST\"", "\"_xlfn.TEST\"")]
    [InlineData("IF(TRUE,\"a \"\"_xlws.X\"\" _xleta.Y\",_xlfn.SUM(A1))",
        "IF(TRUE,\"a \"\"_xlws.X\"\" _xleta.Y\",SUM(A1))")]
    [InlineData("'Sheet _xlfn.Name'!A1+_xlfn.SUM(B1)",
        "'Sheet _xlfn.Name'!A1+SUM(B1)")]
    [InlineData("_xlfn.Sheet!A1+_XLFN._XLWS.FILTER(B1:B3,C1:C3)",
        "_xlfn.Sheet!A1+FILTER(B1:B3,C1:C3)")]
    [InlineData("Table1[[#Headers],[_xlfn.Name]]+_xleta.SUM(A1)",
        "Table1[[#Headers],[_xlfn.Name]]+SUM(A1)")]
    [InlineData("'O''Brien _xlws.Name'!A1+my_xlfn.Name",
        "'O''Brien _xlws.Name'!A1+my_xlfn.Name")]
    public void Normalize_PreservesLiteralsAndSheetNames(string formula, string expected)
    {
        XlsxClosedXmlCellMapper.NormalizeFormulaText(formula).Should().Be(expected);
    }

    [Fact]
    public void LoadEditSaveReload_PreservesLiteralAndQuotedSheetName()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet _xlfn.Name");
        sheet.SetFormula(new CellAddress(sheet.Id, 1, 1), "SUM(B1)");
        using var source = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, source);

        source.Position = 0;
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument xml;
            using (var stream = entry.Open())
                xml = XDocument.Load(stream);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            xml.Descendants(ns + "f").Single().Value =
                "IF(TRUE,\"literal _xlfn.TEST \"\"_xlws.X\"\"\",'Sheet _xlfn.Name'!A1)";
            entry.Delete();
            using var output = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
            xml.Save(output);
        }

        source.Position = 0;
        var adapter = new XlsxFileAdapter();
        var loaded = adapter.Load(source);
        var loadedSheet = loaded.GetSheetAt(0);
        const string expected = "IF(TRUE,\"literal _xlfn.TEST \"\"_xlws.X\"\"\",'Sheet _xlfn.Name'!A1)";
        loadedSheet.GetCell(1, 1)!.FormulaText.Should().Be(expected);
        loadedSheet.SetFormula(new CellAddress(loadedSheet.Id, 2, 1), "SUM(B1)");
        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);
        saved.Position = 0;
        adapter.Load(saved).GetSheetAt(0).GetCell(1, 1)!.FormulaText.Should().Be(expected);
    }
}
