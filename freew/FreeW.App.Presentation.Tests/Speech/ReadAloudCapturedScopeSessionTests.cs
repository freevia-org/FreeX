using FreeW.App.Presentation.Speech;

namespace FreeW.App.Presentation.Tests.Speech;

public sealed class ReadAloudCapturedScopeSessionTests
{
    [Fact]
    public void CaptureRunsAfterPrepareAndBeforeEngineWithoutReadingEitherLegacyProvider()
    {
        var calls = new List<string>(); var engine = new Engine();
        using var session = new ReadAloudSession(Ports(
            () => { calls.Add("capture"); return Scope(); },
            _ => { calls.Add("engine"); return engine; },
            () => calls.Add("prepare")));
        session.Start().Should().BeTrue();
        calls.Should().Equal("prepare", "capture", "engine"); engine.Spoken.Should().Equal("selected suffix");
    }

    [Fact]
    public void ConfiguredRefusalNeverFallsBackToBodyOrCreatesAnEngine()
    {
        var creates = 0;
        using var session = new ReadAloudSession(Ports(() => null, _ => { creates++; return new Engine(); }));
        session.Start().Should().BeFalse(); creates.Should().Be(0);
        session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped);
    }

    [Fact]
    public void InvalidOrEmptyCapturedScopeStaysStoppedWithoutCreatingAnEngine()
    {
        var creates = 0; var scope = Scope(() => false);
        using var session = new ReadAloudSession(Ports(() => scope, _ => { creates++; return new Engine(); }));
        session.Start().Should().BeFalse(); creates.Should().Be(0);
        scope = new ReadAloudScope([], () => true);
        session.Start().Should().BeFalse(); creates.Should().Be(0);
    }

    [Fact]
    public void SettingsContinueTheSameFiniteScopeAtItsCurrentCapturedSliceWithoutRecapturing()
    {
        var first = new Engine(); var replacement = new Engine(); var captures = 0;
        var engines = new Queue<Engine>([first, replacement]);
        using var session = new ReadAloudSession(Ports(() => { captures++; return Scope(); }, _ => engines.Dequeue()));
        session.Start(); session.MoveNext();
        session.ApplySettingsAndContinue(new ReadAloudSettings("Voice", 4, 25)).Should().BeTrue();
        replacement.Spoken.Should().Equal(" last prefix "); captures.Should().Be(1);
        replacement.Complete(0); session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped);
        replacement.Spoken.Should().Equal(" last prefix ");
    }

    [Fact]
    public void SettingsOfPausedScopeStaySilentUntilResumeEvenWithoutNativePauseSupport()
    {
        var first = new Engine(); var replacement = new Engine { SupportsPause = false }; var captures = 0;
        var engines = new Queue<Engine>([first, replacement]);
        using var session = new ReadAloudSession(Ports(() => { captures++; return Scope(); }, _ => engines.Dequeue()));
        session.Start(); session.MoveNext(); session.Pause().Should().BeTrue();
        session.ApplySettingsAndContinue(new ReadAloudSettings(Rate: 2)).Should().BeTrue();
        session.CommandAvailability.State.Should().Be(ReadAloudState.Paused); replacement.Spoken.Should().BeEmpty();
        session.Resume().Should().BeTrue(); replacement.Spoken.Should().Equal(" last prefix ");
        replacement.ResumeCount.Should().Be(0); replacement.PauseCount.Should().Be(0); captures.Should().Be(1);
    }

    [Fact]
    public void StaleSourceDuringSettingsStopsWithoutCreatingAReplacementOrRecapturing()
    {
        var current = true; var creates = 0; var captures = 0; var first = new Engine();
        using var session = new ReadAloudSession(Ports(() => { captures++; return Scope(() => current); }, _ => { creates++; return first; }));
        session.Start(); current = false;
        session.ApplySettingsAndContinue(new ReadAloudSettings(Rate: 3)).Should().BeTrue();
        session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped); creates.Should().Be(1); captures.Should().Be(1);
        first.Spoken.Should().Equal("selected suffix"); first.DisposeCount.Should().Be(1);
        session.Settings.Rate.Should().Be(3);
    }

    [Fact]
    public void SettingsWhileStoppedAndUnchangedSettingsNeverRecaptureOrStartSpeech()
    {
        var creates = 0; var captures = 0; var engine = new Engine();
        using var session = new ReadAloudSession(Ports(() => { captures++; return Scope(); }, _ => { creates++; return engine; }));
        session.ApplySettingsAndContinue(new ReadAloudSettings(Rate: 2)).Should().BeTrue(); creates.Should().Be(0);
        session.Start(); session.ApplySettingsAndContinue(new ReadAloudSettings(Rate: 2)).Should().BeFalse();
        creates.Should().Be(1); captures.Should().Be(1); engine.Spoken.Should().Equal("selected suffix");
    }

    [Fact]
    public void AGuardThatStopsTheSessionDoesNotLetTheOuterStartCreateAnEngine()
    {
        var creates = 0; ReadAloudSession? session = null; var once = false;
        using (session = new ReadAloudSession(Ports(
            () => Scope(() => { if (!once) { once = true; session!.Stop(); } return true; }),
            _ => { creates++; return new Engine(); })))
        {
            session.Start().Should().BeFalse(); creates.Should().Be(0);
            session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped);
        }
    }

    [Fact]
    public void ReplacingAnActiveCaptureWithRefusalStopsItsOldFiniteScope()
    {
        ReadAloudScope? scope = Scope(); var engine = new Engine();
        using var session = new ReadAloudSession(Ports(() => scope, _ => engine));
        session.Start(); scope = null;
        session.Start().Should().BeFalse(); engine.Complete(0);
        session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped); engine.Spoken.Should().Equal("selected suffix");
    }

    [Fact]
    public void DisposedOrReplacedEnginesCannotAdvanceTheNewSessionOrItsSourceGuard()
    {
        var first = new Engine(); var replacement = new Engine(); var guardCalls = 0;
        var engines = new Queue<Engine>([first, replacement]);
        using var session = new ReadAloudSession(Ports(() => Scope(() => { guardCalls++; return true; }), _ => engines.Dequeue()));
        session.Start(); session.ApplySettingsAndContinue(new ReadAloudSettings(Rate: 1));
        var before = guardCalls; first.Complete(0);
        guardCalls.Should().Be(before); replacement.Spoken.Should().Equal("selected suffix");
        session.CommandAvailability.State.Should().Be(ReadAloudState.Playing);
    }

    [Fact]
    public void StateChangedCanStopBeforeTheFirstCapturedUtterance()
    {
        var engine = new Engine(); using var session = new ReadAloudSession(Ports(() => Scope(), _ => engine));
        session.StateChanged += () => { if (session.IsActive) session.Stop(); };
        session.Start().Should().BeFalse(); engine.Spoken.Should().BeEmpty();
        session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped);
    }

    [Fact]
    public void AStopDuringSettingsStateNotificationCancelsItsContinuationWithoutAnotherEngine()
    {
        var creates = 0; var engine = new Engine();
        using var session = new ReadAloudSession(Ports(() => Scope(), _ => { creates++; return engine; }));
        session.Start();
        session.StateChanged += () => { if (!session.IsActive) session.Stop(); };
        session.ApplySettingsAndContinue(new ReadAloudSettings(Rate: 2)).Should().BeTrue();
        session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped); creates.Should().Be(1);
        engine.Spoken.Should().Equal("selected suffix");
    }

    private static ReadAloudSessionPorts Ports(Func<ReadAloudScope?> capture, Func<ReadAloudSettings, ISpeechEngine> engine, Action? prepare = null) => new(
        () => throw new InvalidOperationException("Captured reading must not consult the live body document."),
        () => throw new InvalidOperationException("Captured reading must not recapture the current caret."),
        engine, prepare, capture);

    private static ReadAloudScope Scope(Func<bool>? current = null) => new(
        [new(41, "selected suffix"), new(99, " last prefix ")], current ?? (() => true));

    private sealed class Engine : ISpeechEngine, IDisposable
    {
        public List<string> Spoken { get; } = [];
        public List<Action> Callbacks { get; } = [];
        public bool SupportsPause { get; set; } = true;
        public int PauseCount { get; private set; }
        public int ResumeCount { get; private set; }
        public int DisposeCount { get; private set; }
        public void SpeakAsync(string text, Action onCompleted) { Spoken.Add(text); Callbacks.Add(onCompleted); }
        public void Pause() => PauseCount++;
        public void Resume() => ResumeCount++;
        public void Stop() { }
        public void Dispose() => DisposeCount++;
        public void Complete(int index) => Callbacks[index]();
    }
}
