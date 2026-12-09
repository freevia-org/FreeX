using FluentAssertions.Execution;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    // Selected character formatting only: Normal has no inherited Italic/Underline.
    // This does not specify collapsed pending formatting or paragraph-style reset behavior.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SelectedClearFormattingRemovesManualAndCharacterStyleEffects(bool directUnderline) => Run(() =>
    {
        using var fixture = SelectedClearFixture(directUnderline);
        var paragraph = fixture.Document.Paragraphs.Single();
        paragraph.StyleId.Should().Be("Normal"); paragraph.PlainText.Should().Be("DROPTAIL");
        paragraph.Runs.Should().HaveCount(2); fixture.View.SelectedText.Should().Be("TAIL");
        var originalRuns = paragraph.Runs.ToArray(); var prefix = originalRuns[0]; var suffix = originalRuns[1];
        suffix.StyleId.Should().Be(directUnderline ? null : "CaseUnderline");
        suffix.Formatting.Italic.Should().BeTrue(); suffix.Formatting.Underline.Should().Be(directUnderline);
        var effective = DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, suffix);
        effective.Italic.Should().BeTrue(); effective.Underline.Should().BeTrue();
        SelectedClearExport(fixture.Document, directUnderline, cleared: false); fixture.AssertUntouched();
        var source = Snapshot(fixture.Document); var catalog = StyledCatalog(fixture.Document);
        var owners = fixture.Document.Styles.ToArray(); var initial = fixture.File.Editing.GetCommittedState();
        var saved = fixture.File.SavedIdentity; var paragraphFormat = paragraph.Formatting;
        var defaultRun = fixture.Document.DefaultRun; var defaultParagraph = fixture.Document.DefaultParagraph;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = fixture.File.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);

        // The real public selected-source gesture is invoked exactly once.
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
            {
                run.StyleId.Should().Be(prefix.StyleId); run.Formatting.Should().BeSameAs(prefix.Formatting);
            }
            else
            {
                AssertSelectedClearStyle(run.StyleId);
                run.Formatting.Italic.Should().BeFalse(); run.Formatting.Underline.Should().BeFalse();
            }
            var resolved = DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, run);
            resolved.Italic.Should().BeFalse(); resolved.Underline.Should().BeFalse();
        }
        StyledCatalog(fixture.Document).Should().Be(catalog); StyledCatalogOwners(fixture.Document, owners);
        transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        accepted.Identity.Should().NotBe(initial.Identity); fixture.File.SavedIdentity.Should().Be(saved);
        fixture.File.IsDirty.Should().BeTrue(); fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
        faults.Should().BeEmpty(); SelectedClearExport(fixture.Document, directUnderline, cleared: true);

        fixture.View.Undo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(source); paragraph.Runs.Should().Equal(originalRuns);
        StyledCatalogOwners(fixture.Document, owners); fixture.View.SelectedText.Should().Be("TAIL");
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeFalse();
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeTrue();
        SelectedClearExport(fixture.Document, directUnderline, cleared: false);

        fixture.View.Redo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(after); StyledCatalog(fixture.Document).Should().Be(catalog);
        StyledCatalogOwners(fixture.Document, owners); fixture.View.SelectedText.Should().Be("TAIL");
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
        fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeTrue();
        fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
        SelectedClearExport(fixture.Document, directUnderline, cleared: true);
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        faults.Should().BeEmpty();
    });

    private static Fixture SelectedClearFixture(bool directUnderline) =>
        new(text: "DROPTAIL", selection: "TAIL", configure: document =>
        {
            var raw = DocumentEmbeddedFontTests.Formatting() with
                { LanguageTag = "en-US", ColorHex = "#602B80", Italic = false, Underline = false };
            document.DefaultRun = raw;
            document.DefaultParagraph = ParagraphFormatting.Default;
            document.Styles.Clear();
            document.Styles["Normal"] = new DocumentStyle
                { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = raw };
            // A neutral existing alias is allowed; removing the old link need not choose
            // a particular null-versus-default rStyle serialization spelling.
            document.Styles["DefaultParagraphFont"] = new DocumentStyle
            {
                Id = "DefaultParagraphFont", Name = "Default Paragraph Font", Type = StyleType.Character,
                IsDefault = true, Run = RunFormatting.Default,
            };
            document.Styles["CaseUnderline"] = new DocumentStyle
                { Id = "CaseUnderline", Name = "Case Underline", Type = StyleType.Character, Run = new() { Underline = true } };
            var paragraph = document.Paragraphs.Single(); paragraph.StyleId = "Normal";
            paragraph.Formatting = ParagraphFormatting.Default; paragraph.Runs.Clear();
            paragraph.Runs.Add(new FreeW.Core.Model.Run("DROP", raw));
            paragraph.Runs.Add(new FreeW.Core.Model.Run("TAIL", raw with { Italic = true, Underline = directUnderline })
                { StyleId = directUnderline ? null : "CaseUnderline" });
        });

    private static void AssertSelectedClearStyle(string? styleId)
    {
        styleId.Should().NotBe("CaseUnderline", "selected clearing removes the old character-style link");
        (styleId is null or "DefaultParagraphFont").Should().BeTrue(
            "only no character style or the pre-existing neutral default is allowed, not an arbitrary replacement style");
    }

    private static void SelectedClearExport(TextDocument document, bool directUnderline, bool cleared)
    {
        var before = Snapshot(document); var source = document.Paragraphs.Single();
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        var fresh = DocxReader.Read(bytes); var paragraph = fresh.Paragraphs.Should().ContainSingle().Which;
        paragraph.PlainText.Should().Be("DROPTAIL"); paragraph.StyleId.Should().Be("Normal");
        fresh.Styles["CaseUnderline"].Type.Should().Be(StyleType.Character);
        fresh.Styles["CaseUnderline"].Run.Underline.Should().BeTrue();
        var neutral = fresh.Styles["DefaultParagraphFont"];
        neutral.Type.Should().Be(StyleType.Character); neutral.IsDefault.Should().BeTrue();
        neutral.BasedOnStyleId.Should().BeNull(); neutral.Run.Italic.Should().BeFalse(); neutral.Run.Underline.Should().BeFalse();
        for (var offset = 0; offset < 8; offset++)
        {
            var run = StyledRunAt(paragraph, offset); var selected = offset >= 4;
            if (selected && cleared) AssertSelectedClearStyle(run.StyleId);
            else run.StyleId.Should().Be(selected && !directUnderline ? "CaseUnderline" : null);
            run.Formatting.Italic.Should().Be(selected && !cleared);
            run.Formatting.Underline.Should().Be(selected && !cleared && directUnderline);
            var resolved = DocumentRunFormattingResolver.Resolve(fresh, paragraph, run);
            resolved.Italic.Should().Be(selected && !cleared); resolved.Underline.Should().Be(selected && !cleared);
            if (!selected)
            {
                var raw = StyledRunAt(source, offset).Formatting;
                run.Formatting.FontFamily.Should().Be(raw.FontFamily); run.Formatting.FontSizePt.Should().Be(raw.FontSizePt);
                run.Formatting.LanguageTag.Should().Be(raw.LanguageTag); run.Formatting.ColorHex.Should().Be(raw.ColorHex);
            }
        }
        Snapshot(document).Should().Be(before);
    }
}
