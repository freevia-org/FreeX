using Avalonia.Input.TextInput;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Literal synthetic NSTextView facts; same case IDs/values as independent Core12+edge8.
// Raw SHA256 bb2878e597c8d7b4635630ac579a0a1773964a0da470a6e9b4e5062d6542f61a
// and b3c356238087e22e1f5e2ec35d44e808b52f19d729c69e2ce1dad1a014d4eadf.
// Exact scalar replacement and normalized selection are separate public-client requirements.
// These controls do not establish physical IME or Word behavior.
public sealed partial class BodyCompositionTransactionTests
{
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
    [InlineData("marked-caret-replacement-start", "DRAFT", 0, 0, "0123456789ADRAFTDEFGHIJ", 11, 0, 11, 1, "X", "0123456789AXRAFTDEFGHIJ", 12, 0)]
    [InlineData("marked-caret-before-touch", "DRAFT", 0, 0, "0123456789ADRAFTDEFGHIJ", 11, 0, 10, 1, "LONGER", "0123456789LONGERDRAFTDEFGHIJ", 16, 0)]
    [InlineData("marked-collapsed-caret-insert", "DRAFT", 2, 0, "0123456789ADRAFTDEFGHIJ", 13, 0, 13, 0, "X", "0123456789ADRXAFTDEFGHIJ", 14, 0)]
    [InlineData("marked-leading-combining-collapsed", "\u0301B", 0, 0, "0123456789A\u0301BDEFGHIJ", 10, 0, 19, 1, "Z", "0123456789A\u0301BDEFGHIZ", 10, 0)]
    [InlineData("marked-leading-combining-selected", "\u0301B", 0, 1, "0123456789A\u0301BDEFGHIJ", 10, 2, 19, 1, "Z", "0123456789A\u0301BDEFGHIZ", 10, 2)]
    [InlineData("marked-combining-final-end-inside-cluster", "a\u0301B", 0, 0, "0123456789Aa\u0301BDEFGHIJ", 11, 0, 11, 1, "Z", "0123456789AZ\u0301BDEFGHIJ", 11, 0)]
    [InlineData("marked-combining-only-replacement", "a\u0301B", 0, 3, "0123456789Aa\u0301BDEFGHIJ", 11, 3, 12, 1, "Z", "0123456789AaZBDEFGHIJ", 13, 0)]
    [InlineData("marked-zwj-final-end-before-joiner", "\ud83d\udc69\u200d\ud83d\udcbbX", 0, 0, "0123456789A\ud83d\udc69\u200d\ud83d\udcbbXDEFGHIJ", 11, 0, 11, 2, "Z", "0123456789AZ\u200d\ud83d\udcbbXDEFGHIJ", 11, 0)]
    public Task MeasuredNativeSelectionTransitionsMatchClientPaintCommitAndHistory(
        string caseName, string marked, int relativeStart, int relativeLength, string expectedMarked,
        int markedSelectionStart, int markedSelectionLength, int replacementStart, int replacementLength,
        string inserted, string expectedFinal, int finalSelectionStart, int finalSelectionLength) => Run(() =>
    {
        caseName.Should().NotBeNullOrEmpty();
        using var fixture = new Fixture("0123456789ABCDEFGHIJ", "BC");
        var owners = fixture.Paragraph.Runs.ToArray();
        var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        var draft = Apply(client, initial, 1, TextCompositionOperation.SetMarked, marked, selected: new(relativeStart, relativeLength));
        draft.Status.Should().Be(TextCompositionStatus.Handled); draft.Effect.Should().Be(TextCompositionEffect.Draft);
        draft.Snapshot!.Text.Should().Be(expectedMarked);
        draft.Snapshot.Selection.Should().Be(new TextCompositionRange(markedSelectionStart, markedSelectionLength));
        draft.Snapshot.MarkedRange.Should().Be(new TextCompositionRange(11, marked.Length));
        Layout(fixture.View); Capture(fixture.View).Text.Should().Be(expectedMarked);
        fixture.Paragraph.Runs.Should().Equal(owners); fixture.Transitions.Should().BeEmpty();
        var request = new TextCompositionRequest(initial.LeaseId, draft.Snapshot.Revision, 2,
            TextCompositionOperation.Insert, inserted, new(replacementStart, replacementLength), null);
        var result = client.ApplyComposition(request);
        result.Status.Should().Be(TextCompositionStatus.Handled); result.Effect.Should().Be(TextCompositionEffect.Committed);
        Layout(fixture.View); Capture(fixture.View).Text.Should().Be(expectedFinal);
        fixture.Paragraph.PlainText.Should().Be(expectedFinal); fixture.Transitions.Should().ContainSingle();
        var current = Client(fixture.View).GetCompositionSnapshot()!;
        current.Text.Should().Be(expectedFinal); current.MarkedRange.Should().BeNull();
        current.Selection.Should().Be(new TextCompositionRange(finalSelectionStart, finalSelectionLength));
        fixture.View.SelectedText.Should().Be(expectedFinal.Substring(finalSelectionStart, finalSelectionLength));
        client.ApplyComposition(request).Effect.Should().Be(TextCompositionEffect.Committed);
        fixture.Transitions.Should().ContainSingle();
        fixture.View.Undo(); fixture.Paragraph.Runs.Should().Equal(owners); fixture.View.SelectedText.Should().Be("BC");
        fixture.View.Redo(); fixture.Paragraph.PlainText.Should().Be(expectedFinal);
        fixture.View.SelectedText.Should().Be(expectedFinal.Substring(finalSelectionStart, finalSelectionLength));
        Client(fixture.View).GetCompositionSnapshot()!.Selection.Should().Be(new TextCompositionRange(finalSelectionStart, finalSelectionLength));
    });
}
