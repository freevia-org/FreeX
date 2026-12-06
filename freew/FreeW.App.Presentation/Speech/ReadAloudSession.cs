using Free.Shared.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Speech;

public sealed record ReadAloudSettings(
    string? VoiceName = null,
    int Rate = 0,
    int Volume = 100)
{
    public const int MinimumRate = -10;
    public const int MaximumRate = 10;
    public const int MinimumVolume = 0;
    public const int MaximumVolume = 100;

    public static ReadAloudSettings Default { get; } = new();
}

public static class ReadAloudSettingsNormalizer
{
    public static ReadAloudSettings Normalize(ReadAloudSettings? settings)
    {
        settings ??= ReadAloudSettings.Default;
        return new ReadAloudSettings(
            VoiceName: string.IsNullOrWhiteSpace(settings.VoiceName)
                ? null
                : settings.VoiceName.Trim(),
            Rate: Math.Clamp(
                settings.Rate,
                ReadAloudSettings.MinimumRate,
                ReadAloudSettings.MaximumRate),
            Volume: Math.Clamp(
                settings.Volume,
                ReadAloudSettings.MinimumVolume,
                ReadAloudSettings.MaximumVolume));
    }
}

public sealed record ReadAloudStartPlan(
    IReadOnlyList<ReadAloudSegment> Segments,
    int StartSegmentIndex,
    ReadAloudSettings Settings)
{
    public bool HasSpeakableContent => Segments.Count > 0;
}

public static class ReadAloudStartPlanner
{
    public static ReadAloudStartPlan Plan(
        TextDocument document,
        int requestedStartSegmentIndex,
        ReadAloudSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        var segments = ReadAloudController.ExtractSegments(document);
        var startSegmentIndex = segments.Count == 0
            ? 0
            : Math.Clamp(requestedStartSegmentIndex, 0, segments.Count - 1);
        return new ReadAloudStartPlan(
            Segments: segments,
            StartSegmentIndex: startSegmentIndex,
            Settings: ReadAloudSettingsNormalizer.Normalize(settings));
    }
}

public readonly record struct ReadAloudCommandAvailability(
    bool IsEnabled,
    bool IsChecked,
    ReadAloudState State,
    bool CanStart,
    bool CanPause,
    bool CanResume,
    bool CanStop,
    bool CanMovePrevious,
    bool CanMoveNext)
{
    internal static ReadAloudCommandAvailability From(ReadAloudController? controller)
    {
        var state = controller?.State ?? ReadAloudState.Stopped;
        return new ReadAloudCommandAvailability(
            IsEnabled: true,
            IsChecked: state != ReadAloudState.Stopped,
            State: state,
            CanStart: state == ReadAloudState.Stopped,
            CanPause: controller?.CanPause == true,
            CanResume: controller?.CanResume == true,
            CanStop: controller?.CanStop == true,
            CanMovePrevious: controller?.CanMovePrevious == true,
            CanMoveNext: controller?.CanMoveNext == true);
    }
}

public sealed record ReadAloudSessionPorts(
    Func<TextDocument> GetDocument,
    Func<int> GetStartSegmentIndex,
    Func<ReadAloudSettings, ISpeechEngine> CreateEngine,
    Action? PrepareStart = null,
    Func<ReadAloudScope?>? CaptureScope = null);

/// <summary>
/// Owns renderer-independent Read Aloud command and lifecycle policy. Renderers provide the current
/// document/caret and a native speech engine, then project state changes through their native dispatcher.
/// </summary>
public sealed class ReadAloudSession : IDisposable
{
    private readonly ReadAloudSessionPorts _ports;
    private ReadAloudSettings _settings;
    private ISpeechEngine? _engine;
    private ReadAloudController? _controller;
    private ReadAloudScope? _activeScope;
    private Action? _controllerStateChanged;
    private Action<ReadAloudSegment>? _controllerSegmentStarted;
    private Action<ReadAloudProgress>? _controllerSegmentProgress;
    private long _generation;
    private long _progressEpoch;
    private bool _disposed;

