using Avalonia.Input.TextInput;
using FluentAssertions.Execution;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    // Separate from typed-result controls: a public insertion-state query must retain the
    // inherited style axis while displaying a pending direct override, without a model edit.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CollapsedItalicInsertionQueryKeepsInheritedUnderlineWithoutCanonicalMutation(bool directUnderline) => Run(() =>
    {
        using var fixture = StyledFixture("underline", directReference: directUnderline);
        var paragraph = fixture.Document.Paragraphs.Single();
        paragraph.PlainText.Should().Be("DROPTAIL"); paragraph.Runs.Should().HaveCount(2);
        var suffix = paragraph.Runs[1]; var raw = suffix.Formatting;
        suffix.StyleId.Should().Be(directUnderline ? null : "CaseUnderline");
        raw.Italic.Should().BeFalse(); raw.Underline.Should().Be(directUnderline);
        var sourceFormatting = DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, suffix);
        sourceFormatting.Underline.Should().BeTrue(); sourceFormatting.Italic.Should().BeFalse();
        InteriorStyleExport(fixture.Document, "DROPTAIL", directUnderline);
        var client = Client(fixture.View); client.Selection = new TextSelection(6, 6); Layout(fixture.View);
        client.Selection.Should().Be(new TextSelection(6, 6)); fixture.View.SelectedText.Should().BeEmpty();
        if (!directUnderline)
        {
            client.SupportsPreedit.Should().BeFalse(); (client is ITextCompositionClient).Should().BeFalse();
        }
        var initialQuery = fixture.View.GetSelectionFormatting();
        initialQuery.Run.Underline.Should().BeTrue(); initialQuery.Run.Italic.Should().BeFalse();
        AssertNoDirectGestureNamedStyle(fixture.View); fixture.AssertUntouched();
        var before = Snapshot(fixture.Document); var catalog = StyledCatalog(fixture.Document);
        var owners = fixture.Document.Styles.ToArray(); var initial = fixture.File.Editing.GetCommittedState();
        var saved = fixture.File.SavedIdentity;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = fixture.File.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);

        fixture.View.ToggleItalic();
        var insertion = fixture.View.GetSelectionFormatting();
        using var assertions = new AssertionScope();
        insertion.Run.Italic.Should().BeTrue("the public collapsed gesture requested a direct Italic override");
        insertion.Run.Underline.Should().BeTrue("the pending direct override must not remove the existing character-style axis");
        AssertNoDirectGestureNamedStyle(fixture.View);
        paragraph.Runs[1].Should().BeSameAs(suffix); suffix.Formatting.Should().BeSameAs(raw);
        suffix.StyleId.Should().Be(directUnderline ? null : "CaseUnderline");
        var stillCanonical = DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, suffix);
        stillCanonical.Underline.Should().BeTrue(); stillCanonical.Italic.Should().BeFalse();
        Snapshot(fixture.Document).Should().Be(before); StyledCatalog(fixture.Document).Should().Be(catalog);
        StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Should().Be(initial); fixture.File.SavedIdentity.Should().Be(saved);
        fixture.File.IsDirty.Should().BeFalse(); transitions.Should().BeEmpty(); faults.Should().BeEmpty();
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeFalse();
        fixture.View.SelectedText.Should().BeEmpty(); client.Selection.Should().Be(new TextSelection(6, 6));
        fixture.AssertUntouched(); InteriorStyleExport(fixture.Document, "DROPTAIL", directUnderline);
    });
}
