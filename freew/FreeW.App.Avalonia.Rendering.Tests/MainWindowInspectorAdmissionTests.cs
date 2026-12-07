using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class MainWindowInspectorAdmissionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("accept")]
    [InlineData("cancel")]
    [InlineData("replace")]
    [InlineData("peer-payload")]
    [InlineData("peer-protection")]
    [InlineData("retire")]
    public Task ActualModalAcceptanceStaysWithTheInspectedReportAndOwner(string scenario) => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture();
        var window = fixture.CreateWindow();
        await fixture.Open(window, "source-a.docx", "Inspected title");
        var peer = fixture.OpenPeer(window);
        var source = window.Editor.Document;
        var owner = Owner(window).Editing;
        var initial = Snapshot(source);
        var initialState = owner.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>();
        var peerRefreshes = 0;
        peer.Editor.DocumentChanged += () => peerRefreshes++;
        using var observation = owner.ObserveCommittedTransitions(transitions.Add, _ => { });

        var operation = (Task)typeof(MainWindow).GetMethod("InspectDocumentAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, null)!;
        fixture.Pump();
        var dialog = window.OwnedWindows.OfType<DocumentInspectorDialog>().Should().ContainSingle().Which;
        dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(window);
        operation.IsCompleted.Should().BeFalse("the actual production dialog must still be awaiting the user's decision");
        Field<CheckBox>(dialog, "_properties").IsEnabled.Should().BeTrue();
        foreach (var name in new[] { "_comments", "_revisions", "_bookmarks" }) Field<CheckBox>(dialog, name).IsChecked = false;
        Field<CheckBox>(dialog, "_properties").IsChecked = true;

        if (scenario == "replace")
        {
            await fixture.Open(window, "source-b.docx", "Replacement must survive");
            window.Editor.Document.Should().NotBeSameAs(source);
            Workflow(window).IsDirty.Should().BeFalse();
        }
        else if (scenario == "peer-payload")
        {
            var report = DocumentInspector.Inspect(source);
            peer.Editor.ApplyDocumentProperties(new("Peer replacement title", null, null, null, null, null, null, null, null));
            source.Properties.Title.Should().Be("Peer replacement title");
            DocumentInspector.Inspect(source).Should().Be(report, "equal report counts must not conceal a different inspected payload");
            owner.GetCommittedState().Identity.Should().NotBe(initialState.Identity);
        }
        else if (scenario == "peer-protection")
        {
            peer.Editor.SetProtection(new ProtectionSettings(ProtectionMode.ReadOnly));
            source.Protection.Mode.Should().Be(ProtectionMode.ReadOnly);
            owner.GetCommittedState().Identity.Should().NotBe(initialState.Identity);
        }
        else if (scenario == "retire") window.Editor.Dispose();

        var acceptedSource = Snapshot(source);
        var current = window.Editor.Document;
        var currentSnapshot = Snapshot(current);
        var acceptedState = owner.GetCommittedState();
        var acceptedReceipts = transitions.Count;
        var acceptedPeerRefreshes = peerRefreshes;
        var acceptedDirty = Workflow(peer).IsDirty;
        var status = Field<TextBlock>(window, "_status").Text;
        var button = dialog.GetLogicalDescendants().OfType<Button>().Single(item => scenario == "cancel" ? item.IsCancel : item.IsDefault);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await operation;
        fixture.Pump();

        if (scenario == "accept")
        {
            source.Properties.Title.Should().BeNull();
            source.Comments.Should().ContainKey(7);
            ((Paragraph)source.Blocks[0]).BookmarkName.Should().Be("InspectedBookmark");
            transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.ExternalMutation);
            owner.GetCommittedState().Identity.Should().NotBe(initialState.Identity);
            peerRefreshes.Should().Be(1);
            Workflow(window).IsDirty.Should().BeTrue(); Workflow(peer).IsDirty.Should().BeTrue();
            window.Editor.CanUndo.Should().BeFalse(); peer.Editor.CanUndo.Should().BeFalse();
        }
        else
        {
            Snapshot(source).Should().Be(acceptedSource, "a stale or cancelled Inspector decision cannot remove data on its original source");
            Snapshot(current).Should().Be(currentSnapshot, "an old report cannot remove replacement-document data");
            owner.GetCommittedState().Should().Be(acceptedState);
            transitions.Should().HaveCount(acceptedReceipts);
            peerRefreshes.Should().Be(acceptedPeerRefreshes);
            Workflow(peer).IsDirty.Should().Be(acceptedDirty);
            Field<TextBlock>(window, "_status").Text.Should().Be(status, "refusal/cancellation must not announce selected-data removal");
            if (scenario is "cancel" or "replace" or "retire") acceptedSource.Should().Be(initial);
            if (scenario == "replace") Workflow(window).IsDirty.Should().BeFalse();
        }
        return true;
    }, CancellationToken.None);

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        document.Properties.Title, document.Properties.Author, document.Properties.Subject,
        document.Properties.Keywords, PropertyComments = document.Properties.Comments, document.Properties.Category,
        document.Properties.ContentStatus, document.Properties.Language, document.Properties.Version,
        document.Protection, document.MarkedAsFinal,
        Paragraphs = document.Blocks.Cast<Paragraph>().Select(paragraph => new
        {
            paragraph.StyleId, Bookmarks = paragraph.BookmarkNames.ToArray(),
            Runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting, run.CommentId, run.Revision, run.RevisionAuthor, run.RevisionDateXml }).ToArray()
        }).ToArray(),
        Comments = document.Comments.OrderBy(pair => pair.Key).Select(pair => new
        {
            pair.Key, pair.Value.Author, pair.Value.Initials, pair.Value.DateXml, pair.Value.Resolved,
            Text = pair.Value.Content.Select(paragraph => paragraph.PlainText).ToArray()
        }).ToArray()
    });

    private static T Field<T>(object target, string name) => (T)target.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static OpenDocumentFileSession Owner(MainWindow window) => Field<OpenDocumentFileSession>(window, "_documentSession");
    private static FileCommandWorkflow Workflow(MainWindow window) => Field<SisterAvaloniaFileCommandWorkflow>(window, "_fileWorkflow").Workflow;
    private static FreeWDocumentFileWorkflow Files(MainWindow window) => Field<FreeWDocumentFileWorkflow>(window, "_documentFileWorkflow");

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "freew-inspector-" + Guid.NewGuid().ToString("N"));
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
                    var session = new FreeWAutosaveSession(ports, _store, "inspector-" + Guid.NewGuid().ToString("N"));
                    _autosaves.Add(session); return session;
                }) { Width = 1200, Height = 900 };
            window.Show(); Pump(); return window;
        }

        public async Task Open(MainWindow window, string name, string title)
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var paragraph = new Paragraph("Inspector source payload") { BookmarkName = "InspectedBookmark" };
            paragraph.Runs[0].CommentId = 7; document.Blocks.Add(paragraph);
            document.Comments[7] = new Comment(7, "Anchored inspector annotation", "SyntheticReviewer", "SR");
            document.Properties.Title = title;
            var path = Path.Combine(_directory, name); DocxSnapshotCodec.Write(document, path);
            (await Files(window).OpenPathAsync(path, suppressRecentFiles: true)).Succeeded.Should().BeTrue();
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
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Inspector controls do not submit print jobs.");
    }
}
