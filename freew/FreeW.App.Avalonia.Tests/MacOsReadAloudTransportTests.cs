using System.Diagnostics;
using System.Text;
using FluentAssertions;
using FreeW.App.Avalonia;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsReadAloudTransportTests
{
    [Fact]
    public void MacOs_say_receives_document_text_only_over_utf8_stdin()
    {
        var text = "--not-an-option café 日本語 😀\n" + new string('界', 300_000);
        ProcessStartInfo? startInfo = null;
        var child = new RecordingChild();
        var runner = new AvaloniaSpeechEngine.ProcessSpeechRunner((info, _) =>
        {
            startInfo = info;
            return child;
        });

        using var process = runner.Start(AvaloniaSpeechEngine.CreateMacOsBackend(), text, () => { });

        startInfo.Should().NotBeNull();
        startInfo!.FileName.Should().Be("/usr/bin/say");
        startInfo.ArgumentList.Should().Equal("-f", "-");
        startInfo.RedirectStandardInput.Should().BeTrue();
        startInfo.StandardInputEncoding.Should().BeOfType<UTF8Encoding>();
        startInfo.StandardInputEncoding!.GetPreamble().Should().BeEmpty();
        child.Started.Should().BeTrue();
        child.Input.Should().Be(text);
        process.SupportsPause.Should().BeTrue();
    }

    [Fact]
    public void Other_redirected_backends_keep_their_default_input_encoding()
    {
        ProcessStartInfo? startInfo = null;
        var runner = new AvaloniaSpeechEngine.ProcessSpeechRunner((info, _) =>
        {
            startInfo = info;
            return new RecordingChild();
        });

        using var process = runner.Start(
            new AvaloniaSpeechEngine.SpeechBackend("powershell.exe", [], WriteTextToStandardInput: true),
            "café", () => { });

        startInfo!.RedirectStandardInput.Should().BeTrue();
        startInfo.StandardInputEncoding.Should().BeNull();
    }

    [Fact]
    public void Stopping_a_macOs_utterance_reaps_the_child_and_suppresses_late_completion()
    {
        var child = new RecordingChild();
        Action? exited = null;
        var runner = new AvaloniaSpeechEngine.ProcessSpeechRunner((_, onExited) =>
        {
            exited = onExited;
            return child;
        });
        using var engine = new AvaloniaSpeechEngine(
            _ => AvaloniaSpeechEngine.CreateMacOsBackend(), action => action(), runner);
        var completions = 0;

        engine.SpeakAsync("-text", () => completions++);
        engine.Stop();
        exited!.Invoke();

        child.Killed.Should().BeTrue();
        child.Disposed.Should().BeTrue();
        completions.Should().Be(0);
    }

    [Fact]
    public void Completing_a_macOs_utterance_disposes_the_child_and_advances_once()
    {
        var child = new RecordingChild();
        Action? exited = null;
        var runner = new AvaloniaSpeechEngine.ProcessSpeechRunner((_, onExited) =>
        {
            exited = onExited;
            return child;
        });
        using var engine = new AvaloniaSpeechEngine(
            _ => AvaloniaSpeechEngine.CreateMacOsBackend(), action => action(), runner);
        var completions = 0;

        engine.SpeakAsync("Hello", () => completions++);
        child.Exited = true;
        exited!.Invoke();
        exited.Invoke();

        child.Disposed.Should().BeTrue();
        child.Killed.Should().BeFalse();
        completions.Should().Be(1);
    }

    private sealed class RecordingChild : AvaloniaSpeechEngine.IPlatformSpeechProcess
    {
        public bool Started { get; private set; }
        public bool Killed { get; private set; }
        public bool Disposed { get; private set; }
        public bool Exited { get; set; }
        public string? Input { get; private set; }
        public int? ProcessId => null;
        public bool SupportsPause => true;
        public bool HasExited => Exited || Killed;
        public bool Start() => Started = true;
        public void WriteStandardInput(string text) => Input = text;
        public void Kill() => Killed = true;
        public bool TryPause() => true;
        public bool TryResume() => true;
        public void Dispose() => Disposed = true;
    }
}
