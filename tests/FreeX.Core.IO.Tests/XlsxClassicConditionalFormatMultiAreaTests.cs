using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxClassicConditionalFormatMultiAreaTests
{
    [Fact]
    public void FullSave_FormulaRuleKeepsOneMultiAreaAnchor()
    {
        var workbook = new Workbook("Conditional formats");
        var sheet = workbook.AddSheet("Sheet1");
        GridRange Range(uint column) => new(new CellAddress(sheet.Id, 1, column), new CellAddress(sheet.Id, 5, column));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Range(1),
            AdditionalRanges = [Range(3)],
            RuleType = CfRuleType.Formula,
            FormulaText = "A1>0",
            Priority = 1,
            FormatIfTrue = new CellStyle { Bold = true }
        });

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        using (var xml = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open())
        {
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var rules = XDocument.Load(xml).Root!.Elements(ns + "conditionalFormatting").ToList();
            rules.Should().ContainSingle();
            rules[0].Attribute("sqref")!.Value.Should().Be("A1:A5 C1:C5");
            rules[0].Element(ns + "cfRule")!.Element(ns + "formula")!.Value.Should().Be("A1>0");
        }
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var rule = loaded.Sheets.Single().ConditionalFormats.Should().ContainSingle().Which;
        rule.AdditionalRanges.Should().ContainSingle();
        rule.FormulaText.Should().Be("A1>0");

        using var resaved = new MemoryStream();
        adapter.Save(loaded, resaved);
        resaved.Position = 0;
        using var resavedZip = new ZipArchive(resaved, ZipArchiveMode.Read);
        using var resavedXml = resavedZip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XNamespace resavedNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var resavedRule = XDocument.Load(resavedXml).Root!.Elements(resavedNs + "conditionalFormatting")
            .Should().ContainSingle().Which;
        resavedRule.Attribute("sqref")!.Value.Should().Be("A1:A5 C1:C5");
        resavedRule.Element(resavedNs + "cfRule")!.Element(resavedNs + "formula")!.Value.Should().Be("A1>0");
    }
}
