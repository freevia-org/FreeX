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
        DocxSnapshotCodec.Write(d, path); // Recents intentionally prune missing paths; this is a real opened source.
        DocxReader.Read(path).PlainText.Should().Contain("new source");
        var origin = new DocumentOpenResult(d, path, false, adapter, adapter.Formats[0], DateTime.UtcNow, true);
        DocumentOpenResult? observed = null; var legacyLoads = 0; var names = new List<string?>();
        var workflow = new FreeWDocumentFileWorkflow(lifecycle, new(), new(() => Document("prior"),
            (_, _) => { legacyLoads++; return ValueTask.CompletedTask; }, SetCurrentFileName: names.Add)
        { TryLoadOpenedDocumentAsync = (value, _) => { observed = value; return ValueTask.FromResult(accept ? DocumentNativeLoadReceipt.Accept(() => true) : DocumentNativeLoadReceipt.Declined); } });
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
        { TryLoadSnapshotDocumentAsync = (value, _) => { observed = value; return ValueTask.FromResult(accept ? DocumentNativeLoadReceipt.Accept(() => true) : DocumentNativeLoadReceipt.Declined); } });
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
        { TryLoadImportedDocumentAsync = (value, _) => { observed = value; return ValueTask.FromResult(accept ? DocumentNativeLoadReceipt.Accept(() => true) : DocumentNativeLoadReceipt.Declined); } });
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
            TryLoadOpenedDocumentAsync = (_, _) => { adopted++; return ValueTask.FromResult(DocumentNativeLoadReceipt.Accept(() => true)); }
        });
        var result = await workflow.OpenPathAsync(candidate);
        result.Outcome.Should().Be(DocumentFileExecutionOutcome.Canceled); adopted.Should().Be(0);
        current.Should().BeSameAs(second); secondWindow.IsCurrent.Should().BeTrue(); second.Document.PlainText.Should().Contain("second");
        lifecycle.CurrentPath.Should().Be(prior); lifecycle.RecentEntries.Select(x => x.Path).Should().NotContain(candidate);
    }

    [Fact]
    public async Task AcceptedOpenCannotPublishAfterItsFilenameCallbackReplacesTheCanonicalOwner()
    {
        var owners = new List<OpenDocumentFileSession>();
        OpenDocumentFileSession Own(TextDocument document)
        {
            var owner = new OpenDocumentFileSession(new(document), new(), autosave: new(ports =>
                new FreeWAutosaveSession(ports, new AutosaveSnapshotStore(PathFor("recovery-" + owners.Count)))));
            owners.Add(owner); return owner;
        }
        try
        {
            var current = Own(Document("prior source")); var membership = current.AttachWindow();
            var replacement = Own(Document("replacement owner")); var replacementMembership = replacement.AttachWindow();
            var lifecycle = Lifecycle(); var replacementPath = PathFor("replacement.docx");
            var candidatePath = PathFor("opened-candidate.docx"); var candidate = Document("accepted opened source");
            candidate.UpdateFieldsOnOpen = true; DocxSnapshotCodec.Write(candidate, candidatePath);
            OpenDocumentFileSession? admitted = null; var filenameCallbacks = 0; var fieldCallbacks = 0;
            var workflow = new FreeWDocumentFileWorkflow(lifecycle, new(), new(() => current.Document,
                (_, _) => throw new InvalidOperationException("typed native adoption is required"),
                SetCurrentFileName: _ =>
                {
                    filenameCallbacks++; current = replacement; membership = replacementMembership;
                    lifecycle.MarkDirtyWithPath(replacementPath); // real host chrome mirror for its newly admitted source
                }, UpdateFieldsAsync: _ => { fieldCallbacks++; return ValueTask.CompletedTask; })
            {
                CaptureLoadCurrentness = () =>
                {
                    var captured = current; var window = membership;
                    return () => ReferenceEquals(current, captured) && ReferenceEquals(membership, window) && window.IsCurrent;
                },
                TryLoadOpenedDocumentAsync = (result, _) =>
                {
                    result.Document.UpdateFieldsOnOpen.Should().BeTrue();
                    admitted = Own(result.Document); current = admitted; membership = admitted.AttachWindow();
                    var accepted = admitted; var acceptedWindow = membership;
                    return ValueTask.FromResult(DocumentNativeLoadReceipt.Accept(() =>
                        ReferenceEquals(current, accepted) && ReferenceEquals(membership, acceptedWindow) && acceptedWindow.IsCurrent));
                }
            });
            var result = await workflow.OpenPathAsync(candidatePath);
            result.Outcome.Should().Be(DocumentFileExecutionOutcome.Succeeded,
                "successful native adoption remains a fact even when a later callback replaces its view");
            admitted.Should().NotBeNull(); admitted!.Document.PlainText.Should().Contain("accepted opened source");
            filenameCallbacks.Should().Be(1); current.Should().BeSameAs(replacement);
            lifecycle.CurrentPath.Should().Be(replacementPath); lifecycle.IsDirty.Should().BeTrue();
            fieldCallbacks.Should().Be(0, "field preparation cannot target a source that retired in the filename callback");
            lifecycle.RecentEntries.Select(entry => entry.Path).Should().NotContain(candidatePath);
        }
        finally { foreach (var owner in owners) owner.Dispose(); }
    }

    [Fact]
    public async Task DelayedAcceptedAdoptionCannotPublishToAnotherOwnerOfTheSameDocumentObject()
    {
        var owners = new List<OpenDocumentFileSession>();
        OpenDocumentFileSession Own(TextDocument document)
        {
            var owner = new OpenDocumentFileSession(new(document), new(), autosave: new(ports =>
                new FreeWAutosaveSession(ports, new AutosaveSnapshotStore(PathFor("same-document-recovery-" + owners.Count)))));
            owners.Add(owner); return owner;
        }
        try
        {
            var current = Own(Document("prior source")); var membership = current.AttachWindow();
            var lifecycle = Lifecycle(); var replacementPath = PathFor("recycled-owner.docx");
            var path = PathFor("delayed-open.docx"); DocxSnapshotCodec.Write(Document("same canonical payload"), path);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            OpenDocumentFileSession? admitted = null; var names = new List<string?>();
            var workflow = new FreeWDocumentFileWorkflow(lifecycle, new(), new(() => current.Document,
                (_, _) => throw new InvalidOperationException("typed native adoption is required"), SetCurrentFileName: names.Add)
            {
                CaptureLoadCurrentness = () =>
                {
                    var captured = current; var window = membership;
                    return () => ReferenceEquals(current, captured) && ReferenceEquals(membership, window) && window.IsCurrent;
                },
                TryLoadOpenedDocumentAsync = async (result, _) =>
                {
                    admitted = Own(result.Document); current = admitted; membership = admitted.AttachWindow();
                    var accepted = admitted; var acceptedWindow = membership;
                    var receipt = DocumentNativeLoadReceipt.Accept(() =>
                        ReferenceEquals(current, accepted) && ReferenceEquals(membership, acceptedWindow) && acceptedWindow.IsCurrent);
                    entered.SetResult(); await release.Task;
                    return receipt; // exact accepted-owner witness predates the delayed completion
                }
            });
            var pending = workflow.OpenPathAsync(path); await entered.Task;
            admitted.Should().NotBeNull(); var sameDocument = admitted!.Document; var acceptedId = admitted.Editing.Id;
            admitted.Dispose(); current = Own(sameDocument); membership = current.AttachWindow();
            current.Document.Should().BeSameAs(sameDocument); current.Editing.Id.Should().NotBe(acceptedId);
            lifecycle.MarkDirtyWithPath(replacementPath); release.SetResult(); var result = await pending;
            result.Outcome.Should().Be(DocumentFileExecutionOutcome.Succeeded,
                "the accepted native operation is real even when delivery arrives after its owner retired");
            lifecycle.CurrentPath.Should().Be(replacementPath); lifecycle.IsDirty.Should().BeTrue(); names.Should().BeEmpty();
            lifecycle.RecentEntries.Select(entry => entry.Path).Should().NotContain(path);
        }
        finally { foreach (var owner in owners) owner.Dispose(); }
    }

    [Theory]
    [InlineData("open-path")]
    [InlineData("open-result")]
    [InlineData("snapshot")]
    [InlineData("import")]
    public async Task EachTypedLoadChecksItsAcceptedWitnessAfterTheFilenameCallback(string operation)
    {
        var lifecycle = Lifecycle(); var replacementPath = PathFor("current-owner.docx");
        var document = Document("accepted native payload"); var source = PathFor("load.docx");
        DocxSnapshotCodec.Write(document, source); var import = PathFor("load.pdf"); File.WriteAllText(import, "adapter input");
        var current = true; var adopted = 0; var filenameCallbacks = 0;
        DocumentNativeLoadReceipt Accept()
        {
            adopted++;
            return DocumentNativeLoadReceipt.Accept(() => current);
        }
        var workflow = new FreeWDocumentFileWorkflow(lifecycle, new(pdfImportAdapters: [new ImportAdapter(document)]),
            new(() => document, (_, _) => throw new InvalidOperationException("typed native adoption is required"),
                SetCurrentFileName: _ =>
                {
                    filenameCallbacks++; current = false; lifecycle.MarkDirtyWithPath(replacementPath);
                })
            {
                TryLoadOpenedDocumentAsync = (_, _) => ValueTask.FromResult(Accept()),
                TryLoadSnapshotDocumentAsync = (_, _) => ValueTask.FromResult(Accept()),
                TryLoadImportedDocumentAsync = (_, _) => ValueTask.FromResult(Accept())
            });
        var adapter = new DocxFileAdapter();
        var outcome = operation switch
        {
            "open-path" => (await workflow.OpenPathAsync(source)).Outcome,
            "open-result" => (await workflow.ApplyOpenResultAsync(new(document, source, false,
                adapter, adapter.Formats[0]))).Outcome,
            "snapshot" => (await workflow.OpenSnapshotAsync(source, source)).Outcome,
            "import" => (await workflow.ImportPdfTextPathAsync(import)).Outcome,
            _ => throw new InvalidOperationException()
        };
        outcome.Should().Be(DocumentFileExecutionOutcome.Succeeded); adopted.Should().Be(1); filenameCallbacks.Should().Be(1);
        lifecycle.CurrentPath.Should().Be(replacementPath); lifecycle.IsDirty.Should().BeTrue();
        lifecycle.RecentEntries.Select(entry => entry.Path).Should().NotContain(source);
        workflow.CurrentFileSourceLastWriteTimeUtcForTests.Should().BeNull("retired snapshot/open callbacks cannot adopt an external-write fence");
    }

    [Fact]
    public async Task CancellationAfterNativeAdoptionKeepsTheSuccessWithoutPublishingToTheView()
    {
        using var cancellation = new CancellationTokenSource(); var lifecycle = Lifecycle(); var names = new List<string?>();
        var document = Document("actually adopted"); var adapter = new DocxFileAdapter(); var accepted = false;
        var workflow = new FreeWDocumentFileWorkflow(lifecycle, new(), new(() => document, (_, _) => ValueTask.CompletedTask,
            SetCurrentFileName: names.Add)
        {
            TryLoadOpenedDocumentAsync = (_, _) =>
            {
                accepted = true; var receipt = DocumentNativeLoadReceipt.Accept(() => true);
                cancellation.Cancel(); return ValueTask.FromResult(receipt);
            }
        });
        var path = PathFor("adopted.docx");
        var result = await workflow.ApplyOpenResultAsync(new(document, path, false, adapter, adapter.Formats[0]),
            cancellationToken: cancellation.Token);
        accepted.Should().BeTrue(); result.Outcome.Should().Be(DocumentFileExecutionOutcome.Succeeded);
        names.Should().BeEmpty(); lifecycle.CurrentPath.Should().BeNull(); lifecycle.RecentEntries.Should().BeEmpty();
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
