using System.Buffers.Binary;
using System.Reflection;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;
using NPOI.SS.UserModel;
using NPOI.SS.Util;
using NPOI.Util;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Conditional formats in the Excel 97-2003 format, as Excel writes them: CF records whose
/// relative references are offsets from the cell being formatted (=B2&gt;A2 on B2 is stored as
/// A1&gt;IV1), a CFEx record for each with the rule's place in the order, its "Stop If True", its
/// full colors and the kind of rule it was made as, and CF12 records for color scales, data bars
/// and icon sets. The reader showed the offsets as addresses, gave every rule the first place,
/// read a bold rule as underlined, and left out the CF12 and CFEx records.
/// </summary>
public sealed class XlsConditionalFormatTests
{
    [Fact]
    public void ExcelsRecords_AreReadAsExcelShowsTheRules()
    {
        var sheet = Load(Xls((book, sheet) =>
        {
            var formats = sheet.SheetConditionalFormatting;

            // =B2>A2 on B2:B10, bold: second in Excel's order.
            var relative = (HSSFConditionalFormattingRule)formats.CreateConditionalFormattingRule("A1>0");
            relative.CfRuleRecord.ParsedExpression1 = Tokens(RefN(0, 0), RefN(0, 0xFF), [0x0D]);
            relative.CreateFontFormatting().SetFontStyle(false, true);
            formats.AddConditionalFormatting([CellRangeAddress.ValueOf("B2:B10")], relative);

            // Between 3 and 4 on A1:A5, a pale red fill: first, and not "Stop If True".
            var between = formats.CreateConditionalFormattingRule(ComparisonOperator.Between, "3", "4");
            between.CreatePatternFormatting().FillBackgroundColor = 10;
            formats.AddConditionalFormatting([CellRangeAddress.ValueOf("A1:A5")], between);

            // Top 3 on E1:E20, as the formula Excel writes for Excel 97-2003.
            var top = formats.CreateConditionalFormattingRule("LARGE(($E$1:$E$20),MIN(3,COUNT($E$1:$E$20)))<=E1");
            top.CreatePatternFormatting().FillBackgroundColor = 13;
            formats.AddConditionalFormatting([CellRangeAddress.ValueOf("E1:E20")], top);

            // Cells that contain "t1" on C1:C20, kept with the formula as an .xlsx keeps it.
            var text = (HSSFConditionalFormattingRule)formats.CreateConditionalFormattingRule("A1>0");
            text.CfRuleRecord.ParsedExpression1 = Tokens([0x17, 2, 0, (byte)'t', (byte)'1'], RefN(0, 0), [0x42, 2, 0x52, 0], [0x41, 3, 0], [0x41, 0x26, 0]);
            formats.AddConditionalFormatting([CellRangeAddress.ValueOf("C1:C20")], text);

            Number(sheet);
            AddAfterTable(sheet,
                CfEx("B2:B10", id: 1, rule: 0, template: 0x01, priority: 2, stopIfTrue: true),
                CfEx("A1:A5", id: 2, rule: 0, template: 0x00, priority: 1, stopIfTrue: false, fill: (0xFF, 0xC7, 0xCE), comparison: 1),
                CfEx("E1:E20", id: 3, rule: 0, template: 0x05, priority: 3, stopIfTrue: false, parameters: [0x01, 3, 0]),
                CfEx("C1:C20", id: 4, rule: 0, template: 0x08, priority: 4, stopIfTrue: true));
        }));

        sheet.ConditionalFormats.Select(Describe).Should().Equal(
            "1 A1:A5 CellValue Between 3 4 stop=False",
            "2 B2:B10 Formula B2>A2 stop=True",
            "3 E1:E20 Top10 top 3 stop=False",
            "4 C1:C20 ContainsText \"t1\" NOT(ISERROR(SEARCH(\"t1\",C1))) stop=True");
        var bold = sheet.ConditionalFormats[1].FormatIfTrue!;
        (bold.Bold, bold.DxfBold, bold.Underline, bold.DxfUnderline).Should().Be((true, true, false, null));
        // The full color of the CFEx record, not the palette's nearest.
        sheet.ConditionalFormats[0].FormatIfTrue!.FillColor.Should().Be(new CellColor(0xFF, 0xC7, 0xCE));
    }

