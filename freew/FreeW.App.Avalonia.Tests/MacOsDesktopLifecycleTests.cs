using FreeW.App.Avalonia;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsDesktopLifecycleTests
{
    [Fact]
    public async Task Quit_InlineContinuationAfterCancellation_CanBeRequestedAgain()
    {
        using var gate = new SemaphoreSlim(1, 1);
        var attempts = 0;
        var shutdowns = 0;
        var lifecycle = new MacOsDesktopLifecycle<string>(
            () => shutdowns == 0 ? new[] { "document" } : Array.Empty<string>(),
            _ => Task.FromResult(++attempts > 1),
            () => { shutdowns++; return Task.CompletedTask; },
            gate);

        Task first;
        Task second;
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new InlinePostContext());
            first = lifecycle.RequestQuitAsync();
            second = lifecycle.RequestQuitAsync();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        await Task.WhenAll(first, second);
        attempts.Should().Be(2);
        shutdowns.Should().Be(1);
    }

    [Fact]
    public async Task Quit_CancelLeavesRemainingWindowsOpen_AndCanBeRequestedAgain()
    {
        using var gate = new SemaphoreSlim(1, 1);
        var windows = new List<string> { "first", "second", "third" };
        var closed = new List<string>();
        var cancel = true;
        var shutdowns = 0;
        var lifecycle = new MacOsDesktopLifecycle<string>(
            () => windows.ToArray(),
            window =>
            {
                if (window == "second" && cancel)
                    return Task.FromResult(false);
                closed.Add(window);
                windows.Remove(window);
                return Task.FromResult(true);
            },
            () => { shutdowns++; return Task.CompletedTask; },
            gate);

        await lifecycle.RequestQuitAsync();
        closed.Should().Equal("first");
        windows.Should().Equal("second", "third");
        shutdowns.Should().Be(0);

        cancel = false;
        await lifecycle.RequestQuitAsync();
        closed.Should().Equal("first", "second", "third");
        windows.Should().BeEmpty();
        shutdowns.Should().Be(1);
    }

    [Fact]
    public async Task Quit_ReentrantRequestsShareDecision_AndWaitForActivation()
    {
        using var gate = new SemaphoreSlim(0, 1);
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var shutdowns = 0;
        var lifecycle = new MacOsDesktopLifecycle<string>(
            () => new[] { "document" },
            _ => { calls++; return decision.Task; },
            () => { shutdowns++; return Task.CompletedTask; },
            gate);

        var first = lifecycle.RequestQuitAsync();
        var second = lifecycle.RequestQuitAsync();
        first.Should().BeSameAs(second);
        calls.Should().Be(0);
        gate.Release();
        decision.SetResult(true);
        await Task.WhenAll(first, second);
        calls.Should().Be(1);
        shutdowns.Should().Be(1);
    }

    [Fact]
    public async Task Quit_CloseFailureDoesNotForceShutdown_AndReleasesActivationGate()
    {
        using var gate = new SemaphoreSlim(1, 1);
        var shutdowns = 0;
        var lifecycle = new MacOsDesktopLifecycle<string>(
            () => new[] { "document" },
            _ => Task.FromException<bool>(new InvalidOperationException("close failed")),
            () => { shutdowns++; return Task.CompletedTask; },
            gate);

        Func<Task> quit = lifecycle.RequestQuitAsync;
        await quit.Should().ThrowAsync<InvalidOperationException>();
        shutdowns.Should().Be(0);
        gate.CurrentCount.Should().Be(1);
    }

    [Fact]
    public void Reopen_ActivatesExistingWindowOrCreatesOneAfterLastClose()
    {
        var existing = new WindowState { Visible = true, Active = true };
        var created = 0;
        var shown = 0;
        var activated = new List<WindowState>();
        WindowState Create() { created++; return new WindowState(); }
        void Show(WindowState window) { shown++; window.Visible = true; }
        void Reopen(IReadOnlyList<WindowState> windows) =>
            MacOsDocumentReopen.Open(windows, w => w.Active, w => w.Visible, Create, Show, activated.Add);

        Reopen(new[] { existing });
        created.Should().Be(0);
        shown.Should().Be(0);
        activated.Should().Equal(existing);

        Reopen(Array.Empty<WindowState>());
        created.Should().Be(1);
        shown.Should().Be(1);
        activated.Should().HaveCount(2);
        activated[1].Visible.Should().BeTrue();
    }

    private sealed class WindowState
    {
        public bool Visible { get; set; }
        public bool Active { get; set; }
    }

    private sealed class InlinePostContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => callback(state);
    }
}
