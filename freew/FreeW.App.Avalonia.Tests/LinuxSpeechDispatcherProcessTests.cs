using FluentAssertions;
using FreeW.App.Avalonia;

namespace FreeW.App.Avalonia.Tests;

public sealed class LinuxSpeechDispatcherProcessTests
{
    [Fact]
    public async Task ControlEventsDoNotCompleteAndCancelUsesNativeOrdinal()
    {
        var api = new FakeDispatcher();
        var completions = 0;
        using var speech = LinuxSpeechDispatcherProcess.TryStart("Hello", () => completions++, api);
        api.Notify!(1, 2, 0);
        await speech!.Started;
        api.Notify!(1, 2, 3);
        await speech.Paused;
        api.Notify!(1, 2, 4);
        await speech.Resumed;
        completions.Should().Be(0);
        api.Notify!(1, 2, 2);
        speech.WasCancelled.Should().BeTrue();
        completions.Should().Be(1);
    }

    [Fact]
    public void OwnsConnectionAndCompletesOnlyOnce()
    {
        var api = new FakeDispatcher();
        var completions = 0;
        using var speech = LinuxSpeechDispatcherProcess.TryStart("Hello", () => completions++, api);
        speech.Should().NotBeNull();
        api.Text.Should().Be("Hello");
        speech!.SupportsPause.Should().BeTrue();
        speech.TryPause().Should().BeTrue();
        speech.TryPause().Should().BeFalse();
        speech.TryResume().Should().BeTrue();
        api.Notify!(1, 2, 1);
        api.Notify!(1, 2, 3);
        completions.Should().Be(1);
        speech.HasExited.Should().BeTrue();
        speech.TryPause().Should().BeFalse();
        speech.Dispose();
        api.Closed.Should().Be(1);
        api.Cancelled.Should().Be(0);
    }

    [Fact]
    public void StopCancelsOnlyOwnedConnectionAndSuppressesLateCompletion()
    {
        var api = new FakeDispatcher();
        var completions = 0;
        using var speech = LinuxSpeechDispatcherProcess.TryStart("Hello", () => completions++, api);
        speech!.Kill();
        api.Notify!(1, 2, 3);
        speech.Kill();
        api.Cancelled.Should().Be(1);
        completions.Should().Be(0);
    }

    [Fact]
    public void FailedSubmissionClosesConnection()
    {
        var api = new FakeDispatcher { FailSay = true };
        LinuxSpeechDispatcherProcess.TryStart("Hello", () => { }, api).Should().BeNull();
        api.Closed.Should().Be(1);
    }

    private sealed class FakeDispatcher : LinuxSpeechDispatcherProcess.IDispatcherApi
    {
        public LinuxSpeechDispatcherProcess.Notification? Notify;
        public string? Text;
        public bool FailSay;
        public int Closed, Cancelled;
        public nint Open() => 42;
        public void Close(nint connection) { connection.Should().Be((nint)42); Closed++; }
        public bool EnableCompletion(nint connection, LinuxSpeechDispatcherProcess.Notification callback)
        {
            connection.Should().Be((nint)42);
            Notify = callback;
            return true;
        }
        public int Say(nint connection, string text) { Text = text; return FailSay ? -1 : 1; }
        public int Pause(nint connection) { connection.Should().Be((nint)42); return 0; }
        public int Resume(nint connection) { connection.Should().Be((nint)42); return 0; }
        public int Cancel(nint connection) { connection.Should().Be((nint)42); Cancelled++; return 0; }
    }
}