    [Fact]
    public void AnExcel97File_KeepsItsOrder_AndEachRuleStopsAtTheFirstTrue()
    {
        var sheet = Load(Xls((book, sheet) =>
        {
            var formats = sheet.SheetConditionalFormatting;
            var first = formats.CreateConditionalFormattingRule(ComparisonOperator.GreaterThan, "5");
            first.CreateFontFormatting().SetFontStyle(true, false);
            var second = formats.CreateConditionalFormattingRule(ComparisonOperator.LessThan, "2");
            formats.AddConditionalFormatting([CellRangeAddress.ValueOf("A1:A5"), CellRangeAddress.ValueOf("C1:C2")], first, second);
            var third = formats.CreateConditionalFormattingRule("$A$1=1");
            formats.AddConditionalFormatting([CellRangeAddress.ValueOf("B1")], third);
        }));

        sheet.ConditionalFormats.Select(Describe).Should().Equal(
            "1 A1:A5,C1:C2 CellValue GreaterThan 5 - stop=True",
            "2 A1:A5,C1:C2 CellValue LessThan 2 - stop=True",
            "3 B1 Formula $A$1=1 stop=True");
        var italic = sheet.ConditionalFormats[0].FormatIfTrue!;
        (italic.Italic, italic.Bold, italic.Underline).Should().Be((true, false, false));
    }

    [Fact]
    public void ColorScalesAndIconSets_AreRead()
    {
        var sheet = Load(Xls((book, sheet) =>
        {
            var formats = (HSSFSheetConditionalFormatting)sheet.SheetConditionalFormatting;
            var scale = formats.CreateConditionalFormattingColorScaleRule();
            formats.AddConditionalFormatting([CellRangeAddress.ValueOf("A1:A10")], scale);
            var icons = formats.CreateConditionalFormattingRule(IconSet.GYR_3_ARROW);
            formats.AddConditionalFormatting([CellRangeAddress.ValueOf("D1:D10")], icons);
        }));

        sheet.ConditionalFormats.Select(format => format.RuleType).Should().Equal(
            CfRuleType.ColorScale, CfRuleType.IconSet);
        sheet.ConditionalFormats[0].UseThreeColorScale.Should().BeTrue();
        sheet.ConditionalFormats[1].IconSetStyle.Should().Be("3Arrows");
        sheet.ConditionalFormats[1].IconSetThresholds.Should().HaveCount(3);
    }

