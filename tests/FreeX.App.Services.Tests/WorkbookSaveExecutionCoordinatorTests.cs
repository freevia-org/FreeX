using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSaveExecutionCoordinatorTests
{
    [Fact]
    public void Begin_ExternalWriteDeclined_DoesNotCreateExecution()
    {
        var workbook = CreateWorkbook();
        var originalWriteTime = new DateTime(2026, 8, 6, 1, 0, 0, DateTimeKind.Utc);
        var externalWriteTime = originalWriteTime.AddMinutes(1);
        var promptCount = 0;

        var start = WorkbookSaveExecutionCoordinator.Begin(new WorkbookSaveExecutionStartRequest(
            CurrentFilePath: "Book.fxjson",
            new FileSaveTarget("Book.fxjson", new TestFileAdapter()),
            originalWriteTime,
            GetCurrentWorkbook: () => workbook,
            GetDirtyGeneration: () => 3,
            ConfirmExternallyModifiedOverwrite: _ =>
            {
                promptCount++;
                return false;
            },
            FileExists: _ => true,
            GetLastWriteTimeUtc: _ => externalWriteTime));

        start.Outcome.Should().Be(WorkbookSaveExecutionStartOutcome.ExternalWriteDeclined);
        start.Execution.Should().BeNull();
        promptCount.Should().Be(1);
    }

    [Fact]
    public async Task ExecuteAsync_AcceptedExternalWrite_UsesAcceptedVersionAsServiceBaseline()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "Book.fxjson");
        await File.WriteAllTextAsync(path, "external content");
        var openedWriteTime = File.GetLastWriteTimeUtc(path).AddMinutes(-5);
        var acceptedWriteTime = File.GetLastWriteTimeUtc(path);
        var workbook = CreateWorkbook();
        var adapter = new TestFileAdapter(save: (_, stream) =>
        {
            using var writer = new StreamWriter(stream, leaveOpen: true);
            writer.Write("saved content");
        });

        var start = WorkbookSaveExecutionCoordinator.Begin(new WorkbookSaveExecutionStartRequest(
            path,
            new FileSaveTarget(path, adapter),
            openedWriteTime,
            GetCurrentWorkbook: () => workbook,
            GetDirtyGeneration: () => 1,
            ConfirmExternallyModifiedOverwrite: _ => true));

        var result = await start.Execution!.ExecuteAsync(new WorkbookSaveExecutionRequest(
            CancellationToken.None,
            ProjectViewStateForSave: () => { },
            SaveAsync: invocation => new WorkbookSaveService().SaveAsync(
                invocation.Target.Path,
                invocation.Target.Adapter,
                invocation.Workbook,
                cancellationToken: invocation.CancellationToken,
                expectedLastWriteTimeUtc: invocation.ExpectedLastWriteTimeUtc)));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Succeeded);
        result.CompletionPlan!.MarkSaved.Should().BeTrue();
        (await File.ReadAllTextAsync(path)).Should().Be("saved content");
        acceptedWriteTime.Should().NotBe(openedWriteTime);
    }

    [Fact]
    public async Task ExecuteAsync_SecondExternalWriteAfterAcceptedPrompt_ReturnsConflictAndPreservesDisk()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "Book.fxjson");
        await File.WriteAllTextAsync(path, "first external content");
        var openedWriteTime = File.GetLastWriteTimeUtc(path).AddMinutes(-5);
        var workbook = CreateWorkbook();
        var adapterInvoked = false;
        var adapter = new TestFileAdapter(save: (_, _) => adapterInvoked = true);

        var start = WorkbookSaveExecutionCoordinator.Begin(new WorkbookSaveExecutionStartRequest(
            path,
            new FileSaveTarget(path, adapter),
            openedWriteTime,
            GetCurrentWorkbook: () => workbook,
            GetDirtyGeneration: () => 1,
            ConfirmExternallyModifiedOverwrite: _ => true));

        await File.WriteAllTextAsync(path, "second external content");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));

        var result = await start.Execution!.ExecuteAsync(new WorkbookSaveExecutionRequest(
            CancellationToken.None,
            ProjectViewStateForSave: () => { },
            SaveAsync: invocation => new WorkbookSaveService().SaveAsync(
                invocation.Target.Path,
                invocation.Target.Adapter,
                invocation.Workbook,
                cancellationToken: invocation.CancellationToken,
                expectedLastWriteTimeUtc: invocation.ExpectedLastWriteTimeUtc)));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.ExternalWriteConflict);
        adapterInvoked.Should().BeFalse();
        (await File.ReadAllTextAsync(path)).Should().Be("second external content");
    }

    [Fact]
    public async Task ExecuteAsync_MidSaveEdit_PreservesDirtyCompletionAndPreparationLifetime()
    {
        var workbook = CreateWorkbook();
        var generation = 4;
        var events = new List<string>();
        var lifetime = new CallbackDisposable(() => events.Add("dispose"));
        var start = ReadyExecution(workbook, () => generation);

        var result = await start.ExecuteAsync(new WorkbookSaveExecutionRequest(
            CancellationToken.None,
            ProjectViewStateForSave: () => events.Add("project"),
            SaveAsync: _ =>
            {
                events.Add("save");
                generation++;
                return Task.FromResult<IReadOnlyList<string>>(["warning"]);
            },
            PrepareAsync: _ =>
            {
                events.Add("prepare");
                return Task.FromResult(new WorkbookSaveExecutionPreparation(lifetime: lifetime));
            }));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Succeeded);
        result.Warnings.Should().Equal("warning");
        result.CompletionPlan.Should().BeEquivalentTo(new
        {
            MarkSaved = false,
            ApplyFileContext = true
        });
        events.Should().Equal("prepare", "project", "save", "dispose");
    }

    [Fact]
    public async Task ExecuteAsync_WorkbookReplacedDuringSave_SkipsAllCompletionMutation()
    {
        var original = CreateWorkbook();
        var current = original;
        var start = ReadyExecution(original, () => 2, () => current);

        var result = await start.ExecuteAsync(new WorkbookSaveExecutionRequest(
            CancellationToken.None,
            ProjectViewStateForSave: () => { },
            SaveAsync: _ =>
            {
                current = CreateWorkbook("Replacement");
                return Task.FromResult<IReadOnlyList<string>>([]);
            }));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Succeeded);
        result.CompletionPlan!.MarkSaved.Should().BeFalse();
        result.CompletionPlan.ApplyFileContext.Should().BeFalse();
        result.CompletionPlan.FileContext.Should().BeNull();
    }

    [Fact]
    public async Task ExecuteAsync_CancellationAndFailure_ReturnTypedOutcomes()
    {
        var workbook = CreateWorkbook();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var canceled = await ReadyExecution(workbook, () => 0).ExecuteAsync(new WorkbookSaveExecutionRequest(
            cancellation.Token,
            ProjectViewStateForSave: () => throw new InvalidOperationException("must not project"),
            SaveAsync: _ => throw new InvalidOperationException("must not save")));

        var failure = await ReadyExecution(workbook, () => 0).ExecuteAsync(new WorkbookSaveExecutionRequest(
            CancellationToken.None,
            ProjectViewStateForSave: () => { },
            SaveAsync: _ => throw new IOException("disk full")));

        canceled.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Canceled);
        canceled.Exception.Should().BeOfType<OperationCanceledException>();
        failure.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Failed);
        failure.Exception.Should().BeOfType<IOException>().Which.Message.Should().Be("disk full");
    }

    [Fact]
    public async Task ExecuteAsync_CancellationRequestedAfterSaveCommits_StillReportsSucceeded()
    {
        // Regression for R166 shared-status-progress F1: request.SaveAsync (WorkbookSaveService.SaveAsync)
        // has already durably flushed content and performed the atomic rename before it returns. A cancel
        // observed only *after* that successful return must not turn an already-committed save into a
        // reported Canceled outcome -- that would leave the on-disk file holding the new content while the
        // host skips ApplyCompletion/recent-file registration and tells the user the save was canceled.
        var workbook = CreateWorkbook();
        using var cancellation = new CancellationTokenSource();
        var start = ReadyExecution(workbook, () => 0);

        var result = await start.ExecuteAsync(new WorkbookSaveExecutionRequest(
            cancellation.Token,
            ProjectViewStateForSave: () => { },
            SaveAsync: _ =>
            {
                // Simulates the Cancel button being clicked in the narrow window between the
                // underlying save's atomic commit and the coordinator's post-save continuation.
                cancellation.Cancel();
                return Task.FromResult<IReadOnlyList<string>>([]);
            }));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Succeeded);
        result.CompletionPlan.Should().NotBeNull();
    }

    [Fact]
    public async Task ExecuteAsync_PostCommitTimestampFailure_StillMarksSavedAndRetainsBaseline()
    {
        var workbook = CreateWorkbook();
        var baseline = new DateTime(2026, 8, 6, 1, 0, 0, DateTimeKind.Utc);
        var committed = false;
        var start = WorkbookSaveExecutionCoordinator.Begin(new WorkbookSaveExecutionStartRequest(
            "Book.fxjson", new FileSaveTarget("Book.fxjson", new TestFileAdapter()), baseline,
            () => workbook, () => 1, _ => false,
            FileExists: _ => true,
            GetLastWriteTimeUtc: _ => committed ? throw new IOException("volume unavailable") : baseline));

        var result = await start.Execution!.ExecuteAsync(new WorkbookSaveExecutionRequest(
            CancellationToken.None, () => { },
            _ =>
            {
                committed = true;
                return Task.FromResult<IReadOnlyList<string>>(["existing warning"]);
            }));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Succeeded);
        result.CompletionPlan!.MarkSaved.Should().BeTrue();
        result.SavedLastWriteTimeUtc.Should().Be(baseline);
        result.Warnings.Should().HaveCount(2);
        result.Warnings[0].Should().Be("existing warning");
        result.Warnings[1].Should().Contain("modification time");
    }

    [Fact]
    public async Task ExecuteAsync_AccessScopeCleanupFailure_DoesNotMaskCommit()
    {
        var start = ReadyExecution(CreateWorkbook(), () => 0);
        var result = await start.ExecuteAsync(new WorkbookSaveExecutionRequest(
            CancellationToken.None, () => { },
            _ => Task.FromResult<IReadOnlyList<string>>([]),
            _ => Task.FromResult(new WorkbookSaveExecutionPreparation(
                lifetime: new CallbackDisposable(() => throw new IOException("scope release failed"))))));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Succeeded);
        result.CompletionPlan!.MarkSaved.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteAsync_AccessScopeCleanupFailure_PreservesOriginalSaveError()
    {
        var start = ReadyExecution(CreateWorkbook(), () => 0);
        var failure = new IOException("write failed");
        var result = await start.ExecuteAsync(new WorkbookSaveExecutionRequest(
            CancellationToken.None, () => { },
            _ => throw failure,
            _ => Task.FromResult(new WorkbookSaveExecutionPreparation(
                lifetime: new CallbackDisposable(() => throw new IOException("scope release failed"))))));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Failed);
        result.Exception.Should().BeSameAs(failure);
    }

    [Fact]
    public async Task ExecuteAsync_CancellationObservedBySaveBeforeCommit_StillReportsCanceled()
    {
        // Sibling/no-regression case: when the cancellation is observed *by the save itself* (i.e. it
        // never reaches a durable commit and instead throws OperationCanceledException out of SaveAsync),
        // the coordinator must still report Canceled. This is unaffected by removing the post-save check.
        var workbook = CreateWorkbook();
        using var cancellation = new CancellationTokenSource();
        var start = ReadyExecution(workbook, () => 0);

        var result = await start.ExecuteAsync(new WorkbookSaveExecutionRequest(
            cancellation.Token,
            ProjectViewStateForSave: () => { },
            SaveAsync: _ =>
            {
                cancellation.Cancel();
                throw new OperationCanceledException(cancellation.Token);
            }));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Canceled);
    }

    [Fact]
    public async Task ExecuteAsync_LossesDeclinedBeforeCommit_ReportsCanceled()
    {
        // Cancel in the Excel 97-2003 Compatibility Checker: nothing was written, so the save is
        // canceled, not failed, though the operation's own token was never canceled.
        var start = ReadyExecution(CreateWorkbook(), () => 0);

        var result = await start.ExecuteAsync(new WorkbookSaveExecutionRequest(
            CancellationToken.None,
            ProjectViewStateForSave: () => { },
            SaveAsync: _ => throw new WorkbookSaveDeclinedException()));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Canceled);
    }

    private static WorkbookSaveExecution ReadyExecution(
        Workbook workbook,
        Func<int> getGeneration,
        Func<Workbook>? getWorkbook = null)
    {
        getWorkbook ??= () => workbook;
        var start = WorkbookSaveExecutionCoordinator.Begin(new WorkbookSaveExecutionStartRequest(
            CurrentFilePath: null,
            new FileSaveTarget("Book.fxjson", new TestFileAdapter()),
            ExpectedLastWriteTimeUtc: null,
            getWorkbook,
            getGeneration,
            ConfirmExternallyModifiedOverwrite: _ => throw new InvalidOperationException("no prompt expected"),
            FileExists: _ => false));

        start.CanExecute.Should().BeTrue();
        return start.Execution!;
    }

    private static Workbook CreateWorkbook(string name = "Book")
    {
        var workbook = new Workbook(name);
        workbook.AddSheet("Sheet1");
        return workbook;
    }

    private sealed class CallbackDisposable(Action callback) : IDisposable
    {
        public void Dispose() => callback();
    }
}
