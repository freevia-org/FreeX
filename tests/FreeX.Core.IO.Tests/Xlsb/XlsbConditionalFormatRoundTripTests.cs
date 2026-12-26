using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ModelCellAddress = FreeX.Core.Model.CellAddress;
using ModelCellStyle = FreeX.Core.Model.CellStyle;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// Conditional formatting saved to .xlsb (BIFF12 CONDITIONALFORMATTING / CFRULE records) must come
/// back exactly as the same workbook does through .xlsx.
/// </summary>
public sealed class XlsbConditionalFormatRoundTripTests
{
    [Fact]
    public void SaveThenOpen_KeepsEveryRuleKindLikeXlsx()
    {
        var viaXlsxBook = RoundTripXlsx(BuildWorkbook());
        var viaXlsbBook = RoundTripXlsb(BuildWorkbook(), out var saveWarnings, out var loadWarnings);
        var viaXlsx = viaXlsxBook.Sheets[0].ConditionalFormats;
        var viaXlsb = viaXlsbBook.Sheets[0].ConditionalFormats;

        saveWarnings.Should().BeEmpty();
        loadWarnings.Should().BeEmpty();
        viaXlsb.Should().HaveCount(viaXlsx.Count);
        // Compare what each workbook writes back to .xlsx: rules, their formulas and their formats.
        CanonicalXml(viaXlsbBook).Should().Equal(CanonicalXml(viaXlsxBook));
        viaXlsb.Select(cf => cf.Priority).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Save_WritesConditionalFormattingRecords()
    {
        using var stream = new MemoryStream();
        new XlsbFileAdapter().Save(BuildWorkbook(), stream);
        using var zip = new ZipArchive(new MemoryStream(stream.ToArray()));
        using var entry = zip.GetEntry("xl/worksheets/sheet1.bin")!.Open();
        using var buffer = new MemoryStream();
        entry.CopyTo(buffer);
        var records = FreeX.Core.IO.Xlsb.XlsbRecordReader.ReadAll(buffer.ToArray()).Select(r => r.Type).ToList();

        records.Should().Contain(FreeX.Core.IO.Xlsb.XlsbRecordType.BeginConditionalFormatting);
        // Each logical rule is written once, including the rule with multiple applied ranges.
        records.Count(t => t == FreeX.Core.IO.Xlsb.XlsbRecordType.BeginCFRule).Should().Be(18);
        records.Should().Contain([
            FreeX.Core.IO.Xlsb.XlsbRecordType.BeginColorScale,
            FreeX.Core.IO.Xlsb.XlsbRecordType.BeginDatabar,
            FreeX.Core.IO.Xlsb.XlsbRecordType.BeginIconSet]);
        // Conditional formatting sits after the merged cells and before data validation and print records.
        records.IndexOf(FreeX.Core.IO.Xlsb.XlsbRecordType.BeginConditionalFormatting)
            .Should().BeGreaterThan(records.IndexOf(FreeX.Core.IO.Xlsb.XlsbRecordType.EndSheetData));
        records.LastIndexOf(FreeX.Core.IO.Xlsb.XlsbRecordType.EndConditionalFormatting)
            .Should().BeLessThan(records.IndexOf(FreeX.Core.IO.Xlsb.XlsbRecordType.Margins));
    }

    [Fact]
    public void Open_LibreOfficeSampleWithConditionalFormatting_ReadsTheRule()
    {
        // cond_format.xlsb from LibreOffice's test data: one "cell value > 5" rule on E3:E18.
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "ConditionalFormat.xlsb");
        var result = new XlsbFileAdapter().LoadWithWarnings(File.OpenRead(path));

        result.Warnings.Should().BeEmpty();
        var rule = result.Workbook.Sheets[0].ConditionalFormats.Should().ContainSingle().Subject;
        rule.RuleType.Should().Be(CfRuleType.CellValue);
        rule.Operator.Should().Be(CfOperator.GreaterThan);
        rule.Value1.Should().Be("5");
    }

