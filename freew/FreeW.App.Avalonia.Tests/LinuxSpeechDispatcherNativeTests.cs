using FluentAssertions;
using FreeW.App.Avalonia;

namespace FreeW.App.Avalonia.Tests;

public sealed class LinuxSpeechDispatcherNativeTests
{
    [Fact]
    public async Task PrivateDispatcherSupportsPauseResumeCompletionAndCancel()
    {
        if (Environment.GetEnvironmentVariable("FREEW_TEST_SPEECH_DISPATCHER") != "1") return;
        LinuxSpeechDispatcherProcess.CanConnect().Should().BeTrue();
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (var speech = LinuxSpeechDispatcherProcess.TryStart(
                   string.Join(" ", Enumerable.Repeat("FreeW reads this document aloud using the system speech service.", 4)),
                   () => completed.TrySetResult()))
        {
            speech.Should().NotBeNull();
            await speech!.Started.WaitAsync(TimeSpan.FromSeconds(30));
            speech!.TryPause().Should().BeTrue();
            await speech.Paused.WaitAsync(TimeSpan.FromSeconds(30));
            speech.TryResume().Should().BeTrue();
            await speech.Resumed.WaitAsync(TimeSpan.FromSeconds(30));
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(45));
            speech.HasExited.Should().BeTrue();
            speech.WasCancelled.Should().BeFalse("the dispatcher must finish synthesis, not cancel it");
        }

        var cancelledCompletion = 0;
        using var cancelled = LinuxSpeechDispatcherProcess.TryStart(
            "This utterance is cancelled before it finishes speaking.", () => Interlocked.Increment(ref cancelledCompletion));
        cancelled.Should().NotBeNull();
        cancelled!.Kill();
        cancelled.HasExited.Should().BeTrue();
        cancelledCompletion.Should().Be(0);
    }
}
