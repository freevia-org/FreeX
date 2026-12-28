using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class DataValidationCandidateBoundTests
{
    [Theory]
    [InlineData(5, true)]
    [InlineData(-5, false)]
    public void FormulaBound_SeesProposedValueAndRestoresOriginal(int candidate, bool valid)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var target = new CellAddress(sheet.Id, 1, 2);
        sheet.SetCell(target, Cell.FromValue(new NumberValue(0)));
        var rule = new DataValidation
        {
            AppliesTo = new GridRange(target, target), Type = DvType.Decimal,
            Operator = DvOperator.LessThanOrEqual, Formula1 = "=B1*2", AllowBlank = false
        };

        var error = DataValidationService.Validate(rule, new NumberValue(candidate), sheet, target, workbook);

        (error is null).Should().Be(valid);
        sheet.GetValue(target).Should().Be(new NumberValue(0));
    }

    [Fact]
    public void RelativeFormulaBound_UsesTheCandidateAtTheShiftedTarget()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var first = new CellAddress(sheet.Id, 1, 2);
        var target = new CellAddress(sheet.Id, 2, 2);
        sheet.SetCell(target, Cell.FromValue(new NumberValue(0)));
        var rule = new DataValidation
        {
            AppliesTo = new GridRange(first, target), Type = DvType.WholeNumber,
            Operator = DvOperator.Between, Formula1 = "0", Formula2 = "=B1*2", AllowBlank = false
        };

        DataValidationService.Validate(rule, new NumberValue(5), sheet, target, workbook).Should().BeNull();
        sheet.GetValue(target).Should().Be(new NumberValue(0));
    }
}
