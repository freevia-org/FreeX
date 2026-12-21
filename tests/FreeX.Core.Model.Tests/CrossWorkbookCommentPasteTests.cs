using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class CrossWorkbookCommentPasteTests
{
    [Fact]
    public void PasteUsesSourceSheetEvenWhenDestinationWorkbookHasSameSheetId()
    {
        var sourceWorkbook = new Workbook("source");
        var sourceSheet = sourceWorkbook.AddSheet("Source");
        var destinationWorkbook = new Workbook("destination");
        var collision = new Sheet(sourceSheet.Id, "Collision");
        destinationWorkbook.InsertSheet(0, collision);
        var target = destinationWorkbook.AddSheet("Target");
        var source = new CellAddress(sourceSheet.Id, 1, 1);
        var destination = new CellAddress(target.Id, 2, 1);
        sourceSheet.SetCell(source, Cell.FromValue(new TextValue("source")));
        sourceSheet.Comments[source] = "correct";
        collision.Comments[source] = "wrong";
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            destinationWorkbook, target.Id, new GridRange(source, source),
            [(source, sourceSheet.GetCell(source)!)], new GridRange(destination, destination),
            PasteCellsMode.All, default, sourceSheetOverride: sourceSheet, sourceWorkbookOverride: sourceWorkbook);

        command.Apply(new TestCommandContext(destinationWorkbook)).Success.Should().BeTrue();
        target.Comments[destination].Should().Be("correct");
    }

    [Fact]
    public void OverlappingPasteCapturesCommentsBeforeClearingDestination()
    {
        var workbook = new Workbook("overlap");
        var sheet = workbook.AddSheet("Sheet");
        var a = new CellAddress(sheet.Id, 1, 1);
        var b = new CellAddress(sheet.Id, 1, 2);
        var c = new CellAddress(sheet.Id, 1, 3);
        sheet.SetCell(a, Cell.FromValue(new TextValue("a")));
        sheet.SetCell(b, Cell.FromValue(new TextValue("b")));
        sheet.Comments[a] = "first";
        sheet.Comments[b] = "second";
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(a, b), [(a, sheet.GetCell(a)!), (b, sheet.GetCell(b)!)],
            new GridRange(b, b), PasteCellsMode.All, default, sourceSheetOverride: sheet);
        var ctx = new TestCommandContext(workbook);

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.Comments[b].Should().Be("first");
        sheet.Comments[c].Should().Be("second");
        command.Revert(ctx);
        sheet.Comments[b].Should().Be("second");
        sheet.Comments.ContainsKey(c).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PasteCopiesAnnotationsFromSourceWorkbookAndUndoRestoresDestination(bool tiled)
    {
        var sourceWorkbook = new Workbook("source");
        var sourceSheet = sourceWorkbook.AddSheet("Source");
        var destinationWorkbook = new Workbook("destination");
        var destinationSheet = destinationWorkbook.AddSheet("Destination");
        var source = new CellAddress(sourceSheet.Id, 1, 1);
        var sourceThread = new CellAddress(sourceSheet.Id, 1, 2);
        sourceSheet.SetCell(source, Cell.FromValue(new TextValue("note")));
        sourceSheet.SetCell(sourceThread, Cell.FromValue(new TextValue("thread")));
        sourceSheet.Comments[source] = "original note";
        sourceSheet.CommentAuthors[source] = "Author";
        sourceSheet.ShownComments.Add(source);
        sourceSheet.ThreadedComments[sourceThread] = new ThreadedComment("original thread", "Writer");
        var destination = new CellAddress(destinationSheet.Id, 3, 1);
        destinationSheet.ThreadedComments[destination] = new ThreadedComment("old thread", "Previous");
        var end = new CellAddress(destinationSheet.Id, tiled ? 4u : 3u, 2);
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            destinationWorkbook, destinationSheet.Id, new GridRange(source, sourceThread),
            [(source, sourceSheet.GetCell(source)!), (sourceThread, sourceSheet.GetCell(sourceThread)!)],
            new GridRange(destination, end), PasteCellsMode.All, default, sourceSheetOverride: sourceSheet,
            sourceWorkbookOverride: sourceWorkbook);
        var ctx = new TestCommandContext(destinationWorkbook);

        var outcome = command.Apply(ctx);
        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        destinationSheet.Comments[destination].Should().Be("original note");
        destinationSheet.CommentAuthors[destination].Should().Be("Author");
        destinationSheet.ShownComments.Should().Contain(destination);
        destinationSheet.ThreadedComments.ContainsKey(destination).Should().BeFalse();
        destinationSheet.ThreadedComments[new CellAddress(destinationSheet.Id, 3, 2)].Text.Should().Be("original thread");
        if (tiled)
            destinationSheet.Comments[new CellAddress(destinationSheet.Id, 4, 1)].Should().Be("original note");

        command.Revert(ctx);
        destinationSheet.Comments.Should().BeEmpty();
        destinationSheet.ThreadedComments[destination].Text.Should().Be("old thread");
        sourceSheet.Comments[source].Should().Be("original note");
        sourceSheet.ThreadedComments[sourceThread].Text.Should().Be("original thread");
    }
}
