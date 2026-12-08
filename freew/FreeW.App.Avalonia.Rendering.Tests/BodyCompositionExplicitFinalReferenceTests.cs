using Avalonia.Input.TextInput;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Same independently recorded raw8 source/observations as the Core reference controls:
// c9e5643e69d48e95f2a13507f69ae208c5d7bd63714d80923f396bf3677b0380.
// This is an actual public client/model/history component oracle, not a physical IME/Word proof.
public sealed partial class BodyCompositionTransactionTests
{
    [Theory]
    [InlineData("before-shorter", 4, 3, "X", "0123X789ADRAFTDEFGHIJ", 11, 1)]
    [InlineData("before-longer", 4, 3, "LONGER", "0123LONGER789ADRAFTDEFGHIJ", 16, 1)]
    [InlineData("overlap-left-shorter", 10, 3, "X", "0123456789XAFTDEFGHIJ", 11, 1)]
    [InlineData("overlap-left-longer", 10, 3, "LONGER", "0123456789LONGERAFTDEFGHIJ", 16, 1)]
    [InlineData("exact-mark-shorter", 11, 5, "X", "0123456789AXDEFGHIJ", 12, 0)]
    [InlineData("exact-mark-longer", 11, 5, "LONGER", "0123456789ALONGERDEFGHIJ", 17, 0)]
    [InlineData("after-shorter", 19, 3, "X", "0123456789ADRAFTDEFXJ", 13, 1)]
    [InlineData("after-longer", 19, 3, "LONGER", "0123456789ADRAFTDEFLONGERJ", 13, 1)]
    public Task ExplicitFinalWithActiveMarkCommitsMeasuredStorageAndCaret(string caseName, int start, int length,
        string inserted, string expected, int selectionStart, int selectionLength) => Run(() =>
    {
        caseName.Should().NotBeNullOrEmpty();
        using var fixture = new Fixture("0123456789ABCDEFGHIJ", "BC"); var owners = fixture.Paragraph.Runs.ToArray();
        var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        var marked = Apply(client, initial, 1, TextCompositionOperation.SetMarked, "DRAFT", selected: new(2, 1));
        Layout(fixture.View); Capture(fixture.View).Text.Should().Be("0123456789ADRAFTDEFGHIJ");
        fixture.Paragraph.PlainText.Should().Be("0123456789ABCDEFGHIJ"); fixture.Transitions.Should().BeEmpty();
        var request = new TextCompositionRequest(initial.LeaseId, marked.Snapshot!.Revision, 2,
            TextCompositionOperation.Insert, inserted, new(start, length), null);
        var result = client.ApplyComposition(request); result.Status.Should().Be(TextCompositionStatus.Handled); result.Effect.Should().Be(TextCompositionEffect.Committed);
        Layout(fixture.View); fixture.Paragraph.PlainText.Should().Be(expected); Capture(fixture.View).Text.Should().Be(expected);
        var current = Client(fixture.View).GetCompositionSnapshot()!; current.Text.Should().Be(expected); current.MarkedRange.Should().BeNull();
        current.Selection.Should().Be(new TextCompositionRange(selectionStart, selectionLength));
        fixture.View.SelectedText.Should().Be(expected.Substring(selectionStart, selectionLength)); fixture.Transitions.Should().ContainSingle();
        client.ApplyComposition(request).Effect.Should().Be(TextCompositionEffect.Committed); fixture.Transitions.Should().ContainSingle();
        fixture.View.Undo(); fixture.Paragraph.Runs.Should().Equal(owners); fixture.View.SelectedText.Should().Be("BC");
        fixture.View.Redo(); fixture.Paragraph.PlainText.Should().Be(expected); fixture.View.SelectedText.Should().Be(expected.Substring(selectionStart, selectionLength));
    });
}
