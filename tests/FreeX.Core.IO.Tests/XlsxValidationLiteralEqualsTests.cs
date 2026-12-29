using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxValidationLiteralEqualsTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("\"\"\"Ready\"\",Done\"", "\"Ready\"")]
    [InlineData("\"He said \"\"Hi\"\",Done\"", "He said \"Hi\"")]
    public void LoadEditSave_InlineListWithEscapedQuotes_PreservesItemsAndFormula(string formula, string firstItem)
    {
        using var source = CreateSourceWithListFormula(formula);
        var adapter = new XlsxFileAdapter();
        var loaded = adapter.Load(source);
        var sheet = loaded.GetSheetAt(0);
        var rule = sheet.DataValidations.Should().ContainSingle().Which;
        DataValidationService.GetListItems(rule, sheet, loaded).Should().Equal(firstItem, "Done");
        XlsxDataValidationClosedXmlMapper.NormalizeListFormulaForSave(rule.Formula1!).Should().Be(formula);

        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new TextValue("Edited"));
        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);
        saved.Position = 0;
        using var result = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true);
        using var sheetXml = result.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XDocument.Load(sheetXml).Descendants(Ns + "formula1").Single().Value.Should().Be(formula);
    }

    private static MemoryStream CreateSourceWithListFormula(string formula)
    {
        var workbook = new Workbook("Validation");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1)),
            Type = DvType.List,
            Formula1 = "Ready,Done"
        });
        var source = XlsxPackageTestHelper.SaveWorkbook(workbook);
        source.Position = 0;
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument xml;
            using (var stream = entry.Open())
                xml = XDocument.Load(stream);
            xml.Descendants(Ns + "formula1").Single().Value = formula;
            entry.Delete();
            using var output = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
            xml.Save(output);
        }
        source.Position = 0;
        return source;
    }

    [Fact]
    public void LoadEditSave_InlineListStartingWithEquals_RemainsQuotedLiteral()
    {
        var workbook = new Workbook("Validation");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1)),
            Type = DvType.List,
            Formula1 = "\"Ready,Done\""
        });

        using var source = XlsxPackageTestHelper.SaveWorkbook(workbook);
        source.Position = 0;
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument xml;
            using (var stream = entry.Open())
                xml = XDocument.Load(stream);
            xml.Descendants(Ns + "formula1").Single().Value = "\"=Ready,Done\"";
            entry.Delete();
            using var output = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
            xml.Save(output);
        }

        source.Position = 0;
        var adapter = new XlsxFileAdapter();
        var loaded = adapter.Load(source);
        var loadedSheet = loaded.GetSheetAt(0);
        var rule = loadedSheet.DataValidations.Should().ContainSingle().Which;
        rule.Formula1.Should().Be("\"=Ready,Done\"");
        DataValidationService.GetListItems(rule, loadedSheet, loaded).Should().Equal("=Ready", "Done");
        XlsxDataValidationClosedXmlMapper.NormalizeListFormulaForSave(rule.Formula1!)
            .Should().Be("\"=Ready,Done\"");
        loadedSheet.SetCell(new CellAddress(loadedSheet.Id, 5, 1), new TextValue("Edited"));
        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);
        saved.Position = 0;
        using var result = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true);
        using var sheetXml = result.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XDocument.Load(sheetXml).Descendants(Ns + "formula1").Single().Value
            .Should().Be("\"=Ready,Done\"");
    }
}
