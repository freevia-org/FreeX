namespace FreeW.Core.Model.Tests;

// Independent literal NSTextView observations, protocol ime-active-mark-overlap-v1.
// Probe source 1f9d8f71f41a411cf5bc079fe216d4e73bf2ba50; raw stdout SHA256:
// bb2878e597c8d7b4635630ac579a0a1773964a0da470a6e9b4e5062d6542f61a.
// Original strict reference10/8/8 verdicts are unchanged; these are synthetic native facts,
// not attached physical IME or Word evidence. No expected value comes from the ledger.
public sealed class ActiveMarkOverlapNativeReferenceTests
{
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;

    [Theory]
    [InlineData("marked-selection-left-partial-shorter", "DRAFT", 1, 3, "0123456789ADRAFTDEFGHIJ", 12, 3, 11, 2, "X", "0123456789AXAFTDEFGHIJ", 12, 0)]
    [InlineData("marked-selection-left-partial-longer", "DRAFT", 1, 3, "0123456789ADRAFTDEFGHIJ", 12, 3, 11, 2, "LONGER", "0123456789ALONGERAFTDEFGHIJ", 17, 0)]
    [InlineData("marked-selection-right-partial-shorter", "DRAFT", 1, 3, "0123456789ADRAFTDEFGHIJ", 12, 3, 14, 2, "X", "0123456789ADRAXDEFGHIJ", 15, 0)]
    [InlineData("marked-selection-right-partial-longer", "DRAFT", 1, 3, "0123456789ADRAFTDEFGHIJ", 12, 3, 14, 2, "LONGER", "0123456789ADRALONGERDEFGHIJ", 20, 0)]
    [InlineData("marked-selection-interior-insert-shorter", "DRAFT", 1, 3, "0123456789ADRAFTDEFGHIJ", 12, 3, 13, 0, "X", "0123456789ADRXAFTDEFGHIJ", 14, 0)]
    [InlineData("marked-selection-interior-insert-longer", "DRAFT", 1, 3, "0123456789ADRAFTDEFGHIJ", 12, 3, 13, 0, "LONGER", "0123456789ADRLONGERAFTDEFGHIJ", 19, 0)]
    [InlineData("marked-selection-start-insert", "DRAFT", 1, 3, "0123456789ADRAFTDEFGHIJ", 12, 3, 12, 0, "X", "0123456789ADXRAFTDEFGHIJ", 13, 3)]
    [InlineData("marked-selection-end-insert", "DRAFT", 1, 3, "0123456789ADRAFTDEFGHIJ", 12, 3, 15, 0, "X", "0123456789ADRAFXTDEFGHIJ", 12, 3)]
    [InlineData("marked-combining-collapsed-selection-after-insert", "a\u0301B", 1, 0, "0123456789Aa\u0301BDEFGHIJ", 11, 0, 19, 1, "Z", "0123456789Aa\u0301BDEFGHZJ", 11, 0)]
    [InlineData("marked-combining-partial-selection-after-insert", "a\u0301B", 1, 1, "0123456789Aa\u0301BDEFGHIJ", 11, 2, 19, 1, "Z", "0123456789Aa\u0301BDEFGHZJ", 11, 2)]
    [InlineData("marked-zwj-collapsed-selection-after-insert", "\ud83d\udc69\u200d\ud83d\udcbbX", 2, 0, "0123456789A\ud83d\udc69\u200d\ud83d\udcbbXDEFGHIJ", 11, 0, 19, 1, "Z", "0123456789A\ud83d\udc69\u200d\ud83d\udcbbXDEZGHIJ", 11, 0)]
    [InlineData("marked-zwj-partial-selection-after-insert", "\ud83d\udc69\u200d\ud83d\udcbbX", 2, 1, "0123456789A\ud83d\udc69\u200d\ud83d\udcbbXDEFGHIJ", 11, 5, 19, 1, "Z", "0123456789A\ud83d\udc69\u200d\ud83d\udcbbXDEZGHIJ", 11, 5)]
    public void NativeMarkedSelectionAndExplicitFinalRemainOneSourceBoundTransaction(
        string caseName, string marked, int relativeStart, int relativeLength, string expectedMarked,
        int markedSelectionStart, int markedSelectionLength, int replacementStart, int replacementLength,
        string inserted, string expectedFinal, int finalSelectionStart, int finalSelectionLength)
    {
        caseName.Should().NotBeNullOrEmpty();
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph("0123456789ABCDEFGHIJ");
        document.Blocks.Add(paragraph);
        var originalRuns = paragraph.Runs.ToArray();
        var bus = new DocumentCommandBus(new Context(document));
        var saved = bus.GetCommittedState();
        var prepared = PreparedBodyComposition.Create(document, 0, new(11, 2))!;
        var mark = prepared.SetMarked(0, marked, new(relativeStart, relativeLength), new(RunFormatting.Default));
        mark.Status.Should().Be(StoryParagraphCompositionLedger.OperationStatus.Updated);
        mark.State.Text.Should().Be(expectedMarked);
        mark.State.Mark.Should().Be(new StoryParagraphCompositionLedger.TextRange(11, marked.Length));
        mark.State.Selection.Should().Be(new StoryParagraphCompositionLedger.TextRange(markedSelectionStart, markedSelectionLength));
        paragraph.Runs.Should().Equal(originalRuns);
        paragraph.PlainText.Should().Be("0123456789ABCDEFGHIJ");
        bus.GetCommittedState().Identity.Should().Be(saved.Identity);

        var final = prepared.Insert(1, inserted, new(RunFormatting.Default), new(replacementStart, replacementLength));
        final.Status.Should().Be(StoryParagraphCompositionLedger.OperationStatus.Accepted);
        final.State.Text.Should().Be(expectedFinal);
        final.State.Mark.Should().BeNull();
        final.State.Selection.Should().Be(new StoryParagraphCompositionLedger.TextRange(finalSelectionStart, finalSelectionLength));
        paragraph.Runs.Should().Equal(originalRuns);
        bus.GetCommittedState().Identity.Should().Be(saved.Identity);

        var command = prepared.CreateCommand()!;
        bus.Execute(command);
        paragraph.PlainText.Should().Be(expectedFinal);
        command.Receipt!.CaretOffset.Should().Be(finalSelectionStart);
        command.Receipt.SelectionLength.Should().Be(finalSelectionLength);
        var acceptedRuns = paragraph.Runs.ToArray();
        bus.Undo().Should().BeTrue();
        paragraph.Runs.Should().Equal(originalRuns);
        paragraph.PlainText.Should().Be("0123456789ABCDEFGHIJ");
        bus.GetCommittedState().Identity.Should().Be(saved.Identity);
        bus.Redo().Should().BeTrue();
        paragraph.Runs.Should().Equal(acceptedRuns);
        paragraph.PlainText.Should().Be(expectedFinal);
    }
}
