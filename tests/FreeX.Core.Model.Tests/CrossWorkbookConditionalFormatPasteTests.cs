using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class CrossWorkbookConditionalFormatPasteTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PasteRebasesClippedSourceRulesAndRestoresDestination(bool transpose, bool merge)
    {
        var sourceWorkbook = new Workbook("source");
        var source = sourceWorkbook.AddSheet("Source");
        var destinationWorkbook = new Workbook("destination");
        var collision = new Sheet(source.Id, "Collision");
        destinationWorkbook.InsertSheet(0, collision);
        var target = destinationWorkbook.AddSheet("Target");
        CellAddress S(uint row, uint col) => new(source.Id, row, col);
        CellAddress T(uint row, uint col) => new(target.Id, row, col);
        var rule = new ConditionalFormat
        {
            AppliesTo = new GridRange(S(1, 1), S(1, 3)),
            RuleType = CfRuleType.Formula, FormulaText = "A2>0", Priority = 1
        };
        source.ConditionalFormats.Add(rule);
        collision.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(S(1, 1), S(1, 3)),
            RuleType = CfRuleType.Formula, FormulaText = "A1<0", Priority = 1
        });
        var destination = transpose ? new GridRange(T(4, 4), T(5, 5)) : new GridRange(T(4, 4), T(4, 7));
        var old = new ConditionalFormat
        {
            AppliesTo = destination, RuleType = CfRuleType.Formula, FormulaText = "1>0", Priority = 1
        };
        target.ConditionalFormats.Add(old);
        var sourceRange = new GridRange(S(1, 2), S(1, 3));
        var cells = sourceRange.AllCells().Select(address => (address, Cell.FromValue(new NumberValue(1)))).ToArray();
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            destinationWorkbook, target.Id, sourceRange, cells, destination, PasteCellsMode.All,
            new PasteSpecialOptions(Transpose: transpose, ContentKind: merge
                ? PasteSpecialContentKind.AllMergingConditionalFormats : PasteSpecialContentKind.Default),
            sourceSheetOverride: source, sourceWorkbookOverride: sourceWorkbook);
        rule.FormulaText = "A1<0";
        source.ConditionalFormats.Clear();
        var ctx = new TestCommandContext(destinationWorkbook);

        command.Apply(ctx).Success.Should().BeTrue();
        var pasted = target.ConditionalFormats.Where(r => r.FormulaText != "1>0").ToArray();
        // The two tiles of the destination share one pasted rule, as in Excel.
        pasted.Should().HaveCount(1);
        pasted[0].AppliesTo.Should().Be(destination);
        pasted[0].AdditionalRanges.Should().BeNull();
        pasted[0].FormulaText.Should().Be(transpose ? "E4>0" : "D5>0");
        target.ConditionalFormats.Contains(old).Should().Be(merge);
        collision.ConditionalFormats.Should().ContainSingle().Which.FormulaText.Should().Be("A1<0");

        command.Revert(ctx);
        target.ConditionalFormats.Should().ContainSingle().Which.Should().BeSameAs(old);
        command.Apply(ctx).Success.Should().BeTrue();
        target.ConditionalFormats.Count.Should().Be(merge ? 2 : 1);
    }

    [Fact]
    public void SameWorkbookOverridePreservesCopyTimeRules()
    {
        var workbook = new Workbook("same");
        var sheet = workbook.AddSheet("Sheet");
        var a = new CellAddress(sheet.Id, 1, 1);
        var b = new CellAddress(sheet.Id, 3, 2);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(a, a), RuleType = CfRuleType.Formula, FormulaText = "A1>0"
        });
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(a, a), [(a, Cell.FromValue(new NumberValue(1)))],
            new GridRange(b, b), PasteCellsMode.All, default, sourceSheetOverride: sheet, sourceWorkbookOverride: workbook);
        sheet.ConditionalFormats.Clear();

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.ConditionalFormats.Should().ContainSingle().Which.FormulaText.Should().Be("B3>0");
    }
}
