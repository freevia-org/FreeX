using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.QuickParts;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Tests-first selected HF font capability. Existing Clear-only and unavailable-font controls
// remain unchanged. These are normal headless/public command and dialog paths, not Cocoa proof.
public sealed class HeaderFooterShapeGeneralFontTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public Task RegisteredBoldTurnsOffInheritedBoldWithoutRemovingTheCharacterStyle(bool footer, bool grouped) => InWindow(footer, grouped, false, false, ProtectionMode.None, f =>
    {
        f.Preconditions();
        f.View.GetSelectionFormatting().Run.Bold.Should().BeTrue();
        Command(f.Window, "freew.bold").Execute(RibbonCommandContext.Empty); Layout(f.Window);
        var edited = f.Selected;
        // Fail before history tails when the registered command cannot reach this source.
        DocumentRunFormattingResolver.Resolve(f.Document, f.Target, edited).Bold.Should().BeFalse();
        edited.Formatting.Bold.Should().BeFalse();
        (edited.Formatting.ExplicitlyOff & RunToggleOverrides.Bold).Should().Be(RunToggleOverrides.Bold);
        edited.StyleId.Should().Be("CaseEmphasis");
        edited.Formatting.Italic.Should().BeTrue(); edited.Formatting.FontFamily.Should().BeNull();
        edited.Formatting.ColorHex.Should().Be(f.OriginalRaw.ColorHex);
        DocumentRunFormattingResolver.Resolve(f.Document, f.Target, edited).Underline.Should().BeTrue();
        f.AssertSelection(); f.AssertOwners(); f.AssertUnselected();
        f.Transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
        f.Faults.Should().BeEmpty(); f.Owner.IsDirty.Should().BeTrue(); f.Owner.SavedIdentity.Should().Be(f.Saved);
        var accepted = f.Owner.Editing.GetCommittedState(); var after = Snapshot(f.Document);
        AssertExport(f, edited.Formatting, null);
        f.View.Undo(); Layout(f.Window); f.AssertOriginal(); f.AssertSelection();
        f.View.Redo(); Layout(f.Window); Snapshot(f.Document).Should().Be(after); f.AssertSelection(); f.AssertOwners();
        f.Owner.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity); f.View.CanRedo.Should().BeFalse();
        AssertExport(f, edited.Formatting, null);
        f.Transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActualFontDialogKeepsItsOriginalHfSelectionAcrossFocusAndRefusesRetargeting(bool changeSelection) => InWindow(false, true, false, false, ProtectionMode.None, async f =>
    {
        f.Preconditions();
        f.View.CanOpenFontDialogForCurrentTextTarget().Should().BeTrue("the selected literal HF textbox needs the real Font capability");
        var pending = FontDialog.ShowAndApplyAsync(f.Window, f.View);
        var dialog = f.Window.OwnedWindows.OfType<FontDialog>().Should().ContainSingle().Which;
        dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(f.Window);
        Dispatcher.UIThread.RunJobs(); dialog.UpdateLayout(); Dispatcher.UIThread.RunJobs(); dialog.UpdateLayout();
        var size = FieldControl<ComboBox>(dialog, FontDialogFieldKind.FontSize);
        size.IsVisible.Should().BeTrue(); size.IsEnabled.Should().BeTrue(); size.IsEditable.Should().BeTrue();
        TopLevel.GetTopLevel(size).Should().BeSameAs(dialog);
        dialog.GetVisualDescendants().OfType<ComboBox>().Should().Contain(size);
        size.ApplyTemplate(); dialog.UpdateLayout();
        // Focus the actual attached editable field, as in the existing ribbon-input controls,
        // rather than assuming the ComboBox container is the keyboard recipient.
        var input = size.GetVisualDescendants().OfType<TextBox>()
            .Single(control => control.Name == "PART_EditableTextBox" && control.IsVisible);
        input.IsVisible.Should().BeTrue(); input.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(input).Should().BeSameAs(dialog);
        input.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(input);
        f.View.IsFocused.Should().BeFalse(); size.Text = "18";
        EffectControl(dialog, FontDialogEffectKind.Italic).IsChecked.Should().BeTrue();
        EffectControl(dialog, FontDialogEffectKind.Italic).IsChecked = false;
        var tabs = dialog.GetLogicalDescendants().OfType<TabControl>().Distinct<TabControl>(ReferenceEqualityComparer.Instance).Single();
        tabs.SelectedIndex = 1; dialog.UpdateLayout();
        FieldControl<TextBox>(dialog, FontDialogFieldKind.CharacterSpacing).Text = "1";
        if (changeSelection)
        {
            f.View.PlaceCaretInHeaderFooterShape(f.SourceTarget, 0, 0, 0).Should().BeTrue();
            f.View.SelectedText.Should().BeEmpty(); f.View.HeaderFooterShapeCaretInfo!.Value.ParagraphOffset.Should().Be(0);
        }
        dialog.GetLogicalDescendants().OfType<Button>().Where(button => button.IsDefault)
            .Distinct<Button>(ReferenceEqualityComparer.Instance).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await pending.WaitAsync(TimeSpan.FromSeconds(10)); Layout(f.Window); dialog.IsVisible.Should().BeFalse();
        if (changeSelection)
        {
            Snapshot(f.Document).Should().Be(f.Before); f.Owner.Editing.GetCommittedState().Should().Be(f.Initial);
            f.Target.Runs.Should().Equal(f.OriginalRuns); f.Owner.IsDirty.Should().BeFalse();
            f.View.CanUndo.Should().BeFalse(); f.Transitions.Should().BeEmpty(); f.Faults.Should().BeEmpty();
            f.View.SelectedText.Should().BeEmpty(); f.AssertOwners(); AssertExport(f, f.OriginalRaw, null);
            return;
        }
        var edited = f.Selected;
        edited.Formatting.FontSizePt.Should().Be(18); edited.Formatting.Italic.Should().BeFalse();
        (edited.Formatting.ExplicitlyOff & RunToggleOverrides.Italic).Should().Be(RunToggleOverrides.Italic);
        edited.Formatting.CharacterSpacingPt.Should().Be(1);
        edited.StyleId.Should().Be("CaseEmphasis"); edited.Formatting.FontFamily.Should().BeNull();
        edited.Formatting.Bold.Should().BeFalse(); edited.Formatting.Underline.Should().BeFalse();
        edited.Formatting.ColorHex.Should().Be(f.OriginalRaw.ColorHex);
        var effective = DocumentRunFormattingResolver.Resolve(f.Document, f.Target, edited);
        effective.Bold.Should().BeTrue(); effective.Underline.Should().BeTrue(); effective.Italic.Should().BeFalse();
        f.AssertSelection(); f.AssertOwners(); f.AssertUnselected();
        f.Transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); f.Faults.Should().BeEmpty();
        var after = Snapshot(f.Document); var accepted = f.Owner.Editing.GetCommittedState(); AssertExport(f, edited.Formatting, null);
        f.View.Undo(); Layout(f.Window); f.AssertOriginal(); f.AssertSelection(); f.View.CanUndo.Should().BeFalse();
        f.View.Redo(); Layout(f.Window); Snapshot(f.Document).Should().Be(after); f.AssertSelection(); f.AssertOwners();
        f.Owner.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity); AssertExport(f, edited.Formatting, null);
        f.Transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
    });

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    public Task SelectedHfColorUsesTheCapturedFormattingTrackingPolicy(bool track, bool suppress, bool required) => InWindow(required || track && !suppress, required || track && !suppress,
        track, suppress, required ? ProtectionMode.TrackChangesOnly : ProtectionMode.None, f =>
    {
        f.Preconditions(); f.View.RevisionAuthor = "Reviewer";
        f.View.SetFontColor("#264A72"); Layout(f.Window);
        var edited = f.Selected;
        edited.Formatting.ColorHex.Should().Be("#264A72"); edited.StyleId.Should().Be("CaseEmphasis");
        edited.Formatting.Italic.Should().BeTrue(); edited.Formatting.FontFamily.Should().BeNull();
        var shouldTrack = required || track && !suppress; var revision = edited.FormatRevision;
        if (shouldTrack)
        {
            revision.Should().NotBeNull(); revision!.PreviousStyleId.Should().Be("CaseEmphasis");
            revision.PreviousFormatting.Should().Be(f.OriginalRaw); revision.Author.Should().Be("Reviewer");
            DateTimeOffset.TryParse(revision.DateXml, out _).Should().BeTrue();
        }
        else { revision.Should().BeNull(); f.View.Revisions.Should().BeEmpty(); }
        f.Document.TrackRevisions.Should().Be(track); f.Document.DoNotTrackFormatting.Should().Be(suppress);
        f.Document.Protection.Mode.Should().Be(required ? ProtectionMode.TrackChangesOnly : ProtectionMode.None);
        f.AssertSelection(); f.AssertOwners(); f.AssertUnselected();
        f.Transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); f.Faults.Should().BeEmpty();
        var accepted = f.Owner.Editing.GetCommittedState(); var after = Snapshot(f.Document); AssertExport(f, edited.Formatting, revision);
        f.View.Undo(); Layout(f.Window); f.AssertOriginal(); f.AssertSelection(); f.View.CanUndo.Should().BeFalse();
        f.View.Redo(); Layout(f.Window); Snapshot(f.Document).Should().Be(after); f.AssertSelection(); f.AssertOwners();
        f.Owner.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
        f.Selected.Should().BeSameAs(edited); edited.FormatRevision.Should().BeSameAs(revision); AssertExport(f, edited.Formatting, revision);
        if (shouldTrack)
        {
            var entry = f.View.Revisions.Should().ContainSingle().Which;
            entry.Kind.Should().Be(RevisionEntryKind.Formatting); entry.Run.Should().BeSameAs(edited); entry.Paragraph.Should().BeSameAs(f.Target);
            if (required)
            {
                // Public review is correctly unavailable while this protection remains enforced.
                var beforeRefusal = f.Owner.Editing.GetCommittedState();
                f.View.RejectRevision(entry).Should().BeFalse(); Snapshot(f.Document).Should().Be(after);
                f.Owner.Editing.GetCommittedState().Should().Be(beforeRefusal); edited.FormatRevision.Should().BeSameAs(revision);
            }
            else
            {
                f.View.RejectRevision(entry).Should().BeTrue(); Layout(f.Window);
                f.Selected.StyleId.Should().Be("CaseEmphasis"); f.Selected.Formatting.Should().Be(f.OriginalRaw);
                f.Selected.FormatRevision.Should().BeNull(); f.AssertSelection(); f.AssertOwners(); AssertExport(f, f.OriginalRaw, null);
                var rejected = Snapshot(f.Document); var rejectedState = f.Owner.Editing.GetCommittedState();
                f.View.Undo(); Layout(f.Window); f.Selected.Should().BeSameAs(edited); edited.FormatRevision.Should().BeSameAs(revision);
                Snapshot(f.Document).Should().Be(after); AssertExport(f, edited.Formatting, revision);
                f.View.Redo(); Layout(f.Window); Snapshot(f.Document).Should().Be(rejected); f.AssertSelection(); f.AssertOwners();
                f.Owner.Editing.GetCommittedState().Identity.Should().Be(rejectedState.Identity); AssertExport(f, f.OriginalRaw, null);
            }
        }
        f.Faults.Should().BeEmpty(); return Task.CompletedTask;
    });

    private static Task InWindow(bool footer, bool grouped, bool track, bool suppress, ProtectionMode protection, Func<Fixture, Task> test) => Session.Dispatch<bool>(async () =>
    {
        using var temporary = new TestTemporaryDirectory(nameof(HeaderFooterShapeGeneralFontTests));
        var path = Path.Combine(temporary.Path, "source.docx"); DocxWriter.Write(Create(footer, grouped, track, suppress, protection), path);
        var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme);
        var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery")); var autosaves = new List<FreeWAutosaveSession>();
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([path], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, "recent.json")),
                quickPartLibrary: QuickPartLibrary.LoadFromPath(null), createAutosaveSession: ports =>
                {
                    var session = new FreeWAutosaveSession(ports, store, "hf-font-" + Guid.NewGuid().ToString("N")); autosaves.Add(session); return session;
                }) { Width = 1920, Height = 1100 };
            window.Show(); Layout(window); using var fixture = new Fixture(window, footer, grouped, track, suppress, protection); await test(fixture);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) try { child.Close(); } catch (Exception error) { cleanup.Add(error); }
                try
                {
                    window.Close(); var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                    while (window.IsVisible && DateTime.UtcNow < deadline) { Layout(window); await Task.Delay(5); }
                    window.IsVisible.Should().BeFalse();
                }
                catch (Exception error) { cleanup.Add(error); }
            }
            foreach (var session in autosaves) try { session.Dispose(); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Remove(theme).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup); return true;
    }, CancellationToken.None);

    private sealed class Fixture : IDisposable
    {
        internal readonly MainWindow Window; internal DocumentView View => Window.Editor;
        internal readonly OpenDocumentFileSession Owner; internal TextDocument Document => Owner.Document;
        internal readonly HeaderFooter Story; internal readonly Paragraph Body, Anchor, Target;
        internal readonly ModelRun Drawing; internal readonly Shape Shape; internal readonly DrawingGroup? Group;
        internal readonly bool Footer, Grouped; internal readonly ShapeTextSourceTarget SourceTarget;
        internal readonly ModelRun[] OriginalRuns; internal readonly RunFormatting OriginalRaw;
        internal readonly string Before; internal readonly DocumentCommittedStateSnapshot Initial; internal readonly DocumentStateIdentity? Saved;
        internal readonly List<DocumentCommittedTransition> Transitions = []; internal readonly List<DocumentCommittedObserverFault> Faults = [];
        private readonly IDisposable _observe; private readonly string _body, _catalog, _prefix, _sibling;
        private readonly KeyValuePair<string, DocumentStyle>[] _styles; private readonly ParagraphFormatting _paragraphFormatting;
        private readonly RunFormatting? _mark; private readonly object? _siblingOwner;
        private readonly bool _track, _suppress; private readonly ProtectionMode _protection;
        internal ModelRun Selected => Target.Runs.Single(run => run.Text == "TAIL");
        internal Fixture(MainWindow window, bool footer, bool grouped, bool track, bool suppress, ProtectionMode protection)
        {
            Window = window; Footer = footer; Grouped = grouped; _track = track; _suppress = suppress; _protection = protection; Owner = Field<OpenDocumentFileSession>(window, "_documentSession");
            Story = (footer ? Document.FinalSectionHeadersFooters.Footer : Document.FinalSectionHeadersFooters.Header)!;
            Story.Should().NotBeNull(); Story.IsReadOnly.Should().BeFalse(); Anchor = Story.Paragraphs.Should().ContainSingle().Which;
            Anchor.Runs.Should().HaveCount(2); Drawing = Anchor.Runs[1]; Group = Drawing.DrawingGroup;
            if (grouped)
            {
                Group.Should().NotBeNull(); Group!.IsValid.Should().BeTrue(); Group.Children.Should().HaveCount(2);
                Shape = Group.Children[1].Should().BeOfType<Shape>().Which; _siblingOwner = Group.Children[0];
            }
            else { Drawing.Shape.Should().NotBeNull(); Shape = Drawing.Shape!; }
            Target = Shape.TextParagraphs.Should().ContainSingle().Which; Body = Document.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
            OriginalRuns = Target.Runs.ToArray(); OriginalRaw = Selected.Formatting; _paragraphFormatting = Target.Formatting; _mark = Target.MarkFormatting;
            _styles = Document.Styles.ToArray(); _catalog = JsonSerializer.Serialize(_styles); _body = JsonSerializer.Serialize(Body);
            _prefix = JsonSerializer.Serialize(Anchor.Runs[0]); _sibling = JsonSerializer.Serialize(_siblingOwner);
            Before = Snapshot(Document); Initial = Owner.Editing.GetCommittedState(); Saved = Owner.SavedIdentity;
            View.Focus().Should().BeTrue(); View.FindNext("BODY_TRAP").Should().BeTrue(); View.SelectedText.Should().Be("BODY_TRAP");
            var instance = View.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, Shape)); SourceTarget = instance.SourceTarget;
            View.PlaceCaretInHeaderFooterShape(SourceTarget, 0, 0, 4).Should().BeTrue();
            for (var index = 0; index < 4; index++)
            {
                var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift };
                View.RaiseEvent(key); key.Handled.Should().BeTrue();
            }
            Layout(window); _observe = Owner.Editing.ObserveCommittedTransitions(Transitions.Add, Faults.Add);
        }
        internal void Preconditions()
        {
            AssertSelection(); AssertOwners(); AssertUnselected(); Selected.StyleId.Should().Be("CaseEmphasis");
            Document.TrackRevisions.Should().Be(_track); Document.DoNotTrackFormatting.Should().Be(_suppress);
            Document.Protection.Mode.Should().Be(_protection);
            OriginalRaw.Bold.Should().BeFalse(); OriginalRaw.Underline.Should().BeFalse(); OriginalRaw.Italic.Should().BeTrue();
            OriginalRaw.FontFamily.Should().BeNull(); OriginalRaw.FontSizePt.Should().BeNull();
            var effective = DocumentRunFormattingResolver.Resolve(Document, Target, Selected);
            effective.Bold.Should().BeTrue(); effective.Underline.Should().BeTrue(); effective.Italic.Should().BeTrue();
            AssertExport(this, OriginalRaw, null); Snapshot(Document).Should().Be(Before); Owner.Editing.GetCommittedState().Should().Be(Initial);
            Owner.IsDirty.Should().BeFalse(); View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse(); Transitions.Should().BeEmpty();
        }
        internal void AssertSelection()
        {
            View.HeaderFooterShapeCaretInfo.Should().NotBeNull(); var caret = View.HeaderFooterShapeCaretInfo!.Value;
            caret.SourceTarget.Shape.Should().BeSameAs(Shape); caret.SourceTarget.AnchorParagraph.Should().BeSameAs(Anchor);
            caret.SourceTarget.AnchorRun.Should().BeSameAs(Drawing); caret.SourceTarget.IsCurrent.Should().BeTrue();
            caret.SourceTarget.ChildPath.Should().Equal(Grouped ? new[] { 1 } : Array.Empty<int>());
            caret.Slot.Should().Be(Footer ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header);
            caret.ParagraphIndex.Should().Be(0); caret.ParagraphOffset.Should().Be(8); View.SelectedText.Should().Be("TAIL");
            View.ShapeTextCaretInfo.Should().BeNull(); View.HeaderFooterCaretInfo.Should().BeNull(); View.CellCaretInfo.Should().BeNull();
            var range = View.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
            range.Paragraph.Should().BeSameAs(Target); range.StartOffset.Should().Be(4); range.EndOffset.Should().Be(8); range.IncludesParagraphMark.Should().BeFalse();
        }
        internal void AssertOwners()
        {
            View.Document.Should().BeSameAs(Document); Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(Body);
            JsonSerializer.Serialize(Body).Should().Be(_body); JsonSerializer.Serialize(Document.Styles.ToArray()).Should().Be(_catalog);
            foreach (var style in _styles) Document.Styles[style.Key].Should().BeSameAs(style.Value);
            (Footer ? Document.FinalSectionHeadersFooters.Footer : Document.FinalSectionHeadersFooters.Header).Should().BeSameAs(Story);
            Story.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(Anchor); Anchor.Runs[1].Should().BeSameAs(Drawing);
            JsonSerializer.Serialize(Anchor.Runs[0]).Should().Be(_prefix); Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(Target);
            Target.PlainText.Should().Be("LEFTTAILRIGHT"); Target.Formatting.Should().BeSameAs(_paragraphFormatting); Target.MarkFormatting.Should().BeSameAs(_mark);
            if (Grouped) { Drawing.DrawingGroup.Should().BeSameAs(Group); Group!.Children[0].Should().BeSameAs(_siblingOwner); Group.Children[1].Should().BeSameAs(Shape); JsonSerializer.Serialize(_siblingOwner).Should().Be(_sibling); }
            else Drawing.Shape.Should().BeSameAs(Shape);
        }
        internal void AssertUnselected()
        {
            Target.Runs.Single(run => run.Text == "LEFT").Formatting.Should().BeSameAs(OriginalRuns[0].Formatting);
            Target.Runs.Single(run => run.Text == "RIGHT").Formatting.Should().BeSameAs(OriginalRuns[2].Formatting);
        }
        internal void AssertOriginal()
        {
            Snapshot(Document).Should().Be(Before); Target.Runs.Should().Equal(OriginalRuns);
            for (var index = 0; index < OriginalRuns.Length; index++) Target.Runs[index].Should().BeSameAs(OriginalRuns[index]);
            Owner.Editing.GetCommittedState().Identity.Should().Be(Initial.Identity); Owner.SavedIdentity.Should().Be(Saved); Owner.IsDirty.Should().BeFalse();
            AssertOwners(); AssertUnselected(); AssertExport(this, OriginalRaw, null);
        }
        public void Dispose() => _observe.Dispose();
    }

    private static T FieldControl<T>(FontDialog dialog, FontDialogFieldKind kind) where T : Control => dialog.GetLogicalDescendants().OfType<T>()
        .Where(control => AutomationProperties.GetAutomationId(control) == FontDialogPlanner.Surface.Field(kind).AutomationId)
        .Distinct<T>(ReferenceEqualityComparer.Instance).Single();
    private static CheckBox EffectControl(FontDialog dialog, FontDialogEffectKind kind) => dialog.GetLogicalDescendants().OfType<CheckBox>()
        .Where(control => AutomationProperties.GetAutomationId(control) == FontDialogPlanner.Surface.Effect(kind).AutomationId)
        .Distinct<CheckBox>(ReferenceEqualityComparer.Instance).Single();
    private static IRibbonCommand Command(MainWindow window, string id)
    {
        var registry = Field<IRibbonCommandRegistry>(window, "_ribbonRegistry"); registry.TryGet(id, out var command).Should().BeTrue(); return command!;
    }
    private static T Field<T>(object source, string name) => (T)source.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(source)!;
    private static void AssertExport(Fixture f, RunFormatting raw, FormatRevision? revision)
    {
        var before = Snapshot(f.Document); using var stream = new MemoryStream(); DocxWriter.Write(f.Document, stream); stream.Position = 0;
        var fresh = DocxReader.Read(stream); var story = f.Footer ? fresh.Footer : fresh.Header; story.Should().NotBeNull(); story!.IsReadOnly.Should().BeFalse();
        var drawing = story.Paragraphs.Single().Runs[1]; Shape shape;
        if (f.Grouped) { drawing.DrawingGroup.Should().NotBeNull(); drawing.DrawingGroup!.IsValid.Should().BeTrue(); shape = drawing.DrawingGroup.Children[1].Should().BeOfType<Shape>().Which; }
        else { drawing.Shape.Should().NotBeNull(); shape = drawing.Shape!; }
        var paragraph = shape.TextParagraphs.Should().ContainSingle().Which; paragraph.PlainText.Should().Be("LEFTTAILRIGHT");
        var selected = paragraph.Runs.Single(run => run.Text == "TAIL"); selected.StyleId.Should().Be("CaseEmphasis");
        selected.Formatting.Should().Be(raw); selected.FormatRevision.Should().Be(revision);
        var effective = DocumentRunFormattingResolver.Resolve(fresh, paragraph, selected);
        effective.Bold.Should().Be((raw.ExplicitlyOff & RunToggleOverrides.Bold) == 0);
        effective.Underline.Should().BeTrue(); effective.Italic.Should().Be(raw.Italic);
        fresh.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_TRAP");
        Snapshot(f.Document).Should().Be(before);
    }
    private static TextDocument Create(bool footer, bool grouped, bool track, bool suppress, ProtectionMode protection)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear(); document.Styles.Clear();
        document.TrackRevisions = track; document.DoNotTrackFormatting = suppress; document.Protection = new(protection);
        var raw = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US", Bold = false, Underline = false, Italic = false };
        document.DefaultRun = raw; document.DefaultParagraph = ParagraphFormatting.Default;
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = raw };
        document.Styles["CaseEmphasis"] = new DocumentStyle { Id = "CaseEmphasis", Name = "Case Emphasis", Type = StyleType.Character, Run = new() { Bold = true, Underline = true } };
        document.Blocks.Add(new Paragraph { StyleId = "Normal", Runs = { new ModelRun("BODY_TRAP", raw with { Bold = true }) } });
        var paragraph = new Paragraph { StyleId = "Normal", MarkFormatting = raw, Runs = { new ModelRun("LEFT", raw),
            new ModelRun("TAIL", RunFormatting.Default with { Italic = true }) { StyleId = "CaseEmphasis" }, new ModelRun("RIGHT", raw with { ColorHex = "#235F91" }) } };
        var shape = new Shape(ShapeKind.TextBox, 220, 42, "#FFFFFF"); shape.TextParagraphs.Add(paragraph); ModelRun drawing;
        if (grouped)
        {
            var group = new DrawingGroup { WidthPt = 260, HeightPt = 60 }; group.Children.Add(new Shape(ShapeKind.Rectangle, 12, 12)); group.Children.Add(shape);
            group.ChildOffsets.Add((0, 0)); group.ChildOffsets.Add((20, 5)); drawing = ModelRun.FromDrawingGroup(group);
        }
        else drawing = ModelRun.FromShape(shape);
        var anchor = new Paragraph { StyleId = "Normal", Runs = { new ModelRun("ANCHOR", raw), drawing } };
        var story = new HeaderFooter { Paragraphs = { anchor } }; if (footer) document.Footer = story; else document.Header = story; return document;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters.Header, document.FinalSectionHeadersFooters.Footer,
        styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph,
    });
    private static void Layout(MainWindow window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
}