    public ReadAloudSession(
        ReadAloudSessionPorts ports,
        ReadAloudSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(ports.GetDocument);
        ArgumentNullException.ThrowIfNull(ports.GetStartSegmentIndex);
        ArgumentNullException.ThrowIfNull(ports.CreateEngine);

        _ports = ports;
        _settings = ReadAloudSettingsNormalizer.Normalize(settings);
    }

    public event Action? StateChanged;
    public event Action<ReadAloudSegment>? SegmentStarted;
    public event Action<ReadAloudProgress>? SegmentProgress;

    public bool IsActive => _controller?.IsActive == true;

    public ReadAloudSettings Settings => _settings;

    public ReadAloudCommandAvailability CommandAvailability =>
        ReadAloudCommandAvailability.From(_controller);

    public void ToggleStartStop()
    {
        if (IsActive)
        {
            Stop();
            return;
        }

        Start();
    }

    public bool Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var generation = ++_generation;
        // Preserve the established WPF adapter ordering. Captured targets instead prepare/capture
        // atomically before an engine is needed, and a configured refusal never retries the body.
        if (_ports.CaptureScope is { } capture)
        {
            _activeScope = null;
            _controller?.Stop();
            if (generation != _generation) return false;
            _ports.PrepareStart?.Invoke();
            if (generation != _generation) return false;
            var scope = capture();
            if (generation != _generation || scope is null || scope.Segments.Count == 0 || !CheckSource(scope, generation))
                return false;
            var controller = EnsureController();
            if (generation != _generation || !CheckSource(scope, generation)) return false;
            _activeScope = scope;
            controller.Start(scope);
            return generation == _generation && ReferenceEquals(controller, _controller) && controller.IsActive;
        }

