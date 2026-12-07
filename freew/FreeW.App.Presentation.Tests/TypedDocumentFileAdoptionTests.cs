using Free.Shared.AppServices;
using Free.Shared.IO;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests;

public sealed class TypedDocumentFileAdoptionTests : IDisposable
{
    private readonly TestTemporaryDirectory _temporary = new(nameof(TypedDocumentFileAdoptionTests));
    public void Dispose() => _temporary.Dispose();
    private string PathFor(string name) => Path.Combine(_temporary.Path, name);
    private static TextDocument Document(string text) { var d = TextDocument.CreateEmpty(); d.Blocks.Clear(); d.Blocks.Add(new Paragraph(text)); return d; }
    private FileCommandWorkflow Lifecycle() => new(maxRecentEntries: () => 10, onChanged: () => { },
        promptSaveChanges: _ => SaveChangesPrompt.DontSave, save: () => true,
        loadRecentFilesStore: () => RecentFilesStore.Load(PathFor("recent.json")));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenReceivesExactTypedOriginAndPublishesOnlyAfterAcceptedAdoption(bool accept)
    {
        var lifecycle = Lifecycle(); var prior = PathFor("prior.docx"); lifecycle.MarkSavedWithPath(prior, suppressRecentFiles: true);
        var d = Document("new source"); var path = PathFor("opened.docx"); var adapter = new DocxFileAdapter();
        var origin = new DocumentOpenResult(d, path, false, adapter, adapter.Formats[0], DateTime.UtcNow, true);
        DocumentOpenResult? observed = null; var legacyLoads = 0; var names = new List<string?>();
        var workflow = new FreeWDocumentFileWorkflow(lifecycle, new(), new(() => Document("prior"),
            (_, _) => { legacyLoads++; return ValueTask.CompletedTask; }, SetCurrentFileName: names.Add)
        { TryLoadOpenedDocumentAsync = (value, _) => { observed = value; return ValueTask.FromResult(accept); } });
        var result = await workflow.ApplyOpenResultAsync(origin);
        observed.Should().BeSameAs(origin); observed!.Document.Should().BeSameAs(d);
        observed.SourceLastWriteTimeUtc.Should().Be(origin.SourceLastWriteTimeUtc); observed.IsFileSystemReadOnly.Should().BeTrue();
        legacyLoads.Should().Be(0); result.Outcome.Should().Be(accept ? DocumentFileExecutionOutcome.Succeeded : DocumentFileExecutionOutcome.Canceled);
        lifecycle.CurrentPath.Should().Be(accept ? path : prior);
        names.Should().HaveCount(accept ? 1 : 0);
        if (accept) lifecycle.RecentEntries.Select(x => x.Path).Should().Contain(path);
        else lifecycle.RecentEntries.Select(x => x.Path).Should().NotContain(path);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SnapshotKeepsOriginalTargetAndDeclinePreservesPriorLifecycle(bool accept)
    {
        var lifecycle = Lifecycle(); var prior = PathFor("prior.docx"); lifecycle.MarkSavedWithPath(prior, suppressRecentFiles: true);
        var original = PathFor("original.docx"); var snapshot = PathFor("snapshot.docx");
        DocxSnapshotCodec.Write(Document("snapshot contents"), snapshot); DocxSnapshotCodec.Write(Document("original contents"), original);
        DocumentSnapshotOpenResult? observed = null; var legacyLoads = 0;
        var workflow = new FreeWDocumentFileWorkflow(lifecycle, new(), new(() => Document("prior"),
            (_, _) => { legacyLoads++; return ValueTask.CompletedTask; })
        { TryLoadSnapshotDocumentAsync = (value, _) => { observed = value; return ValueTask.FromResult(accept); } });
        var result = await workflow.OpenSnapshotAsync(snapshot, original);
        observed.Should().NotBeNull(); observed!.TargetPath.Should().Be(original); observed.Document.PlainText.Should().Contain("snapshot contents");
        legacyLoads.Should().Be(0); result.Outcome.Should().Be(accept ? DocumentFileExecutionOutcome.Succeeded : DocumentFileExecutionOutcome.Canceled);
        lifecycle.CurrentPath.Should().Be(accept ? original : prior); lifecycle.IsDirty.Should().Be(accept);
        workflow.CurrentFileSourceLastWriteTimeUtcForTests.Should().Be(accept ? File.GetLastWriteTimeUtc(original) : null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImportCarriesItsAdapterAndDoesNotMakeADeclinedCandidateDirty(bool accept)
    {
        var lifecycle = Lifecycle(); var prior = PathFor("prior.docx"); lifecycle.MarkSavedWithPath(prior, suppressRecentFiles: true);
        var d = Document("imported contents"); var adapter = new ImportAdapter(d); var path = PathFor("import.pdf"); File.WriteAllText(path, "synthetic adapter payload");
        DocumentImportResult? observed = null; var legacyLoads = 0;
        var workflow = new FreeWDocumentFileWorkflow(lifecycle, new(pdfImportAdapters: [adapter]), new(() => Document("prior"),
            (_, _) => { legacyLoads++; return ValueTask.CompletedTask; })
        { TryLoadImportedDocumentAsync = (value, _) => { observed = value; return ValueTask.FromResult(accept); } });
        var result = await workflow.ImportPdfTextPathAsync(path);
        observed.Should().NotBeNull(); observed!.Document.Should().BeSameAs(d); observed.Adapter.Should().BeSameAs(adapter);
        legacyLoads.Should().Be(0); result.Outcome.Should().Be(accept ? DocumentFileExecutionOutcome.Succeeded : DocumentFileExecutionOutcome.Canceled);
        lifecycle.CurrentPath.Should().Be(accept ? null : prior); lifecycle.IsDirty.Should().Be(accept);
    }

    [Fact]
    public async Task NativeAdoptionFailureDoesNotPublishPathRecentsOrFileName()
    {
        var lifecycle = Lifecycle(); var prior = PathFor("prior.docx"); lifecycle.MarkSavedWithPath(prior, suppressRecentFiles: true); var names = new List<string?>();
        var workflow = new FreeWDocumentFileWorkflow(lifecycle, new(), new(() => Document("prior"),
            (_, _) => ValueTask.CompletedTask, SetCurrentFileName: names.Add)
        { TryLoadOpenedDocumentAsync = (_, _) => throw new InvalidOperationException("native attachment failed") });
        var adapter = new DocxFileAdapter(); var path = PathFor("candidate.docx");
        var result = await workflow.ApplyOpenResultAsync(new(Document("candidate"), path, false, adapter, adapter.Formats[0]));
        result.Outcome.Should().Be(DocumentFileExecutionOutcome.Failed); lifecycle.CurrentPath.Should().Be(prior);
        names.Should().BeEmpty(); lifecycle.RecentEntries.Select(x => x.Path).Should().NotContain(path);
    }

    [Fact]
    public async Task DirectOpenReadReentryCannotReplaceAnotherCanonicalOwnerOrPublishItsStalePath()
    {
        using var first = new OpenDocumentFileSession(new(Document("first")), new(), autosave: new(ports =>
            new FreeWAutosaveSession(ports, new AutosaveSnapshotStore(PathFor("first-recovery")))));
        using var second = new OpenDocumentFileSession(new(Document("second")), new(), autosave: new(ports =>
            new FreeWAutosaveSession(ports, new AutosaveSnapshotStore(PathFor("second-recovery")))));
        var firstWindow = first.AttachWindow(); var secondWindow = second.AttachWindow(); var current = first;
        var lifecycle = Lifecycle(); var prior = PathFor("prior.docx"); lifecycle.MarkSavedWithPath(prior, suppressRecentFiles: true);
        var adapter = new ReentrantTextAdapter(() => current = second); var candidate = PathFor("candidate.txt"); File.WriteAllText(candidate, "candidate source");
        var adopted = 0;
        var workflow = new FreeWDocumentFileWorkflow(lifecycle, new([adapter]), new(() => current.Document,
            (_, _) => throw new InvalidOperationException("typed port required"))
        {
            CaptureLoadCurrentness = () => { var captured = current; return () => ReferenceEquals(current, captured) && firstWindow.IsCurrent; },
            TryLoadOpenedDocumentAsync = (_, _) => { adopted++; return ValueTask.FromResult(true); }
        });
        var result = await workflow.OpenPathAsync(candidate);
        result.Outcome.Should().Be(DocumentFileExecutionOutcome.Canceled); adopted.Should().Be(0);
        current.Should().BeSameAs(second); secondWindow.IsCurrent.Should().BeTrue(); second.Document.PlainText.Should().Contain("second");
        lifecycle.CurrentPath.Should().Be(prior); lifecycle.RecentEntries.Select(x => x.Path).Should().NotContain(candidate);
    }

    [Fact]
    public void LiveViewNumberReservationDoesNotSerializeTheDocument()
    {
        var planner = new FreeWDocumentWindowPlanner(); planner.ReserveNextViewNumber().Should().Be(2);
        planner.ReserveNextViewNumber().Should().Be(3);
        planner.CreateNext(Document("legacy snapshot"), null, false).WindowNumber.Should().Be(4);
    }

    private sealed class ReentrantTextAdapter(Action onRead) : IDocumentFileAdapter
    {
        private readonly PlainTextFileAdapter _inner = new();
        public string Extension => _inner.Extension;
        public string FormatName => _inner.FormatName;
        public IReadOnlyList<FileFormatDescriptor> Formats => _inner.Formats;
        public TextDocument Load(Stream stream) { var document = _inner.Load(stream); onRead(); return document; }
        public void Save(TextDocument document, Stream stream) => _inner.Save(document, stream);
    }

    private sealed class ImportAdapter(TextDocument document) : IDocumentFileAdapter
    {
        public string Extension => ".pdf";
        public string FormatName => "Synthetic import adapter";
        public IReadOnlyList<FileFormatDescriptor> Formats { get; } = [new(".pdf", "Synthetic import adapter", CanOpen: true, CanSave: false)];
        public TextDocument Load(Stream stream) => document;
        public void Save(TextDocument source, Stream stream) => throw new NotSupportedException();
    }
}
