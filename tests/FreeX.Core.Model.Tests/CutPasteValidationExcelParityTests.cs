using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Cut and paste replaces the validation of the cells it lands on, as Excel does: the cut cells
/// bring their own rule (or none) and the landing cells' old rule is gone.
/// </summary>
public sealed class CutPasteValidationExcelParityTests
{
    [Fact]
    public void CutPaste_DropsTheLandingCellsRule_AndUndoRestoresIt()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        CellAddress At(uint row, uint col) => new(sheet.Id, row, col);
        var whole = new DataValidation
        {
            AppliesTo = new GridRange(At(2, 4), At(13, 4)), Type = DvType.WholeNumber,
            Operator = DvOperator.Between, Formula1 = "0", Formula2 = "100"
        };
        var list = new DataValidation
        {
            AppliesTo = new GridRange(At(2, 8), At(2, 8)), Type = DvType.List,
            Operator = DvOperator.Between, Formula1 = "\"a,b\""
        };
        var partly = new DataValidation
        {
            AppliesTo = new GridRange(At(3, 8), At(6, 8)), Type = DvType.TextLength,
            Operator = DvOperator.LessThanOrEqual, Formula1 = "5"
        };
        sheet.DataValidations.Add(whole);
        sheet.DataValidations.Add(list);
        sheet.DataValidations.Add(partly);

        var ctx = new TestCommandContext(workbook);
        var command = new MoveRangeCommand(sheet.Id, new GridRange(At(2, 4), At(4, 4)), At(2, 8));
        command.Apply(ctx).Success.Should().BeTrue();

        sheet.DataValidations.Should().NotContain(list, "the list rule on H2 is replaced by the pasted cells");
        partly.AppliesTo.Should().Be(new GridRange(At(5, 8), At(6, 8)));
        new[] { whole.AppliesTo }.Concat(whole.AdditionalRanges).Should().BeEquivalentTo(new[]
        {
            new GridRange(At(5, 4), At(13, 4)),
            new GridRange(At(2, 8), At(4, 8)),
        });

        command.Revert(ctx);
        sheet.DataValidations.Should().Equal(whole, list, partly);
        list.AppliesTo.Should().Be(new GridRange(At(2, 8), At(2, 8)));
        partly.AppliesTo.Should().Be(new GridRange(At(3, 8), At(6, 8)));
        whole.AppliesTo.Should().Be(new GridRange(At(2, 4), At(13, 4)));
        whole.AdditionalRanges.Should().BeEmpty();
    }
}
