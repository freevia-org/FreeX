using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Free.Shared.AppServices.Printing;
using FreeW.App.Presentation.Backstage;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Presentation.Tests;

public sealed class FreeWOutputWorkflowTests : IDisposable
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public FreeWOutputWorkflowTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    private readonly TestTemporaryDirectory _temporaryDirectory = new(nameof(FreeWOutputWorkflowTests));
    private string TempDirectory => _temporaryDirectory.Path;

    public void Dispose() => _temporaryDirectory.Dispose();

    [Theory]
    [InlineData(FreeWExportFormat.Pdf, ".pdf", "application/pdf")]
    [InlineData(FreeWExportFormat.Xps, ".xps", "application/oxps")]
    public void CreatePlan_BuildsPortablePickerRequest(
        FreeWExportFormat format,
        string extension,
        string mimeType)
    {
        var plan = FreeWExportWorkflow.CreatePlan(format, "Quarterly Report.docx");

        plan.SuggestedFileName.Should().Be("Quarterly Report" + extension);
        plan.DefaultExtensionWithDot.Should().Be(extension);
        plan.FileType.Patterns.Should().Equal("*" + extension);
        plan.FileType.MimeTypes.Should().Contain(mimeType);
        plan.Filter.Should().EndWith($"|*{extension}");
    }

    [Fact]
    public async Task ExportExecution_AtomicallyReplacesTargetAndReturnsRendererDetails()
    {
        var target = Path.Combine(TempDirectory, "Document.pdf");
        await File.WriteAllTextAsync(target, "old");
        var plan = FreeWExportWorkflow.CreatePlan(FreeWExportFormat.Pdf, "Document");
        Stream? renderStream = null;

        var result = await FreeWExportWorkflow.ExecuteAsync(
            plan,
            target,
            async (stream, token) =>
            {
                renderStream = stream;
                await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes("new"), token);
                return new FreeWExportArtifact(2, "Skia");
            });

        result.Succeeded.Should().BeTrue();
        result.Message.Should().Contain("2 pages").And.Contain("Skia").And.Contain("Document.pdf");
        (await File.ReadAllTextAsync(target)).Should().Be("new");
        renderStream.Should().NotBeNull();
        renderStream!.CanWrite.Should().BeFalse();
        Directory.GetFiles(TempDirectory).Should().Equal(target);
    }

    [Fact]
    public async Task ExportExecution_FailurePreservesExistingTargetAndCleansTemporaryFile()
    {
        var target = Path.Combine(TempDirectory, "Document.xps");
        await File.WriteAllTextAsync(target, "old");
        var plan = FreeWExportWorkflow.CreatePlan(FreeWExportFormat.Xps, "Document");
        Stream? renderStream = null;

        var result = await FreeWExportWorkflow.ExecuteAsync(
            plan,
            target,
            async (stream, token) =>
            {
                renderStream = stream;
                await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes("partial"), token);
                throw new InvalidOperationException("render failed");
            });

        result.Outcome.Should().Be(FreeWExportExecutionOutcome.Failed);
        result.Message.Should().Contain("render failed");
        (await File.ReadAllTextAsync(target)).Should().Be("old");
        renderStream.Should().NotBeNull();
        renderStream!.CanWrite.Should().BeFalse();
        Directory.GetFiles(TempDirectory).Should().Equal(target);
    }

    [Fact]
    public async Task ExportExecution_CancellationPreservesExistingTargetAndCleansTemporaryFile()
    {
        var target = Path.Combine(TempDirectory, "Document.pdf");
        await File.WriteAllTextAsync(target, "old");
        var plan = FreeWExportWorkflow.CreatePlan(FreeWExportFormat.Pdf, "Document");
        using var cancellation = new CancellationTokenSource();

        var result = await FreeWExportWorkflow.ExecuteAsync(
            plan,
            target,
            async (stream, token) =>
            {
                await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes("partial"), token);
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
                return new FreeWExportArtifact();
            },
            cancellation.Token);

        result.Outcome.Should().Be(FreeWExportExecutionOutcome.Canceled);
        (await File.ReadAllTextAsync(target)).Should().Be("old");
        Directory.GetFiles(TempDirectory).Should().Equal(target);
    }

    /// <summary>
    /// The WPF host blocks on ExecuteAsync. Force an incomplete render/write before its await
    /// chain is registered, then complete it on a dedicated thread with no synchronization context.
    /// Unlike Task.Run(empty), the handshake cannot complete early or wait for thread-pool startup.
    /// </summary>
    [Fact]
    public void ExportExecution_DoesNotDeadlockUiThreadWhenTemporaryFileWriteCompletesOnThreadPool() =>
        VerifyBlockedUiExport(captureOuterAwait: false);

    [Fact]
    public void ExportExecution_ProbeDetectsCapturedContextAndReapsTheBlockedWorker() =>
        VerifyBlockedUiExport(captureOuterAwait: true);

    private static readonly TimeSpan WorkerBound = TimeSpan.FromSeconds(10);

    private void VerifyBlockedUiExport(bool captureOuterAwait)
    {
        var target = Path.Combine(TempDirectory, captureOuterAwait ? "captured-await.pdf" : "controlled-write.pdf");
        File.WriteAllText(target, "old");
        var plan = FreeWExportWorkflow.CreatePlan(FreeWExportFormat.Pdf, "Document");
        // Inline continuation completion on our dedicated writer is intentional: the test must not
        // depend on a shared thread-pool work item being scheduled within its deadlock bound.
        var writeCompletion = new TaskCompletionSource<FreeWExportArtifact>();
        using var executionReturned = new ManualResetEventSlim();
        using var releaseWrite = new ManualResetEventSlim();
        using var uiCompleted = new ManualResetEventSlim();
        using var context = new QueuedSynchronizationContext();
        Stream? renderStream = null;
        Task<FreeWExportExecutionResult>? exportTask = null;
        Task<FreeWExportExecutionResult>? observedTask = null;
        FreeWExportExecutionResult? result = null;
        Exception? uiException = null;
        Exception? writerException = null;
        var writerThreadId = 0;
        var checkpoints = new ConcurrentQueue<string>();
        var started = Stopwatch.GetTimestamp();
        void Checkpoint(string phase)
        {
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            checkpoints.Enqueue(FormattableString.Invariant(
                $"{elapsed:F3}ms thread={Environment.CurrentManagedThreadId} phase={phase} context={SynchronizationContext.Current?.GetType().Name ?? "none"} write={writeCompletion.Task.Status} export={exportTask?.Status.ToString() ?? "null"} observed={observedTask?.Status.ToString() ?? "null"} posts={context.PostCount} uiCompleted={uiCompleted.IsSet}"));
        }
        Checkpoint("created");
        var uiThread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                exportTask = FreeWExportWorkflow.ExecuteAsync(plan, target, (stream, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    renderStream = stream;
                    return new ValueTask<FreeWExportArtifact>(writeCompletion.Task);
                });
                observedTask = captureOuterAwait ? CaptureContextForNegativeControl(exportTask) : exportTask;
                executionReturned.Set();
                Checkpoint("ui-before-block");
                result = observedTask.GetAwaiter().GetResult();
                Checkpoint("ui-result-returned");
            }
            catch (Exception ex) { uiException = ex; Checkpoint("ui-exception:" + ex.GetType().Name); }
            finally
            {
                executionReturned.Set();
                SynchronizationContext.SetSynchronizationContext(null);
                uiCompleted.Set();
                Checkpoint("ui-completed");
            }
        }) { IsBackground = true, Name = "FreeW export blocked UI" };
        var writerThread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                releaseWrite.Wait();
                Checkpoint("writer-woke");
                writerThreadId = Environment.CurrentManagedThreadId;
                if (renderStream is null) throw new InvalidOperationException("The render port was not entered.");
                Checkpoint("writer-before-write");
                renderStream.Write(System.Text.Encoding.UTF8.GetBytes("payload"));
                Checkpoint("writer-after-write");
                // Flush the tiny payload here so file buffering cannot hide a second scheduler
                // dependency. The production executor still owns its flush/dispose/atomic replace.
                Checkpoint("writer-before-flush");
                renderStream.Flush();
                Checkpoint("writer-after-flush");
                Checkpoint("writer-before-set-result");
                var accepted = writeCompletion.TrySetResult(new FreeWExportArtifact(1, "Test"));
                Checkpoint("writer-after-set-result:" + accepted);
            }
            catch (Exception ex)
            {
                writerException = ex;
                Checkpoint("writer-exception:" + ex.GetType().Name);
                writeCompletion.TrySetException(ex);
            }
        }) { IsBackground = true, Name = "FreeW export controlled write" };
        var uiStarted = false;
        var writerStarted = false;
        var threadDiagnostics = string.Equals(Environment.GetEnvironmentVariable("FREEX_EXPORT_THREAD_DIAGNOSTICS"),
            "1", StringComparison.Ordinal);
        ExceptionDispatchInfo? primaryFailure = null;
        var cleanupFailures = new List<Exception>();
        var writerReaped = false;
        var uiReaped = false;

        void ObserveWorkers(string phase)
        {
            if (!threadDiagnostics) return;
            // These are bounded observations of the two owned managed threads, not sampled
            // stacks. Public Thread APIs cannot inspect another thread's managed call stack.
            checkpoints.Enqueue(FormattableString.Invariant(
                $"{Stopwatch.GetElapsedTime(started).TotalMilliseconds:F3}ms phase={phase} pid={Environment.ProcessId} uiId={uiThread.ManagedThreadId} uiAlive={uiThread.IsAlive} uiState={uiThread.ThreadState} writerId={writerThread.ManagedThreadId} writerAlive={writerThread.IsAlive} writerState={writerThread.ThreadState}"));
        }

        void AttemptCleanup(Action action)
        {
            try { action(); }
            catch (Exception ex) { cleanupFailures.Add(ex); }
        }

        try
        {
            uiThread.Start(); uiStarted = true;
            writerThread.Start(); writerStarted = true;
            executionReturned.Wait(WorkerBound).Should().BeTrue("the export must reach its controlled incomplete render");
            uiException.Should().BeNull();
            renderStream.Should().NotBeNull();
            exportTask.Should().NotBeNull(); exportTask!.IsCompleted.Should().BeFalse();
            observedTask.Should().NotBeNull(); observedTask!.IsCompleted.Should().BeFalse();
            context.PostCount.Should().Be(0);
            File.ReadAllText(target).Should().Be("old", "the controlled render has not completed yet");

            Checkpoint("before-release-write");
            releaseWrite.Set();
            var signal = WaitHandle.WaitAny([uiCompleted.WaitHandle, context.Posted], WorkerBound);
            Checkpoint("wait-any-returned:" + signal);
            ObserveWorkers("wait-any-workers");
            signal.Should().Be(captureOuterAwait ? 1 : 0,
                "completion and context capture must be distinguished, rather than inferred from a thread join timeout");
            if (captureOuterAwait)
            {
                // This deliberately broken outer await proves the probe detects a captured context.
                // The real export has completed, but the blocked UI worker cannot receive its result.
                exportTask.IsCompletedSuccessfully.Should().BeTrue();
                observedTask.IsCompleted.Should().BeFalse();
                uiCompleted.IsSet.Should().BeFalse();
                context.PostCount.Should().Be(1);
            }
            else
            {
                context.PostCount.Should().Be(0, "the production export must not need a blocked UI context");
                result.Should().NotBeNull(); result!.Succeeded.Should().BeTrue();
            }
        }
        catch (Exception ex)
        {
            primaryFailure = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            try
            {
                Checkpoint("cleanup-start");
                // Run even after a failed assertion or a detected capture. Unlike the old dropped-post
                // context, this queue can release the UI worker before the temporary directory is removed.
                AttemptCleanup(() =>
                {
                    releaseWrite.Set();
                    if (!writerStarted) writeCompletion.TrySetCanceled();
                });
                AttemptCleanup(() => writerReaped = !writerStarted || writerThread.Join(WorkerBound));
                ObserveWorkers("cleanup-after-writer-join");
                // A failed writer join must not prevent draining the captured negative-control
                // continuation or attempting the UI join. Assertions run only after both attempts.
                AttemptCleanup(() =>
                {
                    var cleanup = Stopwatch.StartNew();
                    while (uiStarted && !uiCompleted.IsSet && cleanup.Elapsed < WorkerBound)
                    {
                        var drained = context.DrainForCleanup();
                        Checkpoint("cleanup-drained:" + drained);
                        var remaining = WorkerBound - cleanup.Elapsed;
                        if (uiCompleted.IsSet || remaining <= TimeSpan.Zero) break;
                        WaitHandle.WaitAny([uiCompleted.WaitHandle, context.Posted], remaining);
                    }
                });
                AttemptCleanup(() => uiReaped = !uiStarted || uiThread.Join(WorkerBound));
                // Draining may also have released an inline writer continuation. Reap an
                // already-finished writer without introducing another cleanup wait bound.
                AttemptCleanup(() => writerReaped = !writerStarted || writerThread.Join(TimeSpan.Zero));
                Checkpoint($"cleanup-workers-reaped:writer={writerReaped},ui={uiReaped}");
                ObserveWorkers("cleanup-final-workers");
            }
            finally
            {
                Checkpoint("cleanup-final-observation");
                _output.WriteLine($"Blocked UI export checkpoints: captureOuterAwait={captureOuterAwait}; Stopwatch.Frequency={Stopwatch.Frequency}");
                foreach (var checkpoint in checkpoints) _output.WriteLine(checkpoint);
                foreach (var failure in cleanupFailures) _output.WriteLine("Secondary cleanup failure: " + failure);
            }
        }

        // Keep the original completion/capture assertion authoritative even if cleanup also
        // fails; its full original stack is retained and both worker outcomes are logged above.
        primaryFailure?.Throw();
        cleanupFailures.Should().BeEmpty("all owned-worker cleanup steps must complete without exceptions");
        writerReaped.Should().BeTrue("the owned write worker must be reaped");
        uiReaped.Should().BeTrue("the owned UI worker must be reaped after draining captured posts");
        uiException.Should().BeNull(); writerException.Should().BeNull();
        writerThreadId.Should().NotBe(uiThread.ManagedThreadId);
        result.Should().NotBeNull(); result!.Succeeded.Should().BeTrue();
        File.ReadAllText(target).Should().Be("payload");
        renderStream!.CanWrite.Should().BeFalse();
        Directory.GetFiles(TempDirectory).Should().Equal(target);
    }

    // Intentionally missing ConfigureAwait(false): this is the negative control, not product code.
    private static async Task<FreeWExportExecutionResult> CaptureContextForNegativeControl(
        Task<FreeWExportExecutionResult> export) => await export;

    /// <summary>
    /// Sibling of <see cref="ExportExecution_DoesNotDeadlockUiThreadWhenTemporaryFileWriteCompletesOnThreadPool"/>:
    /// proves the sweep78-1 fix did not stop ExecuteAsync from working the ordinary way (no
    /// blocked UI thread) -- the neighbouring behaviour the happy-path tests above already
    /// exercise.
    /// </summary>
    [Fact]
    public async Task ExportExecution_StillSucceedsOnOrdinaryCall()
    {
        var target = Path.Combine(TempDirectory, "ordinary.pdf");
        var plan = FreeWExportWorkflow.CreatePlan(FreeWExportFormat.Pdf, "Document");

        var result = await FreeWExportWorkflow.ExecuteAsync(
            plan,
            target,
            async (stream, token) =>
            {
                await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes("payload"), token);
                return new FreeWExportArtifact(1, "Test");
            });

        result.Succeeded.Should().BeTrue();
        File.Exists(target).Should().BeTrue();
    }

    private sealed class QueuedSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();
        private int _postCount;
        public AutoResetEvent Posted { get; } = new(false);
        public int PostCount => Volatile.Read(ref _postCount);

        public override void Post(SendOrPostCallback callback, object? state)
        {
            _queue.Enqueue((callback, state));
            Interlocked.Increment(ref _postCount);
            Posted.Set();
        }

        public int DrainForCleanup()
        {
            var previous = Current;
            var drained = 0;
            SetSynchronizationContext(null);
            try
            {
                while (_queue.TryDequeue(out var item))
                {
                    item.Callback(item.State);
                    drained++;
                }
            }
            finally { SetSynchronizationContext(previous); }
            return drained;
        }

        public void Dispose() => Posted.Dispose();
    }

    [Fact]
    public void PrintRequestPlanner_OwnsGeometryAndBoundedPageRanges()
    {
        var page = new PageSettings { WidthPt = 612, HeightPt = 792 };

        var plan = FreeWPrintRequestPlanner.Create("FreeW Document", page, totalPages: 5);
        var range = FreeWPrintRequestPlanner.ResolvePageRange(
            PrintPageRange.Between(4, 20),
            plan.TotalPages);

        plan.PageWidthDip.Should().BeApproximately(PageLayout.PointsToDip(612), 0.001);
        plan.PageHeightDip.Should().BeApproximately(PageLayout.PointsToDip(792), 0.001);
        range.Should().Be((4, 5));
        FreeWPrintRequestPlanner.FromOneBasedRange(8, 10, 5)
            .Should().Be(PrintPageRange.Single(5));
    }

    [Fact]
    public void PreviewSession_OwnsPageOptionsSummaryAndPrimaryAction()
    {
        var capability = BackstageDirectPrintCapability.Deferred("CUPS unavailable.");
        var session = new FreeWPrintPreviewSession(
            "Report",
            new PageSettings(),
            capability,
            canCreatePdf: true,
            canDirectPrint: false);

        var state = session.SetPageCount(4);
        state = session.GoToPage(99);
        state = session.ApplyOptions(new PrintSelection(
            Copies: 3,
            PageRange: PrintPageRange.Between(2, 10),
            Orientation: PrintOrientation.Landscape,
            Collate: false));

        state.Title.Should().Be("Print Preview - Report");
        state.PageCountText.Should().Be("4 pages");
        state.CurrentPage.Should().Be(4);
        state.Options.Copies.Should().Be(3);
        state.Options.EffectivePageRange.Should().Be(PrintPageRange.Between(2, 4));
        state.PrimaryAction.Action.Should().Be(FreeWPrintPreviewPrimaryAction.CreatePdf);
        state.PrimaryAction.IsEnabled.Should().BeTrue();
        state.Fields.Should().NotBeEmpty();
    }

    [Fact]
    public void PrintCapabilityPlanner_MapsCupsStateToBackstageCapability()
    {
        FreeWPrintMessagePlanner.PlanCapability(true, AvailableDiscovery())
            .IsAvailable.Should().BeTrue();
        FreeWPrintMessagePlanner.PlanCapability(false, null)
            .ActionDescription.Should().Contain("no supported native printer service");
    }

    [Fact]
    public void DocumentSnapshot_ProducesIndependentModel()
    {
        var source = TextDocument.CreateEmpty();
        source.Blocks.Clear();
        source.Blocks.Add(new Paragraph("before"));

        var clone = FreeWDocumentSnapshot.Clone(source);
        ((Paragraph)clone.Blocks[0]).Runs[0].Text = "after";

        source.PlainText.Trim().Should().Be("before");
        clone.PlainText.Trim().Should().Be("after");
    }

    private static PrinterDiscoveryResult AvailableDiscovery() =>
        new(
            PrinterDiscoveryStatus.Available,
            [new PrinterInfo("Office", IsDefault: true)],
            "Office");

}
