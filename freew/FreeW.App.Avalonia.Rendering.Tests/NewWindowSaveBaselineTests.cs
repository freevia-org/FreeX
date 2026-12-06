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

public sealed class NewWindowSaveBaselineTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task ActualNewWindow_FirstSamePathWriteDetectsASiblingSaveButAllowsAnUnchangedSource(
        bool siblingSaved, bool dirtyAtClone) => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture();
        var source = fixture.CreateSource();
        var path = fixture.PathFor("shared.docx");
        DocxSnapshotCodec.Write(Document("original"), path);
        (await Files(source).OpenPathAsync(path, suppressRecentFiles: true)).Succeeded.Should().BeTrue();
        if (dirtyAtClone) source.Editor.InsertText("unsaved source suffix");
        var sourceContent = source.Editor.PlainText;
        Workflow(source).IsDirty.Should().Be(dirtyAtClone);

        var child = fixture.OpenNewWindow(source);
        child.Editor.Document.Should().NotBeSameAs(source.Editor.Document,
            "this repair preserves the existing clone model; shared live views remain a separate parity gap");
        child.Editor.PlainText.Should().Be(sourceContent);
        Workflow(child).CurrentPath.Should().Be(path);
        Workflow(child).IsDirty.Should().Be(dirtyAtClone);
        child.Title.Should().Contain("shared.docx").And.Contain(" : 2");
        child.Title.Contains('*').Should().Be(dirtyAtClone);
        fixture.ConflictMessages.Should().BeEmpty();

        if (siblingSaved)
        {
            source.Editor.SelectAll();
            source.Editor.InsertText("source window saved edit");
            // Same-path Save Copy uses the real SaveTargetAsync overwrite guard regardless of kind,
            // while avoiding persistence to the machine's recent-file store in this normal test.
            (await source.SaveCopyToPathAsync(path)).Should().BeTrue();
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path) + TimeSpan.FromMinutes(1));
        }
        var priorBytes = File.ReadAllBytes(path);
        var priorText = DocxReader.Read(path).PlainText;
        child.Editor.SelectAll();
        child.Editor.InsertText("child window edit");
        Workflow(child).IsDirty.Should().BeTrue();
        var saved = await child.SaveCopyToPathAsync(path);

        if (siblingSaved)
        {
            saved.Should().BeFalse("the actual New Window workflow must surface a conflict before its first stale write");
            fixture.ConflictMessages.Should().ContainSingle().Which.Should().Contain("shared.docx");
            File.ReadAllBytes(path).Should().Equal(priorBytes, "declining must retain the sibling's exact saved bytes");
            DocxReader.Read(path).PlainText.Should().Be(priorText).And.Contain("source window saved edit");
        }
        else
        {
            saved.Should().BeTrue("the baseline must not reject a legitimate first write to an unchanged file");
            fixture.ConflictMessages.Should().BeEmpty();
            DocxReader.Read(path).PlainText.Should().Contain("child window edit");
        }
        Workflow(child).CurrentPath.Should().Be(path);
        Workflow(child).IsDirty.Should().BeTrue("Save Copy preserves the document's dirty state");
        child.Title.Should().Contain("shared.docx").And.Contain(" : 2").And.Contain("*");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task ActualNewWindow_UntitledFirstWriteDoesNotInventAConflict() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture();
        var source = fixture.CreateSource();
        source.Editor.InsertText("untitled source");
        var child = fixture.OpenNewWindow(source);
        Workflow(child).CurrentPath.Should().BeNull();
        child.Editor.SelectAll();
        child.Editor.InsertText("untitled child edit");
        var path = fixture.PathFor("first-save.docx");
        (await child.SaveCopyToPathAsync(path)).Should().BeTrue();
        fixture.ConflictMessages.Should().BeEmpty();
        DocxReader.Read(path).PlainText.Should().Contain("untitled child edit");
        Workflow(child).CurrentPath.Should().BeNull();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task ActualNewWindow_InheritsTheAutosaveServiceWithoutReofferingStartupRecovery() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(seedRecovery: true);
        var source = fixture.CreateSource();
        source.Editor.InsertText("supplied current document");
        fixture.AutosaveSessions.Should().ContainSingle();
        fixture.AutosaveSessions[0].PlanRecoveries().Should().ContainSingle();
        var child = fixture.OpenNewWindow(source);
        fixture.AutosaveSessions.Should().HaveCount(2, "the real child must use the injected autosave service as well");
        fixture.AutosaveSessions[1].PlanRecoveries().Should().ContainSingle(
            "an available prior snapshot makes the no-offer control meaningful, independent of timer duration");
        fixture.UnexpectedDialogs.Should().BeEmpty("New Window supplies its document and must not repeat application startup recovery");
        child.Editor.PlainText.Should().Contain("supplied current document");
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

        private void Pump()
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
