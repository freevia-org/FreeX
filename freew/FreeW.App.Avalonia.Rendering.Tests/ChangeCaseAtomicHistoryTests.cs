using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class ChangeCaseAtomicHistoryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PublicCapitalizeOwnsOneHistoryEntryAndRetainsEachParagraph(bool multiple) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Styles.Clear(); document.Properties.Clear();
        var raw = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US" };
        document.DefaultRun = raw;
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true };
        document.Styles["BodyOne"] = new DocumentStyle { Id = "BodyOne", Name = "Body one", Type = StyleType.Paragraph };
        document.Styles["BodyTwo"] = new DocumentStyle { Id = "BodyTwo", Name = "Body two", Type = StyleType.Paragraph };
        document.Styles["Emphasis"] = new DocumentStyle { Id = "Emphasis", Name = "Emphasis", Type = StyleType.Character, Run = new() { Bold = true } };
        var first = new Paragraph { StyleId = "BodyOne", Formatting = ParagraphFormatting.Default with
            { SpaceBeforePt = 2, SpaceBeforeIsSet = true }, MarkFormatting = raw,
            Runs = { new Run("alpha ", raw) { StyleId = multiple ? "Emphasis" : null }, new Run("bravo", raw with { Italic = true }) } };
        document.Blocks.Add(first);
        if (multiple) document.Blocks.Add(new Paragraph { StyleId = "BodyTwo", Formatting = ParagraphFormatting.Default with
            { SpaceAfterPt = 7, SpaceAfterIsSet = true }, MarkFormatting = raw,
            Runs = { new Run("charlie ", raw with { ColorHex = "#325078" }), new Run("delta", raw) { StyleId = "Emphasis" } } });
        using var owner = new OpenDocumentEditingSession(document);
        using var view = new DocumentView { ShowRuler = false }; view.AttachDocument(owner); Layout(view);
        var paragraphs = document.Blocks.Cast<Paragraph>().ToArray(); var ppr = paragraphs.Select(p => p.Formatting).ToArray();
        var originalRuns = paragraphs.Select(p => p.Runs.ToArray()).ToArray();
        var before = Snapshot(document); var initial = owner.GetCommittedState();
        var sourceText = multiple ? new[] { "alpha bravo", "charlie delta" } : new[] { "alpha bravo" };
        var expectedText = multiple ? new[] { "Alpha Bravo", "Charlie Delta" } : new[] { "Alpha Bravo" };
        AssertDocx(sourceText, preserveRunStyles: true);
        view.SelectAll(); view.SelectedText.Should().Be(string.Join("\n", sourceText)); AssertSelection();
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        var changes = 0; void Changed() => changes++;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observer = owner.ObserveCommittedTransitions(transitions.Add, faults.Add); owner.Changed += Changed;
        try
        {
            view.ChangeSelectionCase(CaseKind.Capitalize); Layout(view);
            paragraphs.Select(p => p.PlainText).Should().Equal(expectedText, "all selected paragraphs transform before history is assessed");
            // Fail at the actual user contract before metadata/export tails if history was split.
            view.Undo(); Layout(view);
            paragraphs.Select(p => p.PlainText).Should().Equal(sourceText, "one Undo must restore every paragraph of the single Change Case action");
            Snapshot(document).Should().Be(before); owner.GetCommittedState().Identity.Should().Be(initial.Identity);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
            for (var index = 0; index < paragraphs.Length; index++)
                paragraphs[index].Runs.Zip(originalRuns[index]).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
            AssertSelection(); AssertDocx(sourceText, preserveRunStyles: true);
            view.Redo(); Layout(view);
            paragraphs.Select(p => p.PlainText).Should().Equal(expectedText);
            for (var index = 0; index < paragraphs.Length; index++)
            {
                document.Blocks[index].Should().BeSameAs(paragraphs[index]); paragraphs[index].Formatting.Should().BeSameAs(ppr[index]);
                paragraphs[index].Runs.Should().HaveCount(originalRuns[index].Length);
                for (var run = 0; run < originalRuns[index].Length; run++)
                {
                    paragraphs[index].Runs[run].StyleId.Should().Be(originalRuns[index][run].StyleId);
                    paragraphs[index].Runs[run].Formatting.Should().Be(originalRuns[index][run].Formatting);
                }
            }
            view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse(); AssertSelection(); AssertDocx(expectedText, preserveRunStyles: true);
            changes.Should().Be(3); transitions.Select(x => x.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo); faults.Should().BeEmpty();
        }
        finally { owner.Changed -= Changed; }

        void AssertSelection()
        {
            var ranges = view.GetSelectionRichSnapshot().Ranges; ranges.Should().HaveCount(paragraphs.Length);
            for (var index = 0; index < ranges.Count; index++)
            {
                ranges[index].Paragraph.Should().BeSameAs(paragraphs[index]); ranges[index].StartOffset.Should().Be(0);
                ranges[index].EndOffset.Should().Be(paragraphs[index].PlainText.Length);
            }
        }
        void AssertDocx(string[] text, bool preserveRunStyles)
        {
            var read = DocumentEmbeddedFontTests.Reopen(document); var actual = read.Blocks.Cast<Paragraph>().ToArray();
            actual.Select(p => p.PlainText).Should().Equal(text);
            for (var index = 0; index < actual.Length; index++)
            {
                actual[index].StyleId.Should().Be(paragraphs[index].StyleId);
                if (preserveRunStyles) actual[index].Runs.Select(r => r.StyleId).Should().Equal(originalRuns[index].Select(r => r.StyleId));
                actual[index].Runs.Select(r => r.Formatting.Italic).Should().Equal(originalRuns[index].Select(r => r.Formatting.Italic));
            }
        }
    }, CancellationToken.None);

    private static void Layout(DocumentView view) { view.Measure(new Size(900, 1000)); view.Arrange(new Rect(0, 0, 900, 1000)); }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { blocks = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
}
