using Free.Shared.AppServices;
using Free.Shared.IO;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Shell;

/// <summary>Initial file facts belong to the canonical document, not a particular native view.
/// Recovery/import callers set InitiallyDirty even when the new authority has an available identity.</summary>
public sealed record OpenDocumentFileOrigin(string? Path = null, bool InitiallyDirty = false,
    bool IsReadOnly = false, DateTime? LastWriteTimeUtc = null);

public sealed record OpenDocumentFileState(string? Path, bool IsDirty, bool IsReadOnly,
    DocumentCommittedStateAvailability Availability, int WindowCount);

/// <summary>Invocation-scoped UI services. The document owner never stores this record or its
/// native delegates. Currentness must include the host's actual invocation/window lifetime.</summary>
public sealed record OpenDocumentFileOperationHost(OpenDocumentFileWindow Window, Func<bool> IsCurrent,
    Func<CancellationToken, ValueTask<DocumentSaveTarget?>>? ChooseSaveTargetAsync = null,
    Func<DocumentSaveCompatibilityPlan, CancellationToken, ValueTask<bool>>? ConfirmCompatibilityAsync = null,
    Func<string, CancellationToken, ValueTask<bool>>? ConfirmExternalOverwriteAsync = null,
    Func<CancellationToken, ValueTask<SaveChangesPrompt>>? ConfirmCloseAsync = null);

public sealed record OpenDocumentFileSaveResult(DocumentFileExecutionOutcome Outcome, bool Written = false,
    bool Adopted = false, DocumentSaveTarget? Target = null,
    DocumentSaveCompatibilityPlan? CompatibilityPlan = null, Exception? Exception = null)
{
    public bool Succeeded => Outcome == DocumentFileExecutionOutcome.Succeeded;
}

/// <summary>Document-owned filesystem observation, independent of any window or editor.</summary>
public sealed record OpenDocumentFileMetadataPorts(Func<string, DateTime> ReadLastWriteTimeUtc);

/// <summary>Factories are invoked once and not retained. The registration receives document-owned
/// tick/emergency actions, not a first window, editor, or native prompt. Scheduling stays on the
/// same serialized actor as the canonical command bus.</summary>
public sealed record OpenDocumentFileAutosavePorts(
    Func<AutosaveDocumentPorts<TextDocument>, FreeWAutosaveSession> CreateSession,
    Func<TimeSpan, Action, Action, IDisposable>? Register = null);

/// <summary>Invocation-scoped native staging. Commit changes only local host ownership; native
/// notification follows the returned result. Rollback restores a partially staged attachment.
/// None of these callbacks is retained by the document or its accepted command history.</summary>
public sealed record OpenDocumentWindowReplacementActions(Func<bool> TryStage, Action Commit, Action Rollback);
public sealed record OpenDocumentWindowReplacementResult(bool Adopted, Exception? Exception = null);

/// <summary>
/// Stable nonvisual file ownership for one editing authority. Hosts serialize source access; the
/// async gate serializes file operations, not arbitrary model writers. It does not wire New Window
/// or replace native renderer lifetime adapters. Disposing explicitly tears down this owner;
/// ordinary user close must use CloseAsync so last-window confirmation cannot be bypassed.
/// </summary>
public sealed class OpenDocumentFileSession : IDisposable
{
    private readonly DocumentPersistenceWorkflow _persistence;
    private readonly DocumentFileExecutionCoordinator _execution;
    private readonly Func<string, DateTime> _readLastWriteTimeUtc;
    private readonly SemaphoreSlim _fileGate = new(1, 1);
    private readonly HashSet<OpenDocumentFileWindow> _windows = [];
    private readonly IDisposable _committedSubscription;
    private readonly FreeWAutosaveSession _autosave;
    private readonly IDisposable? _autosaveRegistration;
    private DocumentStateIdentity? _savedIdentity;
    private bool _initiallyDirty;
    private bool _readOnly;
    private bool _disposed;
    private string? _path;
    private DateTime? _lastWriteTimeUtc;
    private DocumentSaveTarget? _saveTarget;
    private Guid _receiptEpoch = Guid.NewGuid();
    private int _autosaveGeneration;

