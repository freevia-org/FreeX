using System.Reflection;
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
        private MainWindow? _source;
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

        public MainWindow CreateSource()
        {
            _source = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                printService: new NoPrinterService(), suppressStartupRecoveryOffer: true,
                promptSaveChangesAsync: _ => { ClosePrompts++; return Task.FromResult(SaveChangesPrompt.DontSave); },
                createAutosaveSession: ports =>
                {
                    var session = new FreeWAutosaveSession(ports, _store, "live-" + Guid.NewGuid().ToString("N"));
                    AutosaveSessions.Add(session);
                    return session;
                }) { Width = 1200, Height = 900 };
            _source.Show();
            Pump();
            return _source;
        }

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
