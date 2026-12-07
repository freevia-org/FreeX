using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class MainWindowCommentAdmissionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    public static IEnumerable<object[]> Cases =>
        from reply in new[] { false, true }
        from scenario in new[] { "accept", "cancel", "replace", "peer-target", "peer-protection", "comments-only", "retire", "caret-switch" }
        select new object[] { reply, scenario };

    [Theory]
    [MemberData(nameof(Cases))]
    public Task ActualCommentModalDoesNotRecaptureAReplacementOwnerOrTarget(bool reply, string scenario) => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var window = fixture.CreateWindow();
        await fixture.Open(window, "source-a.docx", "Source A", reply);
        var peer = fixture.OpenPeer(window); var source = window.Editor.Document; var owner = Owner(window).Editing;
        window.Editor.FindNext("History").Should().BeTrue(); window.Editor.InsertText("prior history"); window.Editor.Undo();
        window.Editor.CanRedo.Should().BeTrue();
        if (scenario == "comments-only") peer.Editor.SetProtection(ProtectionMode.CommentsOnly);
        window.Editor.FindNext("FIRST").Should().BeTrue(); window.Editor.SelectedText.Should().Be("FIRST");
        window.Activate(); window.Editor.Focus().Should().BeTrue(); fixture.Pump();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(window.Editor);
        if (reply) window.Editor.CommentsAtCaret.Should().NotBeEmpty();
        var originalParagraph = (Paragraph)source.Blocks[0]; var originalThread = source.Comments[7];
        var originalIds = source.Comments.Keys.ToHashSet(); var originalSnapshot = Snapshot(source);
        var initialState = owner.GetCommittedState(); var initialDirty = Workflow(peer).IsDirty;
        var transitions = new List<DocumentCommittedTransition>(); using var observation = owner.ObserveCommittedTransitions(transitions.Add, _ => { });
        var method = reply ? "ReplyToCommentAsync" : "NewCommentAsync";
        var operation = (Task)typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
        fixture.Pump();
        var dialog = window.OwnedWindows.Where(child => child.GetType().Name == "CommentReplyDialog").Should().ContainSingle().Which;
        dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(window); operation.IsCompleted.Should().BeFalse();
        Field<TextBox>(dialog, "_text").Text = "Accepted synthetic comment";

        if (scenario == "replace")
        {
            await fixture.Open(window, "source-b.docx", "Source B", reply);
            window.Editor.Document.Should().NotBeSameAs(source);
            window.Editor.FindNext("FIRST").Should().BeTrue();
            if (reply) window.Editor.CommentsAtCaret.Should().NotBeEmpty("the same ID on B must not authorize an old A reply");
        }
        else if (scenario == "peer-target")
        {
            if (reply) source.Comments[7] = new Comment(7, "Replacement thread", "SyntheticReviewer", "SR");
            else source.Blocks[0] = DocumentModelCloner.CloneParagraph(originalParagraph, RevisionClonePolicy.Preserve);
            owner.RecordExternalMutation(); peer.Editor.InvalidateAfterExternalMutation();
            if (reply) source.Comments[7].Should().NotBeSameAs(originalThread);
            else source.Blocks[0].Should().NotBeSameAs(originalParagraph);
        }
        else if (scenario == "caret-switch")
        {
            window.Editor.FindNext("SECOND").Should().BeTrue(); window.Editor.SelectedText.Should().Be("SECOND");
            owner.GetCommittedState().Should().Be(initialState, "native target movement must be tested without a source transition");
        }
        else if (scenario == "peer-protection") peer.Editor.SetProtection(ProtectionMode.ReadOnly);
        else if (scenario == "retire") window.Editor.Dispose();

        var acceptedSource = Snapshot(source); var current = window.Editor.Document; var currentSnapshot = Snapshot(current);
        var oldParagraph = JsonSerializer.Serialize(originalParagraph); var oldThread = JsonSerializer.Serialize(originalThread);
        var acceptedState = owner.GetCommittedState(); var acceptedReceipts = transitions.Count;
        var dirtyA = Workflow(peer).IsDirty; var currentDirty = Workflow(window).IsDirty;
        var undo = window.Editor.CanUndo; var redo = window.Editor.CanRedo;
        var nativeCaret = window.Editor.AutomationSnapshot(); var selection = window.Editor.SelectedText;
        var currentOwner = Owner(window).Editing; var currentState = currentOwner.GetCommittedState();
        var replacementReceipts = new List<DocumentCommittedTransition>();
        using var currentObservation = ReferenceEquals(currentOwner, owner) ? null : currentOwner.ObserveCommittedTransitions(replacementReceipts.Add, _ => { });
        dialog.GetLogicalDescendants().OfType<Button>().Single(button => scenario == "cancel" ? button.IsCancel : button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await operation; fixture.Pump();

        if (scenario is "accept" or "comments-only")
        {
            if (reply) originalThread.Replies.Should().ContainSingle().Which.PlainText.Should().Be("Accepted synthetic comment");
            else
            {
                var id = source.Comments.Keys.Except(originalIds).Should().ContainSingle().Which;
                source.Comments[id].PlainText.Should().Be("Accepted synthetic comment");
                originalParagraph.Runs.Should().Contain(run => run.CommentId == id);
            }
            source.Comments[8].PlainText.Should().Be("Unrelated thread");
            source.Header!.PlainText.Should().Be("Source A HEADER"); source.Footer!.PlainText.Should().Be("Source A FOOTER");
            transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
            owner.GetCommittedState().Identity.Should().NotBe(initialState.Identity);
            Workflow(window).IsDirty.Should().BeTrue(); Workflow(peer).IsDirty.Should().BeTrue();
            var changed = Snapshot(source); var changedState = owner.GetCommittedState();
            window.Editor.Undo(); Snapshot(source).Should().Be(originalSnapshot); owner.GetCommittedState().Identity.Should().Be(initialState.Identity);
            Workflow(peer).IsDirty.Should().Be(initialDirty);
            window.Editor.Redo(); Snapshot(source).Should().Be(changed); owner.GetCommittedState().Identity.Should().Be(changedState.Identity);
        }
        else
        {
            Snapshot(source).Should().Be(acceptedSource, "a stale or cancelled modal result must not mutate source A");
            Snapshot(current).Should().Be(currentSnapshot, "old source A intent must never become a valid operation on B");
            JsonSerializer.Serialize(originalParagraph).Should().Be(oldParagraph); JsonSerializer.Serialize(originalThread).Should().Be(oldThread);
            owner.GetCommittedState().Should().Be(acceptedState); transitions.Should().HaveCount(acceptedReceipts);
            currentOwner.GetCommittedState().Should().Be(currentState); replacementReceipts.Should().BeEmpty();
            Workflow(peer).IsDirty.Should().Be(dirtyA); Workflow(window).IsDirty.Should().Be(currentDirty);
            window.Editor.CanUndo.Should().Be(undo); window.Editor.CanRedo.Should().Be(redo);
            window.Editor.AutomationSnapshot().Should().BeEquivalentTo(nativeCaret); window.Editor.SelectedText.Should().Be(selection);
            Field<TextBlock>(window, "_status").Text.Should().NotBe(CommentDialogPresentationPlanner.Text.MissingReplyTargetMessage);
            if (scenario == "cancel") Field<TextBlock>(window, "_status").Text.Should().Be(
                FreeWEditorStatusPlanner.Build(new FreeWEditorStatusContext(window.Editor.Document, SelectionText: selection)).CountsStatus);
        }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData("note", false)]
    [InlineData("note", true)]
    [InlineData("header", true)]
    [InlineData("cell", false)]
    public Task UnsupportedOriginalNativeContextNeverFallsBackToTheOuterBody(string context, bool reply) => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var window = fixture.CreateWindow();
        await fixture.Open(window, "unsupported.docx", "Unsupported contrast", reply, includeNote: context == "note");
        var source = window.Editor.Document; var owner = Owner(window).Editing;
        window.Editor.FindNext("FIRST").Should().BeTrue(); window.Activate();
        DocumentView native = window.Editor;
        if (context == "note")
        {
            var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
            pane.ShowAndSelect(true, 47); fixture.Pump();
            native = pane.GetVisualDescendants().OfType<DocumentView>().Single();
            native.FindNext("NOTE").Should().BeTrue();
        }
        else if (context == "header")
        {
            window.Editor.PlaceCaretInHeaderFooter(false, 0, 0); window.Editor.HeaderFooterCaretInfo.Should().NotBeNull();
        }
        else
        {
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph { Runs = { new Run("CELL target") { CommentId = 7 } } });
            var index = source.Blocks.Count; source.Blocks.Add(table); owner.RecordExternalMutation(); window.Editor.InvalidateAfterExternalMutation();
            window.Editor.PlaceCaretInCell(index, 0, 0, 0, 2); window.Editor.CellCaretInfo.Should().NotBeNull();
        }
        native.IsVisible.Should().BeTrue(); native.IsEnabled.Should().BeTrue(); native.Focus().Should().BeTrue(); fixture.Pump();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(native);
        string Observe() => JsonSerializer.Serialize(new { Blocks = source.Blocks.Cast<object>().ToArray(), source.Comments, source.Footnotes, source.Header, source.Footer });
        var before = Observe(); var state = owner.GetCommittedState(); var dirty = Workflow(window).IsDirty;
        var caret = native.AutomationSnapshot(); var selection = native.SelectedText;
        var transitions = new List<DocumentCommittedTransition>(); using var observation = owner.ObserveCommittedTransitions(transitions.Add, _ => { });
        var operation = (Task)typeof(MainWindow).GetMethod(reply ? "ReplyToCommentAsync" : "NewCommentAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
        fixture.Pump();
        var dialogs = window.OwnedWindows.Where(child => child.GetType().Name == "CommentReplyDialog").ToArray();
        foreach (var dialog in dialogs)
        {
            Field<TextBox>(dialog, "_text").Text = "Never redirect to body";
            dialog.GetLogicalDescendants().OfType<Button>().Single(button => button.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        await operation; fixture.Pump();
        dialogs.Should().BeEmpty("the original owner is unsupported for this operation and must not redirect to body");
        Observe().Should().Be(before); owner.GetCommittedState().Should().Be(state); transitions.Should().BeEmpty(); Workflow(window).IsDirty.Should().Be(dirty);
        native.AutomationSnapshot().Should().BeEquivalentTo(caret); native.SelectedText.Should().Be(selection);
        window.FocusManager.GetFocusedElement().Should().BeSameAs(native);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData("accept")]
    [InlineData("comments-only")]
    [InlineData("caret-to-body")]
    [InlineData("peer-cell")]
    [InlineData("peer-thread")]
    public Task ActualCellReplyRetainsItsOriginalCellAndThread(string scenario) => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var window = fixture.CreateWindow();
        await fixture.Open(window, "cell-reply.docx", "Cell reply", reply: true);
        var peer = fixture.OpenPeer(window); var source = window.Editor.Document; var owner = Owner(window).Editing;
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        var paragraph = new Paragraph { Runs = { new Run("CELL original anchor") { CommentId = 7 } } }; cell.Paragraphs.Add(paragraph);
        var tableIndex = source.Blocks.Count; source.Blocks.Add(table); owner.RecordExternalMutation(); window.Editor.InvalidateAfterExternalMutation();
        if (scenario == "comments-only") peer.Editor.SetProtection(ProtectionMode.CommentsOnly);
        window.Editor.PlaceCaretInCell(tableIndex, 0, 0, 0, 4); window.Editor.CellCaretInfo.Should().NotBeNull();
        window.Activate(); window.Editor.Focus().Should().BeTrue(); fixture.Pump();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(window.Editor);
        window.Editor.CommentsAtCaret.Should().ContainSingle().Which.Should().BeSameAs(source.Comments[7]);
        var thread = source.Comments[7]; var state = owner.GetCommittedState();
        var operation = (Task)typeof(MainWindow).GetMethod("ReplyToCommentAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
        fixture.Pump();
        var dialog = window.OwnedWindows.Where(child => child.GetType().Name == "CommentReplyDialog").Should().ContainSingle().Which;
        operation.IsCompleted.Should().BeFalse(); Field<TextBox>(dialog, "_text").Text = "Cell reply accepted";
        if (scenario == "caret-to-body")
        {
            window.Editor.FindNext("SECOND").Should().BeTrue(); window.Editor.CellCaretInfo.Should().BeNull();
            owner.GetCommittedState().Should().Be(state);
        }
        else if (scenario == "peer-cell")
        {
            var replacement = new TableCell(); replacement.Paragraphs.Clear(); replacement.Paragraphs.Add(paragraph);
            table.Rows[0].Cells[0] = replacement; owner.RecordExternalMutation(); peer.Editor.InvalidateAfterExternalMutation();
            table.Rows[0].Cells[0].Should().NotBeSameAs(cell); table.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(paragraph);
        }
        else if (scenario == "peer-thread")
        {
            source.Comments[7] = new Comment(7, "Same ID replacement", "SyntheticReviewer", "SR");
            owner.RecordExternalMutation(); peer.Editor.InvalidateAfterExternalMutation();
        }
        string Observe() => JsonSerializer.Serialize(new { Blocks = source.Blocks.Cast<object>().ToArray(), source.Comments, source.Header, source.Footer });
        var before = Observe(); var beforeState = owner.GetCommittedState(); var dirty = Workflow(window).IsDirty;
        var caret = window.Editor.AutomationSnapshot(); var selection = window.Editor.SelectedText;
        var transitions = new List<DocumentCommittedTransition>(); using var observation = owner.ObserveCommittedTransitions(transitions.Add, _ => { });
        dialog.GetLogicalDescendants().OfType<Button>().Single(button => button.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await operation; fixture.Pump();
        if (scenario is "accept" or "comments-only")
        {
            thread.Replies.Should().ContainSingle().Which.PlainText.Should().Be("Cell reply accepted");
            source.Comments[8].Replies.Should().BeEmpty(); source.Comments[7].Should().BeSameAs(thread);
            transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
            var after = Observe(); var afterState = owner.GetCommittedState();
            peer.Editor.Undo(); Observe().Should().Be(before); owner.GetCommittedState().Identity.Should().Be(beforeState.Identity);
            peer.Editor.Redo(); Observe().Should().Be(after); owner.GetCommittedState().Identity.Should().Be(afterState.Identity);
        }
        else
        {
            Observe().Should().Be(before); thread.Replies.Should().BeEmpty(); owner.GetCommittedState().Should().Be(beforeState);
            transitions.Should().BeEmpty(); Workflow(window).IsDirty.Should().Be(dirty);
            window.Editor.AutomationSnapshot().Should().BeEquivalentTo(caret); window.Editor.SelectedText.Should().Be(selection);
        }
        return true;
    }, CancellationToken.None);

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        document.Properties.Title, document.Protection, document.MarkedAsFinal,
        Blocks = document.Blocks.Cast<Paragraph>().ToArray(), document.Header, document.Footer,
        Comments = document.Comments.OrderBy(pair => pair.Key).ToArray()
    });
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static OpenDocumentFileSession Owner(MainWindow window) => Field<OpenDocumentFileSession>(window, "_documentSession");
    private static FileCommandWorkflow Workflow(MainWindow window) => Field<SisterAvaloniaFileCommandWorkflow>(window, "_fileWorkflow").Workflow;
    private static FreeWDocumentFileWorkflow Files(MainWindow window) => Field<FreeWDocumentFileWorkflow>(window, "_documentFileWorkflow");

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "freew-comment-admission-" + Guid.NewGuid().ToString("N"));
        private readonly FluentTheme _theme = new();
        private readonly List<MainWindow> _windows = [];
        private readonly List<FreeWAutosaveSession> _autosaves = [];
        private readonly AutosaveSnapshotStore _store;
        private readonly IDisposable _observe;

        public Fixture()
        {
            Directory.CreateDirectory(_directory);
            _store = new AutosaveSnapshotStore(Path.Combine(_directory, "recovery"));
            Directory.CreateDirectory(Path.Combine(_directory, "recovery"));
            global::Avalonia.Application.Current!.Styles.Add(_theme);
            _observe = Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
            {
                if (window is MainWindow main) _windows.Add(main);
            });
        }

        public MainWindow CreateWindow()
        {
            var window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                printService: new NoPrinterService(),
                suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(_directory, "recent.json")),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                createAutosaveSession: ports =>
                {
                    var session = new FreeWAutosaveSession(ports, _store, "comment-admission-" + Guid.NewGuid().ToString("N"));
                    _autosaves.Add(session); return session;
                }) { Width = 1200, Height = 900 };
            window.Show(); Pump(); return window;
        }

        public async Task Open(MainWindow window, string name, string title, bool reply, bool includeNote = false)
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var first = new Paragraph("FIRST anchor") { BookmarkName = "OriginalAnchor" };
            var second = new Paragraph("SECOND anchor");
            if (reply) { first.Runs[0].CommentId = 7; second.Runs[0].CommentId = 8; }
            document.Blocks.Add(first); document.Blocks.Add(second);
            document.Blocks.Add(reply ? new Paragraph("resource sentinel") : new Paragraph { Runs = {
                new Run("resource one") { CommentId = 7 }, new Run(" resource two") { CommentId = 8 } } });
            document.Blocks.Add(new Paragraph("History only"));
            document.Comments[7] = new Comment(7, "Original thread", "SyntheticReviewer", "SR");
            document.Comments[8] = new Comment(8, "Unrelated thread", "SyntheticReviewer", "SR");
            document.Header = new HeaderFooter(title + " HEADER"); document.Footer = new HeaderFooter(title + " FOOTER");
            if (includeNote)
            {
                document.Footnotes[47] = new Footnote(47, "NOTE target");
                document.Blocks.Add(new Paragraph { Runs = { new Run("") { FootnoteId = 47 } } });
            }
            document.Properties.Title = title;
            var path = Path.Combine(_directory, name); DocxSnapshotCodec.Write(document, path);
            (await Files(window).OpenPathAsync(path, suppressRecentFiles: true)).Succeeded.Should().BeTrue();
            window.Editor.RevisionAuthor = "SyntheticReviewer";
            Pump(); window.Editor.Document.Properties.Title.Should().Be(title);
        }

        public MainWindow OpenPeer(MainWindow source)
        {
            typeof(MainWindow).GetMethod("OpenNewWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(source, null);
            Pump(); return _windows.Single(window => !ReferenceEquals(window, source));
        }

        public void Pump()
        {
            foreach (var window in _windows.Where(window => window.IsVisible)) window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                foreach (var window in _windows.AsEnumerable().Reverse())
                {
                    foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                    if (!window.IsVisible) continue;
                    window.Close();
                    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                    while (window.IsVisible && DateTime.UtcNow < deadline) { Pump(); await Task.Delay(5); }
                    window.IsVisible.Should().BeFalse();
                }
            }
            finally
            {
                _observe.Dispose();
                global::Avalonia.Application.Current!.Styles.Remove(_theme);
                foreach (var autosave in _autosaves) autosave.Dispose();
                Directory.Delete(_directory, recursive: true);
            }
        }
    }

    private sealed class NoPrinterService : IPlatformPrintService
    {
        public bool IsSupported => false;
        public Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrinterDiscoveryResult(PrinterDiscoveryStatus.NoPrinters, [], null));
        public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Comment controls do not submit print jobs.");
    }
}
