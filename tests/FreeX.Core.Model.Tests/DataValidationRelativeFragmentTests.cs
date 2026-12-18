using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class DataValidationRelativeFragmentTests
{
    private static GridRange Range(Sheet sheet, uint firstRow, uint firstCol, uint lastRow, uint lastCol) =>
        new(new CellAddress(sheet.Id, firstRow, firstCol), new CellAddress(sheet.Id, lastRow, lastCol));

    [Theory]
    [InlineData("clear")]
    [InlineData("set")]
    [InlineData("paste")]
    [InlineData("format")]
    public void RemovingTheAnchorRebasesSurvivingValidation(string operation)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var original = new DataValidation
        {
            AppliesTo = Range(sheet, 1, 1, 5, 1), Type = DvType.Custom,
            Formula1 = "=B1+$C1+B$1+$C$1>0"
        };
        sheet.DataValidations.Add(original);
        var removed = Range(sheet, 1, 1, 2, 1);
        IWorkbookCommand command = operation switch
        {
            "clear" => new ClearDataValidationCommand(sheet.Id, removed),
            "set" => new SetDataValidationCommand(sheet.Id, new DataValidation
            {
                AppliesTo = removed, Type = DvType.List, Formula1 = "Yes,No"
            }),
            "paste" => new PasteDataValidationCommand(sheet.Id, Range(sheet, 1, 6, 2, 6), removed, false),
            _ => new FormatPainterDataValidationCommand(sheet.Id, Range(sheet, 1, 6, 2, 6), removed)
        };
        command.Apply(context).Success.Should().BeTrue();
        var remaining = sheet.DataValidations.Single(rule => rule.AppliesTo == Range(sheet, 3, 1, 5, 1));
        remaining.Formula1.Should().Be("=B3+$C3+B$1+$C$1>0");
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 3), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new NumberValue(1));
        DataValidationService.Validate(remaining, new NumberValue(42), sheet, new CellAddress(sheet.Id, 4, 1), workbook)
            .Should().BeNull();
        command.Revert(context);
        var restored = sheet.DataValidations.Should().ContainSingle().Which;
        restored.Id.Should().Be(original.Id);
        restored.AppliesTo.Should().Be(original.AppliesTo);
        restored.Formula1.Should().Be(original.Formula1);
    }

    [Theory]
    [InlineData(false, "=D5+$C5+D$1+$C$1>0")]
    [InlineData(true, "=C6+$C6+A$1+$C$1>0")]
    public void PastingPartOfARuleUsesItsOriginalAnchor(bool transpose, string expected)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = Range(sheet, 1, 1, 4, 2), Type = DvType.Custom,
            Formula1 = "=B1+$C1+B$1+$C$1>0"
        });
        var source = Range(sheet, 3, 2, 4, 2);
        var destination = new CellAddress(sheet.Id, 5, 3);
        new PasteDataValidationCommand(sheet.Id, source, destination, transpose).Apply(context).Success.Should().BeTrue();
        var pasted = sheet.DataValidations.Single(rule => rule.AppliesTo.Start == destination);
        pasted.Formula1.Should().Be(expected);
    }

    [Fact]
    public void FormatPainterFromAnInteriorCellUsesTheRuleAnchor()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = Range(sheet, 1, 1, 4, 1), Type = DvType.List, Formula1 = "=B1:B3"
        });
        new FormatPainterDataValidationCommand(sheet.Id, Range(sheet, 3, 1, 3, 1), Range(sheet, 5, 3, 6, 3))
            .Apply(context).Success.Should().BeTrue();
        sheet.DataValidations.Single(rule => rule.AppliesTo == Range(sheet, 5, 3, 6, 3))
            .Formula1.Should().Be("=D5:D7");
    }

    [Fact]
    public void SplittingInlineListPreservesCellLikeLiteralAndRebasesBothBounds()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        sheet.DataValidations.Add(new DataValidation { AppliesTo = Range(sheet, 1, 1, 4, 1), Type = DvType.List, Formula1 = "A1" });
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = Range(sheet, 1, 2, 4, 2), Type = DvType.Decimal,
            Operator = DvOperator.Between, Formula1 = "=C1", Formula2 = "=D1"
        });
        new ClearDataValidationCommand(sheet.Id, Range(sheet, 1, 1, 2, 2)).Apply(context).Success.Should().BeTrue();
        sheet.DataValidations.Single(rule => rule.Type == DvType.List).Formula1.Should().Be("A1");
        var bounds = sheet.DataValidations.Single(rule => rule.Type == DvType.Decimal);
        bounds.Formula1.Should().Be("=C3");
        bounds.Formula2.Should().Be("=D3");
    }
}
