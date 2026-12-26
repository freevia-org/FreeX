using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class CrossWorkbookValidationPasteTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PasteUsesCapturedSourceRulesAndUndoRestoresTarget(bool tiled, bool transpose)
    {
        var sourceWorkbook = new Workbook("source");
        var source = sourceWorkbook.AddSheet("Source");
        var destinationWorkbook = new Workbook("destination");
        var collision = new Sheet(source.Id, "Collision");
        destinationWorkbook.InsertSheet(0, collision);
        var target = destinationWorkbook.AddSheet("Target");
        var a = new CellAddress(source.Id, 1, 1);
        var b = new CellAddress(source.Id, 1, 2);
        source.SetCell(a, Cell.FromValue(new TextValue("a")));
        source.SetCell(b, Cell.FromValue(new TextValue("b")));
        source.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(a, b), Type = DvType.List, Formula1 = "Yes,No"
        });
        collision.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(a, b), Type = DvType.List, Formula1 = "Wrong"
        });
        var start = new CellAddress(target.Id, 4, 4);
        var end = new CellAddress(target.Id, tiled ? 5u : 4u, tiled || !transpose ? 5u : 4u);
        if (!tiled && transpose)
            end = new CellAddress(target.Id, 5, 4);
        var old = new DataValidation { AppliesTo = new GridRange(start, end), Type = DvType.List, Formula1 = "Old" };
        target.DataValidations.Add(old);
        var captured = source.DataValidations.Select(rule => rule.Clone()).ToArray();
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            destinationWorkbook, target.Id, new GridRange(a, b),
            [(a, source.GetCell(a)!), (b, source.GetCell(b)!)], new GridRange(start, end),
            PasteCellsMode.All, new PasteSpecialOptions(Transpose: transpose),
            sourceSheetOverride: source, sourceWorkbookOverride: sourceWorkbook,
            sourceValidationsOverride: captured, sourceSheetNameOverride: source.Name);
        source.DataValidations.Clear();
        var ctx = new TestCommandContext(destinationWorkbook);

        command.Apply(ctx).Success.Should().BeTrue();
        target.DataValidations.Should().NotBeEmpty();
        target.DataValidations.Select(rule => rule.Formula1).Should().OnlyContain(value => value == "Yes,No");
        target.DataValidations.Should().Contain(rule => rule.AppliesTo.Contains(start));
        target.DataValidations.Should().Contain(rule => rule.AppliesTo.Contains(end));
        command.Revert(ctx);
        target.DataValidations.Should().ContainSingle().Which.Id.Should().Be(old.Id);
        target.DataValidations[0].Formula1.Should().Be("Old");
        collision.DataValidations[0].Formula1.Should().Be("Wrong");
    }

    [Fact]
    public void OverlappingPastePreservesSourceRuleBeforeClearingDestination()
    {
        var workbook = new Workbook("overlap");
        var sheet = workbook.AddSheet("Sheet");
        var a = new CellAddress(sheet.Id, 1, 1);
        var b = new CellAddress(sheet.Id, 1, 2);
        var c = new CellAddress(sheet.Id, 1, 3);
        sheet.SetCell(a, Cell.FromValue(new TextValue("a")));
        sheet.SetCell(b, Cell.FromValue(new TextValue("b")));
        sheet.DataValidations.Add(new DataValidation { AppliesTo = new GridRange(a, b), Type = DvType.List, Formula1 = "Yes,No" });
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(a, b), [(a, sheet.GetCell(a)!), (b, sheet.GetCell(b)!)],
            new GridRange(b, c), PasteCellsMode.All, default, sourceSheetOverride: sheet);
        var ctx = new TestCommandContext(workbook);
        command.Apply(ctx).Success.Should().BeTrue();
        sheet.DataValidations.Should().Contain(rule => rule.AppliesTo.Contains(c) && rule.Formula1 == "Yes,No");
    }
}
