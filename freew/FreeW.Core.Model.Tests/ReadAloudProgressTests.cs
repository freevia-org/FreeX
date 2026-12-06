namespace FreeW.Core.Model.Tests;

public sealed class ReadAloudProgressTests
{
    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(1, 2, true)]
    [InlineData(3, 1, true)]
    [InlineData(0, 4, true)]
    [InlineData(-1, 1, false)]
    [InlineData(0, 0, false)]
    [InlineData(0, -1, false)]
    [InlineData(2, 1, false)]
    [InlineData(1, 1, false)]
    [InlineData(0, 2, false)]
    [InlineData(4, 1, false)]
    [InlineData(int.MaxValue, 1, false)]
    [InlineData(0, int.MaxValue, false)]
    public void RangesArePositiveBoundedUtf16AndDoNotSplitSurrogatePairs(int start, int length, bool valid) =>
        new SpeechProgressRange(start, length).IsValidFor("a🙂b").Should().Be(valid);

    [Fact]
    public void OptionalEngineProgressCarriesExactAdmittedIdentityAndQueueIndex()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine); var scope = Scope();
        var seen = new List<ReadAloudProgress>(); controller.SegmentProgress += seen.Add;
        controller.Start(scope); engine.Progress(0, new(1, 2));
        engine.ProgressSpeakCount.Should().Be(1); engine.LegacySpeakCount.Should().Be(0);
        seen.Should().Equal(new ReadAloudProgress(scope, 0, new(47, "a🙂b"), new(1, 2)));
        controller.MoveNext().Should().BeTrue(); engine.Progress(1, new(0, 1));
        seen.Last().Scope.Should().BeSameAs(scope); seen.Last().SegmentIndex.Should().Be(1);
        seen.Last().Segment.Should().Be(new ReadAloudSegment(99, "a🙂b"));
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(1, 1)]
    [InlineData(-1, 1)]
    [InlineData(0, 0)]
    [InlineData(0, int.MaxValue)]
    public void InvalidRangesDoNotReachSubscribersOrConsultTheSource(int start, int length)
    {
        var checks = 0; var engine = new Engine(); var controller = new ReadAloudController(engine);
        var seen = new List<ReadAloudProgress>(); controller.SegmentProgress += seen.Add;
        controller.Start(Scope(() => { checks++; return true; })); var before = checks;
        engine.Progress(0, new(start, length));
        seen.Should().BeEmpty(); checks.Should().Be(before); controller.State.Should().Be(ReadAloudState.Playing);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("restart")]
    [InlineData("next")]
    [InlineData("pause")]
    [InlineData("complete")]
    public void StaleOrPausedProgressDoesNotConsultASourceOrReachSubscribers(string change)
    {
        var checks = 0; var engine = new Engine(); var controller = new ReadAloudController(engine);
        var scope = Scope(() => { checks++; return true; }); var seen = new List<ReadAloudProgress>();
        controller.SegmentProgress += seen.Add; controller.Start(scope);
        switch (change)
        {
            case "stop": controller.Stop(); break;
            case "restart": controller.Start(scope); break;
            case "next": controller.MoveNext(); break;
            case "pause": controller.Pause(); break;
            default: engine.Complete(0); break;
        }
        var before = checks; engine.Progress(0, new(0, 1));
        seen.Should().BeEmpty(); checks.Should().Be(before);
    }

    [Fact]
    public void ACurrentProgressRangeStopsAnInvalidatedSourceBeforeAnySubscriber()
    {
        var current = true; var engine = new Engine(); var controller = new ReadAloudController(engine);
        var seen = new List<ReadAloudProgress>(); controller.SegmentProgress += seen.Add;
        controller.Start(Scope(() => current)); current = false; engine.Progress(0, new(0, 1));
        seen.Should().BeEmpty(); controller.State.Should().Be(ReadAloudState.Stopped);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("replace")]
    [InlineData("restart-same-scope")]
    [InlineData("previous")]
    [InlineData("invalidate")]
    public void EachProgressSubscriberIsFencedAgainstAnEarlierReentrantSubscriber(string change)
    {
        var current = true; var engine = new Engine(); var controller = new ReadAloudController(engine);
        var scope = Scope(() => current); var calls = new List<string>();
        controller.SegmentProgress += progress =>
        {
            progress.Scope.Should().BeSameAs(scope); calls.Add("first");
            switch (change)
            {
                case "stop": controller.Stop(); break;
                case "replace": controller.Start(Scope()); break;
                case "restart-same-scope": controller.Start(scope); break;
                case "previous": controller.MovePrevious(); break;
                default: current = false; break;
            }
        };
        controller.SegmentProgress += _ => calls.Add("second");
        controller.Start(scope); engine.Progress(0, new(0, 1));
        calls.Should().Equal("first");
        if (change == "invalidate") controller.State.Should().Be(ReadAloudState.Stopped);
    }

    [Fact]
    public void SourceGuardReentrancyCannotRelabelOldProgressWithAnIdenticalNewScope()
    {
        var armed = false; var engine = new Engine(); var controller = new ReadAloudController(engine);
        var seen = new List<ReadAloudProgress>(); controller.SegmentProgress += seen.Add;
        controller.Start(Scope(() => { if (armed) { armed = false; controller.Start(Scope()); } return true; }));
        armed = true; engine.Progress(0, new(0, 1));
        seen.Should().BeEmpty(); engine.Spoken.Should().Equal("a🙂b", "a🙂b");
    }

    [Fact]
    public void ProgressIsIndependentOfExactlyOnceNaturalCompletion()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine);
        var seen = new List<ReadAloudProgress>(); controller.SegmentProgress += seen.Add;
        controller.Start(Scope()); engine.Progress(0, new(0, 1)); engine.Progress(0, new(1, 2));
        controller.CurrentSegmentIndex.Should().Be(0); engine.Complete(0); engine.Complete(0);
        controller.CurrentSegmentIndex.Should().Be(1); engine.Progress(1, new(3, 1)); engine.Complete(1);
        seen.Should().HaveCount(3); controller.State.Should().Be(ReadAloudState.Stopped);
        engine.Spoken.Should().Equal("a🙂b", "a🙂b");
    }

    [Fact]
    public void SynchronousProgressDuringSpeakAlreadyHasItsAdmittedScope()
    {
        var engine = new Engine { ProgressOnSpeak = new(0, 1) }; var controller = new ReadAloudController(engine);
        var scope = Scope(); var seen = new List<ReadAloudProgress>(); controller.SegmentProgress += seen.Add;
        controller.Start(scope);
        seen.Should().ContainSingle().Which.Should().Be(new ReadAloudProgress(scope, 0, scope.Segments[0], new(0, 1)));
    }

    private static ReadAloudScope Scope(Func<bool>? current = null) => new(
        [new(47, "a🙂b"), new(99, "a🙂b")], current ?? (() => true));

    private sealed class Engine : ISpeechProgressEngine
    {
        public List<string> Spoken { get; } = [];
        public List<Action<SpeechProgressRange>> ProgressCallbacks { get; } = [];
        public List<Action> Completions { get; } = [];
        public int LegacySpeakCount { get; private set; }
        public int ProgressSpeakCount { get; private set; }
        public SpeechProgressRange? ProgressOnSpeak { get; init; }
        public void SpeakAsync(string text, Action onCompleted)
        { LegacySpeakCount++; Spoken.Add(text); Completions.Add(onCompleted); ProgressCallbacks.Add(_ => { }); }
        public void SpeakAsync(string text, Action<SpeechProgressRange> onProgress, Action onCompleted)
        {
            ProgressSpeakCount++; Spoken.Add(text); Completions.Add(onCompleted); ProgressCallbacks.Add(onProgress);
            if (ProgressOnSpeak is { } range) onProgress(range);
        }
        public void Pause() { }
        public void Resume() { }
        public void Stop() { } // Retain callbacks to exercise queued/late delivery after cancellation.
        public void Progress(int index, SpeechProgressRange range) => ProgressCallbacks[index](range);
        public void Complete(int index) => Completions[index]();
    }
}
