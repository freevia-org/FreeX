using Free.Shared.AppServices;

namespace Free.Shared.Shell.Avalonia;

/// <summary>Window-neutral Avalonia scheduling and emergency dispatch. The caller retains the
/// document session and its clean-exit policy; this runtime owns no recovery or document state.
/// The scope separates independent host families without retaining an owner instance.</summary>
public sealed class AvaloniaAutosaveRuntime<TOwnerScope> : IDisposable
{
    private static readonly EmergencySnapshotFanOut<AvaloniaAutosaveRuntime<TOwnerScope>> Emergencies =
        new(static runtime => runtime.TryEmergencySnapshot());
    private static readonly TimeSpan DispatcherTimeout = TimeSpan.FromSeconds(8);
    private readonly object _gate = new();
    private readonly AutosavePeriodicTaskLoop _loop;
    private Action? _snapshot;
    private Action? _emergency;
    private IDisposable? _emergencyRegistration;
    private bool _disposed;

    public AvaloniaAutosaveRuntime(TimeSpan interval, Action snapshot, Action emergency)
        : this(interval, snapshot, emergency, static (delay, tick) => new AutosavePeriodicTaskLoop(delay, tick)) { }

    internal AvaloniaAutosaveRuntime(TimeSpan interval, Action snapshot, Action emergency,
        Func<TimeSpan, Action, AutosavePeriodicTaskLoop> createLoop)
    {
        if (interval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(interval));
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(emergency);
        ArgumentNullException.ThrowIfNull(createLoop);
        _snapshot = snapshot; _emergency = emergency;
        _loop = createLoop(interval, SnapshotOnActor);
    }

    public static int ActiveCount => Emergencies.ActiveCount;
    public static void TrySnapshotAll() => Emergencies.TrySnapshotAll();

    /// <summary>Activates emergency dispatch independently of the periodic loop. Legacy window hosts
    /// register at construction; staged canonical owners wait until their accepted Start.</summary>
    public void RegisterEmergencySnapshots()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _emergencyRegistration ??= Emergencies.Register(this);
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _emergencyRegistration ??= Emergencies.Register(this);
            _loop.Start();
        }
    }

    public Task StopAsync() => _loop.StopAsync();
    private void SnapshotOnActor() => InvokeOnActor(_snapshot);
    public void TryEmergencySnapshot() => InvokeOnActor(_emergency);
    /// <summary>One invocation's emergency transaction, including any actor-owned source lookup.
    /// The callback is not registered or stored by the runtime.</summary>
    public static void TryEmergencySnapshot(Action snapshot) => InvokeOnActor(snapshot);
    private static void InvokeOnActor(Action? action)
    {
        if (action is not null) AvaloniaBoundedDispatcherTransaction.TryExecute(action, DispatcherTimeout);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true; _snapshot = null; _emergency = null;
            try { _emergencyRegistration?.Dispose(); }
            finally { _loop.Dispose(); }
        }
    }
}