    /// <summary>Successful construction transfers editing ownership; failed setup leaves it with
    /// the caller and releases only this attempt's autosave/subscription. Its canonical document is
    /// never replaced; New/Open/Recover creates another owner and moves only its initiating window.</summary>
    public OpenDocumentFileSession(OpenDocumentEditingSession editing, DocumentPersistenceWorkflow persistence,
        OpenDocumentFileOrigin? origin = null, OpenDocumentFileAutosavePorts? autosave = null,
        OpenDocumentFileMetadataPorts? metadata = null)
    {
        Editing = editing ?? throw new ArgumentNullException(nameof(editing));
        _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
        _execution = new(persistence); Document = editing.Document;
        _readLastWriteTimeUtc = metadata?.ReadLastWriteTimeUtc ?? (static path => File.GetLastWriteTimeUtc(path));
        origin ??= new(); _path = string.IsNullOrWhiteSpace(origin.Path) ? null : origin.Path;
        _readOnly = origin.IsReadOnly && _path is not null;
        _lastWriteTimeUtc = _path is null ? null : origin.LastWriteTimeUtc; _initiallyDirty = origin.InitiallyDirty;
        var initial = QueryCurrent();
        if (initial.Availability == DocumentCommittedStateAvailability.InvalidOwner)
            throw new InvalidOperationException("The canonical editing authority is not current.");
        if (!origin.InitiallyDirty && initial.Availability == DocumentCommittedStateAvailability.Available)
            _savedIdentity = initial.Identity;
        var documentPorts = new AutosaveDocumentPorts<TextDocument>(() => _path,
            () => string.IsNullOrWhiteSpace(_path) ? DocumentPersistenceWorkflow.DefaultFallbackDisplayName : System.IO.Path.GetFileName(_path),
            () => IsDirty, () => _autosaveGeneration, write => write(Document));
        // Construct exactly one session. Factory/registration functions are not stored as authority.
        _autosave = autosave?.CreateSession(documentPorts) ?? new FreeWAutosaveSession(documentPorts);
        IDisposable? subscription = null;
        try
        {
            if (QueryCurrent().Availability == DocumentCommittedStateAvailability.InvalidOwner)
                throw new InvalidOperationException("The canonical editing authority retired during setup.");
            subscription = editing.ObserveCommittedTransitions(_ => OnCommittedTransition(), _ => OnObserverFault());
            _committedSubscription = subscription;
            _autosaveRegistration = autosave?.Register?.Invoke(FreeWAutosaveSession.DefaultInterval, Snapshot, TryEmergencySnapshot);
        }
        catch { subscription?.Dispose(); _autosave.Dispose(); throw; }
    }

    public OpenDocumentEditingSession Editing { get; }
    public TextDocument Document { get; }
    public bool IsDisposed => _disposed;
    public string? CurrentPath => _path;
    public bool IsReadOnly => _readOnly;
    public DateTime? SourceLastWriteTimeUtc => _lastWriteTimeUtc;
    public DocumentStateIdentity? SavedIdentity => _savedIdentity;
    public string AutosaveSnapshotId => _autosave.SnapshotId;
    public int WindowCount => _windows.Count;
    public bool IsDirty => Dirty(QueryCurrent());
    public OpenDocumentFileState State
    {
        get { var current = QueryCurrent(); return new(_path, Dirty(current), _readOnly, current.Availability, _windows.Count); }
    }

