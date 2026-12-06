namespace FreeW.Core.Model.Tests;

public sealed class ReadAloudScopeTests
{
    [Fact]
    public void CaptureIsReadOnlyAndPreservesExactTextAndDistinctSuppliedLocations()
    {
        var source = new List<ReadAloudSegment> { new(47, "  same "), new(99, "same") };
        var scope = new ReadAloudScope(source, () => true);
        source[0] = new(0, "replacement"); source.Clear();
        scope.Segments.Should().Equal(new ReadAloudSegment(47, "  same "), new ReadAloudSegment(99, "same"));
        var mutate = () => ((IList<ReadAloudSegment>)scope.Segments)[0] = new(0, "mutation");
        mutate.Should().Throw<NotSupportedException>();
        var engine = new Engine(); var controller = new ReadAloudController(engine);
        controller.Start(scope); engine.Complete(0); engine.Complete(1);
        engine.Spoken.Should().Equal("  same ", "same"); controller.State.Should().Be(ReadAloudState.Stopped);
    }

    [Fact]
    public void AnInvalidInitialScopeDoesNotEnqueueAnything()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine);
        controller.Start(Scope(() => false));
        engine.Spoken.Should().BeEmpty(); controller.State.Should().Be(ReadAloudState.Stopped);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("previous")]
    [InlineData("next")]
    [InlineData("completion")]
    public void SourceCurrencyIsCheckedBeforeEveryTransportAndAutomaticEnqueue(string action)
    {
        var current = true; var engine = new Engine(); var controller = new ReadAloudController(engine);
        controller.Start(Scope(() => current));
        if (action == "resume") controller.Pause().Should().BeTrue();
        current = false;
        switch (action)
        {
            case "pause": controller.Pause().Should().BeFalse(); break;
            case "resume": controller.Resume().Should().BeFalse(); break;
            case "previous": controller.MovePrevious().Should().BeFalse(); break;
            case "next": controller.MoveNext().Should().BeFalse(); break;
            default: engine.Complete(0); break;
        }
        engine.Spoken.Should().Equal("selected suffix");
        controller.State.Should().Be(ReadAloudState.Stopped); controller.Segments.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NextAtFiniteScopeEndStillRetiresAnInvalidSource(bool initiallyPaused)
    {
        var current = true;
        var engine = new Engine();
        var controller = new ReadAloudController(engine);
        controller.Start(new ReadAloudScope([new(41, "only selected text")], () => current),
            initiallyPaused: initiallyPaused);

        controller.CanMoveNext.Should().BeFalse();
        controller.MoveNext().Should().BeFalse();
        controller.State.Should().Be(initiallyPaused ? ReadAloudState.Paused : ReadAloudState.Playing);
        var spokenBefore = engine.Spoken.ToArray();

        current = false;
        controller.MoveNext().Should().BeFalse();
        controller.State.Should().Be(ReadAloudState.Stopped);
        controller.Segments.Should().BeEmpty();
        engine.Spoken.Should().Equal(spokenBefore);
    }

    [Fact]
    public void SegmentStartedCanStopBeforeTheEngineReceivesTheSegment()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine);
        controller.SegmentStarted += _ => controller.Stop();
        controller.Start(Scope());
        engine.Spoken.Should().BeEmpty(); controller.State.Should().Be(ReadAloudState.Stopped);
    }

    [Theory]
    [InlineData("state")]
    [InlineData("segment")]
    public void ReentrantStartDoesNotEnqueueTheSupersededScopeAfterItsReplacement(string callback)
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine); var once = false;
        void Replace()
        {
            if (once) return; once = true;
            controller.Start(new ReadAloudScope([new(88, "replacement")], () => true));
        }
        if (callback == "state") controller.StateChanged += () => { if (controller.State == ReadAloudState.Playing) Replace(); };
        else controller.SegmentStarted += _ => Replace();
        controller.Start(Scope());
        engine.Spoken.Should().Equal("replacement"); controller.CurrentSegmentIndex.Should().Be(0);
    }

    [Fact]
    public void CurrencyChangingInsideSegmentStartedPreventsTheEnqueue()
    {
        var current = true; var engine = new Engine(); var controller = new ReadAloudController(engine);
        controller.SegmentStarted += _ => current = false;
        controller.Start(Scope(() => current));
        engine.Spoken.Should().BeEmpty(); controller.State.Should().Be(ReadAloudState.Stopped);
    }

    [Fact]
    public void AReentrantCurrencyGuardCannotResurrectAStoppedRun()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine); var once = false;
        controller.Start(Scope(() => { if (!once) { once = true; controller.Stop(); } return true; }));
        engine.Spoken.Should().BeEmpty(); controller.State.Should().Be(ReadAloudState.Stopped);
    }

    [Fact]
    public void OldRunCompletionCannotAdvanceTheNewScopeOrEvenCallItsSourceGuard()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine); var guardCalls = 0;
        controller.Start(Scope());
        controller.Start(new ReadAloudScope([new(7, "new one"), new(8, "new two")], () => { guardCalls++; return true; }));
        var before = guardCalls; engine.Complete(0);
        engine.Spoken.Should().Equal("selected suffix", "new one"); guardCalls.Should().Be(before);
        controller.CurrentSegmentIndex.Should().Be(0);
    }

    [Fact]
    public void OldUtteranceCompletionAfterNextCannotSkipAnotherCapturedSlice()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine); controller.Start(Scope());
        controller.MoveNext().Should().BeTrue(); engine.Complete(0);
        engine.Spoken.Should().Equal("selected suffix", "current"); controller.CurrentSegmentIndex.Should().Be(1);
    }

    [Fact]
    public void DuplicateNaturalCompletionAdvancesExactlyOnce()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine); controller.Start(Scope());
        engine.Complete(0); engine.Complete(0);
        engine.Spoken.Should().Equal("selected suffix", "current"); controller.CurrentSegmentIndex.Should().Be(1);
    }

    [Fact]
    public void StopInvalidatesCallbacksBeforeCallingAnEngineThatCompletesSynchronouslyOnCancel()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine); controller.Start(Scope());
        engine.OnStop = () => engine.Complete(0); controller.Stop();
        engine.Spoken.Should().Equal("selected suffix"); controller.State.Should().Be(ReadAloudState.Stopped);
    }

    [Fact]
    public void CompletionWhilePausedIsHeldAndConsumedOnceWhenResumed()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine); controller.Start(Scope());
        controller.Pause().Should().BeTrue(); engine.Complete(0);
        controller.State.Should().Be(ReadAloudState.Paused); engine.Spoken.Should().Equal("selected suffix");
        controller.Resume().Should().BeTrue();
        engine.Spoken.Should().Equal("selected suffix", "current"); controller.CurrentSegmentIndex.Should().Be(1);
        engine.Complete(0); engine.Spoken.Should().Equal("selected suffix", "current");
    }

    [Fact]
    public void InitiallyPausedScopeDoesNotSpeakOrRequireNativeResumeUntilExplicitlyResumed()
    {
        var engine = new Engine { SupportsPause = false }; var controller = new ReadAloudController(engine);
        controller.Start(Scope(), 1, initiallyPaused: true);
        controller.State.Should().Be(ReadAloudState.Paused); engine.Spoken.Should().BeEmpty();
        controller.CanResume.Should().BeTrue(); controller.Resume().Should().BeTrue();
        engine.Spoken.Should().Equal("current"); engine.ResumeCount.Should().Be(0); engine.PauseCount.Should().Be(0);
    }

    [Fact]
    public void PreviousAndNextStayInsideTheCapturedBoundaryIncludingPausedNavigation()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine); controller.Start(Scope());
        controller.MovePrevious().Should().BeTrue(); controller.Pause(); controller.MoveNext().Should().BeTrue();
        controller.State.Should().Be(ReadAloudState.Playing); controller.MoveNext().Should().BeTrue();
        controller.MoveNext().Should().BeFalse(); engine.Complete(3);
        engine.Spoken.Should().Equal("selected suffix", "selected suffix", "current", "last prefix");
        controller.State.Should().Be(ReadAloudState.Stopped); controller.Segments.Should().BeEmpty();
    }

    [Fact]
    public void FailedNativePauseAndResumeDoNotClaimAChangedState()
    {
        var engine = new Engine { PauseSucceeds = false }; var controller = new ReadAloudController(engine); controller.Start(Scope());
        controller.Pause().Should().BeFalse(); controller.State.Should().Be(ReadAloudState.Playing);
        engine.PauseSucceeds = true; controller.Pause().Should().BeTrue(); engine.ResumeSucceeds = false;
        controller.Resume().Should().BeFalse(); controller.State.Should().Be(ReadAloudState.Paused);
    }

    [Theory]
    [InlineData("state")]
    [InlineData("segment")]
    public void ReentrantPauseBeforeInitialEnqueueRemainsSilentUntilResume(string callback)
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine); var once = false;
        void PauseOnce() { if (once) return; once = true; controller.Pause().Should().BeTrue(); }
        if (callback == "state") controller.StateChanged += () => { if (controller.State == ReadAloudState.Playing) PauseOnce(); };
        else controller.SegmentStarted += _ => PauseOnce();
        controller.Start(Scope());
        engine.Spoken.Should().BeEmpty(); controller.State.Should().Be(ReadAloudState.Paused);
        controller.Resume().Should().BeTrue(); engine.Spoken.Should().Equal("selected suffix"); engine.ResumeCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReentrantPauseDuringResumeKeepsStagedOrCompletedSpeechSilent(bool completed)
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine);
        if (completed)
        {
            controller.Start(Scope()); controller.Pause().Should().BeTrue(); engine.Complete(0);
        }
        else controller.Start(Scope(), 1, initiallyPaused: true);
        engine.SupportsPause = false;
        var initialPauseCalls = engine.PauseCount; var once = false;
        controller.StateChanged += () =>
        {
            if (controller.State != ReadAloudState.Playing || once) return;
            once = true; controller.Pause().Should().BeTrue("no utterance exists to suspend at this transition");
        };
        controller.Resume().Should().BeFalse(); controller.State.Should().Be(ReadAloudState.Paused);
        engine.PauseCount.Should().Be(initialPauseCalls); engine.ResumeCount.Should().Be(0);
        engine.Spoken.Should().Equal(completed ? ["selected suffix"] : []);
        controller.Resume().Should().BeTrue();
        engine.Spoken.Should().Equal(completed ? ["selected suffix", "current"] : ["current"]);
        engine.ResumeCount.Should().Be(0);
    }

    [Fact]
    public void NaturalCompletionInsideNativeResumeStillAllowsReentrantPauseBeforeTheNextEnqueue()
    {
        var engine = new Engine(); var controller = new ReadAloudController(engine);
        controller.Start(Scope()); controller.Pause().Should().BeTrue();
        engine.OnResume = () => engine.Complete(0); var once = false;
        controller.StateChanged += () =>
        {
            if (controller.State != ReadAloudState.Playing || once) return;
            once = true; controller.Pause().Should().BeTrue();
        };
        controller.Resume().Should().BeFalse(); controller.State.Should().Be(ReadAloudState.Paused);
        engine.PauseCount.Should().Be(1); engine.ResumeCount.Should().Be(1); engine.Spoken.Should().Equal("selected suffix");
        controller.Resume().Should().BeTrue(); engine.Spoken.Should().Equal("selected suffix", "current");
        engine.ResumeCount.Should().Be(1);
    }

    private static ReadAloudScope Scope(Func<bool>? current = null) => new(
        [new(41, "selected suffix"), new(90, "current"), new(99, "last prefix")], current ?? (() => true));

    private sealed class Engine : ISpeechEngine
    {
        public List<string> Spoken { get; } = [];
        public List<Action> Callbacks { get; } = [];
        public bool SupportsPause { get; set; } = true;
        public bool PauseSucceeds { get; set; } = true;
        public bool ResumeSucceeds { get; set; } = true;
        public int PauseCount { get; private set; }
        public int ResumeCount { get; private set; }
        public Action? OnStop { get; set; }
        public Action? OnResume { get; set; }
        public void SpeakAsync(string text, Action onCompleted) { Spoken.Add(text); Callbacks.Add(onCompleted); }
        public void Pause() => PauseCount++;
        public void Resume() => ResumeCount++;
        public bool TryPause() { PauseCount++; return PauseSucceeds; }
        public bool TryResume() { ResumeCount++; var callback = OnResume; OnResume = null; callback?.Invoke(); return ResumeSucceeds; }
        public void Stop() { var callback = OnStop; OnStop = null; callback?.Invoke(); }
        public void Complete(int index) => Callbacks[index](); // Deliberately retain late/duplicate callbacks.
    }
}
