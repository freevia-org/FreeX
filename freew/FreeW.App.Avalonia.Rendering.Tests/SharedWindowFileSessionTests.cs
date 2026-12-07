using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class SharedWindowFileSessionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task ActualNewWindow_SharesTheCanonicalDocumentAndHistoryWithDistinctSelections() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var source = fixture.CreateSource();
        source.Editor.InsertText("shared initial"); var child = fixture.OpenNewWindow(source);
        child.Editor.Document.Should().BeSameAs(source.Editor.Document);
        source.Editor.InsertText(" appended"); child.Editor.PlainText.Should().Be(source.Editor.PlainText);
        source.Editor.SelectedText.Should().BeEmpty(); child.Editor.SelectAll();
        child.Editor.SelectedText.Should().Contain("shared initial"); source.Editor.SelectedText.Should().BeEmpty();
        child.Editor.Undo(); source.Editor.PlainText.Should().Contain("shared initial").And.NotContain("appended");
        source.Editor.Redo(); child.Editor.PlainText.Should().Contain("appended");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task ActualSaveFromEitherWindowWritesTheLivePeerAndSharesItsTypedSavepoint() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var source = fixture.CreateSource();
        var path = fixture.PathFor("canonical.docx"); DocxSnapshotCodec.Write(Document("saved initial"), path);
        (await Files(source).OpenPathAsync(path, suppressRecentFiles: true)).Succeeded.Should().BeTrue();
        var child = fixture.OpenNewWindow(source); child.Editor.SelectAll(); child.Editor.InsertText("edited in peer");
        var save = (Task<bool>)typeof(MainWindow).GetMethod("SaveAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(source, null)!;
        (await save).Should().BeTrue(); DocxReader.Read(path).PlainText.Should().Contain("edited in peer");
        Workflow(source).IsDirty.Should().BeFalse(); Workflow(child).IsDirty.Should().BeFalse();
        child.Editor.Undo(); Workflow(source).IsDirty.Should().BeTrue(); Workflow(child).IsDirty.Should().BeTrue();
        child.Editor.Redo(); Workflow(source).IsDirty.Should().BeFalse(); Workflow(child).IsDirty.Should().BeFalse();
        fixture.ConflictMessages.Should().BeEmpty(); return true;
    }, CancellationToken.None);

    [Fact]
    public Task ClosingTheOriginalSharedWindowDoesNotPromptOrStopTheDocumentsOnlyAutosave() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var source = fixture.CreateSource(); source.Editor.InsertText("unsaved shared source");
        var child = fixture.OpenNewWindow(source); source.Close();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (source.IsVisible && DateTime.UtcNow < deadline) { fixture.Pump(); await Task.Delay(5); }
        source.IsVisible.Should().BeFalse(); fixture.ClosePrompts.Should().Be(0, "another top-level view still owns the live source");
        fixture.AutosaveSessions.Should().ContainSingle(); child.IsVisible.Should().BeTrue();
        child.Editor.InsertText(" after first close"); child.Editor.PlainText.Should().Contain("unsaved shared source").And.Contain("after first close");
        child.Editor.Undo(); child.Editor.PlainText.Should().Contain("unsaved shared source").And.NotContain("after first close");
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task HeaderFooterPromptEditSharesDirtyStateAndPeerSaveClosesWithoutAnotherPrompt(bool footer) => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var source = fixture.CreateSource();
        var path = fixture.PathFor("shared-story.docx"); DocxSnapshotCodec.Write(Document("saved body"), path);
        (await Files(source).OpenPathAsync(path, suppressRecentFiles: true)).Succeeded.Should().BeTrue();
        var child = fixture.OpenNewWindow(source);
        Workflow(source).IsDirty.Should().BeFalse(); Workflow(child).IsDirty.Should().BeFalse();

        const string text = "Edited shared page story";
        child.Editor.ApplyHeaderFooterText(footer, text); fixture.Pump();
        child.Editor.Document.Should().BeSameAs(source.Editor.Document);
        Workflow(source).IsDirty.Should().BeTrue(); Workflow(child).IsDirty.Should().BeTrue();
        var save = (Task<bool>)typeof(MainWindow).GetMethod("SaveAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(source, null)!;
        (await save).Should().BeTrue();
        var reopened = DocxReader.Read(path); var story = footer ? reopened.Footer : reopened.Header;
        story.Should().NotBeNull(); string.Join("", story!.Paragraphs.Select(paragraph => paragraph.PlainText)).Should().Be(text);
        Workflow(source).IsDirty.Should().BeFalse(); Workflow(child).IsDirty.Should().BeFalse();
        Workflow(source).CurrentPath.Should().Be(path); Workflow(child).CurrentPath.Should().Be(path);

        foreach (var window in new[] { child, source })
        {
            window.Close(); var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (window.IsVisible && DateTime.UtcNow < deadline) { fixture.Pump(); await Task.Delay(5); }
            window.IsVisible.Should().BeFalse();
        }
        fixture.ClosePrompts.Should().Be(0, "the peer save established the canonical story edit's saved state");
        fixture.ConflictMessages.Should().BeEmpty(); return true;
    }, CancellationToken.None);

    [Fact]
    public Task NewInOneWindowMovesOnlyThatViewToAnIndependentUntitledDocument() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var source = fixture.CreateSource(); source.Editor.InsertText("old canonical source");
        var child = fixture.OpenNewWindow(source);
        var create = (Task<bool>)typeof(MainWindow).GetMethod("NewDocumentAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(source, null)!;
        (await create).Should().BeTrue(); source.Editor.Document.Should().NotBeSameAs(child.Editor.Document);
        child.Editor.PlainText.Should().Contain("old canonical source"); source.Editor.PlainText.Should().NotContain("old canonical source");
        child.Editor.InsertText(" peer remains live"); source.Editor.PlainText.Should().NotContain("peer remains live");
        Workflow(source).CurrentPath.Should().BeNull(); Workflow(source).IsDirty.Should().BeFalse();
        fixture.ClosePrompts.Should().Be(0, "replacing one of two views does not discard the shared source");
        fixture.AutosaveSessions.Should().HaveCount(2, "two canonical documents each own one autosave after the view moves");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task StaleOpenPickerCannotReplaceTheNewOwnerOrPublishItsPath() => Session.Dispatch<bool>(async () =>
    {
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = new Fixture(); var source = fixture.CreateSource(_ => { entered.SetResult(); return answer.Task; });
        var path = fixture.PathFor("stale-open.docx"); DocxSnapshotCodec.Write(Document("stale candidate"), path);
        var open = (Task)typeof(MainWindow).GetMethod("OpenAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(source, null)!;
        await entered.Task;
        var create = (Task<bool>)typeof(MainWindow).GetMethod("NewDocumentAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(source, null)!;
        (await create).Should().BeTrue(); source.Editor.InsertText("owner B live source");
        var current = source.Editor.Document; answer.SetResult(path); await open;
        source.Editor.Document.Should().BeSameAs(current); source.Editor.PlainText.Should().Contain("owner B live source").And.NotContain("stale candidate");
        Workflow(source).CurrentPath.Should().BeNull(); Workflow(source).IsDirty.Should().BeTrue();
        Workflow(source).RecentEntries.Select(entry => entry.Path).Should().NotContain(path); return true;
    }, CancellationToken.None);

    [Fact]
    public Task FailedReadKeepsTheOriginalSharedOwnerHistoryAndFileIdentity() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var source = fixture.CreateSource(); source.Editor.InsertText("prior accepted source");
        var child = fixture.OpenNewWindow(source); var original = source.Editor.Document;
        var path = fixture.PathFor("invalid.docx"); File.WriteAllText(path, "not an OOXML package");
        var result = await Files(source).OpenPathAsync(path, suppressRecentFiles: true);
        result.Outcome.Should().Be(DocumentFileExecutionOutcome.Failed); source.Editor.Document.Should().BeSameAs(original);
        child.Editor.Document.Should().BeSameAs(original); fixture.ClosePrompts.Should().Be(0); fixture.AutosaveSessions.Should().ContainSingle();
        Workflow(source).CurrentPath.Should().BeNull(); Workflow(source).RecentEntries.Select(x => x.Path).Should().NotContain(path);
        child.Editor.Undo(); source.Editor.PlainText.Should().NotContain("prior accepted source");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task FailedNativeAttachmentRollsBackTheViewWithoutRetiringItsOriginalSharedMembership() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var source = fixture.CreateSource(); source.Editor.InsertText("retained accepted source");
        var child = fixture.OpenNewWindow(source); var original = source.Editor.Document;
        var owner = Field<OpenDocumentFileSession>(source, "_documentSession"); var snapshotId = owner.AutosaveSnapshotId;
        var path = fixture.PathFor("valid-candidate.docx"); DocxSnapshotCodec.Write(Document("candidate attachment"), path);
        var rejected = false;
        void FailCandidate()
        {
            if (!rejected && source.Editor.PlainText.Contains("candidate attachment", StringComparison.Ordinal))
            { rejected = true; throw new InvalidOperationException("synthetic native attachment callback failure"); }
        }
        source.Editor.DocumentLoaded += FailCandidate;
        try
        {
            var result = await Files(source).OpenPathAsync(path, suppressRecentFiles: true);
            rejected.Should().BeTrue(); result.Outcome.Should().Be(DocumentFileExecutionOutcome.Failed);
            source.Editor.Document.Should().BeSameAs(original); child.Editor.Document.Should().BeSameAs(original);
            Field<OpenDocumentFileSession>(source, "_documentSession").Should().BeSameAs(owner);
            owner.WindowCount.Should().Be(2); owner.Editing.AttachedViewCount.Should().Be(2); owner.IsDisposed.Should().BeFalse();
            owner.AutosaveSnapshotId.Should().Be(snapshotId); Workflow(source).CurrentPath.Should().BeNull();
            Workflow(source).RecentEntries.Select(x => x.Path).Should().NotContain(path);
            child.Editor.Undo(); source.Editor.PlainText.Should().NotContain("retained accepted source");
        }
        finally { source.Editor.DocumentLoaded -= FailCandidate; }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task SaveAsFromAPeerPublishesOnePathAndSavepointToBothWindowTitles() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var path = fixture.PathFor("shared-save.docx");
        var source = fixture.CreateSource(savePicker: _ => Task.FromResult<FreeWDocumentSavePickerResult?>(new(path)));
        source.Editor.InsertText("shared save contents"); var child = fixture.OpenNewWindow(source);
        var save = (Task<bool>)typeof(MainWindow).GetMethod("SaveAsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(child, null)!;
        (await save).Should().BeTrue(); DocxReader.Read(path).PlainText.Should().Contain("shared save contents");
        Workflow(source).CurrentPath.Should().Be(path); Workflow(child).CurrentPath.Should().Be(path);
        source.Title.Should().Contain("shared-save.docx").And.NotContain("*"); child.Title.Should().Contain("shared-save.docx").And.Contain(" : 2").And.NotContain("*");
        child.Editor.Undo(); source.Title.Should().Contain("*"); child.Title.Should().Contain("*");
        source.Editor.Redo(); source.Title.Should().NotContain("*"); child.Title.Should().NotContain("*");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task PreviewSaveAndNewWindowUseTheFixedTemplateWithoutReplacingTheVisibleRecord() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var source = fixture.CreateSource(); source.Editor.InsertText("Dear «Name».");
        var owner = Field<OpenDocumentFileSession>(source, "_documentSession"); var canonical = owner.Document;
        var merge = Field<FreeW.App.Avalonia.Ribbon.MailMergeEngine>(source, "_mailMerge");
        merge.LoadRecipientsCsv("Name\nRecipientOne\nRecipientTwo"); merge.TogglePreview();
        source.Editor.Document.Should().NotBeSameAs(canonical); source.Editor.PlainText.Should().Contain("RecipientOne");
        var path = fixture.PathFor("template-copy.docx"); (await source.SaveCopyToPathAsync(path)).Should().BeTrue();
        DocxReader.Read(path).PlainText.Should().Contain("«Name»").And.NotContain("RecipientOne");
        source.Editor.PlainText.Should().Contain("RecipientOne"); var child = fixture.OpenNewWindow(source);
        child.Editor.Document.Should().BeSameAs(canonical); child.Editor.PlainText.Should().Contain("«Name»");
        source.Editor.PlainText.Should().Contain("RecipientOne"); fixture.AutosaveSessions.Should().ContainSingle();
        merge.TogglePreview(); source.Editor.Document.Should().BeSameAs(canonical);
        child.Editor.Undo(); source.Editor.PlainText.Should().NotContain("«Name»");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task FinishedMergeCreatesANewDirtyOwnerAndRestoresTheOriginalTemplateView() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var source = fixture.CreateSource(); source.Editor.InsertText("Dear «Name».");
        var owner = Field<OpenDocumentFileSession>(source, "_documentSession"); var template = owner.Document;
        var merge = Field<FreeW.App.Avalonia.Ribbon.MailMergeEngine>(source, "_mailMerge");
        merge.LoadRecipientsCsv("Name\nRecipientOne\nRecipientTwo"); merge.TogglePreview();
        var output = merge.FinishMerge(); output.Should().NotBeNull();
        var generated = fixture.OtherWindow(source);
        generated.Editor.Document.Should().BeSameAs(output).And.NotBeSameAs(template);
        generated.Editor.PlainText.Should().Contain("RecipientOne").And.Contain("RecipientTwo");
        source.Editor.Document.Should().BeSameAs(template); source.Editor.PlainText.Should().Contain("«Name»").And.NotContain("RecipientOne");
        merge.Session.IsPreviewing.Should().BeFalse(); Workflow(generated).CurrentPath.Should().BeNull(); Workflow(generated).IsDirty.Should().BeTrue();
        Field<OpenDocumentFileSession>(generated, "_documentSession").Should().NotBeSameAs(owner);
        fixture.AutosaveSessions.Should().HaveCount(2, "the template and generated result are two independent canonical documents");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task ClosedOriginalWindowIsCollectibleWhileItsPeerReplaysAcceptedHistory() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var created = CreateOriginalAndRequestClose(fixture);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (IsVisible(created.Original) && DateTime.UtcNow < deadline) { fixture.Pump(); await Task.Delay(5); }
        IsVisible(created.Original).Should().BeFalse(); fixture.ForgetClosedWindow(created.Original);
        created.Peer.Activate(); created.Peer.Editor.Focus(); fixture.Pump(); await Task.Yield();
        for (var attempt = 0; attempt < 8 && created.Original.IsAlive; attempt++)
        { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); fixture.Pump(); await Task.Delay(5); }
        created.Original.IsAlive.Should().BeFalse("the live file owner/history/registration must retain data, not the original native window");
        created.Peer.Editor.PlainText.Should().Contain("accepted before closing");
        created.Peer.Editor.Undo(); created.Peer.Editor.PlainText.Should().NotContain("accepted before closing");
        created.Peer.Editor.Redo(); created.Peer.Editor.PlainText.Should().Contain("accepted before closing");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task CompletedSaveCannotPublishItsRetiredOwnersPathOrRecentsIntoAReplacementView() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var path = fixture.PathFor("retired-save.docx");
        var source = fixture.CreateSource(savePicker: _ => Task.FromResult<FreeWDocumentSavePickerResult?>(new(path)));
        source.Editor.InsertText("actual saved source");
        var acceptedOwner = Field<OpenDocumentFileSession>(source, "_documentSession");
        var membership = Field<OpenDocumentFileWindow>(source, "_documentWindow");
        var replacement = Document("replacement source stays dirty untitled"); var replaced = false;
        using var observe = membership.ObserveState(state =>
        {
            if (replaced || state.Path != path || state.IsDirty) return;
            replaced = true;
            source.Editor.LoadDocument(replacement); // real native unscoped-load route during accepted write publication
        });
        var save = (Task<bool>)typeof(MainWindow).GetMethod("SaveAsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(source, null)!;
        (await save).Should().BeTrue("the original disk write actually succeeded before its view retired");
        replaced.Should().BeTrue(); DocxReader.Read(path).PlainText.Should().Contain("actual saved source").And.NotContain("replacement source");
        source.Editor.Document.Should().BeSameAs(replacement);
        Field<OpenDocumentFileSession>(source, "_documentSession").Should().NotBeSameAs(acceptedOwner);
        Workflow(source).CurrentPath.Should().BeNull(); Workflow(source).IsDirty.Should().BeTrue();
        Workflow(source).RecentEntries.Select(entry => entry.Path).Should().NotContain(path,
            "a successful retired invocation cannot publish into another source's native file workflow");
        return true;
    }, CancellationToken.None);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Original, MainWindow Peer) CreateOriginalAndRequestClose(Fixture fixture)
    {
        var source = fixture.CreateSource(); source.Editor.InsertText("accepted before closing");
        var peer = fixture.OpenNewWindow(source); var weak = new WeakReference(source); source.Close();
        return (weak, peer);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsVisible(WeakReference reference) => reference.Target is MainWindow { IsVisible: true };

    private static TextDocument Document(string text)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph(text));
        return document;
    }

    private static T Field<T>(MainWindow window, string name) => (T)typeof(MainWindow)
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    private static FileCommandWorkflow Workflow(MainWindow window) =>
        Field<SisterAvaloniaFileCommandWorkflow>(window, "_fileWorkflow").Workflow;
    private static FreeWDocumentFileWorkflow Files(MainWindow window) => Field<FreeWDocumentFileWorkflow>(window, "_documentFileWorkflow");

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "freew-new-window-" + Guid.NewGuid().ToString("N"));
        private readonly FluentTheme _theme = new();
        private readonly IDisposable _observeWindows;
        private readonly List<MainWindow> _windows = [];
        private readonly AutosaveSnapshotStore _store;
        public List<string> ConflictMessages { get; } = [];
        public int ClosePrompts { get; private set; }
        public List<string> UnexpectedDialogs { get; } = [];
        public List<FreeWAutosaveSession> AutosaveSessions { get; } = [];

        public Fixture(bool seedRecovery = false)
        {
            Directory.CreateDirectory(_directory);
            global::Avalonia.Application.Current!.Styles.Add(_theme);
            _store = new AutosaveSnapshotStore(PathFor("recovery"));
            Directory.CreateDirectory(PathFor("recovery"));
            if (seedRecovery)
            {
                const string id = "prior-synthetic-session";
                DocxSnapshotCodec.Write(Document("earlier synthetic recovery"), _store.GetSnapshotPath(id));
                File.WriteAllText(_store.GetSidecarPath(id), AutosaveSnapshotStore.SerializeSidecar(new AutosaveSidecar
                { SnapshotId = id, DisplayName = "Earlier synthetic document", TimestampUtc = DateTime.UtcNow.ToString("O") }));
                _store.EnumerateCandidates().Should().ContainSingle();
            }
            _observeWindows = Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
            {
                if (window is MainWindow main)
                { _windows.Add(main); return; }
                // Observe the actual modal surface, then decline through its real button provider.
                Dispatcher.UIThread.Post(() => DeclineDialog(window), DispatcherPriority.Background);
            });
        }

        public string PathFor(string name) => System.IO.Path.Combine(_directory, name);

        public MainWindow CreateSource(Func<FreeWDocumentOpenPickerRequest, Task<string?>>? picker = null,
            Func<FreeWDocumentSavePickerRequest, Task<FreeWDocumentSavePickerResult?>>? savePicker = null)
        {
            var source = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                printService: new NoPrinterService(), suppressStartupRecoveryOffer: true,
                pickDocumentOpenPathAsync: picker,
                pickDocumentSaveTargetAsync: savePicker,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(PathFor("recent.json")),
                promptSaveChangesAsync: _ => { ClosePrompts++; return Task.FromResult(SaveChangesPrompt.DontSave); },
                createAutosaveSession: ports =>
                {
                    var session = new FreeWAutosaveSession(ports, _store, "live-" + Guid.NewGuid().ToString("N"));
                    AutosaveSessions.Add(session);
                    return session;
                }) { Width = 1200, Height = 900 };
            source.Show();
            Pump();
            return source;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void ForgetClosedWindow(WeakReference reference)
        {
            if (reference.Target is MainWindow source && !source.IsVisible) _windows.Remove(source);
        }

        public MainWindow OtherWindow(MainWindow source) => _windows.Single(window => !ReferenceEquals(window, source));

        public MainWindow OpenNewWindow(MainWindow source)
        {
            _windows.Should().ContainSingle();
            typeof(MainWindow).GetMethod("OpenNewWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(source, null);
            Pump();
            _windows.Should().HaveCount(2, "the actual production New Window path must create the sibling");
            var child = _windows.Single(window => !ReferenceEquals(window, source));
            child.IsVisible.Should().BeTrue();
            return child;
        }

        private void DeclineDialog(Window window)
        {
            if (!window.IsVisible) return;
            if (window is AvaloniaSaveChangesDialog)
            {
                InvokeNegativeButton(window);
                return;
            }
            if (window is not AvaloniaUserMessageDialog dialog)
            {
                UnexpectedDialogs.Add(window.GetType().Name);
                window.Close();
                return;
            }
            var text = string.Join("\n", dialog.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text));
            if (dialog.MessageButtons == UserMessageButtons.YesNo
                && dialog.MessageIcon == UserMessageIcon.Warning
                && text.Contains("changed by another program", StringComparison.Ordinal))
                ConflictMessages.Add(text);
            else if (dialog.MessageButtons != UserMessageButtons.YesNoCancel)
            {
                UnexpectedDialogs.Add(text);
                dialog.Close(UserMessageResult.Cancel);
                return;
            }
            InvokeNegativeButton(dialog);
        }

        private static void InvokeNegativeButton(Window dialog)
        {
            var no = ((Control)dialog.Content!).GetVisualDescendants().OfType<Button>()
                .Single(button => !button.IsDefault && !button.IsCancel);
            var provider = ControlAutomationPeer.CreatePeerForElement(no).GetProvider<IInvokeProvider>();
            provider.Should().NotBeNull();
            provider!.Invoke();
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
                    if (!window.IsVisible) continue;
                    foreach (var owned in window.OwnedWindows.ToArray()) owned.Close();
                    var closed = false;
                    window.Closed += (_, _) => closed = true;
                    window.Close();
                    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                    while (!closed && DateTime.UtcNow < deadline)
                    { Pump(); await Task.Delay(5); }
                    closed.Should().BeTrue("the actual close/save gate must finish before deleting owned scratch");
                }
            }
            finally
            {
                _observeWindows.Dispose();
                global::Avalonia.Application.Current!.Styles.Remove(_theme);
                foreach (var session in AutosaveSessions) session.Dispose();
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
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("No print submission in save controls.");
    }
}
