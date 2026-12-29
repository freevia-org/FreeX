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

    private static IReadOnlyList<WorkbookRuleSnapshot.Fact> Read(
        string formula, string color, string prompt, string allowBlank, bool alternateStyleIndex = false)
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
            Add("xl/worksheets/sheet1.xml", $"""
                <worksheet xmlns="{main}">
                  <conditionalFormatting sqref="A1:A5"><cfRule type="expression" priority="7" dxfId="{(alternateStyleIndex ? 1 : 0)}" stopIfTrue="0"><formula>{formula}</formula></cfRule></conditionalFormatting>
                  <dataValidations><dataValidation type="list" sqref="B1:B5" allowBlank="{allowBlank}" prompt="{prompt}"><formula1>Choices</formula1></dataValidation></dataValidations>
                </worksheet>
                """);
        }
        stream.Position = 0;
        return WorkbookRuleSnapshot.Read(stream);
    }
}
