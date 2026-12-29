using System.IO.Compression;
using System.Text;
using FluentAssertions;
using FreeX.ExcelE2E;

namespace FreeX.App.Host.Tests;

public sealed class ExcelE2ERuleSnapshotTests
{
    [Fact]
    public void RulesCompareFormulasDifferentialStylesAndValidationMessages()
    {
        var original = Read("A1>5", "FF112233", "Choose a value", "1");
        var changedFormula = Read("A1>6", "FF112233", "Choose a value", "1");
        var changedStyle = Read("A1>5", "FF445566", "Choose a value", "1");
        var changedPrompt = Read("A1>5", "FF112233", "Different prompt", "1");
        var changedFlag = Read("A1>5", "FF112233", "Choose a value", "0");

        original.Should().HaveCount(2);
        changedFormula.Single(f => f.Kind == "condFormat").Value.Should()
            .NotBe(original.Single(f => f.Kind == "condFormat").Value);
        changedStyle.Single(f => f.Kind == "condFormat").Value.Should()
            .NotBe(original.Single(f => f.Kind == "condFormat").Value);
        changedPrompt.Single(f => f.Kind == "validation").Value.Should()
            .NotBe(original.Single(f => f.Kind == "validation").Value);
        changedFlag.Single(f => f.Kind == "validation").Value.Should()
            .NotBe(original.Single(f => f.Kind == "validation").Value);
    }

    [Fact]
    public void RuleComparisonResolvesDifferentialStyleIdsAndNormalizesDefaults()
    {
        var first = Read("A1>5", "FF112233", "Choose a value", "0");
        var second = Read("=A1>5", "FF112233", "Choose a value", "false", alternateStyleIndex: true);

        second.Should().Equal(first);
    }

    [Fact]
    public void ExtendedRulesAreComparedEvenWhenLegacyFallbackIsUnchanged()
    {
        var first = Read("A1>5", "FF112233", "Choose a value", "0", extendedValue: "10");
        var second = Read("A1>5", "FF112233", "Choose a value", "0", extendedValue: "20");

        first.Should().Contain(f => f.Kind == "condFormatExtended");
        first.Should().Contain(f => f.Kind == "validationExtended");
        second.Single(f => f.Kind == "condFormatExtended").Value.Should()
            .NotBe(first.Single(f => f.Kind == "condFormatExtended").Value);
        second.Single(f => f.Kind == "validationExtended").Value.Should()
            .NotBe(first.Single(f => f.Kind == "validationExtended").Value);
    }

    private static IReadOnlyList<WorkbookRuleSnapshot.Fact> Read(
        string formula, string color, string prompt, string allowBlank, bool alternateStyleIndex = false,
        string? extendedValue = null)
    {
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string package = "http://schemas.openxmlformats.org/package/2006/relationships";
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), Encoding.UTF8);
                writer.Write(content);
            }

            Add("xl/workbook.xml", $"""<workbook xmlns="{main}" xmlns:r="{rel}"><sheets><sheet name="Sheet1" r:id="rId1"/></sheets></workbook>""");
            Add("xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="{package}"><Relationship Id="rId1" Target="worksheets/sheet1.xml"/></Relationships>""");
            var style = $"""<dxf><font><color rgb="{color}"/></font></dxf>""";
            Add("xl/styles.xml", $"""<styleSheet xmlns="{main}"><dxfs>{(alternateStyleIndex ? "<dxf/>" : "")}{style}</dxfs></styleSheet>""");
            var extension = extendedValue is null ? "" : $"""
                <extLst><ext uri="test"><x:conditionalFormatting xmlns:x="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main" xmlns:m="http://schemas.microsoft.com/office/excel/2006/main">
                  <x:cfRule type="expression" priority="1"><x:formula>{extendedValue}</x:formula></x:cfRule><m:sqref>C1</m:sqref>
                </x:conditionalFormatting><x:dataValidation xmlns:x="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main" type="whole">
                  <x:formula1><m:f xmlns:m="http://schemas.microsoft.com/office/excel/2006/main">{extendedValue}</m:f></x:formula1>
                </x:dataValidation></ext></extLst>
                """;
            Add("xl/worksheets/sheet1.xml", $"""
                <worksheet xmlns="{main}">
                  <conditionalFormatting sqref="A1:A5"><cfRule type="expression" priority="7" dxfId="{(alternateStyleIndex ? 1 : 0)}" stopIfTrue="0"><formula>{formula}</formula></cfRule></conditionalFormatting>
                  <dataValidations><dataValidation type="list" sqref="B1:B5" allowBlank="{allowBlank}" prompt="{prompt}"><formula1>Choices</formula1></dataValidation></dataValidations>
                  {extension}
                </worksheet>
                """);
        }
        stream.Position = 0;
        return WorkbookRuleSnapshot.Read(stream);
    }
}