    [Fact]
    public void EachKindOfRule_IsSaved_AndReadBackAsItWas()
    {
        var workbook = new Workbook("Cf");
        var sheet = workbook.AddSheet("Sheet1");
        var red = new CellColor(0xFF, 0x00, 0x00);
        var priority = 0;
        ConditionalFormat Rule(string range, CfRuleType type, Action<ConditionalFormat> set)
        {
            var ranges = range.Split(',').Select(part => GridRange.ParseCellOrRange(part, sheet.Id)).ToList();
            var format = new ConditionalFormat
            {
                AppliesTo = ranges[0],
                AdditionalRanges = ranges.Count > 1 ? ranges.Skip(1).ToList() : null,
                RuleType = type,
                Priority = ++priority,
                FormatIfTrue = new CellStyle { FillColor = red },
            };
            set(format);
            sheet.ConditionalFormats.Add(format);
            return format;
        }

        Rule("A1:A10", CfRuleType.CellValue, rule => (rule.Operator, rule.Value1, rule.Value2) = (CfOperator.Between, "1", "5"));
        Rule("B2:B10", CfRuleType.Formula, rule => (rule.FormulaText, rule.StopIfTrue) = ("B2>A2", true));
        Rule("C1:C10", CfRuleType.Top10, rule => (rule.AboveAverage, rule.TopBottomRank) = (true, 3));
        Rule("D1:D10", CfRuleType.Top10, rule => (rule.AboveAverage, rule.TopBottomRank, rule.TopBottomPercent) = (false, 10, true));
        Rule("E1:E10", CfRuleType.AboveAverage, rule => (rule.AboveAverage, rule.EqualAverage) = (false, true));
        Rule("F1:F10", CfRuleType.AboveAverage, rule => (rule.AboveAverage, rule.StdDevCount) = (true, 2));
        Rule("G1:G10", CfRuleType.DuplicateValues, _ => { });
        Rule("H1:H10", CfRuleType.UniqueValues, _ => { });
        Rule("I1:I10", CfRuleType.ContainsText, rule => rule.TextRuleText = "x");
        Rule("J1:J10", CfRuleType.EndsWith, rule => rule.TextRuleText = "z");
        Rule("K1:K10", CfRuleType.NoBlanks, _ => { });
        Rule("L1:L10", CfRuleType.DateOccurring, rule => rule.DateOccurringPeriod = "lastWeek");
        Rule("M1:M10", CfRuleType.ColorScale, rule => rule.FormatIfTrue = null);
        Rule("N1:N10", CfRuleType.IconSet, rule => (rule.FormatIfTrue, rule.IconSetStyle) = (null, "3Arrows"));
        Rule("P1:P5,P7:P9", CfRuleType.Top10, rule => (rule.AboveAverage, rule.TopBottomRank) = (true, 3));

        var (back, warnings) = SaveAndLoad(workbook);

        warnings.Should().BeEmpty();
        back.ConditionalFormats.Select(Kind).Should().Equal(sheet.ConditionalFormats.Select(Kind));
        back.ConditionalFormats.Where(format => format.RuleType is not (CfRuleType.ColorScale or CfRuleType.IconSet))
            .Should().OnlyContain(format => format.FormatIfTrue!.FillColor == red);
        back.ConditionalFormats[1].FormulaText.Should().Be("B2>A2");
        back.ConditionalFormats[8].FormulaText.Should().Be("NOT(ISERROR(SEARCH(\"x\",I1)))");
    }