        var legacyController = EnsureController();
        if (generation != _generation) return false;
        _activeScope = null;
        legacyController.Stop();
        if (generation != _generation) return false;
        _ports.PrepareStart?.Invoke();
        if (generation != _generation) return false;
        var startSegmentIndex = _ports.GetStartSegmentIndex();
        if (generation != _generation) return false;
        var document = _ports.GetDocument();
        if (generation != _generation) return false;
        var plan = ReadAloudStartPlanner.Plan(
            document,
            startSegmentIndex,
            _settings);
        _activeScope = new ReadAloudScope(plan.Segments, () => true);
        legacyController.Start(_activeScope, plan.StartSegmentIndex);
        return generation == _generation && ReferenceEquals(legacyController, _controller) && legacyController.IsActive;
    }

    public bool Pause() => _controller?.Pause() == true;

    public bool Resume() => _controller?.Resume() == true;

    public void TogglePause() => _controller?.TogglePause();

    public bool MovePrevious() => _controller?.MovePrevious() == true;

    public bool MoveNext() => _controller?.MoveNext() == true;

    public void Stop()
    {
        ++_generation;
        _activeScope = null;
        _controller?.Stop();
    }

    public bool HandleDocumentChanged()
    {
        if (!IsActive)
            return false;

        Stop();
        return true;
    }

    public bool ApplySettings(ReadAloudSettings? settings)
    {
        var normalized = ReadAloudSettingsNormalizer.Normalize(settings);
        if (normalized == _settings)
            return false;

        var generation = ++_generation;
        _settings = normalized;
        _activeScope = null;
        var wasActive = ReleaseController();
        if (wasActive && generation == _generation) StateChanged?.Invoke();
        return true;
    }

    /// <summary>Changes the voice/speed without returning to the document caret. An active
    /// session continues at its current paragraph, preserving a paused state.</summary>
    public bool ApplySettingsAndContinue(ReadAloudSettings? settings)
    {
        var normalized = ReadAloudSettingsNormalizer.Normalize(settings);
        if (normalized == _settings) return false;
        var state = CommandAvailability.State;
        var scope = _activeScope;
        var segmentIndex = _controller?.CurrentSegmentIndex ?? 0;
        var generation = ++_generation;
        _settings = normalized;
        _activeScope = null;
        var wasActive = ReleaseController();
        if (wasActive && generation == _generation) StateChanged?.Invoke();
        if (generation != _generation || state == ReadAloudState.Stopped || scope is null
            || !CheckSource(scope, generation)) return true;
        var controller = EnsureController();
        if (generation != _generation || !CheckSource(scope, generation)) return true;
        _activeScope = scope;
        controller.Start(scope, segmentIndex, initiallyPaused: state == ReadAloudState.Paused);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ++_generation;
        _activeScope = null;
        ReleaseController();
    }

    private ReadAloudController EnsureController()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_controller is not null)
            return _controller;

        var engine = _ports.CreateEngine(_settings)
            ?? throw new InvalidOperationException("The Read Aloud engine factory returned null.");
        if (_disposed || _controller is not null)
        {
            if (!ReferenceEquals(engine, _engine) && engine is IDisposable unused) unused.Dispose();
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _controller!;
        }
        var controller = new ReadAloudController(engine);
        _engine = engine;
        _controller = controller;
        _controllerStateChanged = () =>
        {
            if (!ReferenceEquals(_controller, controller)) return;
            ++_progressEpoch;
            if (!controller.IsActive) _activeScope = null;
            StateChanged?.Invoke();
        };
        _controllerSegmentStarted = segment =>
        {
            if (!ReferenceEquals(_controller, controller)) return;
            ++_progressEpoch;
            SegmentStarted?.Invoke(segment);
        };
        _controllerSegmentProgress = progress => ForwardProgress(controller, progress);
        controller.StateChanged += _controllerStateChanged;
        controller.SegmentStarted += _controllerSegmentStarted;
        controller.SegmentProgress += _controllerSegmentProgress;
        return _controller;
    }

    private void ForwardProgress(ReadAloudController controller, ReadAloudProgress progress)
    {
        var generation = _generation;
        var epoch = _progressEpoch;
        bool IsCurrent() => !_disposed && generation == _generation && epoch == _progressEpoch
            && ReferenceEquals(_controller, controller) && ReferenceEquals(_activeScope, progress.Scope)
            && controller.State == ReadAloudState.Playing && controller.CurrentSegmentIndex == progress.SegmentIndex;
        if (!IsCurrent() || SegmentProgress is not { } handlers) return;
        var subscribers = handlers.GetInvocationList();
        for (var index = 0; index < subscribers.Length; index++)
        {
            if (!IsCurrent()) return;
            ((Action<ReadAloudProgress>)subscribers[index])(progress);
            if (!IsCurrent()) return;
            // The controller brackets this entire forwarding callback with its source guard. Only
            // an intervening session subscriber requires another full guard before the next one.
            if (index + 1 < subscribers.Length && !CheckSource(progress.Scope, generation)) return;
        }
    }

    private bool ReleaseController()
    {
        var controller = _controller;
        var engine = _engine;
        var wasActive = controller?.IsActive == true;
        _controller = null;
        _engine = null;
        _activeScope = null;
        if (controller is not null)
        {
            controller.StateChanged -= _controllerStateChanged;
            controller.SegmentStarted -= _controllerSegmentStarted;
            controller.SegmentProgress -= _controllerSegmentProgress;
            controller.Stop();
        }

        if (engine is IDisposable disposable)
            disposable.Dispose();
        return wasActive;
    }

    private bool CheckSource(ReadAloudScope scope, long generation)
    {
        if (generation != _generation || _disposed) return false;
        var current = scope.IsCurrent;
        if (generation != _generation || _disposed) return false;
        if (!current) Stop();
        return current;
    }
}

/// <summary>Shared ribbon projection over the portable Read Aloud session.</summary>
public sealed class FreeWReadAloudRibbonCommand : IRibbonStatefulCommand, IDisposable
{
    private readonly ReadAloudSession _session;

    public FreeWReadAloudRibbonCommand(ReadAloudSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _session.StateChanged += OnSessionStateChanged;
    }

    public event Action? StateChanged;

    public void Execute(RibbonCommandContext context) => _session.ToggleStartStop();

    public RibbonCommandState GetState()
    {
        var state = _session.CommandAvailability;
        return new RibbonCommandState(IsEnabled: state.IsEnabled, IsChecked: state.IsChecked);
    }

    public void Dispose()
    {
        _session.StateChanged -= OnSessionStateChanged;
        _session.Dispose();
    }

    private void OnSessionStateChanged() => StateChanged?.Invoke();
}
