using System.Runtime.CompilerServices;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Avalonia;

/// <summary>One scheduler/emergency registration per canonical document. It stores document actions,
/// never a native window, editor, chooser, or prompt. A staged candidate stays inactive until adopted.</summary>
internal sealed class OpenDocumentAutosaveRegistration : IDisposable
{
    private static readonly ConditionalWeakTable<OpenDocumentFileSession, OpenDocumentAutosaveRegistration> Owners = new();
    private static readonly EmergencySnapshotFanOut<OpenDocumentAutosaveRegistration> Emergencies = new(static entry => entry.SnapshotEmergency());
    private readonly AutosavePeriodicTaskLoop _loop;
    private Action? _snapshot;
    private Action? _emergency;
    private IDisposable? _emergencyLease;
    private bool _started;
    private bool _disposed;
    public OpenDocumentAutosaveRegistration(TimeSpan interval, Action snapshot, Action emergency)
    {
        _snapshot = snapshot; _emergency = emergency;
        _loop = new(interval, () => InvokeOnActor(_snapshot));
    }
    public static void Bind(OpenDocumentFileSession owner, OpenDocumentAutosaveRegistration registration) => Owners.Add(owner, registration);
    public static void Start(OpenDocumentFileSession owner)
    {
        if (!owner.IsDisposed && Owners.TryGetValue(owner, out var registration)) registration.Start();
    }
    private void Start()
    {
        if (_disposed || _started) return;
        _started = true; _emergencyLease = Emergencies.Register(this); _loop.Start();
    }
    private static void InvokeOnActor(Action? action)
    {
        if (action is not null) AvaloniaBoundedDispatcherTransaction.TryExecute(action, TimeSpan.FromSeconds(8));
    }
    private void SnapshotEmergency() => InvokeOnActor(_emergency);
    public static void TrySnapshotAll() => Emergencies.TrySnapshotAll();
    internal static int ActiveCount => Emergencies.ActiveCount;
    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        _snapshot = null; _emergency = null;
        try { _emergencyLease?.Dispose(); } finally { _loop.Dispose(); }
    }
}