    public OpenDocumentFileWindow AttachWindow()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var window = new OpenDocumentFileWindow(this); _windows.Add(window); Publish(); return window;
    }

    internal bool IsCurrent(OpenDocumentFileWindow window) => !_disposed && _windows.Contains(window);
    private bool Current(OpenDocumentFileOperationHost host)
    {
        if (_disposed || !_windows.Contains(host.Window)) return false;
        try { return host.IsCurrent() && !_disposed && _windows.Contains(host.Window); } catch { return false; }
    }
    private DocumentCommittedStateSnapshot QueryCurrent()
    {
        if (_disposed || !ReferenceEquals(Editing.Document, Document))
            return new(DocumentCommittedStateAvailability.InvalidOwner, null, 0);
        try { return Editing.GetCommittedState(); }
        catch (ObjectDisposedException) { return new(DocumentCommittedStateAvailability.InvalidOwner, null, 0); }
    }
    private bool Dirty(DocumentCommittedStateSnapshot current) => _initiallyDirty
        || current.Availability != DocumentCommittedStateAvailability.Available
        || _savedIdentity is not { } saved || current.Identity is not { } now || now != saved;

    private void OnCommittedTransition()
    {
        if (_disposed) return;
        _receiptEpoch = Guid.NewGuid();
        // Compatibility scheduling counter only; never saved-state equivalence or a cast of a Core sequence.
        _autosaveGeneration = unchecked(_autosaveGeneration + 1);
        Publish(); // Each delivery queries CURRENT source, rather than a historical receipt.After.
    }
    private void OnObserverFault()
    {
        if (_disposed) return;
        _savedIdentity = null; _receiptEpoch = Guid.NewGuid();
        _autosaveGeneration = unchecked(_autosaveGeneration + 1); Publish();
    }
    private void Publish()
    {
        foreach (var window in _windows.ToArray())
            window.Notify(); // Requeries between callbacks; an earlier callback may mutate/close the owner.
    }

    public Task<OpenDocumentFileSaveResult> SaveAsync(OpenDocumentFileOperationHost host,
        CancellationToken cancellationToken = default) => RunSaveAsync(host, null, false, DocumentSaveExecutionKind.Save, cancellationToken);
    public Task<OpenDocumentFileSaveResult> SaveAsAsync(OpenDocumentFileOperationHost host,
        DocumentSaveExecutionKind kind = DocumentSaveExecutionKind.Save, CancellationToken cancellationToken = default) =>
        RunSaveAsync(host, null, true, kind, cancellationToken);
    public Task<OpenDocumentFileSaveResult> SaveTargetAsync(OpenDocumentFileOperationHost host, DocumentSaveTarget target,
        DocumentSaveExecutionKind kind = DocumentSaveExecutionKind.Save, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target); return RunSaveAsync(host, target, false, kind, cancellationToken);
    }
    private async Task<OpenDocumentFileSaveResult> RunSaveAsync(OpenDocumentFileOperationHost host,
        DocumentSaveTarget? target, bool chooseTarget, DocumentSaveExecutionKind kind, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!Current(host)) return new(DocumentFileExecutionOutcome.Canceled);
        try { await _fileGate.WaitAsync(cancellationToken); }
        catch (OperationCanceledException ex) { return new(DocumentFileExecutionOutcome.Canceled, Exception: ex); }
        try { return await SaveCoreAsync(host, target, chooseTarget, kind, cancellationToken); }
        finally { _fileGate.Release(); }
    }
    private async Task<OpenDocumentFileSaveResult> SaveCoreAsync(OpenDocumentFileOperationHost host,
        DocumentSaveTarget? target, bool chooseTarget, DocumentSaveExecutionKind kind, CancellationToken cancellationToken)
    {
        if (!Current(host)) return new(DocumentFileExecutionOutcome.Canceled);
        var written = false; var adopted = false;
        try
        {
            if (target is null && !chooseTarget && !_readOnly && _path is not null)
            {
                if (_saveTarget is { } saved && PlatformPathIdentityComparer.Current.Equals(saved.Path, _path)) target = saved;
                else if (_persistence.TryResolveCurrentSaveTarget(_path, Document, out var current)) target = current;
            }
            if (target is null)
            {
                if (host.ChooseSaveTargetAsync is null) return new(DocumentFileExecutionOutcome.SaveAsRequired);
                target = await host.ChooseSaveTargetAsync(cancellationToken);
                if (!Current(host) || cancellationToken.IsCancellationRequested) return new(DocumentFileExecutionOutcome.Canceled);
                if (target is null) return new(DocumentFileExecutionOutcome.Canceled);
            }
            if (_readOnly && PlatformPathIdentityComparer.Current.Equals(_path, target.Path))
                return new(DocumentFileExecutionOutcome.SaveAsRequired, Target: target);
            DocumentCommittedStateSnapshot before = default; Guid epoch = default;
            var expected = PlatformPathIdentityComparer.Current.Equals(_path, target.Path) ? _lastWriteTimeUtc : null;
            var result = await _execution.SaveAsync(new DocumentSaveExecutionRequest(Document, target, kind,
                ConfirmCompatibilityAsync: host.ConfirmCompatibilityAsync is null ? null : async (plan, token) =>
                {
                    if (!Current(host)) return false;
                    var confirmed = await host.ConfirmCompatibilityAsync(plan, token);
                    return Current(host) && confirmed;
                },
                CompleteSaveAsync: (_, _) => ValueTask.CompletedTask,
                ExpectedLastWriteTimeUtc: expected,
                ConfirmExternallyModifiedOverwriteAsync: host.ConfirmExternalOverwriteAsync is null ? null : async (path, token) =>
                {
                    if (!Current(host)) return false;
                    var confirmed = await host.ConfirmExternalOverwriteAsync(path, token);
                    return Current(host) && confirmed;
                })
            {
                WriteHooks = new(
                    _ =>
                    {
                        if (!Current(host)) return false;
                        before = QueryCurrent(); epoch = _receiptEpoch;
                        return before.Availability is DocumentCommittedStateAvailability.Available or DocumentCommittedStateAvailability.Uncertain;
                    },
                    savedTarget =>
                    {
                        written = true; // True even if cancellation or host retirement follows the completed disk write.
                        if (kind == DocumentSaveExecutionKind.Save && !_disposed)
                        {
                            try
                            {
                                var after = QueryCurrent();
                                // Capture the real write receipt before metadata ports or UI publication can reenter.
                                // Snapshots/epoch attest serialization coherence, never clean-position equivalence.
                                var checkpoint = before.Availability == DocumentCommittedStateAvailability.Available
                                    && after.Availability == DocumentCommittedStateAvailability.Available
                                    && before == after && epoch == _receiptEpoch ? before.Identity : null;
                                // Complete fallible filesystem observation before changing any path/fence facts.
                                var timestamp = _readLastWriteTimeUtc(savedTarget.Path);
                                var conformance = savedTarget.Adapter is DocxFileAdapter docx ? docx.Conformance : (OoxmlDocumentConformance?)null;
                                if (_disposed) return;
                                Document.Preserved.SourceDocxConformance = conformance;
                                _path = savedTarget.Path; _lastWriteTimeUtc = timestamp;
                                _readOnly = false; _saveTarget = savedTarget; _initiallyDirty = false;
                                _savedIdentity = checkpoint; adopted = true; Publish();
                            }
                            catch
                            {
                                _savedIdentity = null; _initiallyDirty = true;
                                throw; // Disk success remains a fact; metadata failure is not hidden as success.
                            }
                        }
                    })
            }, cancellationToken);
            // Legacy UI completion may be canceled after disk success. The document owner reports
            // the actual write, not a fabricated failure/adoption rollback or a second write.
            var outcome = written && result.Outcome == DocumentFileExecutionOutcome.Canceled
                ? DocumentFileExecutionOutcome.Succeeded
                : !written && !Current(host) ? DocumentFileExecutionOutcome.Canceled : result.Outcome;
            return new(outcome, written, adopted, target, result.CompatibilityPlan,
                outcome == DocumentFileExecutionOutcome.Succeeded ? null : result.Exception);
        }
        catch (OperationCanceledException ex)
        {
            if (written) _savedIdentity = null;
            return new(DocumentFileExecutionOutcome.Canceled, written, adopted, target, Exception: ex);
        }
        catch (Exception ex)
        {
            if (written) _savedIdentity = null;
            return new(DocumentFileExecutionOutcome.Failed, written, adopted, target, Exception: ex);
        }
    }

    public async Task<bool> CloseAsync(OpenDocumentFileOperationHost host, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!Current(host)) return false;
        try { await _fileGate.WaitAsync(cancellationToken); }
        catch (OperationCanceledException) { return false; }
        try
        {
            if (!await ConfirmDepartureCoreAsync(host, cancellationToken)) return false;
            Release(host.Window);
            if (_windows.Count == 0) DisposeCore(cleanExit: true);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        finally { _fileGate.Release(); }
    }

    /// <summary>Replaces one host attachment while retaining this membership until the candidate
    /// is staged and its ownership commit succeeds. The caller owns the candidate and its rollback;
    /// canceled/failed staging cannot discard the old canonical source. There is no nested gate.
    /// Post-commit retirement errors are reported alongside Adopted=true, never fictional rollback.</summary>
    public async Task<OpenDocumentWindowReplacementResult> ReplaceWindowAsync(OpenDocumentFileOperationHost host,
        OpenDocumentWindowReplacementActions actions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host); ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(actions.TryStage); ArgumentNullException.ThrowIfNull(actions.Commit);
        ArgumentNullException.ThrowIfNull(actions.Rollback);
        if (!Current(host)) return new(false);
        try { await _fileGate.WaitAsync(cancellationToken); }
        catch (OperationCanceledException) { return new(false); }
        var staging = false; var adopted = false; Exception? failure = null;
        try
        {
            if (!await ConfirmDepartureCoreAsync(host, cancellationToken)) return new(false);
            var approved = QueryCurrent(); var approvedEpoch = _receiptEpoch;
            staging = true;
            if (!actions.TryStage()) return new(false);
            // Source edits during the actual attachment need a new decision. Restoring the native
            // view must not discard them merely because an earlier prompt approved another state.
            if (!Current(host) || cancellationToken.IsCancellationRequested
                || QueryCurrent() != approved || _receiptEpoch != approvedEpoch) return new(false);
            actions.Commit();
            if (QueryCurrent() != approved || _receiptEpoch != approvedEpoch) return new(false);
            adopted = true;
            Release(host.Window);
            if (_windows.Count == 0) DisposeCore(cleanExit: true);
            return new(true);
        }
        catch (OperationCanceledException error) { return new(adopted, adopted ? error : null); }
        catch (Exception error) { failure = error; return new(adopted, error); }
        finally
        {
            try
            {
                if (staging && !adopted)
                {
                    try { actions.Rollback(); }
                    catch (Exception rollbackError)
                    {
                        if (failure is not null) throw new AggregateException("Native replacement and rollback failed.", failure, rollbackError);
                        throw;
                    }
                }
            }
            finally { _fileGate.Release(); }
        }
    }

    private async Task<bool> ConfirmDepartureCoreAsync(OpenDocumentFileOperationHost host, CancellationToken cancellationToken)
    {
        if (!Current(host)) return false;
        if (_windows.Count > 1) return true;
        var beforePrompt = QueryCurrent(); var promptEpoch = _receiptEpoch;
        if (Dirty(beforePrompt))
        {
            if (host.ConfirmCloseAsync is null) return false;
            var choice = await host.ConfirmCloseAsync(cancellationToken);
            if (!Current(host) || cancellationToken.IsCancellationRequested || choice == SaveChangesPrompt.Cancel) return false;
            if (_windows.Count > 1) return true;
            if (choice == SaveChangesPrompt.Save)
            {
                var saved = await SaveCoreAsync(host, null, false, DocumentSaveExecutionKind.Save, cancellationToken);
                if (!saved.Succeeded || !Current(host) || cancellationToken.IsCancellationRequested || IsDirty) return false;
            }
            else
            {
                var afterPrompt = QueryCurrent();
                if (afterPrompt.Availability is not (DocumentCommittedStateAvailability.Available or DocumentCommittedStateAvailability.Uncertain)
                    || beforePrompt != afterPrompt || promptEpoch != _receiptEpoch) return false;
            }
        }
        var closeBoundary = QueryCurrent(); var closeEpoch = _receiptEpoch;
        if (!Current(host) || cancellationToken.IsCancellationRequested) return false;
        return QueryCurrent() == closeBoundary && _receiptEpoch == closeEpoch;
    }
    private void Release(OpenDocumentFileWindow window)
    {
        if (_windows.Remove(window)) { window.Retire(); Publish(); }
    }

    /// <summary>Plans recovery from this document-owned store without constructing another live
    /// autosave session. Recovery UI and candidate completion remain invocation-scoped.</summary>
    public IReadOnlyList<AutosaveRecoveryPlan> PlanRecoveries()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _autosave.PlanRecoveries();
    }

    /// <summary>Terminal notification after the native host has already retired, not a user close
    /// decision. Surviving windows retain their authority. An unconfirmed last teardown preserves
    /// recovery rather than deleting it or inventing a successful discard.</summary>
    public void AbandonRetiredWindow(OpenDocumentFileWindow window)
    {
        if (_disposed || !_windows.Contains(window)) return;
        if (_windows.Count == 1) TryEmergencySnapshot();
        Release(window);
        if (_windows.Count == 0) DisposeCore(cleanExit: false);
    }

    public int GetSourceSaveFilterIndex(string? preferredExtension = null)
    {
        if (_saveTarget is { } saved && (string.IsNullOrWhiteSpace(preferredExtension)
            || string.Equals(saved.Format?.Extension ?? saved.Adapter.Extension, preferredExtension, StringComparison.OrdinalIgnoreCase)))
        {
            var index = 0;
            foreach (var adapter in _persistence.Adapters)
            foreach (var format in adapter.Formats.Where(format => format.CanSave))
            {
                index++;
                if (ReferenceEquals(adapter, saved.Adapter) && (saved.Format is null || format == saved.Format)) return index;
            }
        }
        return _persistence.GetSourceSaveFilterIndex(Document, preferredExtension);
    }

    public bool TryResolveSaveTarget(string path, int filterIndex, out DocumentSaveTarget target)
    {
        if (filterIndex == 0 && _saveTarget is { } saved
            && string.Equals(saved.Format?.Extension ?? saved.Adapter.Extension, System.IO.Path.GetExtension(path), StringComparison.OrdinalIgnoreCase))
        {
            target = saved with { Path = path }; return true;
        }
        return filterIndex > 0 ? _persistence.TryResolveSaveTarget(path, filterIndex, out target)
            : _persistence.TryResolveCurrentSaveTarget(path, Document, out target);
    }

    public void Snapshot() => SnapshotCore(false);
    public void TryEmergencySnapshot() => SnapshotCore(true);
    private void SnapshotCore(bool emergency)
    {
        if (_disposed || !_fileGate.Wait(0)) return;
        try
        {
            if (QueryCurrent().Availability is DocumentCommittedStateAvailability.PendingMutation or DocumentCommittedStateAvailability.InvalidOwner) return;
            if (emergency) _autosave.TryEmergencySnapshot(); else _autosave.Snapshot();
        }
        finally { _fileGate.Release(); }
    }
    /// <summary>Unconfirmed terminal teardown stops scheduling and releases authority but preserves
    /// recovery payload. Only successful last-window CloseAsync performs clean-exit deletion.</summary>
    public void Dispose() => DisposeCore(cleanExit: false);
    private void DisposeCore(bool cleanExit)
    {
        if (_disposed) return;
        _disposed = true; _committedSubscription.Dispose();
        foreach (var window in _windows.ToArray()) window.Retire(); _windows.Clear();
        try { _autosaveRegistration?.Dispose(); }
        finally
        {
            try { if (cleanExit) _autosave.CompleteCleanExit(); }
            finally { try { _autosave.Dispose(); } finally { Editing.Dispose(); } }
        }
        // Pending operations still need to release their gate and observe retirement. No WaitHandle
        // is allocated; the managed semaphore is collected with this owner after they settle.
    }
}

