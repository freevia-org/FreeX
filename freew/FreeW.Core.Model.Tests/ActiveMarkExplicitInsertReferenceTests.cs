namespace FreeW.Core.Model.Tests;

// Literal expected vectors come from actual unattached NSTextView observations, source2fbf7708,
// stdout SHA256 c9e5643e69d48e95f2a13507f69ae208c5d7bd63714d80923f396bf3677b0380.
// Original8 verdicts remain FAILED solely on inactive mark sentinel; no Word/physicalIME claim.
public sealed class ActiveMarkExplicitInsertReferenceTests
{
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    [Theory]
    [InlineData("before-shorter", 4, 3, "X", "0123X789ADRAFTDEFGHIJ", 11, 1)]
    [InlineData("before-longer", 4, 3, "LONGER", "0123LONGER789ADRAFTDEFGHIJ", 16, 1)]
    [InlineData("overlap-left-shorter", 10, 3, "X", "0123456789XAFTDEFGHIJ", 11, 1)]
    [InlineData("overlap-left-longer", 10, 3, "LONGER", "0123456789LONGERAFTDEFGHIJ", 16, 1)]
    [InlineData("exact-mark-shorter", 11, 5, "X", "0123456789AXDEFGHIJ", 12, 0)]
    [InlineData("exact-mark-longer", 11, 5, "LONGER", "0123456789ALONGERDEFGHIJ", 17, 0)]
    [InlineData("after-shorter", 19, 3, "X", "0123456789ADRAFTDEFXJ", 13, 1)]
    [InlineData("after-longer", 19, 3, "LONGER", "0123456789ADRAFTDEFLONGERJ", 13, 1)]
    public void ActiveMarkExplicitFinalUsesMeasuredCurrentStorageAndSelection(string caseName, int start, int length,
        string inserted, string expected, int selectionStart, int selectionLength)
    {
        caseName.Should().NotBeNullOrEmpty();
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); var paragraph = new Paragraph("0123456789ABCDEFGHIJ"); document.Blocks.Add(paragraph);
        var owners = paragraph.Runs.ToArray(); var bus = new DocumentCommandBus(new Context(document)); var saved = bus.GetCommittedState();
        var prepared = PreparedBodyComposition.Create(document, 0, new(11, 2))!;
        prepared.SetMarked(0, "DRAFT", new(2, 1), new(RunFormatting.Default)).Status.Should().Be(StoryParagraphCompositionLedger.OperationStatus.Updated);
        prepared.Current.Text.Should().Be("0123456789ADRAFTDEFGHIJ");
        var result = prepared.Insert(1, inserted, new(RunFormatting.Default), new(start, length));
        result.Status.Should().Be(StoryParagraphCompositionLedger.OperationStatus.Accepted); result.State.Text.Should().Be(expected);
        result.State.Mark.Should().BeNull(); result.State.Selection.Should().Be(new StoryParagraphCompositionLedger.TextRange(selectionStart, selectionLength));
        paragraph.Runs.Should().Equal(owners); paragraph.PlainText.Should().Be("0123456789ABCDEFGHIJ");
        var command = prepared.CreateCommand()!; bus.Execute(command); paragraph.PlainText.Should().Be(expected);
        command.Receipt!.CaretOffset.Should().Be(selectionStart); command.Receipt.SelectionLength.Should().Be(selectionLength);
        var after = paragraph.Runs.ToArray(); bus.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(owners); bus.GetCommittedState().Identity.Should().Be(saved.Identity);
        bus.Redo().Should().BeTrue(); paragraph.Runs.Should().Equal(after); paragraph.PlainText.Should().Be(expected);
    }
}
