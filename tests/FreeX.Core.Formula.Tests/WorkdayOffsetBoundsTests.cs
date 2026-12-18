using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class WorkdayOffsetBoundsTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=WORKDAY(45000,2147483647)")]
    [InlineData("=WORKDAY(45000,-2147483647)")]
    [InlineData("=WORKDAY.INTL(45000,2147483647,\"0000011\",A1)")]
    [InlineData("=WORKDAY.INTL(45000,-2147483647,1,A1)")]
    [InlineData("=WORKDAY(1,-2)")]
    [InlineData("=WORKDAY.INTL(1,-2)")]
    [InlineData("=WORKDAY(2958465,1)")]
    [InlineData("=WORKDAY.INTL(2958465,1)")]
    public void OffsetOutsideExcelDateRange_ReturnsNum(string formula)
    {
        var sheet = CreateSheet(out var workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(45293));
        _eval.Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=WORKDAY(45292,1,A1)", 45294)]
    [InlineData("=WORKDAY.INTL(45292,1,\"0000011\",A1)", 45294)]
    [InlineData("=WORKDAY.INTL(45292,1,\"0000000\",A1)", 45294)]
    [InlineData("=WORKDAY(45294,-1,A1)", 45292)]
    [InlineData("=WORKDAY.INTL(45294,-1,1,A1)", 45292)]
    public void OrdinaryOffsets_RespectWeekendsAndHolidays(string formula, double expected)
    {
        var sheet = CreateSheet(out var workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(45293));
        _eval.Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=WORKDAY(0,0)", 0)]
    [InlineData("=WORKDAY.INTL(0,0,\"1111111\")", 0)]
    [InlineData("=WORKDAY(0,1)", 3)]
    [InlineData("=WORKDAY.INTL(0,1,\"0000011\")", 3)]
    [InlineData("=WORKDAY(0,-1)", -1)]
    [InlineData("=WORKDAY.INTL(0,-1)", -1)]
    public void OffsetsUse1904Epoch(string formula, double expected)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        var result = _eval.Evaluate(formula, sheet, workbook);
        if (expected < 0)
            result.Should().Be(ErrorValue.Num);
        else
            result.Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("0000011")]
    [InlineData("1000000")]
    [InlineData("1111110")]
    [InlineData("0000000")]
    [InlineData("0101010")]
    public void WholeWeekSkipping_MatchesDayByDayAcrossWeekendMasks(string mask)
    {
        var sheet = CreateSheet(out var workbook);
        var monday = new DateTime(2024, 1, 1);
        foreach (var startOffset in new[] { 0, 5, 6 })
        foreach (var days in new[] { -100, -20, -5, -1, 1, 5, 20, 100 })
        {
            var date = monday.AddDays(startOffset);
            var remaining = Math.Abs(days);
            while (remaining > 0)
            {
                date = date.AddDays(Math.Sign(days));
                var weekday = ((int)date.DayOfWeek + 6) % 7;
                if (mask[weekday] == '0')
                    remaining--;
            }

            var expected = 45292 + (date - monday).Days;
            var formula = $"=WORKDAY.INTL({45292 + startOffset},{days},\"{mask}\")";
            _eval.Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected), formula);
        }
    }

    private static Sheet CreateSheet(out Workbook workbook)
    {
        workbook = new Workbook();
        return workbook.AddSheet("S");
    }
}