/// <summary>Explicit top-level membership, independent of body/split/note editor lease count.
/// Retiring a window clears its callbacks even if native code retains this small token afterward.</summary>
public sealed class OpenDocumentFileWindow
{
    private OpenDocumentFileSession? _owner;
    private readonly HashSet<Subscription> _subscriptions = [];
    internal OpenDocumentFileWindow(OpenDocumentFileSession owner) => _owner = owner;
    public Guid Id { get; } = Guid.NewGuid();
    public bool IsCurrent => _owner?.IsCurrent(this) == true;
    public IDisposable ObserveState(Action<OpenDocumentFileState> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        if (!IsCurrent) throw new InvalidOperationException("The top-level window membership has retired.");
        var subscription = new Subscription(this, onChanged); _subscriptions.Add(subscription); return subscription;
    }
    internal void Notify()
    {
        foreach (var subscription in _subscriptions.ToArray())
        {
            if (!IsCurrent) break;
            subscription.Notify();
        }
    }
    internal void Retire()
    {
        _owner = null;
        foreach (var subscription in _subscriptions.ToArray()) subscription.Dispose();
    }
    private sealed class Subscription(OpenDocumentFileWindow window, Action<OpenDocumentFileState> onChanged) : IDisposable
    {
        private OpenDocumentFileWindow? _window = window;
        private Action<OpenDocumentFileState>? _onChanged = onChanged;
        internal void Notify()
        {
            if (_window is not { IsCurrent: true } current || current._owner is not { } owner) return;
            try { _onChanged?.Invoke(owner.State); } catch { /* One native observer cannot poison canonical publication. */ }
        }
        public void Dispose()
        {
            var current = _window; _window = null; _onChanged = null; current?._subscriptions.Remove(this);
        }
    }
}
