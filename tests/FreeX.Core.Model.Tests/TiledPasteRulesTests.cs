using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class TiledPasteRulesTests
{
    [Theory]
    [InlineData(PasteCellsMode.All, false, false)]
    [InlineData(PasteCellsMode.All, true, false)]
    [InlineData(PasteCellsMode.Formats, false, false)]
    [InlineData(PasteCellsMode.Formats, true, false)]
    [InlineData(PasteCellsMode.All, false, true)]
    public void TiledPaste_CarriesRulesAcrossClippedTilesAndRestoresOnUndo(
        PasteCellsMode mode, bool transpose, bool merge)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        CellAddress Address(uint row, uint col) => new(sheet.Id, row, col);
        var source = new GridRange(Address(1, 1), Address(2, 2));
        var destination = new GridRange(Address(5, 5), Address(9, 7));
        var ruleRange = new GridRange(Address(1, 1), Address(1, 2));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = ruleRange, RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan, Value1 = "10", Priority = 1
        });
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = ruleRange, Type = DvType.List, Formula1 = "Yes,No"
        });
        var oldRange = new GridRange(Address(4, 5), Address(9, 5));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = oldRange, RuleType = CfRuleType.CellValue,
            Operator = CfOperator.LessThan, Value1 = "0", Priority = 2
        });
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = oldRange, Type = DvType.Decimal, Formula1 = "1"
        });
        var cells = source.AllCells().Select(a => (a, Cell.FromValue(new NumberValue(1)))).ToList();
        var options = new PasteSpecialOptions(Transpose: transpose,
            ContentKind: merge ? PasteSpecialContentKind.AllMergingConditionalFormats : PasteSpecialContentKind.Default);
        var command = PasteCommandFactory.CreateInternalPasteCommand(workbook, sheet.Id, source, cells,
            destination, mode, options);

        command.Apply(context).Success.Should().BeTrue();
        foreach (var address in destination.AllCells())
        {
            var expected = transpose ? (address.Col - 5) % 2 == 0 : (address.Row - 5) % 2 == 0;
            sheet.ConditionalFormats.Any(r => r.Value1 == "10" && r.Contains(address)).Should().Be(expected);
            if (mode == PasteCellsMode.All)
                sheet.DataValidations.Any(r => r.Formula1 == "Yes,No" && r.AppliesTo.Contains(address)).Should().Be(expected);
        }
        sheet.ConditionalFormats.Any(r => r.Value1 == "0" && r.Contains(Address(5, 5))).Should().Be(merge);
        sheet.ConditionalFormats.Any(r => r.Value1 == "0" && r.Contains(Address(4, 5))).Should().BeTrue();
        command.Revert(context);
        sheet.ConditionalFormats.Should().HaveCount(2);
        sheet.DataValidations.Should().HaveCount(2);
        command.Apply(context).Success.Should().BeTrue();
        command.Revert(context);
        sheet.ConditionalFormats.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(PasteCellsMode.All)]
    [InlineData(PasteCellsMode.Formats)]
    public void PasteWithoutSourceConditionalFormats_ClearsOnlyDestination(PasteCellsMode mode)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        CellAddress Address(uint row, uint col) => new(sheet.Id, row, col);
        var source = new GridRange(Address(1, 1), Address(2, 1));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(Address(4, 1), Address(7, 1)),
            RuleType = CfRuleType.CellValue, Operator = CfOperator.GreaterThan, Value1 = "10"
        });
        var command = PasteCommandFactory.CreateInternalPasteCommand(workbook, sheet.Id, source,
            source.AllCells().Select(a => (a, Cell.FromValue(BlankValue.Instance))).ToList(),
            Address(5, 1), mode, default);
        command.Apply(context).Success.Should().BeTrue();
        sheet.ConditionalFormats.Any(r => r.Contains(Address(4, 1))).Should().BeTrue();
        sheet.ConditionalFormats.Any(r => r.Contains(Address(5, 1))).Should().BeFalse();
        sheet.ConditionalFormats.Any(r => r.Contains(Address(6, 1))).Should().BeFalse();
        sheet.ConditionalFormats.Any(r => r.Contains(Address(7, 1))).Should().BeTrue();
        command.Revert(context);
        sheet.ConditionalFormats.Should().ContainSingle();
    }
}
