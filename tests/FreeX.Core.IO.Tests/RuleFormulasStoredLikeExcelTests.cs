using System.IO.Compression;
using System.Text.RegularExpressions;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel: conditional-format and data-validation formulas are stored like cell formulas,
/// with an @ as <c>_xlfn.SINGLE(...)</c> and newer functions with their <c>_xlfn.</c> prefix, and are
/// shown without them. Saving a workbook whose conditional format used an @ failed outright (ClosedXML
/// could not parse it), and newer functions in either kind of rule were written without their
/// prefix, which Excel reads as unknown functions.
/// </summary>
public sealed class RuleFormulasStoredLikeExcelTests
{
    [Theory]
    [InlineData("SUM(@B3:B4)>0", "SUM(_xlfn.SINGLE(B3:B4))&gt;0")]
    [InlineData("XLOOKUP(1,B3:B4,B3:B4)>0", "_xlfn.XLOOKUP(1,B3:B4,B3:B4)&gt;0")]
    public void RuleFormulas_AreStoredAsExcelDoes_AndReadBackAsTyped(string typed, string stored)
    {
        var workbook = new Workbook("rules");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 3, 4), new CellAddress(sheet.Id, 4, 4)),
            Priority = 1,
            RuleType = CfRuleType.Formula,
            FormulaText = typed,
            FormatIfTrue = new CellStyle { Bold = true, DxfBold = true }
        });
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 3, 5), new CellAddress(sheet.Id, 4, 5)),
            Type = DvType.Custom,
            Formula1 = typed
        });

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            var xml = reader.ReadToEnd();
            Regex.Matches(xml, @"<(?:\w+:)?formula1?>([^<]*)</").Select(m => m.Groups[1].Value)
                .Should().Equal(stored, stored);
        }

        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved).GetSheetAt(0);
        reloaded.ConditionalFormats.Single().FormulaText.Should().Be(typed);
        reloaded.DataValidations.Single().Formula1.Should().Be(typed);
    }

    [Fact]
    public void ListValidation_KeepsAnAtInItsItems()
    {
        var workbook = new Workbook("rules");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1)),
            Type = DvType.List,
            Formula1 = "a@b,c"
        });

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        new XlsxFileAdapter().Load(saved).GetSheetAt(0).DataValidations.Single().Formula1.Should().Be("a@b,c");
    }

    [Fact]
    public void FormulaThresholds_AndAFormulaListSource_AreStoredAsExcelDoes()
    {
        var workbook = new Workbook("rules");
        var sheet = workbook.AddSheet("Sheet1");
        GridRange Range(uint col) => new(new CellAddress(sheet.Id, 1, col), new CellAddress(sheet.Id, 5, col));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Range(1), Priority = 1, RuleType = CfRuleType.ColorScale,
            MinThresholdType = CfThresholdType.Formula, MinThresholdValue = "@B1:B5",
            MaxThresholdType = CfThresholdType.Formula, MaxThresholdValue = "XLOOKUP(1,B1:B5,B1:B5)",
            MinColor = new RgbColor(255, 0, 0), MaxColor = new RgbColor(0, 255, 0)
        });
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Range(2), Priority = 2, RuleType = CfRuleType.DataBar,
            DataBarMinThresholdType = CfThresholdType.Formula, DataBarMinThresholdValue = "@B1:B5",
            DataBarMaxThresholdType = CfThresholdType.Max
        });
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = Range(3), Type = DvType.List, Formula1 = "=XLOOKUP(1,B1:B5,B1:B5)"
        });

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            var xml = reader.ReadToEnd();
            xml.Should().NotContain("@B1").And.NotContain(">XLOOKUP").And.NotContain("\"XLOOKUP");
            xml.Should().Contain("_xlfn.SINGLE(B1:B5)").And.Contain("_xlfn.XLOOKUP(1,B1:B5,B1:B5)");
        }

        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved).GetSheetAt(0);
        var scale = reloaded.ConditionalFormats.Single(f => f.RuleType == CfRuleType.ColorScale);
        (scale.MinThresholdValue, scale.MaxThresholdValue).Should().Be(("@B1:B5", "XLOOKUP(1,B1:B5,B1:B5)"));
        reloaded.ConditionalFormats.Single(f => f.RuleType == CfRuleType.DataBar).DataBarMinThresholdValue.Should().Be("@B1:B5");
        reloaded.DataValidations.Single().Formula1.Should().Be("=XLOOKUP(1,B1:B5,B1:B5)");
    }
}
