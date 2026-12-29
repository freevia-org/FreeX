using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Excel gives inserted rows the format of the row above and inserted columns the format of the
/// column to their left, and conditional formatting, data validation and the column's width count as
/// format. Checked in Excel: a data bar on A1:A2 and a validation on F1:F2, then a row inserted at 3
/// and a column at B, give A1:B3 and G1:G3, and the new column B takes column A's width of 18.
/// FreeX left the rules at A1:A2 and gave the new column the default width.
/// </summary>
public sealed class InsertedRowsAndColumnsTakeTheirNeighboursFormatTests
{
    private static GridRange Range(Sheet sheet, uint row1, uint col1, uint row2, uint col2) =>
        new(new CellAddress(sheet.Id, row1, col1), new CellAddress(sheet.Id, row2, col2));

    private static (Workbook Workbook, Sheet Sheet, ConditionalFormat DataBar, DataValidation Validation) Build()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var dataBar = new ConditionalFormat { AppliesTo = Range(sheet, 1, 1, 2, 1), Priority = 1, RuleType = CfRuleType.DataBar };
        var validation = new DataValidation
        {
            AppliesTo = Range(sheet, 1, 6, 2, 6), Type = DvType.WholeNumber,
            Operator = DvOperator.Between, Formula1 = "1", Formula2 = "9",
        };
        sheet.ConditionalFormats.Add(dataBar);
        sheet.DataValidations.Add(validation);
        sheet.ColumnWidths[1] = 18;
        return (workbook, sheet, dataBar, validation);
    }

    [Fact]
    public void RowInsertedRightUnderTheRules_IsCoveredByThem()
    {
        var (workbook, sheet, dataBar, validation) = Build();

        new InsertRowsCommand(sheet.Id, beforeRow: 3, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        dataBar.AppliesTo.Should().Be(Range(sheet, 1, 1, 3, 1));
        validation.AppliesTo.Should().Be(Range(sheet, 1, 6, 3, 6));
    }

    [Fact]
    public void ColumnInsertedRightOfTheRules_IsCoveredByThem_AndTakesTheWidth()
    {
        var (workbook, sheet, dataBar, validation) = Build();

        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 2).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        dataBar.AppliesTo.Should().Be(Range(sheet, 1, 1, 2, 3));
        validation.AppliesTo.Should().Be(Range(sheet, 1, 8, 2, 8), "the validation is further right and only moves");
        sheet.ColumnWidths.Should().Contain(2, 18).And.Contain(3, 18);
    }

    [Fact]
    public void RowAndColumnInsert_MatchExcelsResult()
    {
        var (workbook, sheet, dataBar, validation) = Build();
        var ctx = new TestCommandContext(workbook);

        new InsertRowsCommand(sheet.Id, beforeRow: 3, count: 1).Apply(ctx).Success.Should().BeTrue();
        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(ctx).Success.Should().BeTrue();

        dataBar.AppliesTo.Should().Be(Range(sheet, 1, 1, 3, 2));
        validation.AppliesTo.Should().Be(Range(sheet, 1, 7, 3, 7));
        sheet.ColumnWidths.Should().Contain(2, 18);
    }

    [Fact]
    public void InsertWithAGapBelowOrRightOfTheRules_LeavesThemAlone()
    {
        var (workbook, sheet, dataBar, validation) = Build();
        var ctx = new TestCommandContext(workbook);

        new InsertRowsCommand(sheet.Id, beforeRow: 4, count: 1).Apply(ctx).Success.Should().BeTrue();
        new InsertColumnsCommand(sheet.Id, beforeCol: 3, count: 1).Apply(ctx).Success.Should().BeTrue();

        dataBar.AppliesTo.Should().Be(Range(sheet, 1, 1, 2, 1));
        validation.AppliesTo.Should().Be(Range(sheet, 1, 7, 2, 7));
        sheet.ColumnWidths.Should().NotContainKey(3);
    }

    [Fact]
    public void Undo_PutsTheRulesAndWidthsBack()
    {
        var (workbook, sheet, dataBar, _) = Build();
        var ctx = new TestCommandContext(workbook);
        var insert = new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1);

        insert.Apply(ctx).Success.Should().BeTrue();
        insert.Revert(ctx);

        dataBar.AppliesTo.Should().Be(Range(sheet, 1, 1, 2, 1));
        sheet.ColumnWidths.Should().ContainSingle().Which.Should().Be(new KeyValuePair<uint, double>(1, 18));
    }
}
