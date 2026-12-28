using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A conditional format that explicitly turns bold or italic off (Excel writes <c>&lt;i val="0"/&gt;</c>)
/// un-italicises an italic cell, so the explicit off survives the save and a reload.
/// </summary>
public sealed class ConditionalFormatExplicitOffToggleTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData(CfRuleType.CellValue)]
    [InlineData(CfRuleType.Formula)]
    public void ExplicitOffToggles_AreWrittenAndReadBack(CfRuleType ruleType)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(20));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 1)),
            Priority = 1,
            RuleType = ruleType,
            Operator = ruleType == CfRuleType.Formula ? default : CfOperator.GreaterThan,
            Value1 = ruleType == CfRuleType.Formula ? null : "10",
            FormulaText = ruleType == CfRuleType.Formula ? "$A1>10" : null,
            FormatIfTrue = new CellStyle { Bold = true, DxfBold = true, DxfItalic = false },
        });

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            int dxfId;
            using (var sheetEntry = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open())
                dxfId = int.Parse(XDocument.Load(sheetEntry).Descendants(Ns + "cfRule").Single().Attribute("dxfId")!.Value);
            using var entry = archive.GetEntry("xl/styles.xml")!.Open();
            var font = XDocument.Load(entry).Descendants(Ns + "dxf").ElementAt(dxfId).Element(Ns + "font")!;
            font.Element(Ns + "b").Should().NotBeNull();
            font.Element(Ns + "b")!.Attribute("val")?.Value.Should().NotBe("0");
            font.Element(Ns + "i").Should().NotBeNull();
            font.Element(Ns + "i")!.Attribute("val")!.Value.Should().Be("0");
        }

        stream.Position = 0;
        var style = new XlsxFileAdapter().Load(stream).Sheets[0].ConditionalFormats.Single().FormatIfTrue!;
        style.Bold.Should().BeTrue();
        style.DxfItalic.Should().BeFalse();
    }
}
