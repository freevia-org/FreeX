using Avalonia.Input;
using Avalonia.Input.TextInput;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    [Fact]
    public Task ClearThenItalicDoesNotReinferTheExistingCharacterStyleWhileTheResetIsPending() => Run(() =>
    {
        using var fixture = StyledFixture("underline");
        var paragraph = fixture.Document.Paragraphs.Single();
        paragraph.PlainText.Should().Be("DROPTAIL"); paragraph.Runs.Should().HaveCount(2);
        var suffix = paragraph.Runs[1]; var suffixFormat = suffix.Formatting;
        suffix.StyleId.Should().Be("CaseUnderline"); suffixFormat.Underline.Should().BeFalse();
        DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, suffix).Underline.Should().BeTrue();
        var client = Client(fixture.View); client.Selection = new TextSelection(6, 6); Layout(fixture.View);
        client.Selection.Should().Be(new TextSelection(6, 6)); fixture.View.SelectedText.Should().BeEmpty();
        client.SupportsPreedit.Should().BeFalse(); (client is ITextCompositionClient).Should().BeFalse();
        AssertNoDirectGestureNamedStyle(fixture.View); fixture.AssertUntouched();
        var before = Snapshot(fixture.Document); var catalog = StyledCatalog(fixture.Document);
        var owners = fixture.Document.Styles.ToArray(); var initial = fixture.File.Editing.GetCommittedState();
        var saved = fixture.File.SavedIdentity;
        var transitions = new List<DocumentCommittedTransition>();
        using var observe = fixture.File.Editing.ObserveCommittedTransitions(transitions.Add, _ => { });

        // Preserve the existing pending raw-reset behavior. This is not a Clear All
        // Formatting/style-removal contract for the canonical selected source.
        fixture.View.ClearFormatting(); fixture.View.ToggleItalic();
        var insertion = fixture.View.GetSelectionFormatting();
        insertion.Run.Italic.Should().BeTrue(); insertion.Run.Underline.Should().BeFalse();
        AssertNoDirectGestureNamedStyle(fixture.View); fixture.AssertUntouched();
        suffix.StyleId.Should().Be("CaseUnderline"); suffix.Formatting.Should().BeSameAs(suffixFormat);

        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "X" };
        fixture.View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(fixture.View);
        paragraph.PlainText.Should().Be("DROPTAXIL");
        var typed = StyledRunAt(paragraph, 6); typed.StyleId.Should().BeNull();
        typed.Formatting.Should().Be(RunFormatting.Default with { Italic = true });
        var effective = DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, typed);
        effective.Italic.Should().BeTrue(); effective.Underline.Should().BeFalse();
        foreach (var offset in new[] { 4, 5, 7, 8 })
        {
            var unchanged = StyledRunAt(paragraph, offset);
            unchanged.StyleId.Should().Be("CaseUnderline"); unchanged.Formatting.Should().BeSameAs(suffixFormat);
        }
        StyledCatalog(fixture.Document).Should().Be(catalog); StyledCatalogOwners(fixture.Document, owners);
        fixture.Document.Paragraphs.Single().Should().BeSameAs(paragraph);
        Client(fixture.View).Selection.Should().Be(new TextSelection(7, 7)); fixture.View.SelectedText.Should().BeEmpty();
        transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        var after = Snapshot(fixture.Document); var accepted = fixture.File.Editing.GetCommittedState();
        accepted.Identity.Should().NotBe(initial.Identity); fixture.File.SavedIdentity.Should().Be(saved);
        fixture.File.IsDirty.Should().BeTrue();

        fixture.View.Undo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(before); StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeFalse();
        Client(fixture.View).Selection.Should().Be(new TextSelection(6, 6));
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeTrue();

        fixture.View.Redo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(after); StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeTrue();
        StyledRunAt(paragraph, 6).StyleId.Should().BeNull();
        Client(fixture.View).Selection.Should().Be(new TextSelection(7, 7));
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
    });
}