    [Fact]
    public void ARuleExcel2007Added_IsWritten_WithTheFormulaExcelWritesForExcel97()
    {
        var workbook = new Workbook("Cf");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = GridRange.ParseCellOrRange("C2:C10", sheet.Id),
            RuleType = CfRuleType.Top10,
            AboveAverage = true,
            TopBottomRank = 3,
            Priority = 1,
        });

        var bytes = Save(workbook);

        using var book = new HSSFWorkbook(new MemoryStream(bytes));
        var hssf = (HSSFSheet)book.GetSheetAt(0);
        var rule = hssf.SheetConditionalFormatting.GetConditionalFormattingAt(0).GetRule(0);
        // Stored as Excel stores it: the C2 at the end is the offset (0,0), shown here as A1.
        rule.Formula1.Should().Be("LARGE(($C$2:$C$10),MIN(3,COUNT($C$2:$C$10)))<=A1");
        var extension = ExtensionRecords(hssf).Should().ContainSingle().Subject;
        (extension[25], extension[26], extension[31], extension[32]).Should().Be(((byte)0x05, (byte)1, (byte)0x01, (byte)3));
    }

    [Fact]
    public void AnUnchangedSheet_KeepsItsRecordsAsTheFileHadThem()
    {
        var source = Xls((book, sheet) =>
        {
            var formats = sheet.SheetConditionalFormatting;
            formats.AddConditionalFormatting([CellRangeAddress.ValueOf("A1:A5")], formats.CreateConditionalFormattingRule(ComparisonOperator.GreaterThan, "5"));
            Number(sheet);
            // A template this FreeX does not know, which it must not drop or change.
            AddAfterTable(sheet, CfEx("A1:A5", 1, 0, template: 0x30, priority: 1, stopIfTrue: false));
        });
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(source));
        workbook.Sheets[0].SetCell(new FreeX.Core.Model.CellAddress(workbook.Sheets[0].Id, 3, 3), new TextValue("edited"));

        var bytes = Save(workbook);

        using var book = new HSSFWorkbook(new MemoryStream(bytes));
        ExtensionRecords((HSSFSheet)book.GetSheetAt(0)).Should().ContainSingle()
            .Which[25].Should().Be(0x30);
    }

    [Theory]
    [InlineData("Other!A1>1")]
    // Excel refused the whole file for these two ("Office has detected a problem with this file").
    [InlineData("A1>SUM({1,2,3})")]
    [InlineData("SUM((A1:A2,B1:B2))>0")]
    [InlineData("OR(A1={1,2})")]
    [InlineData("SUM((A1,B1))>1")]
    // NPOI threw its own exception for these, which failed the save.
    [InlineData("A1>'[Book2.xlsx]Sheet1'!$A$1")]
    [InlineData("A1>[ext.xls]Sheet1!$A$1")]
    public void ARuleTheFormatCannotHold_IsLeftOut_WithAWarning_AndTheRestAreSaved(string formula)
    {
        var workbook = new Workbook("Cf");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.AddSheet("Other");
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = GridRange.ParseCellOrRange("A1", sheet.Id),
            RuleType = CfRuleType.Formula,
            FormulaText = formula,
            Priority = 1,
        });
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = GridRange.ParseCellOrRange("B1", sheet.Id),
            RuleType = CfRuleType.Formula,
            FormulaText = "B1>1",
            Priority = 2,
        });

        var (back, warnings) = SaveAndLoad(workbook);

        back.ConditionalFormats.Should().ContainSingle().Which.FormulaText.Should().Be("B1>1");
        warnings.Should().ContainSingle(warning => warning.Contains("1 conditional format is", StringComparison.Ordinal));
    }

    [Fact]
    public void AColorScale_IsWrittenWithTheHeaderExcelNeedsToOpenTheFile()
    {
        var workbook = new Workbook("Cf");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = GridRange.ParseCellOrRange("A1:A10", sheet.Id),
            RuleType = CfRuleType.ColorScale,
            Priority = 1,
        });

        var bytes = Save(workbook);

        using var book = new HSSFWorkbook(new MemoryStream(bytes));
        var header = ((HSSFSheet)book.GetSheetAt(0)).Sheet.ConditionalFormattingTable.Get(0).Header;
        header.Should().BeOfType<CFHeader12Record>();
        // FrtRefHeaderU.grbitFrt, after the record's 4-byte header and rt: Excel refuses 0.
        header.Serialize()[6].Should().Be(1);
    }

    [Fact]
    public void ATopRuleOverTwoRanges_IsWrittenInTheNewerRecord_AsExcelDoes()
    {
        var workbook = new Workbook("Cf");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = GridRange.ParseCellOrRange("P1:P5", sheet.Id),
            AdditionalRanges = [GridRange.ParseCellOrRange("P7:P9", sheet.Id)],
            RuleType = CfRuleType.Top10,
            AboveAverage = true,
            TopBottomRank = 3,
            Priority = 1,
        });

        var bytes = Save(workbook);

        using var book = new HSSFWorkbook(new MemoryStream(bytes));
        var hssf = (HSSFSheet)book.GetSheetAt(0);
        // Excel could not open the file when this was a CF record with a formula over both ranges.
        var rule = hssf.Sheet.ConditionalFormattingTable.Get(0).GetRule(0).Should().BeOfType<CFRule12Record>().Subject;
        rule.ConditionType.Should().Be(5);
        ExtensionRecords(hssf).Should().BeEmpty();
        Load(bytes).ConditionalFormats.Should().ContainSingle().Which.TopBottomRank.Should().Be(3);
    }

    [Fact]
    public void AFunctionNewerThanTheFormat_IsCalledThroughAHiddenName_AsExcelWritesIt()
    {
        var workbook = new Workbook("Cf");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = GridRange.ParseCellOrRange("D1:D3", sheet.Id),
            RuleType = CfRuleType.Formula,
            FormulaText = "AGGREGATE(9,6,A1:A5)>0",
            Priority = 1,
        });

        var bytes = Save(workbook);

        // As an add-in call (NPOI's NameX) Excel showed the rule but never applied it, and with
        // the range as a value AGGREGATE saw one cell.
        using var book = new HSSFWorkbook(new MemoryStream(bytes));
        var tokens = ((HSSFSheet)book.GetSheetAt(0)).SheetConditionalFormatting.GetConditionalFormattingAt(0).GetRule(0) is HSSFConditionalFormattingRule rule
            ? rule.CfRuleRecord.ParsedExpression1
            : [];
        var name = tokens.OfType<NamePtg>().Should().ContainSingle().Subject;
        var record = book.Workbook.GetNameRecord(name.Index);
        (record.NameText, record.OptionFlag).Should().Be(("_xlfn.AGGREGATE", (short)0x000B));
        tokens.OfType<AreaPtgBase>().Single().PtgClass.Should().Be(Ptg.CLASS_REF);
        Load(bytes).ConditionalFormats.Should().ContainSingle().Which.FormulaText.Should().Be("AGGREGATE(9,6,A1:A5)>0");
    }

    [Fact]
    public void RulesForTheSameCells_ShareABlock_UpToThree_AsExcelWritesThem()
    {
        var workbook = new Workbook("Cf");
        var sheet = workbook.AddSheet("Sheet1");
        void Add(string range, string formula) => sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = GridRange.ParseCellOrRange(range, sheet.Id),
            RuleType = CfRuleType.Formula,
            FormulaText = formula,
            Priority = sheet.ConditionalFormats.Count + 1,
            FormatIfTrue = new FreeX.Core.Model.CellStyle { Bold = true },
        });
        Add("A1:A5", "A1>1");
        Add("B1:B5", "B1>2");
        Add("A1:A5", "A1>3");
        Add("A1:A5", "A1>4");
        Add("A1:A5", "A1>5");

        var bytes = Save(workbook);

        using var book = new HSSFWorkbook(new MemoryStream(bytes));
        var hssf = (HSSFSheet)book.GetSheetAt(0);
        var formats = hssf.SheetConditionalFormatting;
        Enumerable.Range(0, formats.NumConditionalFormattings)
            .Select(index => formats.GetConditionalFormattingAt(index))
            .Select(block => $"{block.GetFormattingRanges()[0].FormatAsString()} {block.NumberOfRules}")
            .Should().Equal("A1:A5 3", "B1:B5 1", "A1:A5 1");
        Enumerable.Range(0, hssf.Sheet.NumConditionalFormattings)
            .Select(index => (int)hssf.Sheet.ConditionalFormattingTable.Get(index).Header.ID)
            .Should().Equal(1, 2, 3);
        // Each CFEx names its block and its place there, with the rule's place in the order.
        ExtensionRecords(hssf)
            .Select(record => (BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(20)),
                BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(22)),
                BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(26))))
            .Should().Equal(((ushort)1, (ushort)0, (ushort)1), ((ushort)2, (ushort)0, (ushort)2),
                ((ushort)1, (ushort)1, (ushort)3), ((ushort)1, (ushort)2, (ushort)4), ((ushort)3, (ushort)0, (ushort)5));
        Load(bytes).ConditionalFormats.Select(Describe).Should().Equal(
            "1 A1:A5 Formula A1>1 stop=False",
            "2 B1:B5 Formula B1>2 stop=False",
            "3 A1:A5 Formula A1>3 stop=False",
            "4 A1:A5 Formula A1>4 stop=False",
            "5 A1:A5 Formula A1>5 stop=False");
    }

    [Fact]
    public void ARuleAfterTheThirdForTheSameCells_IsRead_AndSavedOnce_WhenTheRulesChange()
    {
        // Excel writes a fourth rule for A1:A5 as a CF12 record after a CFEx record that names
        // the block (fIsCF12): here a top 10 rule, as Excel wrote it.
        var bytes = Xls((book, sheet) =>
        {
            var formats = sheet.SheetConditionalFormatting;
            var rules = new[] { "A1>1", "A1>2", "A1>3" }
                .Select(formula =>
                {
                    var rule = formats.CreateConditionalFormattingRule(formula);
                    rule.CreatePatternFormatting().FillBackgroundColor = 10;
                    return rule;
                })
                .ToArray();
            formats.AddConditionalFormatting([CellRangeAddress.ValueOf("A1:A5")], rules);
            Number(sheet);
            AddAfterTable(sheet,
                CfEx("A1:A5", id: 1, rule: 0, template: 0x01, priority: 1, stopIfTrue: true),
                CfEx("A1:A5", id: 1, rule: 1, template: 0x01, priority: 2, stopIfTrue: true),
                CfEx("A1:A5", id: 1, rule: 2, template: 0x01, priority: 3, stopIfTrue: true),
                new UnknownRecord(0x087B, Convert.FromHexString("7B0801000000040000000000010000000100")),
                new UnknownRecord(0x087A, Convert.FromHexString(
                    "7A080000000000000000000005000000000026000000FFFF3BA002800000C0060000FFFF000001000500140002000000FFFF00FF0000000000000000000001060005001000000000000000000000000000000000040000010A00")));
        });

        var workbook = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(bytes)).Workbook;
        var sheet = workbook.Sheets[0];

        sheet.ConditionalFormats.Select(Describe).Should().Equal(
            "1 A1:A5 Formula A1>1 stop=True",
            "2 A1:A5 Formula A1>2 stop=True",
            "3 A1:A5 Formula A1>3 stop=True",
            "4 A1:A5 Top10 top 10 stop=False");

        sheet.ConditionalFormats.RemoveAt(0);
        var saved = Save(workbook);
        Load(saved).ConditionalFormats.Select(Describe).Should().Equal(
            "1 A1:A5 Formula A1>2 stop=True",
            "2 A1:A5 Formula A1>3 stop=True",
            "3 A1:A5 Top10 top 10 stop=False");
    }

    private static string Kind(ConditionalFormat format) =>
        $"{format.Priority} {string.Join(",", format.AllRanges.Select(range => range.ToString()))} {format.RuleType} " +
        $"{format.Operator} {format.Value1} {format.Value2} {format.AboveAverage} {format.EqualAverage} {format.StdDevCount} " +
        $"{format.TopBottomRank} {format.TopBottomPercent} {format.TextRuleText} {format.DateOccurringPeriod} {format.StopIfTrue} " +
        $"{format.UseThreeColorScale} {format.IconSetStyle}";

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);
        return stream.ToArray();
    }

    private static (Sheet Sheet, IReadOnlyList<string> Warnings) SaveAndLoad(Workbook workbook)
    {
        using var stream = new MemoryStream();
        var warnings = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream).Warnings;
        return (Load(stream.ToArray()), warnings.ToList());
    }

    private static List<byte[]> ExtensionRecords(HSSFSheet sheet) =>
        ((System.Collections.IList)typeof(InternalSheet)
            .GetField("records", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(sheet.Sheet)!)
        .OfType<UnknownRecord>()
        .Where(record => record.Sid == 0x087B)
        .Select(record => record.Serialize())
        .ToList();

    private static string Describe(ConditionalFormat format)
    {
        var ranges = string.Join(",", format.AllRanges.Select(range => range.Start == range.End ? range.Start.ToA1() : range.ToString()));
        var body = format.RuleType switch
        {
            CfRuleType.CellValue => $"{format.Operator} {format.Value1} {format.Value2 ?? "-"}",
            CfRuleType.Formula => format.FormulaText,
            CfRuleType.Top10 => $"{(format.AboveAverage ? "top" : "bottom")} {format.TopBottomRank}{(format.TopBottomPercent ? "%" : "")}",
            CfRuleType.ContainsText => $"\"{format.TextRuleText}\" {format.FormulaText}",
            _ => format.FormulaText,
        };
        return $"{format.Priority} {ranges} {format.RuleType} {body} stop={format.StopIfTrue}";
    }

    private static byte[] RefN(int row, int col) =>
        [0x2C, (byte)row, (byte)(row >> 8), (byte)col, 0xC0];

    private static Ptg[] Tokens(params byte[][] parts)
    {
        var bytes = parts.SelectMany(part => part).ToArray();
        return Ptg.ReadTokens(bytes.Length, new LittleEndianByteArrayInputStream(bytes));
    }

    private static void Number(HSSFSheet sheet)
    {
        var table = sheet.Sheet.ConditionalFormattingTable;
        for (var index = 0; index < sheet.Sheet.NumConditionalFormattings; index++)
            table.Get(index).Header.ID = index + 1;
    }

    private static void AddAfterTable(HSSFSheet sheet, params UnknownRecord[] records)
    {
        var list = (System.Collections.IList)typeof(InternalSheet)
            .GetField("records", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(sheet.Sheet)!;
        var at = list.IndexOf(sheet.Sheet.ConditionalFormattingTable) + 1;
        foreach (var record in records)
            list.Insert(at++, record);
    }

    // A CFEx record as Excel writes one (MS-XLS 2.4.42), for a rule of a CF block.
    private static UnknownRecord CfEx(
        string range, int id, int rule, int template, int priority, bool stopIfTrue,
        (byte R, byte G, byte B)? fill = null, byte[]? parameters = null, int comparison = 0)
    {
        var area = CellRangeAddress.ValueOf(range);
        var data = new List<byte>();
        void U16(int value) => data.AddRange(BitConverter.GetBytes((ushort)value));
        U16(0x087B);
        U16(1);
        U16(area.FirstRow);
        U16(area.LastRow);
        U16(area.FirstColumn);
        U16(area.LastColumn);
        data.AddRange(new byte[4]);
        U16(id);
        U16(rule);
        data.Add((byte)comparison);
        data.Add((byte)template);
        U16(priority);
        data.Add((byte)(stopIfTrue ? 0x03 : 0x01));
        data.Add((byte)(fill is null ? 0 : 1));
        if (fill is { } color)
        {
            // DXFN: only a pattern block, then the extension with the fill as RGB.
            var dxf = new List<byte>();
            dxf.AddRange(BitConverter.GetBytes(1u << 29));
            dxf.AddRange(new byte[2]);
            dxf.AddRange([0, 0, 0x40, 0x05]);
            dxf.AddRange([0, 0, 0xFF, 0xFF, 0, 0, 1, 0]);
            dxf.AddRange([5, 0, 20, 0, 2, 0, 0, 0, color.R, color.G, color.B, 0xFF]);
            dxf.AddRange(new byte[8]);
            data.AddRange(BitConverter.GetBytes(dxf.Count));
            data.AddRange(dxf);
        }
        data.Add(16);
        var block = new byte[16];
        (parameters ?? []).CopyTo(block, 0);
        data.AddRange(block);
        return new UnknownRecord(0x087B, data.ToArray());
    }

    private static byte[] Xls(Action<HSSFWorkbook, HSSFSheet> build)
    {
        using var book = new HSSFWorkbook();
        var sheet = (HSSFSheet)book.CreateSheet("Sheet1");
        build(book, sheet);
        using var stream = new MemoryStream();
        book.Write(stream);
        return stream.ToArray();
    }

    private static Sheet Load(byte[] bytes) =>
        new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(bytes)).Workbook.Sheets[0];
}
