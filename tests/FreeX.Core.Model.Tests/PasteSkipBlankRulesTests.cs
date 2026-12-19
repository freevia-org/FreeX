using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class PasteSkipBlankRulesTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SkipBlanks_PreservesDestinationRulesAtBlankSourceCells(bool transpose, bool tiled)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        CellAddress Address(uint row, uint col) => new(sheet.Id, row, col);
        var source = new GridRange(Address(1, 1), Address(2, 2));
        var destination = new GridRange(Address(5, 5), tiled ? Address(9, 8) : Address(6, 6));
        var oldRange = destination;
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = source, RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan, Value1 = "10", Priority = 1
        });
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = oldRange, RuleType = CfRuleType.CellValue,
            Operator = CfOperator.LessThan, Value1 = "0", Priority = 2
        });
        sheet.DataValidations.Add(new DataValidation { AppliesTo = source, Type = DvType.List, Formula1 = "Yes,No" });
        sheet.DataValidations.Add(new DataValidation { AppliesTo = oldRange, Type = DvType.Decimal, Formula1 = "1" });
        var cells = source.AllCells().Select(a => (a,
            Cell.FromValue(a == Address(1, 1) || a == Address(2, 2)
                ? new NumberValue(1) : BlankValue.Instance))).ToList();
        var command = PasteCommandFactory.CreateInternalPasteCommand(workbook, sheet.Id, source, cells,
            destination, PasteCellsMode.All, new PasteSpecialOptions(Transpose: transpose, SkipBlanks: true));

        command.Apply(context).Success.Should().BeTrue();
        foreach (var address in destination.AllCells())
        {
            var copied = (address.Row - 5) % 2 == (address.Col - 5) % 2;
            sheet.ConditionalFormats.Any(r => r.Value1 == "10" && r.Contains(address)).Should().Be(copied);
            sheet.ConditionalFormats.Any(r => r.Value1 == "0" && r.Contains(address)).Should().Be(!copied);
            sheet.DataValidations.Any(r => r.Formula1 == "Yes,No" && r.AppliesTo.Contains(address)).Should().Be(copied);
            sheet.DataValidations.Any(r => r.Formula1 == "1" && r.AppliesTo.Contains(address)).Should().Be(!copied);
        }
        command.Revert(context);
        sheet.ConditionalFormats.Should().HaveCount(2);
        sheet.DataValidations.Should().HaveCount(2);
    }
}
