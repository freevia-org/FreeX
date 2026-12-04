using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Conditional-format / data-validation range behavior under structural edits, measured against real Excel
/// (Range.FormatConditions.AppliesTo and Range.Validation after the same operation; round probes-cf-dv).
/// </summary>
public sealed class ExcelProbeRuleStructuralEditTests
{
    private static GridRange Rng(Sheet sheet, uint r1, uint c1, uint r2, uint c2) =>
        new(new CellAddress(sheet.Id, r1, c1), new CellAddress(sheet.Id, r2, c2));

    private static (Workbook wb, Sheet sheet, TestCommandContext ctx) Setup()
    {
        var wb = new Workbook("t");
        var sheet = wb.AddSheet("Sheet1");
        for (uint r = 1; r <= 10; r++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, r, 1), Cell.FromValue(new NumberValue(r)));
            sheet.SetCell(new CellAddress(sheet.Id, r, 2), Cell.FromValue(new NumberValue(11 - r)));
        }

        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = Rng(sheet, 1, 1, 10, 1), Priority = 1, RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan, Value1 = "5", FormatIfTrue = new CellStyle { FillColor = new CellColor(255, 0, 0) }
        });
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = Rng(sheet, 1, 1, 10, 1), Type = DvType.WholeNumber, Operator = DvOperator.Between, Formula1 = "1", Formula2 = "100"
        });
        return (wb, sheet, new TestCommandContext(wb));
    }

    private static bool CfCovers(Sheet sheet, uint row, uint col) =>
        sheet.ConditionalFormats.Any(rule => rule.Contains(new CellAddress(sheet.Id, row, col)));

    private static bool DvCovers(Sheet sheet, uint row, uint col) =>
        DataValidationService.GetApplicable(sheet, new CellAddress(sheet.Id, row, col)).Any();

    [Fact]
    public void CutPartOfARule_SplitsIt_AndUndoRestoresIt()
    {
        var (_, sheet, ctx) = Setup();
        var command = new MoveRangeCommand(sheet.Id, Rng(sheet, 1, 1, 3, 1), new CellAddress(sheet.Id, 1, 3));

        command.Apply(ctx).Success.Should().BeTrue();

        for (uint row = 1; row <= 3; row++)
        {
            CfCovers(sheet, row, 1).Should().BeFalse($"A{row} was cut out of the rule");
            DvCovers(sheet, row, 1).Should().BeFalse();
            CfCovers(sheet, row, 3).Should().BeTrue($"C{row} received the moved cells' rule");
            DvCovers(sheet, row, 3).Should().BeTrue();
        }

        for (uint row = 4; row <= 10; row++)
        {
            CfCovers(sheet, row, 1).Should().BeTrue();
            DvCovers(sheet, row, 1).Should().BeTrue();
        }

        command.Revert(ctx);

        sheet.ConditionalFormats.Single().AppliesTo.Should().Be(Rng(sheet, 1, 1, 10, 1));
        (sheet.ConditionalFormats.Single().AdditionalRanges?.Count ?? 0).Should().Be(0);
        sheet.DataValidations.Single().AppliesTo.Should().Be(Rng(sheet, 1, 1, 10, 1));
        sheet.DataValidations.Single().AdditionalRanges.Should().BeEmpty();
    }

    [Fact]
    public void CutAMiddleCell_LeavesAHoleAndMovesItsRule()
    {
        var (_, sheet, ctx) = Setup();

        new MoveRangeCommand(sheet.Id, Rng(sheet, 4, 1, 4, 1), new CellAddress(sheet.Id, 4, 3)).Apply(ctx).Success.Should().BeTrue();

        CfCovers(sheet, 4, 1).Should().BeFalse();
        CfCovers(sheet, 4, 3).Should().BeTrue();
        CfCovers(sheet, 3, 1).Should().BeTrue();
        CfCovers(sheet, 5, 1).Should().BeTrue();
        DvCovers(sheet, 4, 1).Should().BeFalse();
        DvCovers(sheet, 4, 3).Should().BeTrue();
    }

    [Fact]
    public void InsertRowDirectlyBelowARule_ExtendsIt_ButNotOneRowFurtherDown()
    {
        var (_, sheet, ctx) = Setup();
        new InsertRowsCommand(sheet.Id, beforeRow: 11).Apply(ctx).Success.Should().BeTrue();
        sheet.ConditionalFormats.Single().AppliesTo.Should().Be(Rng(sheet, 1, 1, 11, 1));
        sheet.DataValidations.Single().AppliesTo.Should().Be(Rng(sheet, 1, 1, 11, 1));

        var (_, sheet2, ctx2) = Setup();
        new InsertRowsCommand(sheet2.Id, beforeRow: 12).Apply(ctx2).Success.Should().BeTrue();
        sheet2.ConditionalFormats.Single().AppliesTo.Should().Be(Rng(sheet2, 1, 1, 10, 1));
    }

    [Fact]
    public void InsertColumnDirectlyRightOfARule_ExtendsIt_ButInsertingAtItsFirstColumnDoesNot()
    {
        var (_, sheet, ctx) = Setup();
        new InsertColumnsCommand(sheet.Id, beforeCol: 2).Apply(ctx).Success.Should().BeTrue();
        sheet.ConditionalFormats.Single().AppliesTo.Should().Be(Rng(sheet, 1, 1, 10, 2));
        sheet.DataValidations.Single().AppliesTo.Should().Be(Rng(sheet, 1, 1, 10, 2));

        var (_, sheet2, ctx2) = Setup();
        new InsertColumnsCommand(sheet2.Id, beforeCol: 1).Apply(ctx2).Success.Should().BeTrue();
        sheet2.ConditionalFormats.Single().AppliesTo.Should().Be(Rng(sheet2, 1, 2, 10, 2), "the rule moves right with its cells");
    }

    [Fact]
    public void InsertCellsShiftRight_MovesOnlyTheBandCellsOfTheRule()
    {
        var (_, sheet, ctx) = Setup();

        new InsertCellsCommand(sheet.Id, Rng(sheet, 5, 1, 5, 1), InsertCellsShiftDirection.Right).Apply(ctx).Success.Should().BeTrue();

        CfCovers(sheet, 5, 1).Should().BeFalse("the shifted cell took its rule with it");
        CfCovers(sheet, 5, 2).Should().BeTrue();
        CfCovers(sheet, 4, 1).Should().BeTrue();
        CfCovers(sheet, 6, 1).Should().BeTrue();
        DvCovers(sheet, 5, 1).Should().BeFalse();
        DvCovers(sheet, 5, 2).Should().BeTrue();
    }

    [Fact]
    public void FillDown_ExtendsTheRulesOverTheWholeFilledRange_IncludingAPartialTile()
    {
        var (_, sheet, ctx) = Setup();
        var command = new AutofillCommand(sheet.Id, Rng(sheet, 9, 1, 10, 1), Rng(sheet, 11, 1, 13, 1));

        command.Apply(ctx).Success.Should().BeTrue();

        for (uint row = 11; row <= 13; row++)
        {
            CfCovers(sheet, row, 1).Should().BeTrue($"A{row} is part of the fill");
            DvCovers(sheet, row, 1).Should().BeTrue();
        }

        command.Revert(ctx);

        CfCovers(sheet, 11, 1).Should().BeFalse("undo removes the extension");
        DvCovers(sheet, 11, 1).Should().BeFalse();
        DvCovers(sheet, 13, 1).Should().BeFalse();
        sheet.ConditionalFormats.Single().AppliesTo.Should().Be(Rng(sheet, 1, 1, 10, 1));
    }

    [Fact]
    public void FillRight_ExtendsTheConditionalFormat()
    {
        var (_, sheet, ctx) = Setup();

        new AutofillCommand(sheet.Id, Rng(sheet, 1, 1, 10, 1), Rng(sheet, 1, 2, 10, 3)).Apply(ctx).Success.Should().BeTrue();

        CfCovers(sheet, 5, 2).Should().BeTrue();
        CfCovers(sheet, 10, 3).Should().BeTrue();
    }

    [Fact]
    public void PasteSpecialFormats_CarriesTheConditionalFormat_ButNotTheValidation()
    {
        var (wb, sheet, ctx) = Setup();
        var source = Rng(sheet, 1, 1, 3, 1);
        var cells = source.AllCells()
            .Select(address => (address, sheet.GetCell(address) ?? Cell.FromValue(new BlankValue())))
            .ToList();

        var command = PasteCommandFactory.CreateInternalPasteCommand(
            wb, sheet.Id, source, cells, new CellAddress(sheet.Id, 1, 3), PasteCellsMode.Formats, new PasteSpecialOptions());
        command.Apply(ctx).Success.Should().BeTrue();

        CfCovers(sheet, 2, 3).Should().BeTrue("Paste Special > Formats copies conditional formatting");
        DvCovers(sheet, 2, 3).Should().BeFalse("it does not copy data validation");
    }
}
