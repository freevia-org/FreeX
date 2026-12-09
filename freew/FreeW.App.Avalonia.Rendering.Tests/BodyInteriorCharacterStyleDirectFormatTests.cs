using System.Reflection;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using FluentAssertions.Execution;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using NativeDocumentView = FreeW.App.Avalonia.Editing.DocumentView;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CollapsedItalicTypingRetainsExistingCharacterStyleAndDirectOverrides(bool directUnderline) => Run(() =>
    {
        var reference = InteriorDirectUnderlineReference();
        using var fixture = StyledFixture("underline", directReference: directUnderline);
        var paragraph = fixture.Document.Paragraphs.Single();
        paragraph.PlainText.Should().Be("DROPTAIL"); paragraph.Runs.Should().HaveCount(2);
        var originalRuns = paragraph.Runs.ToArray(); var suffix = originalRuns[1];
        var prefixFormat = originalRuns[0].Formatting; var suffixFormat = suffix.Formatting;
        suffix.StyleId.Should().Be(directUnderline ? null : "CaseUnderline");
        suffixFormat.Underline.Should().Be(directUnderline); suffixFormat.Italic.Should().BeFalse();
        DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, suffix).Underline.Should().BeTrue();
        DirectItalicSourceExport(fixture.Document, "DROPTAIL", directUnderline, italicOffset: null);
        var client = Client(fixture.View); client.Selection = new TextSelection(6, 6); Layout(fixture.View);
        client.Selection.Should().Be(new TextSelection(6, 6)); fixture.View.SelectedText.Should().BeEmpty();
        AssertRectangle(client.CursorRectangle, reference.Caret); AssertPaint(fixture.View, reference.Paint);
        if (!directUnderline)
        {
            client.SupportsPreedit.Should().BeFalse(); (client is ITextCompositionClient).Should().BeFalse();
        }
        AssertNoDirectGestureNamedStyle(fixture.View); fixture.AssertUntouched();
        var source = Snapshot(fixture.Document); var catalog = StyledCatalog(fixture.Document);
        var owners = fixture.Document.Styles.ToArray(); var initial = fixture.File.Editing.GetCommittedState();
        var saved = fixture.File.SavedIdentity; var paragraphFormat = paragraph.Formatting; var paragraphStyle = paragraph.StyleId;
        var defaultRun = fixture.Document.DefaultRun; var defaultParagraph = fixture.Document.DefaultParagraph;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = fixture.File.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);

        // The real collapsed public gesture requests a raw Italic override, not a named style.
        fixture.View.ToggleItalic();
        fixture.View.GetSelectionFormatting().Run.Italic.Should().BeTrue();
        AssertNoDirectGestureNamedStyle(fixture.View);
        Snapshot(fixture.Document).Should().Be(source); fixture.File.Editing.GetCommittedState().Should().Be(initial);
        fixture.File.IsDirty.Should().BeFalse(); fixture.File.SavedIdentity.Should().Be(saved);
        transitions.Should().BeEmpty(); faults.Should().BeEmpty(); fixture.AssertUntouched();
        suffix.Formatting.Should().BeSameAs(suffixFormat); suffix.StyleId.Should().Be(directUnderline ? null : "CaseUnderline");
        DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, suffix).Underline.Should().BeTrue();

        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "X" };
        fixture.View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(fixture.View);
        paragraph.PlainText.Should().Be("DROPTAXIL");
        var after = Snapshot(fixture.Document); var accepted = fixture.File.Editing.GetCommittedState();
        using var assertions = new AssertionScope();
        AssertNoDirectGestureNamedStyle(fixture.View);
        fixture.View.Document.Should().BeSameAs(fixture.Document); fixture.File.Editing.Document.Should().BeSameAs(fixture.Document);
        fixture.Document.Paragraphs.Single().Should().BeSameAs(paragraph);
        var typed = StyledRunAt(paragraph, 6); typed.Text.Should().Be("X");
        typed.StyleId.Should().Be(directUnderline ? null : "CaseUnderline");
        typed.Formatting.Should().Be(suffixFormat with { Italic = true },
            "only the explicitly requested raw Italic axis changes; inherited underline must not be flattened");
        var effective = DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, typed);
        effective.Italic.Should().BeTrue(); effective.Underline.Should().BeTrue();
        for (var offset = 0; offset < 9; offset++)
        {
            if (offset == 6) continue;
            var run = StyledRunAt(paragraph, offset);
            run.StyleId.Should().Be(offset < 4 || directUnderline ? null : "CaseUnderline");
            run.Formatting.Should().BeSameAs(offset < 4 ? prefixFormat : suffixFormat);
            var resolved = DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, run);
            resolved.Italic.Should().BeFalse(); resolved.Underline.Should().Be(offset >= 4);
        }
        paragraph.Formatting.Should().BeSameAs(paragraphFormat); paragraph.StyleId.Should().Be(paragraphStyle);
        fixture.Document.DefaultRun.Should().BeSameAs(defaultRun); fixture.Document.DefaultParagraph.Should().BeSameAs(defaultParagraph);
        StyledCatalog(fixture.Document).Should().Be(catalog); StyledCatalogOwners(fixture.Document, owners);
        Client(fixture.View).Selection.Should().Be(new TextSelection(7, 7)); fixture.View.SelectedText.Should().BeEmpty();
        transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        accepted.Identity.Should().NotBe(initial.Identity); fixture.File.SavedIdentity.Should().Be(saved);
        fixture.File.IsDirty.Should().BeTrue(); faults.Should().BeEmpty();
        fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
        DirectItalicSourceExport(fixture.Document, "DROPTAXIL", directUnderline, italicOffset: 6);

        fixture.View.Undo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(source); StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeFalse();
        Client(fixture.View).Selection.Should().Be(new TextSelection(6, 6));
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeTrue();
        DirectItalicSourceExport(fixture.Document, "DROPTAIL", directUnderline, italicOffset: null);

        fixture.View.Redo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(after); StyledCatalog(fixture.Document).Should().Be(catalog);
        StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeTrue();
        Client(fixture.View).Selection.Should().Be(new TextSelection(7, 7));
        fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
        DirectItalicSourceExport(fixture.Document, "DROPTAXIL", directUnderline, italicOffset: 6);
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        faults.Should().BeEmpty();
    });

    private static void AssertNoDirectGestureNamedStyle(NativeDocumentView view) =>
        typeof(NativeDocumentView).GetField("_pendingNamedStyle", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(view).Should().BeNull("this ordinary direct gesture never selects a named style");

    private static void DirectItalicSourceExport(TextDocument document, string text, bool directUnderline, int? italicOffset)
    {
        // Reuse the unchanged A2 raw-rStyle/underline/font/catalog fresh-read checks.
        InteriorStyleExport(document, text, directUnderline);
        var before = Snapshot(document);
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        var fresh = DocxReader.Read(bytes); var paragraph = fresh.Paragraphs.Should().ContainSingle().Which;
        paragraph.PlainText.Should().Be(text);
        for (var offset = 0; offset < text.Length; offset++)
        {
            var run = StyledRunAt(paragraph, offset);
            run.Formatting.Italic.Should().Be(offset == italicOffset);
            DocumentRunFormattingResolver.Resolve(fresh, paragraph, run).Italic.Should().Be(offset == italicOffset);
        }
        Snapshot(document).Should().Be(before);
    }
}
