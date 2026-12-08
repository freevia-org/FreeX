using System.Runtime.CompilerServices;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Avalonia;

/// <summary>One scheduler/emergency registration per canonical document. It stores document actions,
/// never a native window, editor, chooser, or prompt. A staged candidate stays inactive until adopted.</summary>
internal sealed class OpenDocumentAutosaveRegistration : IDisposable
{
    private static readonly ConditionalWeakTable<OpenDocumentFileSession, OpenDocumentAutosaveRegistration> Owners = new();
    private readonly AvaloniaAutosaveRuntime<OpenDocumentFileSession> _runtime;
    private bool _disposed;
    public OpenDocumentAutosaveRegistration(TimeSpan interval, Action snapshot, Action emergency) =>
        _runtime = new(interval, snapshot, emergency);
    public static void Bind(OpenDocumentFileSession owner, OpenDocumentAutosaveRegistration registration) => Owners.Add(owner, registration);
    public static void Start(OpenDocumentFileSession owner)
    {
        if (!owner.IsDisposed && Owners.TryGetValue(owner, out var registration)) registration.Start();
    }
    private void Start()
    {
        if (!_disposed) _runtime.Start();
    }
    public static void TrySnapshotAll() => AvaloniaAutosaveRuntime<OpenDocumentFileSession>.TrySnapshotAll();
    internal static int ActiveCount => AvaloniaAutosaveRuntime<OpenDocumentFileSession>.ActiveCount;
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _runtime.Dispose();
    }
}
