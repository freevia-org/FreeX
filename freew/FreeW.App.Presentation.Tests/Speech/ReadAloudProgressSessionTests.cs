using FreeW.App.Presentation.Speech;

namespace FreeW.App.Presentation.Tests.Speech;

public sealed class ReadAloudProgressSessionTests
{
    [Fact]
    public void ProgressRetainsTheExactOuterScopeAndQueuePositionAcrossSettings()
    {
        var scope = Scope(); var first = new Engine(); var replacement = new Engine();
        var engines = new Queue<Engine>([first, replacement]); var seen = new List<ReadAloudProgress>();
        using var session = Session(() => scope, _ => engines.Dequeue()); session.SegmentProgress += seen.Add;
        session.Start(); first.Progress(0, new(0, 1)); session.MoveNext(); first.Progress(1, new(1, 2));
        session.ApplySettingsAndContinue(new ReadAloudSettings(Rate: 2)); replacement.Progress(0, new(3, 1));
        seen.Select(item => item.Scope).Should().OnlyContain(item => ReferenceEquals(item, scope));
        seen.Select(item => item.SegmentIndex).Should().Equal(0, 1, 1);
        seen.Select(item => item.Segment.ParagraphIndex).Should().Equal(47, 99, 99);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("replace")]
    [InlineData("restart-same-scope")]
    [InlineData("previous")]
    [InlineData("invalidate")]
    public void SessionSubscribersCannotReinterpretProgressAfterAnEarlierObserverChangesPlayback(string change)
    {
        var current = true; var original = Scope(() => current); var capture = original; var engine = new Engine();
        using var session = Session(() => capture, _ => engine); var calls = new List<string>();
        session.SegmentProgress += progress =>
        {
            progress.Scope.Should().BeSameAs(original); calls.Add("first");
            switch (change)
            {
                case "stop": session.Stop(); break;
                case "replace": capture = Scope(); session.Start(); break;
                case "restart-same-scope": session.Start(); break;
                case "previous": session.MovePrevious(); break;
                default: current = false; break;
            }
        };
        session.SegmentProgress += _ => calls.Add("second");
        session.Start(); engine.Progress(0, new(0, 1));
        calls.Should().Equal("first");
        if (change == "invalidate") session.IsActive.Should().BeFalse();
    }

    [Fact]
    public void PausedSettingsStaySilentAndLateOldEngineProgressNeverTouchesItsGuard()
    {
        var checks = 0; var scope = Scope(() => { checks++; return true; });
        var first = new Engine(); var replacement = new Engine(); var engines = new Queue<Engine>([first, replacement]);
        using var session = Session(() => scope, _ => engines.Dequeue()); var seen = new List<ReadAloudProgress>();
        session.SegmentProgress += seen.Add; session.Start(); session.Pause();
        session.ApplySettingsAndContinue(new ReadAloudSettings(Rate: 2)); replacement.Spoken.Should().BeEmpty();
        var before = checks; first.Progress(0, new(0, 1)); checks.Should().Be(before); seen.Should().BeEmpty();
        session.Resume().Should().BeTrue(); replacement.Progress(0, new(1, 2));
        seen.Should().ContainSingle().Which.Scope.Should().BeSameAs(scope);
        session.Dispose(); before = checks; replacement.Progress(0, new(0, 1));
        checks.Should().Be(before); seen.Should().HaveCount(1);
    }

    private static ReadAloudScope Scope(Func<bool>? current = null) => new(
        [new(47, "a🙂b"), new(99, "a🙂b")], current ?? (() => true));

    private static ReadAloudSession Session(Func<ReadAloudScope?> capture, Func<ReadAloudSettings, ISpeechEngine> engine) => new(
        new ReadAloudSessionPorts(() => throw new InvalidOperationException("No body fallback"), () => 0, engine, CaptureScope: capture));

    private sealed class Engine : ISpeechProgressEngine, IDisposable
    {
        public List<string> Spoken { get; } = [];
        public List<Action<SpeechProgressRange>> Callbacks { get; } = [];
        public void SpeakAsync(string text, Action onCompleted) { Spoken.Add(text); Callbacks.Add(_ => { }); }
        public void SpeakAsync(string text, Action<SpeechProgressRange> onProgress, Action onCompleted)
        { Spoken.Add(text); Callbacks.Add(onProgress); }
        public void Pause() { }
        public void Resume() { }
        public void Stop() { }
        public void Dispose() { }
        public void Progress(int index, SpeechProgressRange range) => Callbacks[index](range);
    }
}