    /// <summary>The workbook's conditional formats and their formats as .xlsx XML, attribute order and priorities aside.</summary>
    private static List<string> CanonicalXml(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        using var zip = new ZipArchive(new MemoryStream(stream.ToArray()));
        XDocument Load(string path)
        {
            using var entry = zip.GetEntry(path)!.Open();
            return XDocument.Load(entry);
        }

        var sheet = Load("xl/worksheets/sheet1.xml").Root!;
        var styles = Load("xl/styles.xml").Root!;
        var dxfs = styles.Elements().FirstOrDefault(e => e.Name.LocalName == "dxfs")?.Elements().ToList() ?? [];
        var result = new List<string>();
        foreach (var block in sheet.Elements().Where(e => e.Name.LocalName == "conditionalFormatting"))
        {
            foreach (var rule in block.Elements())
            {
                var copy = new XElement(rule);
                copy.Attribute("priority")?.Remove();
                var dxf = copy.Attribute("dxfId") is { } id ? dxfs[int.Parse(id.Value)] : null;
                copy.Attribute("dxfId")?.Remove();
                result.Add(block.Attribute("sqref")!.Value + " " + Sorted(copy) + " " + (dxf is null ? "" : Sorted(dxf)));
            }
        }
        return result;
    }

    /// <summary>Attributes that only restate the SpreadsheetML default and mean nothing either way.</summary>
    private static bool IsDefault(XElement element, XAttribute attribute) => (element.Name.LocalName, attribute.Name.LocalName, attribute.Value) switch
    {
        ("cfRule", "bottom" or "percent" or "stopIfTrue" or "equalAverage", "0") => true,
        ("cfRule", "aboveAverage", "1") => true,
        ("cfRule", "operator", _) => element.Attribute("type")?.Value == "expression",
        ("b" or "i" or "strike", "val", "1") => true,
        _ => attribute.IsNamespaceDeclaration,
    };

    private static string Sorted(XElement element) =>
        "<" + element.Name.LocalName + string.Concat(element.Attributes().Where(a => !IsDefault(element, a)).OrderBy(a => a.Name.LocalName).Select(a => $" {a.Name.LocalName}=\"{a.Value}\"")) + ">"
        + (element.HasElements ? string.Concat(element.Elements().Select(Sorted)) : element.Value)
        + "</" + element.Name.LocalName + ">";

    private static Workbook RoundTripXlsx(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        return new XlsxFileAdapter().Load(stream);
    }

    private static Workbook RoundTripXlsb(Workbook workbook, out IReadOnlyList<string> saveWarnings, out IReadOnlyList<string> loadWarnings)
    {
        using var stream = new MemoryStream();
        saveWarnings = new XlsbFileAdapter().SaveWithWarnings(workbook, stream).Warnings;
        stream.Position = 0;
        var result = new XlsbFileAdapter().LoadWithWarnings(stream);
        loadWarnings = result.Warnings;
        return result.Workbook;
    }

    internal static Workbook BuildWorkbook()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Data");
        var id = sheet.Id;
        for (uint row = 1; row <= 20; row++)
        {
            sheet.SetCell(new ModelCellAddress(id, row, 1), new NumberValue(row * 3 % 17));
            sheet.SetCell(new ModelCellAddress(id, row, 2), new TextValue(row % 3 == 0 ? "apple" : "pear"));
            sheet.SetCell(new ModelCellAddress(id, row, 3), new NumberValue(45000 + row));
        }

        GridRange R(uint r1, uint c1, uint r2, uint c2) => new(new ModelCellAddress(id, r1, c1), new ModelCellAddress(id, r2, c2));
        var red = new ModelCellStyle { FontColor = new CellColor(0xC0, 0, 0), Bold = true };
        var fill = new ModelCellStyle { FillPatternStyle = CellFillPatternStyle.Solid, FillColor = new CellColor(0xFF, 0xEB, 0x9C) };
        var priority = 1;
        void Add(ConditionalFormat cf)
        {
            cf.Priority = priority++;
            sheet.ConditionalFormats.Add(cf);
        }

