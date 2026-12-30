using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class DataValidationStylePreservationTests
{
    [Theory]
    [InlineData(false, false, 5)]
    [InlineData(false, false, -5)]
    [InlineData(false, true, 5)]
    [InlineData(false, true, -5)]
    [InlineData(true, false, 5)]
    [InlineData(true, false, -5)]
    [InlineData(true, true, 5)]
    [InlineData(true, true, -5)]
    public void FormulaValidationRestoresFormattingOfAnEmptyCell(bool custom, bool runBacked, int candidate)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var target = new CellAddress(sheet.Id, 1, 2);
        var style = new StyleId(7);
        if (runBacked)
            sheet.SetStyleOnlyRuns([new StyleOnlyRun(1, 1, 3, style)]);
        else
            sheet.SetStyleOnly(1, 2, style);
        sheet.SetStyleOnlySource(1, 2, StyleOnlySource.Row);
        var originalStyle = sheet.CaptureStyleOnlyState(1, 2);
        var originalCount = sheet.StyleOnlyCellCount;
        var rule = new DataValidation
        {
            AppliesTo = new GridRange(target, target),
            Type = custom ? DvType.Custom : DvType.Decimal,
            Operator = DvOperator.LessThanOrEqual,
            Formula1 = custom ? "=B1>0" : "=B1*2",
            AllowBlank = false
        };

        var error = DataValidationService.Validate(rule, new NumberValue(candidate), sheet, target, workbook);

        (error is null).Should().Be(candidate > 0);
        sheet.GetCell(target).Should().BeNull();
        sheet.GetStyleOnly(1, 2).Should().Be(style);
        sheet.CaptureStyleOnlyState(1, 2).Should().Be(originalStyle);
        sheet.StyleOnlyCellCount.Should().Be(originalCount);
    }
}
