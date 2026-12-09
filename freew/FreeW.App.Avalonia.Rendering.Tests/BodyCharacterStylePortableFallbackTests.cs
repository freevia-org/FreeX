using Avalonia.Input;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    [Fact]
    public Task StyledLiteralWithFootnoteSiblingRetainsOrdinaryTypingAndItsExistingAnchor()
        => Run(() =>
    {
        using var fixture = new Fixture("LEFT", "LEFT", document =>
        {
            BuiltInStyles.EnsureSeeded(document, "Strong");
            var sourceParagraph = document.Paragraphs.Single();
            sourceParagraph.Runs[0].StyleId = "Strong";
            document.Footnotes[7] = new Footnote(7) { Content = { new Paragraph("NOTE_BASE") } };
            sourceParagraph.Runs.Add(FreeW.Core.Model.Run.FootnoteReference(7));
        });
        var paragraph = fixture.Document.Paragraphs.Single();
        paragraph.Runs[0].Text.Should().Be("LEFT"); paragraph.Runs[0].StyleId.Should().Be("Strong");
        paragraph.Runs.Count(run => run.FootnoteId == 7).Should().Be(1);
        var note = fixture.Document.Footnotes[7]; var noteParagraph = note.Content.Should().ContainSingle().Which;
        noteParagraph.PlainText.Should().Be("NOTE_BASE");
        var beforeText = paragraph.PlainText; beforeText.Should().StartWith("LEFT");
        foreach (var key in new[] { Key.Left, Key.Right, Key.Right })
        {
            var move = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
            fixture.View.RaiseEvent(move); move.Handled.Should().BeTrue();
        }
        Layout(fixture.View); fixture.View.SelectedText.Should().BeEmpty(); fixture.AssertUntouched();
        var before = Snapshot(fixture.Document); var catalog = StyledCatalog(fixture.Document);
        var owners = fixture.Document.Styles.ToArray(); var initial = fixture.File.Editing.GetCommittedState();
        var saved = fixture.File.SavedIdentity;
        var transitions = new List<DocumentCommittedTransition>();
        using var observe = fixture.File.Editing.ObserveCommittedTransitions(transitions.Add, _ => { });

        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "X" };
        fixture.View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(fixture.View);
        paragraph.PlainText.Should().Be(beforeText.Insert(2, "X"), "unsupported styled-command shape must retain the ordinary fallback");
        fixture.Document.Paragraphs.Single().Should().BeSameAs(paragraph);
        paragraph.Runs.Count(run => run.FootnoteId == 7).Should().Be(1);
        fixture.Document.Footnotes[7].Should().BeSameAs(note);
        note.Content.Should().ContainSingle().Which.Should().BeSameAs(noteParagraph);
        noteParagraph.PlainText.Should().Be("NOTE_BASE");
        StyledCatalog(fixture.Document).Should().Be(catalog); StyledCatalogOwners(fixture.Document, owners);
        // This is an ordinary-fallback preservation control, not a grant of styled/marked
        // authority to footnote-bearing paragraphs. No new-text StyleId is required here.
        transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        var after = Snapshot(fixture.Document); var accepted = fixture.File.Editing.GetCommittedState();
        accepted.Identity.Should().NotBe(initial.Identity); fixture.File.SavedIdentity.Should().Be(saved);
        fixture.File.IsDirty.Should().BeTrue(); fixture.View.CanUndo.Should().BeTrue();

        fixture.View.Undo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(before); StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeFalse();
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeTrue();
        paragraph.Runs.Count(run => run.FootnoteId == 7).Should().Be(1);
        fixture.Document.Footnotes[7].Should().BeSameAs(note); noteParagraph.PlainText.Should().Be("NOTE_BASE");

        fixture.View.Redo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(after); StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeTrue();
        paragraph.Runs.Count(run => run.FootnoteId == 7).Should().Be(1);
        fixture.Document.Footnotes[7].Should().BeSameAs(note); noteParagraph.PlainText.Should().Be("NOTE_BASE");
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
    });
}