        Add(new ConditionalFormat { AppliesTo = R(1, 1, 20, 1), RuleType = CfRuleType.CellValue, Operator = CfOperator.GreaterThan, Value1 = "10", FormatIfTrue = red, StopIfTrue = true });
        Add(new ConditionalFormat { AppliesTo = R(1, 1, 20, 1), RuleType = CfRuleType.CellValue, Operator = CfOperator.Between, Value1 = "2", Value2 = "$A$1+1", FormatIfTrue = fill });
        Add(new ConditionalFormat
        {
            AppliesTo = R(1, 1, 5, 1),
            AdditionalRanges = [R(8, 1, 9, 2)],
            RuleType = CfRuleType.Formula,
            FormulaText = "AND($A1>3,MOD(ROW(),2)=0)",
            FormatIfTrue = fill,
        });
        Add(new ConditionalFormat { AppliesTo = R(1, 2, 20, 2), RuleType = CfRuleType.ContainsText, TextRuleText = "app", FormatIfTrue = red });
        Add(new ConditionalFormat { AppliesTo = R(1, 2, 20, 2), RuleType = CfRuleType.BeginsWith, TextRuleText = "pe", FormatIfTrue = fill });
        Add(new ConditionalFormat { AppliesTo = R(1, 2, 20, 2), RuleType = CfRuleType.Blanks, FormatIfTrue = fill });
        Add(new ConditionalFormat { AppliesTo = R(1, 2, 20, 2), RuleType = CfRuleType.NoErrors, FormatIfTrue = fill });
        Add(new ConditionalFormat { AppliesTo = R(1, 3, 20, 3), RuleType = CfRuleType.DateOccurring, DateOccurringPeriod = "lastMonth", FormatIfTrue = red });
        Add(new ConditionalFormat { AppliesTo = R(1, 1, 20, 1), RuleType = CfRuleType.Top10, TopBottomRank = 3, FormatIfTrue = red });
        Add(new ConditionalFormat { AppliesTo = R(1, 1, 20, 1), RuleType = CfRuleType.Top10, TopBottomRank = 20, TopBottomPercent = true, NativeAttributes = new Dictionary<string, string> { ["bottom"] = "1" }, FormatIfTrue = fill });
        Add(new ConditionalFormat { AppliesTo = R(1, 1, 20, 1), RuleType = CfRuleType.AboveAverage, AboveAverage = false, EqualAverage = true, FormatIfTrue = fill });
        Add(new ConditionalFormat { AppliesTo = R(1, 1, 20, 1), RuleType = CfRuleType.AboveAverage, AboveAverage = true, StdDevCount = 1, FormatIfTrue = red });
        Add(new ConditionalFormat { AppliesTo = R(1, 2, 20, 2), RuleType = CfRuleType.DuplicateValues, FormatIfTrue = fill });
        Add(new ConditionalFormat { AppliesTo = R(1, 3, 20, 3), RuleType = CfRuleType.UniqueValues, FormatIfTrue = red });
        Add(new ConditionalFormat { AppliesTo = R(1, 1, 20, 1), RuleType = CfRuleType.ColorScale });
        Add(new ConditionalFormat
        {
            AppliesTo = R(1, 3, 20, 3),
            RuleType = CfRuleType.ColorScale,
            UseThreeColorScale = true,
            MinThresholdType = CfThresholdType.Number,
            MinThresholdValue = "45002",
            MidThresholdType = CfThresholdType.Percent,
            MidThresholdValue = "40",
            MaxThresholdType = CfThresholdType.Formula,
            MaxThresholdValue = "MAX($C$1:$C$20)",
            MinColor = new RgbColor(1, 2, 3),
            MidColor = new RgbColor(4, 5, 6),
            MaxColor = new RgbColor(7, 8, 9),
        });
        Add(new ConditionalFormat { AppliesTo = R(1, 1, 20, 1), RuleType = CfRuleType.DataBar, DataBarColor = new RgbColor(0x63, 0x8E, 0xC6), DataBarShowValue = false });
        var icons = new ConditionalFormat { AppliesTo = R(1, 3, 20, 3), RuleType = CfRuleType.IconSet, IconSetStyle = "4Rating", IconSetReverse = true, IconSetShowValue = false };
        icons.IconSetThresholds.Add(new CfThresholdModel(CfThresholdType.Percent, "0"));
        icons.IconSetThresholds.Add(new CfThresholdModel(CfThresholdType.Percent, "25"));
        icons.IconSetThresholds.Add(new CfThresholdModel(CfThresholdType.Number, "45010", false));
        icons.IconSetThresholds.Add(new CfThresholdModel(CfThresholdType.Percentile, "90"));
        Add(icons);
        return workbook;
    }
}
