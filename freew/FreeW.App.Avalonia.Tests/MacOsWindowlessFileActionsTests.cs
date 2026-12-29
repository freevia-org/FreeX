using FreeW.App.Avalonia;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsWindowlessFileActionsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingWindow_UsesItsWorkflowWithoutCreatingOrClosing(bool open)
    {
        var existing = new WindowState();
        var newCalls = 0;
        var openCalls = 0;
        await MacOsWindowlessFileActions.ExecuteAsync(
            open, () => existing,
            () => throw new InvalidOperationException("Unexpected window"),
            _ => throw new InvalidOperationException("Unexpected show"),
            window => { window.Should().BeSameAs(existing); newCalls++; },
            window => { window.Should().BeSameAs(existing); openCalls++; return Task.FromResult(false); },
            _ => true,
            _ => throw new InvalidOperationException("Unexpected close"));

        newCalls.Should().Be(open ? 0 : 1);
        openCalls.Should().Be(open ? 1 : 0);
    }

    [Fact]
    public async Task NewWithoutWindows_ShowsOneBlankWindow()
    {
        var window = new WindowState();
        var shown = 0;
        await MacOsWindowlessFileActions.ExecuteAsync<WindowState>(
            false, () => null, () => window, _ => shown++,
            _ => throw new InvalidOperationException("Already blank"),
            _ => throw new InvalidOperationException("Unexpected open"),
            _ => true,
            _ => throw new InvalidOperationException("Unexpected close"));
        shown.Should().Be(1);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 0)]
    public async Task OpenWithoutWindows_ClosesOnlyUntouchedCanceledOwner(
        bool selected, bool editedWhilePicking, int expectedCloses)
    {
        var window = new WindowState();
        var picker = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var shown = 0;
        var closed = 0;
        var task = MacOsWindowlessFileActions.ExecuteAsync<WindowState>(
            true, () => null, () => window, _ => shown++,
            _ => throw new InvalidOperationException("Unexpected new"),
            _ => picker.Task, w => !w.Edited,
            _ => { closed++; return Task.FromResult(true); });

        shown.Should().Be(1);
        window.Edited = editedWhilePicking;
        picker.SetResult(selected);
        await task;
        closed.Should().Be(expectedCloses);
    }

    private sealed class WindowState
    {
        public bool Edited { get; set; }
    }
}
