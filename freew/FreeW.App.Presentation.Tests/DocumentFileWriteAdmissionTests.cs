using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentFileWriteAdmissionTests : IDisposable
{
    private readonly TestTemporaryDirectory _temporary = new(nameof(DocumentFileWriteAdmissionTests));
    public void Dispose() => _temporary.Dispose();

    [Fact]
    public async Task AdmissionAndSuccessBracketTheActualWriteAfterCompatibilityAwait()
    {
        var adapter = new PlainTextFileAdapter(); var document = Document("before");
        var workflow = new DocumentPersistenceWorkflow([adapter]);
        var target = new DocumentSaveTarget(Path.Combine(_temporary.Path, "written.txt"), adapter, adapter.Formats.First(format => format.Extension == adapter.Extension));
        workflow.BuildSaveCompatibilityPlan(document, target).RequiresConfirmation.Should().BeTrue();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new List<string>();
        var save = new DocumentFileExecutionCoordinator(workflow).SaveAsync(new(document, target, DocumentSaveExecutionKind.Save,
            ConfirmCompatibilityAsync: async (_, _) => { entered.SetResult(); return await answer.Task; },
            CompleteSaveAsync: (_, _) => { events.Add("legacy-complete"); return ValueTask.CompletedTask; })
        {
            WriteHooks = new(_ => { events.Add("admit:" + document.PlainText); File.Exists(target.Path).Should().BeFalse(); return true; },
                _ => { events.Add("wrote"); File.ReadAllText(target.Path).Should().Contain("after"); })
        });
        await entered.Task; events.Should().BeEmpty(); document.Blocks[0] = new Paragraph("after"); answer.SetResult(true);
        (await save).Succeeded.Should().BeTrue(); events.Should().Equal("admit:after", "wrote", "legacy-complete");
    }

    [Fact]
    public async Task RefusedAdmissionDoesNotWriteOrPublishSuccessfulPersistence()
    {
        var adapter = new DocxFileAdapter(); var target = Target(adapter, "refused.docx");
        await File.WriteAllTextAsync(target.Path, "keep"); var successes = 0;
        var result = await Coordinator(adapter).SaveAsync(new(Document("new"), target, DocumentSaveExecutionKind.SaveCopy)
        { WriteHooks = new(_ => false, _ => successes++) });
        result.Outcome.Should().Be(DocumentFileExecutionOutcome.Canceled); successes.Should().Be(0);
        File.ReadAllText(target.Path).Should().Be("keep");
    }

    [Fact]
    public async Task AThrowingWriterLeavesTheDestinationAndNeverReportsWriteSuccess()
    {
        var adapter = new HookedAdapter(() => throw new IOException("writer failed"));
        var target = Target(adapter, "error.docx"); await File.WriteAllTextAsync(target.Path, "keep");
        var successes = 0;
        var result = await Coordinator(adapter).SaveAsync(new(Document("new"), target, DocumentSaveExecutionKind.SaveCopy)
        { WriteHooks = new(_ => true, _ => successes++) });
        result.Outcome.Should().Be(DocumentFileExecutionOutcome.Failed); successes.Should().Be(0);
        File.ReadAllText(target.Path).Should().Be("keep");
    }

    [Fact]
    public async Task DiskSuccessIsReportedEvenWhenCancellationPreventsLegacyCompletion()
    {
        using var cancel = new CancellationTokenSource(); var adapter = new HookedAdapter(cancel.Cancel);
        var target = Target(adapter, "canceled-after-write.docx"); var successes = 0; var completed = 0;
        var result = await Coordinator(adapter).SaveAsync(new(Document("written"), target, DocumentSaveExecutionKind.Save,
            CompleteSaveAsync: (_, _) => { completed++; return ValueTask.CompletedTask; })
        { WriteHooks = new(_ => true, _ => successes++) }, cancel.Token);
        result.Outcome.Should().Be(DocumentFileExecutionOutcome.Canceled);
        successes.Should().Be(1); completed.Should().Be(0); DocxReader.Read(target.Path).PlainText.Should().Be("written");
    }

    [Fact]
    public async Task CancellationInsideAdmissionPreventsTheWriteUnlikeCancellationInsideTheWriter()
    {
        using var cancel = new CancellationTokenSource(); var adapter = new DocxFileAdapter();
        var target = Target(adapter, "canceled-in-admission.docx"); await File.WriteAllTextAsync(target.Path, "keep");
        var successes = 0;
        var result = await Coordinator(adapter).SaveAsync(new(Document("new"), target, DocumentSaveExecutionKind.SaveCopy)
        { WriteHooks = new(_ => { cancel.Cancel(); return true; }, _ => successes++) }, cancel.Token);
        result.Outcome.Should().Be(DocumentFileExecutionOutcome.Canceled); successes.Should().Be(0);
        File.ReadAllText(target.Path).Should().Be("keep");
    }

    private DocumentSaveTarget Target(IDocumentFileAdapter adapter, string name) =>
        new(Path.Combine(_temporary.Path, name), adapter, adapter.Formats.First(format => format.Extension == adapter.Extension));
    private static DocumentFileExecutionCoordinator Coordinator(IDocumentFileAdapter adapter) => new(new([adapter]));
    private static TextDocument Document(string text) { var d = new TextDocument(); d.Blocks.Add(new Paragraph(text)); return d; }
    private sealed class HookedAdapter(Action before) : IDocumentFileAdapter
    {
        private readonly DocxFileAdapter _inner = new();
        public string Extension => _inner.Extension;
        public string FormatName => _inner.FormatName;
        public TextDocument Load(Stream stream) => _inner.Load(stream);
        public void Save(TextDocument document, Stream stream) { before(); _inner.Save(document, stream); }
    }
}
