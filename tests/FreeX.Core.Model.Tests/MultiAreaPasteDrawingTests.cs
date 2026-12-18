using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class MultiAreaPasteDrawingTests
{
    [Fact]
    public void OverlappingPasteReadsTrailingAreaBeforeOverwritingIt()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var first = new CellAddress(sheet.Id, 1, 1);
        var last = new CellAddress(sheet.Id, 1, 3);
        sheet.Comments[first] = "first";
        sheet.Comments[last] = "last";
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(first, last),
            new[] { (first, Cell.FromValue(new TextValue("a"))), (last, Cell.FromValue(new TextValue("c"))) },
            last, PasteCellsMode.All, default, [new GridRange(first, first), new GridRange(last, last)]);

        command.Apply(context).Success.Should().BeTrue();
        sheet.Comments[last].Should().Be("first");
        sheet.Comments[new CellAddress(sheet.Id, 1, 5)].Should().Be("last");
        command.Revert(context);
        sheet.Comments[first].Should().Be("first");
        sheet.Comments[last].Should().Be("last");
    }

    [Fact]
    public void PastePreservesCommentsAndValidationInDestinationGaps()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var first = new CellAddress(sheet.Id, 1, 1);
        var last = new CellAddress(sheet.Id, 1, 3);
        var destination = new CellAddress(sheet.Id, 10, 10);
        var gap = new CellAddress(sheet.Id, 10, 11);
        sheet.Comments[first] = "copied";
        sheet.Comments[gap] = "keep";
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(gap, gap), Type = DvType.WholeNumber, Formula1 = "1"
        });
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(first, last),
            new[] { (first, Cell.FromValue(new TextValue("a"))), (last, Cell.FromValue(new TextValue("c"))) },
            destination, PasteCellsMode.All, default, [new GridRange(first, first), new GridRange(last, last)]);

        command.Apply(context).Success.Should().BeTrue();
        sheet.Comments[destination].Should().Be("copied");
        sheet.Comments[gap].Should().Be("keep");
        sheet.DataValidations.Should().ContainSingle(rule => rule.AppliesTo.Contains(gap));
        command.Revert(context);
        sheet.Comments[gap].Should().Be("keep");
        sheet.DataValidations.Should().ContainSingle(rule => rule.AppliesTo.Contains(gap));
    }

    [Fact]
    public void PasteCarriesOnlyDrawingsAnchoredInCopiedAreas()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var first = new CellAddress(sheet.Id, 1, 1);
        var gap = new CellAddress(sheet.Id, 1, 2);
        var last = new CellAddress(sheet.Id, 1, 3);
        var destination = new CellAddress(sheet.Id, 10, 10);
        var range = new GridRange(first, last);
        var areas = new[] { new GridRange(first, first), new GridRange(last, last) };
        var selectedShape = new DrawingShapeModel { Anchor = first };
        var gapShape = new DrawingShapeModel { Anchor = gap };
        sheet.DrawingShapes.Add(selectedShape);
        sheet.DrawingShapes.Add(gapShape);
        var selectedTextBox = new TextBoxModel { Anchor = last, Text = "selected" };
        var gapTextBox = new TextBoxModel { Anchor = gap, Text = "gap" };
        sheet.TextBoxes.Add(selectedTextBox);
        sheet.TextBoxes.Add(gapTextBox);

        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, range,
            new[] { (first, Cell.FromValue(new TextValue("a"))), (last, Cell.FromValue(new TextValue("c"))) },
            destination, PasteCellsMode.All, default, areas);

        var outcome = command.Apply(context);
        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        sheet.DrawingShapes.Should().HaveCount(3);
        sheet.TextBoxes.Should().HaveCount(3);
        sheet.DrawingShapes.Single(s => s.Id != selectedShape.Id && s.Id != gapShape.Id)
            .Anchor.Should().Be(destination);
        sheet.TextBoxes.Single(t => t.Id != selectedTextBox.Id && t.Id != gapTextBox.Id)
            .Anchor.Should().Be(new CellAddress(sheet.Id, 10, 12));
        command.Revert(context);
        sheet.DrawingShapes.Should().HaveCount(2);
        sheet.TextBoxes.Should().HaveCount(2);
    }
}
