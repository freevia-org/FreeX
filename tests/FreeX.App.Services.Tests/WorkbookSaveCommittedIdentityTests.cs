using FluentAssertions;
using Free.Shared.AppServices;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>Portable ordering and completion contracts; native security-scope validity still needs macOS acceptance.</summary>
public sealed class WorkbookSaveCommittedIdentityTests
{
    [Fact]
    public async Task SaveTargetAsync_RefreshesAfterActualWriteWithLiveScope_ThenAppliesAndRegistersOnce()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "Created.fxjson");
        var before = Identity(path, "before-create");
        var committed = Identity(path, "after-commit");
        var workbook = CreateWorkbook();
        var events = new List<string>();
        var disposed = false;
        var completionCount = 0;
        var recentCount = 0;
        var generationReads = 0;
        var adapter = new TestFileAdapter(save: (_, stream) =>
        {
            using var writer = new StreamWriter(stream, leaveOpen: true);
            writer.Write("committed synthetic workbook");
        });
        var storePath = Path.Combine(temp.Path, "recent.json");
        var store = RecentFilesStore.Load(storePath);
        var workflow = new WorkbookFileWorkflow([adapter], registerRecentFile: request =>
        {
            events.Add("recent");
            recentCount++;
            request.FileAccessIdentity.Should().BeSameAs(committed);
            return RecentFileRegistrationService.RegisterIfNeeded(store, request);
        });

        File.Exists(path).Should().BeFalse();
        var result = await workflow.SaveTargetAsync(new WorkbookSaveWorkflowRequest(
            IsDirty: true,
            CurrentFilePath: null,
            new FileSaveTarget(path, adapter),
            ExpectedLastWriteTimeUtc: null,
            GetCurrentWorkbook: () => workbook,
            GetDirtyGeneration: () => { generationReads++; return 0; },
            ConfirmExternallyModifiedOverwrite: _ => throw new InvalidOperationException("new target"),
            ProjectViewStateForSave: () => events.Add("project"),
            SaveAsync: async invocation =>
            {
                events.Add("save");
                disposed.Should().BeFalse();
                return await new WorkbookSaveService().SaveAsync(invocation.Target.Path, invocation.Target.Adapter,
                    invocation.Workbook, cancellationToken: invocation.CancellationToken);
            },
            ApplyCompletion: plan =>
            {
                events.Add("apply");
                completionCount++;
                plan.MarkSaved.Should().BeTrue();
                plan.FileContext!.FileAccessIdentity.Should().BeSameAs(committed);
            },
            PrepareAsync: _ =>
            {
                events.Add("prepare");
                return Task.FromResult(new WorkbookSaveExecutionPreparation(before,
                    new CallbackDisposable(() => { disposed = true; events.Add("dispose"); }),
                    resolveCommittedFileAccessIdentityAsync: async () =>
                    {
                        events.Add("refresh");
                        disposed.Should().BeFalse();
                        (await File.ReadAllTextAsync(path)).Should().Be("committed synthetic workbook");
                        await Task.Yield();
                        disposed.Should().BeFalse();
                        return committed;
                    }));
            }));

        result.Succeeded.Should().BeTrue();
        result.RequireCompletionPlan().FileContext!.FileAccessIdentity.Should().BeSameAs(committed);
        events.Should().Equal("prepare", "project", "save", "refresh", "dispose", "apply", "recent");
        completionCount.Should().Be(1);
        recentCount.Should().Be(1);
        generationReads.Should().Be(2, "one start and one completion use the original generation contract");
        RecentFilesStore.Load(storePath).Snapshot().Should().ContainSingle().Which
            .FileAccessIdentity.Should().Be(committed);
    }

    [Theory]
    [InlineData("throw")]
    [InlineData("cancel")]
    [InlineData("null")]
    [InlineData("mismatch")]
    public async Task RefreshFailureAfterCommit_RetainsPriorIdentity_AndReportsSuccess(string failure)
    {
        using var temp = new TestTemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var path = Path.Combine(temp.Path, "Saved.fxjson");
        var prior = Identity(path, "previous-grant");
        var refreshCount = 0;
        var disposed = false;
        var execution = Execution(path, CreateWorkbook());

        var result = await execution.ExecuteAsync(new WorkbookSaveExecutionRequest(
            cancellation.Token,
            ProjectViewStateForSave: () => { },
            SaveAsync: _ => Task.FromResult<IReadOnlyList<string>>(["committed warning"]),
            PrepareAsync: _ => Task.FromResult(new WorkbookSaveExecutionPreparation(prior,
                new CallbackDisposable(() => disposed = true),
                resolveCommittedFileAccessIdentityAsync: () =>
                {
                    refreshCount++;
                    switch (failure)
                    {
                        case "throw": return Task.FromException<WorkbookFileAccessIdentity?>(new IOException("refresh failed"));
                        case "cancel":
                            cancellation.Cancel();
                            return Task.FromCanceled<WorkbookFileAccessIdentity?>(cancellation.Token);
                        case "null": return Task.FromResult<WorkbookFileAccessIdentity?>(null);
                        default: return Task.FromResult<WorkbookFileAccessIdentity?>(Identity(Path.Combine(temp.Path, "Other.fxjson"), "wrong-file"));
                    }
                }))));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Succeeded);
        result.Exception.Should().BeNull();
        result.Warnings.Should().Equal("committed warning");
        result.CompletionPlan!.MarkSaved.Should().BeTrue();
        result.CompletionPlan.FileContext!.FileAccessIdentity.Should().BeSameAs(prior);
        result.CompletionPlan.FileContext.RecentFileRegistration.FileAccessIdentity.Should().BeSameAs(prior);
        refreshCount.Should().Be(1);
        disposed.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UncommittedFailedOrCanceledSave_DoesNotInvokeResolver(bool cancel)
    {
        using var temp = new TestTemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var path = Path.Combine(temp.Path, "NotCommitted.fxjson");
        var refreshCount = 0;
        var disposed = false;
        var result = await Execution(path, CreateWorkbook()).ExecuteAsync(new WorkbookSaveExecutionRequest(
            cancellation.Token,
            ProjectViewStateForSave: () => { },
            SaveAsync: _ =>
            {
                if (!cancel) throw new IOException("write failed");
                cancellation.Cancel();
                throw new OperationCanceledException(cancellation.Token);
            },
            PrepareAsync: _ => Task.FromResult(new WorkbookSaveExecutionPreparation(
                lifetime: new CallbackDisposable(() => disposed = true),
                resolveCommittedFileAccessIdentityAsync: () =>
                {
                    refreshCount++;
                    return Task.FromResult<WorkbookFileAccessIdentity?>(Identity(path, "must-not-capture"));
                }))));

        result.Outcome.Should().Be(cancel ? WorkbookSaveExecutionOutcome.Canceled : WorkbookSaveExecutionOutcome.Failed);
        result.CompletionPlan.Should().BeNull();
        refreshCount.Should().Be(0);
        disposed.Should().BeTrue();
        File.Exists(path).Should().BeFalse();
    }

    [Fact]
    public async Task CancellationRequestedAfterCommit_StillRefreshesAndProducesSuccessfulCompletion()
    {
        using var temp = new TestTemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var path = Path.Combine(temp.Path, "Committed.fxjson");
        var refreshed = Identity(path, "durable-grant");
        var refreshCount = 0;
        var result = await Execution(path, CreateWorkbook()).ExecuteAsync(new WorkbookSaveExecutionRequest(
            cancellation.Token,
            ProjectViewStateForSave: () => { },
            SaveAsync: _ =>
            {
                cancellation.Cancel();
                return Task.FromResult<IReadOnlyList<string>>([]);
            },
            PrepareAsync: _ => Task.FromResult(new WorkbookSaveExecutionPreparation(
                resolveCommittedFileAccessIdentityAsync: async () =>
                {
                    refreshCount++;
                    cancellation.IsCancellationRequested.Should().BeTrue();
                    await Task.Yield();
                    return refreshed;
                }))));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Succeeded);
        result.CompletionPlan!.FileContext!.FileAccessIdentity.Should().BeSameAs(refreshed);
        refreshCount.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AsyncRefresh_KeepsGenerationAndReplacedWorkbookCompletionGuards(bool replaceWorkbook)
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "Saved.fxjson");
        var original = CreateWorkbook();
        var current = original;
        var generation = 3;
        var refreshed = Identity(path, "new-grant");
        var result = await Execution(path, original, () => generation, () => current)
            .ExecuteAsync(new WorkbookSaveExecutionRequest(
                CancellationToken.None,
                ProjectViewStateForSave: () => { },
                SaveAsync: _ => Task.FromResult<IReadOnlyList<string>>([]),
                PrepareAsync: _ => Task.FromResult(new WorkbookSaveExecutionPreparation(
                    resolveCommittedFileAccessIdentityAsync: async () =>
                    {
                        await Task.Yield();
                        if (replaceWorkbook) current = CreateWorkbook();
                        else generation++;
                        return refreshed;
                    }))));

        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Succeeded);
        result.CompletionPlan!.MarkSaved.Should().BeFalse();
        result.CompletionPlan.ApplyFileContext.Should().Be(!replaceWorkbook);
        if (replaceWorkbook) result.CompletionPlan.FileContext.Should().BeNull();
        else result.CompletionPlan.FileContext!.FileAccessIdentity.Should().BeSameAs(refreshed);
    }

    [Fact]
    public async Task NoOptionalResolver_PreservesExistingConstructorIdentity()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "Saved.fxjson");
        var prior = Identity(path, "unchanged");
        var result = await Execution(path, CreateWorkbook()).ExecuteAsync(new WorkbookSaveExecutionRequest(
            CancellationToken.None,
            ProjectViewStateForSave: () => { },
            SaveAsync: _ => Task.FromResult<IReadOnlyList<string>>([]),
            PrepareAsync: _ => Task.FromResult(new WorkbookSaveExecutionPreparation(prior))));
        result.Outcome.Should().Be(WorkbookSaveExecutionOutcome.Succeeded);
        result.CompletionPlan!.FileContext!.FileAccessIdentity.Should().BeSameAs(prior);
    }

    private static WorkbookFileAccessIdentity Identity(string path, string syntheticPayload) =>
        new(path, "synthetic-bookmark", syntheticPayload);

    private static WorkbookSaveExecution Execution(string path, Workbook workbook,
        Func<int>? generation = null, Func<Workbook>? current = null) =>
        WorkbookSaveExecutionCoordinator.Begin(new WorkbookSaveExecutionStartRequest(
            CurrentFilePath: null,
            new FileSaveTarget(path, new TestFileAdapter()),
            ExpectedLastWriteTimeUtc: null,
            GetCurrentWorkbook: current ?? (() => workbook),
            GetDirtyGeneration: generation ?? (() => 0),
            ConfirmExternallyModifiedOverwrite: _ => throw new InvalidOperationException("new target"),
            FileExists: _ => false)).Execution!;

    private static Workbook CreateWorkbook()
    {
        var workbook = new Workbook("Synthetic");
        workbook.AddSheet("Sheet1");
        return workbook;
    }

    private sealed class CallbackDisposable(Action callback) : IDisposable
    {
        public void Dispose() => callback();
    }
}
