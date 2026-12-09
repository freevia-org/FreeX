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
    [Fact]
    public Task OrdinaryInternalBoundaryTypingRetainsLeftCharacterStyleWithoutStealingRightStyle() => Run(() =>
    {
        using var fixture = new Fixture("LEFTRIGHT", "LEFT", document =>
        {
            var sourceFormatting = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US", ColorHex = "#602B80" };
            document.DefaultRun = sourceFormatting; document.Styles.Clear();
            document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", IsDefault = true, Run = sourceFormatting };
            document.Styles["BoundaryLeft"] = new DocumentStyle
                { Id = "BoundaryLeft", Name = "Boundary Left", Type = StyleType.Character, Run = new() { Underline = true } };
            document.Styles["BoundaryRight"] = new DocumentStyle
                { Id = "BoundaryRight", Name = "Boundary Right", Type = StyleType.Character, Run = new() { Strikethrough = true } };
            var sourceParagraph = document.Paragraphs.Single(); sourceParagraph.Runs.Clear();
            sourceParagraph.Runs.Add(new FreeW.Core.Model.Run("LEFT", sourceFormatting) { StyleId = "BoundaryLeft" });
            sourceParagraph.Runs.Add(new FreeW.Core.Model.Run("RIGHT", sourceFormatting) { StyleId = "BoundaryRight" });
        });
        var paragraph = fixture.Document.Paragraphs.Single(); var originalRuns = paragraph.Runs.ToArray();
        paragraph.PlainText.Should().Be("LEFTRIGHT"); paragraph.Runs.Should().HaveCount(2);
        originalRuns[0].StyleId.Should().Be("BoundaryLeft"); originalRuns[1].StyleId.Should().Be("BoundaryRight");
        var raw = originalRuns[0].Formatting; originalRuns[1].Formatting.Should().BeSameAs(raw);
        raw.Underline.Should().BeFalse(); raw.Strikethrough.Should().BeFalse();
        DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, originalRuns[0]).Underline.Should().BeTrue();
        DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, originalRuns[1]).Strikethrough.Should().BeTrue();
        BoundaryStyleExport(fixture.Document, "LEFTRIGHT", 4);
        var paragraphFormat = paragraph.Formatting; var paragraphStyle = paragraph.StyleId;
        var defaultRun = fixture.Document.DefaultRun; var defaultParagraph = fixture.Document.DefaultParagraph;
        var client = Client(fixture.View); client.Selection = new TextSelection(4, 4); Layout(fixture.View);
        client.Selection.Should().Be(new TextSelection(4, 4)); client.SurroundingText.Should().Be("LEFTRIGHT");
        fixture.View.SelectedText.Should().BeEmpty(); client.SupportsPreedit.Should().BeFalse();
        (client is ITextCompositionClient).Should().BeFalse();
        double.IsFinite(client.CursorRectangle.X).Should().BeTrue(); double.IsFinite(client.CursorRectangle.Y).Should().BeTrue();
        client.CursorRectangle.Width.Should().BeGreaterThan(0); client.CursorRectangle.Height.Should().BeGreaterThan(0);
        fixture.AssertUntouched();
        var source = Snapshot(fixture.Document); var catalog = StyledCatalog(fixture.Document);
        var owners = fixture.Document.Styles.ToArray(); var initial = fixture.File.Editing.GetCommittedState();
        var saved = fixture.File.SavedIdentity;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = fixture.File.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);

        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "X" };
        fixture.View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(fixture.View);
        paragraph.PlainText.Should().Be("LEFTXRIGHT");
        fixture.View.Document.Should().BeSameAs(fixture.Document);
        fixture.File.Editing.Document.Should().BeSameAs(fixture.Document);
        fixture.Document.Paragraphs.Single().Should().BeSameAs(paragraph);
        var after = Snapshot(fixture.Document); var accepted = fixture.File.Editing.GetCommittedState();

        using var assertions = new AssertionScope();
        StyledRunAt(paragraph, 4).StyleId.Should().Be("BoundaryLeft", "positive-offset typing uses the same left source as its raw formatting");
        paragraph.Runs.Should().HaveCount(2, "equal left policy may coalesce, but a different right style must remain separate");
        paragraph.Runs[0].Text.Should().Be("LEFTX"); paragraph.Runs[^1].Text.Should().Be("RIGHT");
        for (var offset = 0; offset < 10; offset++)
        {
            var run = StyledRunAt(paragraph, offset); run.StyleId.Should().Be(offset < 5 ? "BoundaryLeft" : "BoundaryRight");
            run.Formatting.Should().BeSameAs(raw); run.Formatting.Underline.Should().BeFalse(); run.Formatting.Strikethrough.Should().BeFalse();
            var resolved = DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, run);
            resolved.Underline.Should().Be(offset < 5); resolved.Strikethrough.Should().Be(offset >= 5);
        }
        paragraph.Formatting.Should().BeSameAs(paragraphFormat); paragraph.StyleId.Should().Be(paragraphStyle);
        fixture.Document.DefaultRun.Should().BeSameAs(defaultRun); fixture.Document.DefaultParagraph.Should().BeSameAs(defaultParagraph);
        StyledCatalog(fixture.Document).Should().Be(catalog); StyledCatalogOwners(fixture.Document, owners);
        Client(fixture.View).Selection.Should().Be(new TextSelection(5, 5)); fixture.View.SelectedText.Should().BeEmpty();
        transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        accepted.Identity.Should().NotBe(initial.Identity); fixture.File.SavedIdentity.Should().Be(saved);
        fixture.File.IsDirty.Should().BeTrue(); faults.Should().BeEmpty();
        BoundaryStyleExport(fixture.Document, "LEFTXRIGHT", 5);

        fixture.View.Undo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(source); StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeFalse();
        Client(fixture.View).Selection.Should().Be(new TextSelection(4, 4));
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeTrue();
        BoundaryStyleExport(fixture.Document, "LEFTRIGHT", 4);

        fixture.View.Redo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(after); StyledCatalog(fixture.Document).Should().Be(catalog);
        StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeTrue();
        Client(fixture.View).Selection.Should().Be(new TextSelection(5, 5));
        fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
        BoundaryStyleExport(fixture.Document, "LEFTXRIGHT", 5);
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        faults.Should().BeEmpty();
    });

    private static void BoundaryStyleExport(TextDocument document, string text, int leftLength)
    {
        var before = Snapshot(document); using var bytes = new MemoryStream();
        DocxWriter.Write(document, bytes); bytes.Position = 0; var fresh = DocxReader.Read(bytes);
        var paragraph = fresh.Paragraphs.Should().ContainSingle().Which; paragraph.PlainText.Should().Be(text);
        fresh.Styles["BoundaryLeft"].Type.Should().Be(StyleType.Character);
        fresh.Styles["BoundaryLeft"].Run.Underline.Should().BeTrue();
        fresh.Styles["BoundaryRight"].Type.Should().Be(StyleType.Character);
        fresh.Styles["BoundaryRight"].Run.Strikethrough.Should().BeTrue();
        var source = document.Paragraphs.Single();
        for (var offset = 0; offset < text.Length; offset++)
        {
            var run = StyledRunAt(paragraph, offset); var raw = StyledRunAt(source, offset).Formatting;
            run.StyleId.Should().Be(offset < leftLength ? "BoundaryLeft" : "BoundaryRight");
            run.Formatting.FontFamily.Should().Be(raw.FontFamily); run.Formatting.FontSizePt.Should().Be(raw.FontSizePt);
            run.Formatting.LanguageTag.Should().Be(raw.LanguageTag); run.Formatting.ColorHex.Should().Be(raw.ColorHex);
            run.Formatting.Underline.Should().BeFalse(); run.Formatting.Strikethrough.Should().BeFalse();
            var resolved = DocumentRunFormattingResolver.Resolve(fresh, paragraph, run);
            resolved.Underline.Should().Be(offset < leftLength); resolved.Strikethrough.Should().Be(offset >= leftLength);
        }
        Snapshot(document).Should().Be(before);
    }
}
