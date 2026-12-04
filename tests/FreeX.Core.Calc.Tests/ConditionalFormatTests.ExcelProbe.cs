using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>
/// Excel-parity probes for conditional formatting: each expectation was measured against real Excel with
/// Range.DisplayFormat (round probes-cf-dv), so these pin Excel's behavior, not an assumption.
/// </summary>
public partial class ConditionalFormatTests
{
    private static GridRange Rng(Sheet sheet, uint r1, uint c1, uint r2, uint c2) =>
        new(new CellAddress(sheet.Id, r1, c1), new CellAddress(sheet.Id, r2, c2));

    private static CellStyle FillStyle(byte r, byte g, byte b) => new() { FillColor = new CellColor(r, g, b) };

    private static void SetNumbers(Sheet sheet, uint col, params double[] values)
    {
        for (var i = 0; i < values.Length; i++)
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(i + 1), col), Cell.FromValue(new NumberValue(values[i])));
    }

    [Fact]
    public void BlanksRule_TreatsWhitespaceOnlyTextAsBlank_LikeExcel()
    {
        // Excel's Blanks rule is LEN(TRIM(cell))=0 and No Blanks is its negation.
        var (wb, sheet) = MakeWorkbook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new TextValue("   ")));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Cell.FromValue(new TextValue("x")));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), Cell.FromValue(new TextValue("   ")));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), Cell.FromValue(new TextValue("x")));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 1, 1, 2, 1), Priority = 1, RuleType = CfRuleType.Blanks, FormatIfTrue = FillStyle(255, 0, 0)
        });
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 1, 3, 2, 3), Priority = 2, RuleType = CfRuleType.NoBlanks, FormatIfTrue = FillStyle(255, 0, 0)
        });

        var vp = GetViewport(wb, sheet);

        GetCell(vp, 1, 1).Style?.FillColor.Should().Be(new CellColor(255, 0, 0), "spaces-only text is blank to Excel");
        GetCell(vp, 2, 1).Style?.FillColor.Should().BeNull();
        GetCell(vp, 1, 3).Style?.FillColor.Should().BeNull("spaces-only text is not 'no blanks'");
        GetCell(vp, 2, 3).Style?.FillColor.Should().Be(new CellColor(255, 0, 0));
    }

    [Fact]
    public void DuplicateValues_ComparesNumbersAtFifteenSignificantDigits_LikeExcel()
    {
        // 0.1+0.2 (0.30000000000000004) and 0.3 are duplicates in Excel; 0.30000000000001 is not.
        var (wb, sheet) = MakeWorkbook();
        SetNumbers(sheet, 1, 0.1 + 0.2, 0.3, 0.30000000000001);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 1, 1, 3, 1), Priority = 1, RuleType = CfRuleType.DuplicateValues, FormatIfTrue = FillStyle(255, 0, 0)
        });

        var vp = GetViewport(wb, sheet);

        GetCell(vp, 1, 1).Style?.FillColor.Should().Be(new CellColor(255, 0, 0));
        GetCell(vp, 2, 1).Style?.FillColor.Should().Be(new CellColor(255, 0, 0));
        GetCell(vp, 3, 1).Style?.FillColor.Should().BeNull();
    }

    [Fact]
    public void StopIfTrue_OnlyStopsRulesOverTheSameRangeSet_LikeExcel()
    {
        // A1:A10 "> 2" red + Stop If True; a lower-priority font rule on the sub-range A3:A8 still applies where
        // the first rule matched (Excel scopes Stop If True to the rules sharing the identical range).
        var (wb, sheet) = MakeWorkbook();
        SetNumbers(sheet, 1, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 1, 1, 10, 1), Priority = 1, RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan, Value1 = "2", StopIfTrue = true, FormatIfTrue = FillStyle(255, 0, 0)
        });
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 3, 1, 8, 1), Priority = 2, RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan, Value1 = "0",
            FormatIfTrue = new CellStyle { FontColor = new CellColor(255, 255, 255), DxfFontColor = new CellColor(255, 255, 255) }
        });
        // And a lower rule over the SAME range is still stopped.
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 1, 1, 10, 1), Priority = 3, RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan, Value1 = "0", FormatIfTrue = FillStyle(0, 0, 255)
        });

        var vp = GetViewport(wb, sheet);

        GetCell(vp, 5, 1).Style!.FillColor.Should().Be(new CellColor(255, 0, 0), "the stopped same-range blue rule never applies");
        GetCell(vp, 5, 1).Style!.FontColor.Should().Be(new CellColor(255, 255, 255), "the sub-range rule is outside the stop scope");
        GetCell(vp, 9, 1).Style!.FontColor.Should().NotBe(new CellColor(255, 255, 255), "A9 is outside the sub-range");
        GetCell(vp, 1, 1).Style!.FillColor.Should().Be(new CellColor(0, 0, 255), "the first rule is false for 1, so the third applies");
    }

    [Fact]
    public void TwoColorScale_TruncatesTheChannelDelta_LikeExcel()
    {
        // White -> red over -5..20: value 3 is t = 0.32, 255 * 0.32 = 81.6 -> Excel truncates to 81 (G = B = 174),
        // where rounding would give 173.
        var (wb, sheet) = MakeWorkbook();
        SetNumbers(sheet, 1, 3, -5, 20);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 1, 1, 3, 1), Priority = 1, RuleType = CfRuleType.ColorScale,
            MinColor = new RgbColor(255, 255, 255), MaxColor = new RgbColor(255, 0, 0),
            MinThresholdType = CfThresholdType.Min, MaxThresholdType = CfThresholdType.Max
        });

        var vp = GetViewport(wb, sheet);

        GetCell(vp, 1, 1).Style!.FillColor.Should().Be(new CellColor(255, 174, 174));
        GetCell(vp, 2, 1).Style!.FillColor.Should().Be(new CellColor(255, 255, 255));
        GetCell(vp, 3, 1).Style!.FillColor.Should().Be(new CellColor(255, 0, 0));
    }

    [Fact]
    public void ThreeColorScale_UpperHalfLandsOneStepShortOfAnExactWholeStepDelta_LikeExcel()
    {
        // Red -> yellow -> green with the midpoint at the 50th percentile (5): value 10 is a third of the way up
        // the upper half; Excel yields (171, 229, 26) (exact-integer channel products land one step lower).
        var (wb, sheet) = MakeWorkbook();
        SetNumbers(sheet, 1, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 20, -5, 0);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 1, 1, 13, 1), Priority = 1, RuleType = CfRuleType.ColorScale, UseThreeColorScale = true,
            MinColor = new RgbColor(255, 0, 0), MidColor = new RgbColor(255, 255, 0), MaxColor = new RgbColor(0, 176, 80),
            MinThresholdType = CfThresholdType.Min,
            MidThresholdType = CfThresholdType.Percentile, MidThresholdValue = "50",
            MaxThresholdType = CfThresholdType.Max
        });

        var vp = GetViewport(wb, sheet);

        GetCell(vp, 6, 1).Style!.FillColor.Should().Be(new CellColor(239, 250, 5));
        GetCell(vp, 8, 1).Style!.FillColor.Should().Be(new CellColor(205, 240, 15));
        GetCell(vp, 10, 1).Style!.FillColor.Should().Be(new CellColor(171, 229, 26));
    }

    [Fact]
    public void ColorScale_InvertedNumberEndpoints_DoNotThrowAndOrderTheStopsByValue()
    {
        // A hand-authored file can carry min > max; Excel orders the stops by value and keeps the colors in
        // min/mid/max order (the evaluator used to throw an ArgumentException from Math.Clamp).
        var (wb, sheet) = MakeWorkbook();
        SetNumbers(sheet, 1, 1, 5, 10);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 1, 1, 3, 1), Priority = 1, RuleType = CfRuleType.ColorScale, UseThreeColorScale = true,
            MinColor = new RgbColor(255, 0, 0), MidColor = new RgbColor(255, 255, 0), MaxColor = new RgbColor(0, 176, 80),
            MinThresholdType = CfThresholdType.Number, MinThresholdValue = "8",
            MidThresholdType = CfThresholdType.Number, MidThresholdValue = "5",
            MaxThresholdType = CfThresholdType.Number, MaxThresholdValue = "2"
        });

        var vp = GetViewport(wb, sheet);

        GetCell(vp, 1, 1).Style!.FillColor.Should().Be(new CellColor(255, 0, 0));
        GetCell(vp, 2, 1).Style!.FillColor.Should().Be(new CellColor(255, 255, 0));
        GetCell(vp, 3, 1).Style!.FillColor.Should().Be(new CellColor(0, 176, 80));
    }

    [Fact]
    public void CellValueRule_OperandThatIsADefinedNameOrCrossSheetCell_IsResolved()
    {
        // "Cell Value > Thr" with Thr naming one cell, and "> Other!$B$1": both operands evaluate to a 1x1 range
        // that used to be rejected as non-scalar, so the rules never matched.
        var (wb, sheet) = MakeWorkbook();
        var other = wb.AddSheet("Other");
        other.SetCell(new CellAddress(other.Id, 1, 1), Cell.FromValue(new NumberValue(5)));
        other.SetCell(new CellAddress(other.Id, 1, 2), Cell.FromValue(new NumberValue(8)));
        wb.NamedRanges["Thr"] = new GridRange(new CellAddress(other.Id, 1, 1), new CellAddress(other.Id, 1, 1));
        SetNumbers(sheet, 1, 4, 6, 9);
        SetNumbers(sheet, 3, 4, 6, 9);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 1, 1, 3, 1), Priority = 1, RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan, Value1 = "Thr", FormatIfTrue = FillStyle(0, 255, 0)
        });
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 1, 3, 3, 3), Priority = 2, RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan, Value1 = "Other!$B$1", FormatIfTrue = FillStyle(0, 0, 255)
        });

        var vp = GetViewport(wb, sheet);

        GetCell(vp, 1, 1).Style?.FillColor.Should().BeNull();
        GetCell(vp, 2, 1).Style?.FillColor.Should().Be(new CellColor(0, 255, 0));
        GetCell(vp, 3, 1).Style?.FillColor.Should().Be(new CellColor(0, 255, 0));
        GetCell(vp, 2, 3).Style?.FillColor.Should().BeNull();
        GetCell(vp, 3, 3).Style?.FillColor.Should().Be(new CellColor(0, 0, 255));
    }
}
