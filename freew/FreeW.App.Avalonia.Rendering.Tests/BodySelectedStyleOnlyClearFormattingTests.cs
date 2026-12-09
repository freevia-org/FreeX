using FluentAssertions.Execution;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    [Fact]
    public Task SelectedStyleOnlyClearFormattingPublishesAnUndoableStyleRemoval() => Run(() =>
    {
        using var fixture = new Fixture(text: "DROPTAIL", selection: "TAIL", configure: document =>
        {
            var raw = DocumentEmbeddedFontTests.Formatting() with
                { LanguageTag = "en-US", ColorHex = "#602B80", Italic = false, Underline = false };
            document.DefaultRun = raw; document.DefaultParagraph = ParagraphFormatting.Default;
            document.Styles.Clear();
            document.Styles["Normal"] = new DocumentStyle
                { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = raw };
            document.Styles["DefaultParagraphFont"] = new DocumentStyle
            {
                Id = "DefaultParagraphFont", Name = "Default Paragraph Font", Type = StyleType.Character,
                IsDefault = true, Run = RunFormatting.Default,
            };
            document.Styles["CaseUnderline"] = new DocumentStyle
                { Id = "CaseUnderline", Name = "Case Underline", Type = StyleType.Character, Run = new() { Underline = true } };
            var sourceParagraph = document.Paragraphs.Single(); sourceParagraph.StyleId = "Normal";
            sourceParagraph.Formatting = ParagraphFormatting.Default; sourceParagraph.Runs.Clear();
            sourceParagraph.Runs.Add(new FreeW.Core.Model.Run("DROP", raw));
            sourceParagraph.Runs.Add(new FreeW.Core.Model.Run("TAIL", RunFormatting.Default) { StyleId = "CaseUnderline" });
        });
        var paragraph = fixture.Document.Paragraphs.Single(); var originalRuns = paragraph.Runs.ToArray();
        var prefixFormat = originalRuns[0].Formatting;
        originalRuns[1].Formatting.Should().BeSameAs(RunFormatting.Default);
        originalRuns[1].StyleId.Should().Be("CaseUnderline");
        DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, originalRuns[1]).Underline.Should().BeTrue();
        DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, originalRuns[0]).Underline.Should().BeFalse();
        fixture.View.SelectedText.Should().Be("TAIL");
        SelectedStyleOnlyExport(fixture.Document, cleared: false); fixture.AssertUntouched();
        var before = Snapshot(fixture.Document); var initial = fixture.File.Editing.GetCommittedState();
        var saved = fixture.File.SavedIdentity; var catalog = StyledCatalog(fixture.Document);
        var owners = fixture.Document.Styles.ToArray(); var paragraphFormat = paragraph.Formatting;
        var defaultRun = fixture.Document.DefaultRun; var defaultParagraph = fixture.Document.DefaultParagraph;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = fixture.File.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);

        // The raw transform is an identity; removing the character-style link is still a real edit.
        fixture.View.ClearFormatting(); Layout(fixture.View);
        var after = Snapshot(fixture.Document); var accepted = fixture.File.Editing.GetCommittedState();
        using var assertions = new AssertionScope();
        fixture.View.Document.Should().BeSameAs(fixture.Document);
        fixture.File.Editing.Document.Should().BeSameAs(fixture.Document);
        fixture.Document.Paragraphs.Single().Should().BeSameAs(paragraph);
        paragraph.PlainText.Should().Be("DROPTAIL"); fixture.View.SelectedText.Should().Be("TAIL");
        paragraph.StyleId.Should().Be("Normal"); paragraph.Formatting.Should().BeSameAs(paragraphFormat);
        fixture.Document.DefaultRun.Should().BeSameAs(defaultRun);
        fixture.Document.DefaultParagraph.Should().BeSameAs(defaultParagraph);
        for (var offset = 0; offset < 8; offset++)
        {
            var run = StyledRunAt(paragraph, offset);
            if (offset < 4)
            { run.StyleId.Should().BeNull(); run.Formatting.Should().BeSameAs(prefixFormat); }
            else
            { AssertSelectedClearStyle(run.StyleId); run.Formatting.Should().Be(RunFormatting.Default); }
            DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, run).Underline.Should().BeFalse();
        }
        StyledCatalog(fixture.Document).Should().Be(catalog); StyledCatalogOwners(fixture.Document, owners);
        // Compare the sequence independently: missing history must not cause a null .Which dereference.
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
        accepted.Identity.Should().NotBe(initial.Identity); fixture.File.SavedIdentity.Should().Be(saved);
        fixture.File.IsDirty.Should().BeTrue(); fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
        faults.Should().BeEmpty(); SelectedStyleOnlyExport(fixture.Document, cleared: true);

        fixture.View.Undo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(before); paragraph.Runs.Should().Equal(originalRuns);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeFalse();
        fixture.View.SelectedText.Should().Be("TAIL"); fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeTrue();
        StyledCatalogOwners(fixture.Document, owners); SelectedStyleOnlyExport(fixture.Document, cleared: false);

        fixture.View.Redo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(after); StyledCatalog(fixture.Document).Should().Be(catalog);
        StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeTrue();
        fixture.View.SelectedText.Should().Be("TAIL"); fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
        SelectedStyleOnlyExport(fixture.Document, cleared: true);
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        faults.Should().BeEmpty();
    });

    private static void SelectedStyleOnlyExport(TextDocument document, bool cleared)
    {
        var before = Snapshot(document); var source = document.Paragraphs.Single();
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        var fresh = DocxReader.Read(bytes); var paragraph = fresh.Paragraphs.Should().ContainSingle().Which;
        paragraph.PlainText.Should().Be("DROPTAIL"); paragraph.StyleId.Should().Be("Normal");
        fresh.Styles["CaseUnderline"].Run.Underline.Should().BeTrue();
        fresh.Styles["DefaultParagraphFont"].Run.Underline.Should().BeFalse();
        for (var offset = 0; offset < 8; offset++)
        {
            var run = StyledRunAt(paragraph, offset);
            if (offset >= 4 && cleared) AssertSelectedClearStyle(run.StyleId);
            else run.StyleId.Should().Be(offset < 4 ? null : "CaseUnderline");
            run.Formatting.Underline.Should().BeFalse(); run.Formatting.Italic.Should().BeFalse();
            DocumentRunFormattingResolver.Resolve(fresh, paragraph, run).Underline.Should().Be(offset >= 4 && !cleared);
            if (offset < 4)
            {
                var raw = StyledRunAt(source, offset).Formatting;
                run.Formatting.FontFamily.Should().Be(raw.FontFamily); run.Formatting.FontSizePt.Should().Be(raw.FontSizePt);
                run.Formatting.LanguageTag.Should().Be(raw.LanguageTag); run.Formatting.ColorHex.Should().Be(raw.ColorHex);
            }
        }
        Snapshot(document).Should().Be(before);
    }
}
