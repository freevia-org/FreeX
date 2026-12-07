using System.Collections.Concurrent;

namespace Free.Shared.AppServices.Tests;

public sealed class AtomicExportAsyncDisposalContextTests
{
    [Fact]
    public async Task StreamDisposal_DoesNotRequireTheCallersSynchronizationContext()
    {
        // No physical output is created: only the public provider transaction is exercised.
        var target = Path.Combine(AppContext.BaseDirectory, $"synthetic-disposal-{Guid.NewGuid():N}.pdf");
        var provider = new DisposalFactory();
        var context = new QueuedSynchronizationContext();
        var previousContext = SynchronizationContext.Current;
        Task<OperationOutcome<int, AtomicExportValidationIssue, AtomicExportFailure>> operation;
        bool reachedDisposal;
        bool operationWasPending;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            operation = new AtomicExportExecutor(provider).ExecuteAsync(target, (output, _) =>
            {
                output.WriteByte(7);
                return ValueTask.FromResult(23);
            });
            reachedDisposal = provider.Output.DisposalStarted;
            operationWasPending = !operation.IsCompleted;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        // Deliberately complete the genuinely pending DisposeAsync outside the captured
        // context. Unlike Task.Run(no-op), this cannot finish before its await is registered.
        // Running without any context also prevents xUnit's caller context affecting the test.
        int capturedPosts;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            provider.Output.CompleteDisposal();
            capturedPosts = context.PostCount;
            // Always settle the old, incorrect implementation before asserting failure.
            // A failed regression leaves no parked worker or uncompleted export behind.
            context.Drain();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
        var result = await operation.WaitAsync(TimeSpan.FromSeconds(5));

        reachedDisposal.Should().BeTrue("rendering and flushing finish synchronously before disposal");
        operationWasPending.Should().BeTrue("the disposal task was incomplete when the executor awaited it");
        capturedPosts.Should().Be(0, "export cleanup must not require a blocked UI context to be pumped");
        result.Status.Should().Be(OperationStatus.Completed);
        result.Value.Should().Be(23);
        provider.Committed.Should().BeTrue();
        provider.DisposeCount.Should().Be(1);
        provider.Output.CanWrite.Should().BeFalse();
    }

    private sealed class DisposalFactory : IAtomicExportTransactionFactory, IAtomicExportTransaction
    {
        public ControlledDisposalStream Output { get; } = new();
        public string TemporaryPath { get; private set; } = string.Empty;
        public bool Committed { get; private set; }
        public int DisposeCount { get; private set; }
        public IAtomicExportTransaction Create(string destinationPath, string temporaryExtension)
        {
            TemporaryPath = destinationPath + ".stage" + temporaryExtension;
            return this;
        }
        public Stream OpenWrite(bool useAsync) => Output;
        public void Commit(Action validateDestination)
        {
            validateDestination();
            if (Output.CanWrite) throw new InvalidOperationException("Publication preceded stream disposal.");
            Committed = true;
        }
        public void Dispose() => DisposeCount++;
    }

    private sealed class ControlledDisposalStream : MemoryStream
    {
        // Intentionally inline continuations: completing outside the captured context
        // synchronously exposes whether the implicit disposal await posts back to it.
        private readonly TaskCompletionSource _disposed = new();
        public bool DisposalStarted { get; private set; }
        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
        public override ValueTask DisposeAsync()
        {
            DisposalStarted = true;
            return new ValueTask(_disposed.Task);
        }
        public void CompleteDisposal()
        {
            base.Dispose(disposing: true);
            _disposed.TrySetResult();
        }
    }

    private sealed class QueuedSynchronizationContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _pending = new();
        public int PostCount { get; private set; }
        public override void Post(SendOrPostCallback callback, object? state)
        {
            PostCount++;
            _pending.Enqueue((callback, state));
        }
        public void Drain()
        {
            while (_pending.TryDequeue(out var pending)) pending.Callback(pending.State);
        }
    }
}
