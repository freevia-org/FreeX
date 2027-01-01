using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A conditional format's font offers none, single and double underline in Excel. The .xls writer
/// wrote any underline as single and the reader read double as single; checked in Excel.
/// </summary>
public sealed class XlsConditionalFormatUnderlineTests
{
    private static byte[] SaveRule(bool doubleUnderline)
    {
        var workbook = new Workbook("Cf");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = GridRange.ParseCellOrRange("A1:A5", sheet.Id),
            RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan,
            Value1 = "1",
            FormatIfTrue = new CellStyle { Underline = true, DxfUnderline = true, DoubleUnderline = doubleUnderline },
        });
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    [Theory]
    [InlineData(false, FontUnderlineType.Single)]
    [InlineData(true, FontUnderlineType.Double)]
    public void TheRulesUnderline_IsWrittenAsItIs(bool doubleUnderline, FontUnderlineType expected)
    {
        using var book = new HSSFWorkbook(new MemoryStream(SaveRule(doubleUnderline)));
        var rule = book.GetSheetAt(0).SheetConditionalFormatting.GetConditionalFormattingAt(0).GetRule(0);

        rule.FontFormatting!.UnderlineType.Should().Be(expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheRulesUnderline_IsReadBack(bool doubleUnderline)
    {
        var style = new LegacyXlsFileAdapter().Load(new MemoryStream(SaveRule(doubleUnderline)))
            .Sheets[0].ConditionalFormats.Single().FormatIfTrue!;

        (style.Underline, style.DoubleUnderline).Should().Be((true, doubleUnderline));
    }
}
