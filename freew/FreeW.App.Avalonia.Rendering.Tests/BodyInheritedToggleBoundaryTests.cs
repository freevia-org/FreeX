using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyInheritedToggleBoundaryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task PartialSelectionAcrossCharacterStylesUsesOneEffectiveDesiredState(bool mixed, bool tracked) => InView(mixed, tracked, f =>
    {
        f.View.FindNext("bcde").Should().BeTrue(); f.View.SelectedText.Should().Be("bcde");
        var range = f.View.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        range.Paragraph.Should().BeSameAs(f.Paragraph); range.StartOffset.Should().Be(1); range.EndOffset.Should().Be(5);
        range.IncludesParagraphMark.Should().BeFalse();
        Effective(f, f.Paragraph.Runs[0]).Bold.Should().BeTrue(); Effective(f, f.Paragraph.Runs[1]).Bold.Should().Be(!mixed);
        var before = Snapshot(f.Document); var beforeRuns = f.Paragraph.Runs.ToArray(); var initial = f.Owner.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observer = f.Owner.ObserveCommittedTransitions(transitions.Add, faults.Add);
        f.View.ToggleBold(); f.Layout();
        f.Paragraph.Runs.Select(run => run.Text).Should().Equal("a", "bc", "de", "f");
        var selected = f.Paragraph.Runs.Skip(1).Take(2).ToArray();
        selected.Select(run => run.StyleId).Should().Equal("First", "Second");
        foreach (var run in selected)
        {
            Effective(f, run).Bold.Should().Be(mixed); run.Formatting.Bold.Should().Be(mixed);
            (run.Formatting.ExplicitlyOff & RunToggleOverrides.Bold).Should().Be(mixed ? RunToggleOverrides.None : RunToggleOverrides.Bold);
            run.Formatting.ColorHex.Should().Be("#602B80"); run.Formatting.FontFamily.Should().BeNull();
            if (tracked)
            {
                run.FormatRevision.Should().NotBeNull(); run.FormatRevision!.PreviousStyleId.Should().Be(run.StyleId);
                run.FormatRevision.PreviousFormatting.Should().Be(beforeRuns[run.StyleId == "First" ? 0 : 1].Formatting);
            }
            else run.FormatRevision.Should().BeNull();
        }
        Effective(f, f.Paragraph.Runs[0]).Bold.Should().BeTrue(); Effective(f, f.Paragraph.Runs[3]).Bold.Should().Be(!mixed);
        f.Paragraph.Runs[0].Formatting.Should().BeSameAs(beforeRuns[0].Formatting);
        f.Paragraph.Runs[3].Formatting.Should().BeSameAs(beforeRuns[1].Formatting);
        f.AssertOwners(); f.View.SelectedText.Should().Be("bcde");
        transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();
        var after = Snapshot(f.Document); var accepted = f.Owner.GetCommittedState();
        using (var bytes = new MemoryStream())
        {
            DocxWriter.Write(f.Document, bytes); bytes.Position = 0; var fresh = DocxReader.Read(bytes); var paragraph = (Paragraph)fresh.Blocks[0];
            paragraph.Runs.Select(run => run.Text).Should().Equal("a", "bc", "de", "f");
            foreach (var run in paragraph.Runs.Skip(1).Take(2)) DocumentRunFormattingResolver.Resolve(fresh, paragraph, run).Bold.Should().Be(mixed);
        }
        f.View.Undo(); f.Layout(); Snapshot(f.Document).Should().Be(before); f.Owner.GetCommittedState().Identity.Should().Be(initial.Identity);
        for (var index = 0; index < beforeRuns.Length; index++) f.Paragraph.Runs[index].Should().BeSameAs(beforeRuns[index]);
        f.View.Redo(); f.Layout(); Snapshot(f.Document).Should().Be(after); f.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
        for (var index = 0; index < selected.Length; index++) f.Paragraph.Runs[index + 1].Should().BeSameAs(selected[index]);
        f.AssertOwners(); f.View.SelectedText.Should().Be("bcde"); faults.Should().BeEmpty();
    });

    [Fact]
    public Task AnExplicitlySelectedParagraphMarkParticipatesInTheDesiredState() => InView(false, false, f =>
    {
        f.View.FindNext("TAIL").Should().BeTrue();
        var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift };
        f.View.RaiseEvent(key); key.Handled.Should().BeTrue(); f.Layout();
        var ranges = f.View.GetSelectionRichSnapshot().Ranges;
        ranges.Should().HaveCount(2); ranges[0].Paragraph.Should().BeSameAs(f.Paragraph);
        ranges[0].IncludesParagraphMark.Should().BeTrue(); ranges[0].StartOffset.Should().Be(0); ranges[0].EndOffset.Should().Be(4);
        ranges[1].Paragraph.Should().BeSameAs(f.Next); ranges[1].StartOffset.Should().Be(0); ranges[1].EndOffset.Should().Be(0);
        Effective(f, f.Paragraph.Runs[0]).Bold.Should().BeTrue();
        f.Paragraph.MarkFormatting.Should().NotBeNull();
        DocumentRunFormattingResolver.Resolve(f.Document, f.Paragraph, f.Paragraph.MarkFormatting!).Bold.Should().BeFalse();
        var before = Snapshot(f.Document); var mark = f.Paragraph.MarkFormatting;
        var initial = f.Owner.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
        using var observer = f.Owner.ObserveCommittedTransitions(transitions.Add, _ => { });
        f.View.ToggleBold(); f.Layout();
        Effective(f, f.Paragraph.Runs[0]).Bold.Should().BeTrue(); f.Paragraph.MarkFormatting!.Bold.Should().BeTrue();
        f.Next.Runs.Should().ContainSingle().Which.Text.Should().Be("NEXT"); f.Next.Runs[0].Formatting.Bold.Should().BeFalse();
        transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
        var after = Snapshot(f.Document); var accepted = f.Owner.GetCommittedState();
        f.View.Undo(); f.Layout(); Snapshot(f.Document).Should().Be(before); f.Paragraph.MarkFormatting.Should().BeSameAs(mark);
        f.Owner.GetCommittedState().Identity.Should().Be(initial.Identity);
        f.View.Redo(); f.Layout(); Snapshot(f.Document).Should().Be(after); f.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
    }, selectedMark: true);

    [Fact]
    public Task ReadOnlySelectionDoesNotPublishAFormattingOrHistoryChange() => InView(false, false, f =>
    {
        f.View.FindNext("bcde").Should().BeTrue(); f.Document.Protection = new(ProtectionMode.ReadOnly);
        f.Owner.RecordExternalMutation(); var before = Snapshot(f.Document); var initial = f.Owner.GetCommittedState();
        f.View.ToggleBold(); f.Layout(); Snapshot(f.Document).Should().Be(before); f.Owner.GetCommittedState().Should().Be(initial);
        f.View.CanUndo.Should().BeFalse(); f.View.CanRedo.Should().BeFalse(); f.View.SelectedText.Should().Be("bcde"); f.AssertOwners();
    });

    [Fact]
    public Task AStaleCapturedFontTargetCannotBorrowTheNewBodySelection() => InView(false, false, f =>
    {
        f.View.FindNext("bcde").Should().BeTrue(); var target = f.View.CaptureFontFormattingTarget();
        f.View.FindNext("NEXT").Should().BeTrue(); var before = Snapshot(f.Document); var initial = f.Owner.GetCommittedState();
        var invoked = false;
        f.View.TryExecuteFontFormatting(target, "Character Formatting", () => { invoked = true; f.View.ToggleBold(); }).Should().BeFalse();
        invoked.Should().BeFalse(); Snapshot(f.Document).Should().Be(before); f.Owner.GetCommittedState().Should().Be(initial);
        f.View.CanUndo.Should().BeFalse(); f.View.CanRedo.Should().BeFalse(); f.View.SelectedText.Should().Be("NEXT"); f.AssertOwners();
    });

    private static Task InView(bool mixed, bool tracked, Action<Fixture> test, bool selectedMark = false) => Session.Dispatch<bool>(() =>
    {
        using var f = new Fixture(mixed, tracked, selectedMark); test(f); return true;
    }, CancellationToken.None);
    private static RunFormatting Effective(Fixture f, ModelRun run) => DocumentRunFormattingResolver.Resolve(f.Document, f.Paragraph, run);
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { body = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph, document.Protection, document.TrackRevisions, document.DoNotTrackFormatting });
    private sealed class Fixture : IDisposable
    {
        internal readonly TextDocument Document; internal readonly Paragraph Paragraph, Next;
        internal readonly OpenDocumentEditingSession Owner; internal readonly DocumentView View; private readonly Window _window;
        private readonly KeyValuePair<string, DocumentStyle>[] _styles; private readonly string _catalog;
        internal Fixture(bool mixed, bool tracked, bool selectedMark)
        {
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear(); Document.Properties.Clear(); Document.Styles.Clear();
            var basis = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US" };
            Document.DefaultRun = basis; Document.DefaultParagraph = ParagraphFormatting.Default; Document.TrackRevisions = tracked;
            Document.Styles["First"] = new DocumentStyle { Id = "First", Name = "First", Type = StyleType.Character, Run = new RunFormatting { Bold = true } };
            Document.Styles["Second"] = new DocumentStyle { Id = "Second", Name = "Second", Type = StyleType.Character, Run = new RunFormatting { Bold = !mixed } };
            var raw = RunFormatting.Default with { ColorHex = "#602B80" };
            Paragraph = new Paragraph { MarkFormatting = basis, Runs = { new ModelRun("abc", raw) { StyleId = "First" }, new ModelRun("def", raw) { StyleId = "Second" } } };
            if (selectedMark)
            {
                Paragraph.Runs.Clear(); Paragraph.Runs.Add(new ModelRun("TAIL", RunFormatting.Default) { StyleId = "First" });
                Paragraph.MarkFormatting = RunFormatting.Default;
            }
            Next = new Paragraph { Runs = { new ModelRun("NEXT", basis) } }; Document.Blocks.Add(Paragraph); Document.Blocks.Add(Next);
            _styles = Document.Styles.ToArray(); _catalog = JsonSerializer.Serialize(_styles);
            Owner = new OpenDocumentEditingSession(Document); View = new DocumentView(); View.AttachDocument(Owner); View.RevisionAuthor = "Reviewer";
            _window = new Window { Content = View, Width = 900, Height = 800 }; _window.Show(); Layout(); View.Focus().Should().BeTrue();
            View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse();
        }
        internal void Layout() { Dispatcher.UIThread.RunJobs(); _window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); _window.UpdateLayout(); }
        internal void AssertOwners()
        {
            View.Document.Should().BeSameAs(Document); Document.Blocks[0].Should().BeSameAs(Paragraph); Document.Blocks[1].Should().BeSameAs(Next);
            JsonSerializer.Serialize(Document.Styles.ToArray()).Should().Be(_catalog);
            foreach (var style in _styles) Document.Styles[style.Key].Should().BeSameAs(style.Value);
        }
        public void Dispose() { try { _window.Close(); View.Dispose(); } finally { Owner.Dispose(); } }
    }
}
