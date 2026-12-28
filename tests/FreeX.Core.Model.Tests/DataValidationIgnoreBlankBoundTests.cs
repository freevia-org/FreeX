using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class DataValidationIgnoreBlankBoundTests
{
    [Theory]
    [InlineData(DvType.WholeNumber)]
    [InlineData(DvType.Decimal)]
    [InlineData(DvType.Date)]
    [InlineData(DvType.Time)]
    [InlineData(DvType.TextLength)]
    public void BlankReferencedBound_AllowsEntryOnlyWhenIgnoreBlankIsOn(DvType type)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var target = new CellAddress(sheet.Id, 1, 2);
        var rule = new DataValidation
        {
            AppliesTo = new GridRange(target, target), Type = type, Operator = DvOperator.Between,
            Formula1 = "=$A$1", Formula2 = "5", AllowBlank = true
        };
        ScalarValue value = type == DvType.TextLength ? new TextValue("longer") : new NumberValue(10);

        DataValidationService.Validate(rule, value, sheet, target, workbook).Should().BeNull();
        rule.AllowBlank = false;
        DataValidationService.Validate(rule, value, sheet, target, workbook).Should().NotBeNull();
        rule.AllowBlank = true;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new NumberValue(1)));
        DataValidationService.Validate(rule, value, sheet, target, workbook).Should().NotBeNull();
    }

    [Fact]
    public void BlankReferencedMaximum_UsesShiftedReferenceForEachTarget()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var first = new CellAddress(sheet.Id, 1, 2);
        var second = new CellAddress(sheet.Id, 2, 2);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new NumberValue(5)));
        var rule = new DataValidation
        {
            AppliesTo = new GridRange(first, second), Type = DvType.WholeNumber,
            Operator = DvOperator.Between, Formula1 = "0", Formula2 = "=A1", AllowBlank = true
        };

        DataValidationService.Validate(rule, new NumberValue(10), sheet, first, workbook).Should().NotBeNull();
        DataValidationService.Validate(rule, new NumberValue(10), sheet, second, workbook).Should().BeNull();
    }

    [Fact]
    public void BlankBoundOnAnotherSheet_AlsoWorksThroughSingleCellName()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Entry");
        var limits = workbook.AddSheet("Limits");
        var limit = new CellAddress(limits.Id, 1, 1);
        workbook.DefineNamedRange("LimitCell", new GridRange(limit, limit));
        var target = new CellAddress(sheet.Id, 1, 2);
        var rule = new DataValidation
        {
            AppliesTo = new GridRange(target, target), Type = DvType.Decimal,
            Operator = DvOperator.LessThan, Formula1 = "=Limits!$A$1", AllowBlank = true
        };

        DataValidationService.Validate(rule, new NumberValue(10), sheet, target, workbook).Should().BeNull();
        rule.Formula1 = "=LimitCell";
        DataValidationService.Validate(rule, new NumberValue(10), sheet, target, workbook).Should().BeNull();
        limits.SetCell(limit, Cell.FromValue(new NumberValue(5)));
        DataValidationService.Validate(rule, new NumberValue(10), sheet, target, workbook).Should().NotBeNull();
    }

    [Fact]
    public void UnusedOrCalculatedBoundsAndSelfReferences_DoNotTriggerBlankExemption()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var target = new CellAddress(sheet.Id, 1, 2);
        var rule = new DataValidation
        {
            AppliesTo = new GridRange(target, target), Type = DvType.WholeNumber,
            Operator = DvOperator.LessThan, Formula1 = "5", Formula2 = "=A1", AllowBlank = true
        };
        DataValidationService.Validate(rule, new NumberValue(10), sheet, target, workbook).Should().NotBeNull();
        rule.Formula1 = "=A1+5";
        DataValidationService.Validate(rule, new NumberValue(10), sheet, target, workbook).Should().NotBeNull();
        rule.Formula1 = "=B1";
        DataValidationService.Validate(rule, new NumberValue(10), sheet, target, workbook).Should().NotBeNull();
    }
}
