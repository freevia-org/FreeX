using Avalonia.Input;
using Avalonia.Input.TextInput;
using FluentAssertions.Execution;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    // Offset6 is strictly within TAIL[4..8), with no selection or pending style gesture.
    // The independently authored direct-underlined twin exercises the same ordinary routed input.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OrdinaryInteriorTypingRetainsAuthoredCharacterStyleAndEffectiveUnderline(bool directUnderline) => Run(() =>
    {
        var reference = InteriorDirectUnderlineReference();
        using var fixture = StyledFixture("underline", directReference: directUnderline);
        var paragraph = fixture.Document.Paragraphs.Single();
        var originalRuns = paragraph.Runs.ToArray();
        var prefixFormat = originalRuns[0].Formatting; var suffixFormat = originalRuns[1].Formatting;
        var paragraphFormat = paragraph.Formatting; var paragraphStyle = paragraph.StyleId;
        var defaultRun = fixture.Document.DefaultRun; var defaultParagraph = fixture.Document.DefaultParagraph;
        paragraph.PlainText.Should().Be("DROPTAIL"); paragraph.Runs.Should().HaveCount(2);
        paragraph.Runs[0].Text.Should().Be("DROP"); paragraph.Runs[1].Text.Should().Be("TAIL");
        originalRuns[1].StyleId.Should().Be(directUnderline ? null : "CaseUnderline");
        suffixFormat.Underline.Should().Be(directUnderline);
        DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, originalRuns[1]).Underline.Should().BeTrue();
        InteriorStyleExport(fixture.Document, "DROPTAIL", directUnderline);
        var client = Client(fixture.View);
        client.Selection = new TextSelection(6, 6); Layout(fixture.View);
        client.Selection.Should().Be(new TextSelection(6, 6)); fixture.View.SelectedText.Should().BeEmpty();
        client.SurroundingText.Should().Be("DROPTAIL");
        AssertRectangle(client.CursorRectangle, reference.Caret); AssertPaint(fixture.View, reference.Paint);
        if (!directUnderline)
        {
            client.SupportsPreedit.Should().BeFalse();
            (client is ITextCompositionClient).Should().BeFalse("ordinary style inheritance grants no composition authority");
        }
        fixture.AssertUntouched();
        var source = Snapshot(fixture.Document); var catalog = StyledCatalog(fixture.Document);
        var owners = fixture.Document.Styles.ToArray(); var initial = fixture.File.Editing.GetCommittedState();
        var saved = fixture.File.SavedIdentity;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = fixture.File.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);

        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "X" };
        fixture.View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(fixture.View);
        paragraph.PlainText.Should().Be("DROPTAXIL");
        fixture.View.Document.Should().BeSameAs(fixture.Document);
        fixture.File.Editing.Document.Should().BeSameAs(fixture.Document);
        fixture.Document.Paragraphs.Single().Should().BeSameAs(paragraph);
        var after = Snapshot(fixture.Document); var accepted = fixture.File.Editing.GetCommittedState();

        // Aggregate independent after-state/history/export checks so the first lost rStyle does
        // not hide whether the ordinary command, exact Undo or Redo were actually reached.
        using var assertions = new AssertionScope();
        paragraph.Formatting.Should().BeSameAs(paragraphFormat); paragraph.StyleId.Should().Be(paragraphStyle);
        fixture.Document.DefaultRun.Should().BeSameAs(defaultRun); fixture.Document.DefaultParagraph.Should().BeSameAs(defaultParagraph);
        var typed = StyledRunAt(paragraph, 6);
        typed.StyleId.Should().Be(directUnderline ? null : "CaseUnderline");
        typed.Formatting.Underline.Should().Be(directUnderline,
            "style-backed input retains a raw style link; the direct twin retains its direct underline");
        DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, typed).Underline.Should().BeTrue();
        for (var offset = 0; offset < 9; offset++)
        {
            if (offset == 6) continue;
            var run = StyledRunAt(paragraph, offset);
            run.StyleId.Should().Be(offset < 4 || directUnderline ? null : "CaseUnderline");
            run.Formatting.Should().BeSameAs(offset < 4 ? prefixFormat : suffixFormat);
            DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, run).Underline.Should().Be(offset >= 4);
        }
        StyledCatalog(fixture.Document).Should().Be(catalog); StyledCatalogOwners(fixture.Document, owners);
        var current = Client(fixture.View); current.SurroundingText.Should().Be("DROPTAXIL");
        current.Selection.Should().Be(new TextSelection(7, 7)); fixture.View.SelectedText.Should().BeEmpty();
        transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        accepted.Identity.Should().NotBe(initial.Identity); fixture.File.SavedIdentity.Should().Be(saved);
        fixture.File.IsDirty.Should().BeTrue(); faults.Should().BeEmpty();
        fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
        InteriorStyleExport(fixture.Document, "DROPTAXIL", directUnderline);

        fixture.View.Undo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(source); StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeFalse();
        Client(fixture.View).Selection.Should().Be(new TextSelection(6, 6)); fixture.View.SelectedText.Should().BeEmpty();
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeTrue();
        InteriorStyleExport(fixture.Document, "DROPTAIL", directUnderline);

        fixture.View.Redo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(after); StyledCatalog(fixture.Document).Should().Be(catalog);
        StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeTrue();
        Client(fixture.View).Selection.Should().Be(new TextSelection(7, 7));
        fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
        InteriorStyleExport(fixture.Document, "DROPTAXIL", directUnderline);
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        faults.Should().BeEmpty();
    });

    private static ExpectedPaint InteriorDirectUnderlineReference()
    {
        using var literal = StyledFixture("underline", directReference: true);
        InteriorStyleExport(literal.Document, "DROPTAIL", directUnderline: true);
        var suffix = literal.Document.Paragraphs.Single().Runs[1];
        suffix.StyleId.Should().BeNull(); suffix.Formatting.Underline.Should().BeTrue();
        var client = Client(literal.View); client.Selection = new TextSelection(6, 6); Layout(literal.View);
        client.Selection.Should().Be(new TextSelection(6, 6)); literal.View.SelectedText.Should().BeEmpty();
        var result = new ExpectedPaint(Capture(literal.View), client.CursorRectangle);
        double.IsFinite(result.Caret.X).Should().BeTrue(); double.IsFinite(result.Caret.Y).Should().BeTrue();
        result.Caret.Width.Should().BeGreaterThan(0); result.Caret.Height.Should().BeGreaterThan(0);
        literal.AssertUntouched(); return result;
    }

    private static void InteriorStyleExport(TextDocument document, string text, bool directUnderline)
    {
        var before = Snapshot(document); var source = document.Paragraphs.Single();
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        var fresh = DocxReader.Read(bytes); var paragraph = fresh.Paragraphs.Should().ContainSingle().Which;
        paragraph.PlainText.Should().Be(text);
        fresh.Styles["CaseUnderline"].Run.Underline.Should().BeTrue();
        fresh.Styles["CaseUnderline"].Type.Should().Be(StyleType.Character);
        for (var offset = 0; offset < text.Length; offset++)
        {
            var run = StyledRunAt(paragraph, offset); var raw = StyledRunAt(source, offset);
            run.StyleId.Should().Be(offset < 4 || directUnderline ? null : "CaseUnderline");
            run.Formatting.Underline.Should().Be(offset >= 4 && directUnderline);
            run.Formatting.FontFamily.Should().Be(raw.Formatting.FontFamily);
            run.Formatting.FontSizePt.Should().Be(raw.Formatting.FontSizePt);
            run.Formatting.LanguageTag.Should().Be(raw.Formatting.LanguageTag);
            run.Formatting.ColorHex.Should().Be(raw.Formatting.ColorHex);
            DocumentRunFormattingResolver.Resolve(fresh, paragraph, run).Underline.Should().Be(offset >= 4);
        }
        Snapshot(document).Should().Be(before);
    }
}
