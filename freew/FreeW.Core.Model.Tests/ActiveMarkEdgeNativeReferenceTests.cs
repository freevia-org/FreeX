namespace FreeW.Core.Model.Tests;

// Literal unattached NSTextView facts: active-mark-edge-v1, source4621ec445b.
// Raw SHA256 b3c356238087e22e1f5e2ec35d44e808b52f19d729c69e2ce1dad1a014d4eadf.
// Selection is observed independently of exact UTF16 replacement: cross-mark clusters may
// expand selection outside the mark or move a final caret before the inserted scalar end.
// These facts do not establish physical IME, Word, or general Unicode-version equivalence.
public sealed class ActiveMarkEdgeNativeReferenceTests
{
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;

    [Theory]
    [InlineData("marked-caret-replacement-start", "DRAFT", 0, 0, "0123456789ADRAFTDEFGHIJ", 11, 0, 11, 1, "X", "0123456789AXRAFTDEFGHIJ", 12, 0)]
    [InlineData("marked-caret-before-touch", "DRAFT", 0, 0, "0123456789ADRAFTDEFGHIJ", 11, 0, 10, 1, "LONGER", "0123456789LONGERDRAFTDEFGHIJ", 16, 0)]
    [InlineData("marked-collapsed-caret-insert", "DRAFT", 2, 0, "0123456789ADRAFTDEFGHIJ", 13, 0, 13, 0, "X", "0123456789ADRXAFTDEFGHIJ", 14, 0)]
    [InlineData("marked-leading-combining-collapsed", "\u0301B", 0, 0, "0123456789A\u0301BDEFGHIJ", 10, 0, 19, 1, "Z", "0123456789A\u0301BDEFGHIZ", 10, 0)]
    [InlineData("marked-leading-combining-selected", "\u0301B", 0, 1, "0123456789A\u0301BDEFGHIJ", 10, 2, 19, 1, "Z", "0123456789A\u0301BDEFGHIZ", 10, 2)]
    [InlineData("marked-combining-final-end-inside-cluster", "a\u0301B", 0, 0, "0123456789Aa\u0301BDEFGHIJ", 11, 0, 11, 1, "Z", "0123456789AZ\u0301BDEFGHIJ", 11, 0)]
    [InlineData("marked-combining-only-replacement", "a\u0301B", 0, 3, "0123456789Aa\u0301BDEFGHIJ", 11, 3, 12, 1, "Z", "0123456789AaZBDEFGHIJ", 13, 0)]
    [InlineData("marked-zwj-final-end-before-joiner", "\ud83d\udc69\u200d\ud83d\udcbbX", 0, 0, "0123456789A\ud83d\udc69\u200d\ud83d\udcbbXDEFGHIJ", 11, 0, 11, 2, "Z", "0123456789AZ\u200d\ud83d\udcbbXDEFGHIJ", 11, 0)]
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
