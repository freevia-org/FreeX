using Free.Shared.AppServices;
using Free.Shared.IO;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Shell;

public sealed record FreeWDocumentFilePorts(
    Func<TextDocument> GetDocument,
    Func<TextDocument, CancellationToken, ValueTask> LoadDocumentAsync,
    Func<CancellationToken, ValueTask>? PrepareDocumentAsync = null,
    Func<DocumentSaveCompatibilityPlan, CancellationToken, ValueTask<bool>>? ConfirmSaveCompatibilityAsync = null,
    Func<CancellationToken, ValueTask>? UpdateFieldsAsync = null,
    Action<string?>? SetCurrentFileName = null,
    // r137-remediation2: asks the user whether to overwrite a save target that was modified by
    // another program since it was opened/last saved. Null (the default) means the host wired
    // nothing, which SaveTargetAsync treats as "always decline" -- never silently overwrite.
    Func<string, CancellationToken, ValueTask<bool>>? ConfirmExternallyModifiedOverwriteAsync = null)
{
    // Init-only extensions preserve the existing positional constructor/deconstruction contract.
    // Native adoption returns its accepting owner's lifetime witness before legacy publication.
    // Captured once before persistence reads; source edits do not invalidate this view/owner witness.
    public Func<Func<bool>>? CaptureLoadCurrentness { get; init; }
    public Func<DocumentOpenResult, CancellationToken, ValueTask<DocumentNativeLoadReceipt>>? TryLoadOpenedDocumentAsync { get; init; }
    public Func<DocumentSnapshotOpenResult, CancellationToken, ValueTask<DocumentNativeLoadReceipt>>? TryLoadSnapshotDocumentAsync { get; init; }
    public Func<DocumentImportResult, CancellationToken, ValueTask<DocumentNativeLoadReceipt>>? TryLoadImportedDocumentAsync { get; init; }
}

public sealed record DocumentOpenWorkflowResult(
    DocumentFileExecutionOutcome Outcome,
    DocumentOpenResult? OpenResult = null,
    Exception? Exception = null)
{
    public bool Succeeded => Outcome == DocumentFileExecutionOutcome.Succeeded;
}

public sealed record DocumentSaveWorkflowResult(
    DocumentFileExecutionOutcome Outcome,
    DocumentSaveTarget? Target = null,
    DocumentSaveCompatibilityPlan? CompatibilityPlan = null,
    Exception? Exception = null)
{
    public bool Succeeded => Outcome == DocumentFileExecutionOutcome.Succeeded;

    public bool RequiresSaveAs => Outcome == DocumentFileExecutionOutcome.SaveAsRequired;
}

public sealed record DocumentImportWorkflowResult(
    DocumentFileExecutionOutcome Outcome,
    DocumentImportResult? ImportResult = null,
    Exception? Exception = null)
{
    public bool Succeeded => Outcome == DocumentFileExecutionOutcome.Succeeded;
}

public sealed record DocumentSnapshotWorkflowResult(
    DocumentFileExecutionOutcome Outcome,
    DocumentSnapshotOpenResult? SnapshotResult = null,
    Exception? Exception = null)
{
    public bool Succeeded => Outcome == DocumentFileExecutionOutcome.Succeeded;
}

/// <summary>
/// Owns FreeW's renderer-neutral document file execution and lifecycle publication. Native hosts keep
/// file pickers, compatibility dialogs, status/error presentation, controls, focus, and editor realization.
/// </summary>
public sealed class FreeWDocumentFileWorkflow
{
    private readonly FileCommandWorkflow _lifecycle;
    private readonly DocumentPersistenceWorkflow _persistence;
    private readonly DocumentFileExecutionCoordinator _execution;
    private readonly FreeWDocumentFilePorts _ports;

    // r137-remediation2: the write time observed on the CURRENT document's source file, captured at
    // open (DocumentOpenResult.SourceLastWriteTimeUtc) and rebased after each successful save to the
    // path it just wrote. SaveTargetAsync only forwards this as the external-modification guard's
    // expected time when the save target is the SAME path this field tracks (PlatformPathIdentity-
    // Comparer) -- a Save-As/Save-Copy to a different path establishes a new identity with nothing to
    // compare, so the guard is naturally skipped there without any extra branching. Never explicitly
    // reset on File>New: New clears _lifecycle.CurrentPath to null, and the path-identity gate above
    // is already false against a null CurrentPath, so a stale value here is inert.
    private DateTime? _currentFileSourceLastWriteTimeUtc;

    // r174-freew-persistence-readonly-open (host wiring): the path DocumentPersistenceWorkflow.Open
    // reported as write-restricted (OS read-only attribute, read-only share/volume, denied ACL), or
    // null when the current document has no such restriction. Stored as the PATH rather than a bare
    // bool for the same reason _currentFileSourceLastWriteTimeUtc is gated on path identity: File >
    // New, Save-As to a writable target, or any other change of document identity moves CurrentPath
    // away from this value, which makes a stale entry inert instead of needing an explicit reset on
    // every lifecycle path that could clear it.
    private string? _readOnlySourcePath;

    // Preserve a duplicate-extension writer selected by Save As for later saves of this document.
    // A weak document identity prevents a new document reusing the path from inheriting the choice.
    private (DocumentSaveTarget Target, WeakReference<TextDocument> Document)? _currentSaveTarget;

    public int GetSourceSaveFilterIndex(string? preferredExtension = null) =>
        _persistence.GetSourceSaveFilterIndex(_ports.GetDocument(), preferredExtension);

    /// <summary>
    /// Whether the document currently loaded came from a file that cannot be written back to.
    /// Hosts surface this the way FreeX does (a <c>[Read-Only]</c> title suffix), and
    /// <see cref="SaveCurrentPathAsync"/> routes Save through Save-As while it is set, mirroring
    /// FreeX's <c>WorkbookReadOnlySession.ResolveExistingSaveTarget</c> returning null.
    /// </summary>
    public bool IsCurrentFileReadOnly =>
        _readOnlySourcePath is not null
        && PlatformPathIdentityComparer.Current.Equals(_lifecycle.CurrentPath, _readOnlySourcePath);

    /// <summary>
    /// r172: the external-modification guard baseline, exposed so a test can assert that a code
    /// path which OPENS a document actually armed it. The guard behaviour itself (prompt, refuse)
    /// is pinned behaviourally elsewhere; this exists for paths that construct a whole window,
    /// where driving the confirm dialog is not reachable from a headless test.
    /// </summary>
    public DateTime? CurrentFileSourceLastWriteTimeUtcForTests => _currentFileSourceLastWriteTimeUtc;

    /// <summary>Companion to the property above: the save target recovery adopted.</summary>
    public string? CurrentPathForTests => _lifecycle.CurrentPath;

    public FreeWDocumentFileWorkflow(
        FileCommandWorkflow lifecycle,
        DocumentPersistenceWorkflow persistence,
        FreeWDocumentFilePorts ports)
    {
        _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
        _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
        _ports = ports ?? throw new ArgumentNullException(nameof(ports));
        ArgumentNullException.ThrowIfNull(ports.GetDocument);
        ArgumentNullException.ThrowIfNull(ports.LoadDocumentAsync);
        _execution = new DocumentFileExecutionCoordinator(persistence);
    }

    public DocumentPersistenceWorkflow Persistence => _persistence;

    private Func<bool>? CaptureNativeLoadCurrentness()
    {
        if (_ports.CaptureLoadCurrentness is not { } capture) return null;
        return capture() ?? (static () => false);
    }


    public async Task<DocumentOpenWorkflowResult> OpenPathAsync(
        string path,
        bool suppressRecentFiles = false,
        CancellationToken cancellationToken = default,
        DocumentTemplateOpenMode templateMode = DocumentTemplateOpenMode.NewDocument)
    {
        var result = await _execution.OpenAsync(new DocumentOpenExecutionRequest(
            path,
            suppressRecentFiles,
            _ports.LoadDocumentAsync,
            CompleteOpenAsync: (openResult, suppressRecent, _) =>
            {
                PublishOpenedDocument(openResult, suppressRecent);
                return ValueTask.CompletedTask;
            },
            PrepareFieldContextAsync: (savedPath, _) =>
            {
                _ports.SetCurrentFileName?.Invoke(FileName(savedPath));
                return ValueTask.CompletedTask;
            },
            UpdateFieldsAsync: _ports.UpdateFieldsAsync,
            TemplateMode: templateMode)
        {
            TryLoadOpenedDocumentAsync = _ports.TryLoadOpenedDocumentAsync,
            IsInvocationCurrent = CaptureNativeLoadCurrentness()
        }, cancellationToken);

        return new(result.Outcome, result.OpenResult, result.Exception);
    }

    /// <summary>
    /// Loads an in-memory template document (a built-in template) as the editor's new, untitled
    /// document. The caller owns the dirty gate and the saved-without-path publication (the shared
    /// lifecycle's New), exactly as it does for a blank File &gt; New.
    /// </summary>
    public async Task LoadNewDocumentAsync(
        TextDocument document,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        await _ports.LoadDocumentAsync(document, cancellationToken);
        _ports.SetCurrentFileName?.Invoke(null);
        if (document.UpdateFieldsOnOpen && _ports.UpdateFieldsAsync is not null)
            await _ports.UpdateFieldsAsync(cancellationToken);
    }

    public async Task<DocumentOpenWorkflowResult> ApplyOpenResultAsync(
        DocumentOpenResult result,
        bool suppressRecentFiles = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (CaptureNativeLoadCurrentness()?.Invoke() == false)
                return new(DocumentFileExecutionOutcome.Canceled, result);
            cancellationToken.ThrowIfCancellationRequested();
            DocumentNativeLoadReceipt? native = null;
            if (_ports.TryLoadOpenedDocumentAsync is { } adopt)
            {
                native = await adopt(result, cancellationToken);
                if (!native.Value.Adopted) return new(DocumentFileExecutionOutcome.Canceled, result);
            }
            else await _ports.LoadDocumentAsync(result.Document, cancellationToken);
            bool SuppressPublication() => native is { } accepted && (!accepted.IsCurrent || cancellationToken.IsCancellationRequested);
            if (SuppressPublication()) return new(DocumentFileExecutionOutcome.Succeeded, result);
            _ports.SetCurrentFileName?.Invoke(FileName(result.SavedPath));
            if (SuppressPublication()) return new(DocumentFileExecutionOutcome.Succeeded, result);

            if (result.Document.UpdateFieldsOnOpen && _ports.UpdateFieldsAsync is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await _ports.UpdateFieldsAsync(cancellationToken);
            }

            if (SuppressPublication()) return new(DocumentFileExecutionOutcome.Succeeded, result);
            PublishOpenedDocument(result, suppressRecentFiles);
            return new(DocumentFileExecutionOutcome.Succeeded, result);
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            return new(DocumentFileExecutionOutcome.Canceled, Exception: ex);
        }
        catch (Exception ex)
        {
            return new(DocumentFileExecutionOutcome.Failed, Exception: ex);
        }
    }

    public async Task<DocumentImportWorkflowResult> ImportPdfTextPathAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var invocationCurrent = CaptureNativeLoadCurrentness();
            var result = _persistence.ImportPdfText(path);
            if (invocationCurrent?.Invoke() == false) return new(DocumentFileExecutionOutcome.Canceled, result);
            cancellationToken.ThrowIfCancellationRequested();
            DocumentNativeLoadReceipt? native = null;
            if (_ports.TryLoadImportedDocumentAsync is { } adopt)
            {
                native = await adopt(result, cancellationToken);
                if (!native.Value.Adopted) return new(DocumentFileExecutionOutcome.Canceled, result);
            }
            else await _ports.LoadDocumentAsync(result.Document, cancellationToken);
            bool SuppressPublication() => native is { } accepted && (!accepted.IsCurrent || cancellationToken.IsCancellationRequested);
            if (SuppressPublication()) return new(DocumentFileExecutionOutcome.Succeeded, result);
            _ports.SetCurrentFileName?.Invoke(null);
            if (SuppressPublication()) return new(DocumentFileExecutionOutcome.Succeeded, result);
            _lifecycle.MarkDirtyWithPath(null);
            return new(DocumentFileExecutionOutcome.Succeeded, result);
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            return new(DocumentFileExecutionOutcome.Canceled, Exception: ex);
        }
        catch (Exception ex)
        {
            return new(DocumentFileExecutionOutcome.Failed, Exception: ex);
        }
    }

    public async Task<DocumentSnapshotWorkflowResult> OpenSnapshotAsync(
        string snapshotPath,
        string? originalPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotPath);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var invocationCurrent = CaptureNativeLoadCurrentness();
            var result = _persistence.OpenSnapshot(snapshotPath, originalPath);
            if (invocationCurrent?.Invoke() == false) return new(DocumentFileExecutionOutcome.Canceled, result);
            cancellationToken.ThrowIfCancellationRequested();
            DocumentNativeLoadReceipt? native = null;
            if (_ports.TryLoadSnapshotDocumentAsync is { } adopt)
            {
                native = await adopt(result, cancellationToken);
                if (!native.Value.Adopted) return new(DocumentFileExecutionOutcome.Canceled, result);
            }
            else await _ports.LoadDocumentAsync(result.Document, cancellationToken);
            bool SuppressPublication() => native is { } accepted && (!accepted.IsCurrent || cancellationToken.IsCancellationRequested);
            if (SuppressPublication()) return new(DocumentFileExecutionOutcome.Succeeded, result);
            _ports.SetCurrentFileName?.Invoke(FileName(result.TargetPath));
            if (SuppressPublication()) return new(DocumentFileExecutionOutcome.Succeeded, result);
            // Recompute the guard baseline from the ORIGINAL path's current on-disk write time, not
            // the snapshot's -- comparing against the snapshot would fire a spurious "modified by
            // someone else" warning on every ordinary recover-then-save (matches FreeX's
            // SetCurrentFilePathForRecovery rationale). No original file (moved/deleted since the
            // crash) means nothing to compare against, so the guard stays off until the next save.
            _currentFileSourceLastWriteTimeUtc =
                result.TargetPath is not null && File.Exists(result.TargetPath)
                    ? File.GetLastWriteTimeUtc(result.TargetPath)
                    : null;
            // Recovery adopts the ORIGINAL file as its save target, so carry over the same
            // write-restriction verdict OpenSnapshot computed for it -- otherwise recovering onto a
            // read-only original lands in exactly the fully-editable-with-no-indication state this
            // change removes from Open.
            _readOnlySourcePath = result.IsFileSystemReadOnly ? result.TargetPath : null;
            _lifecycle.MarkDirtyWithPath(result.TargetPath);
            return new(DocumentFileExecutionOutcome.Succeeded, result);
        }
        catch (OperationCanceledException ex)
            when (cancellationToken.IsCancellationRequested || ex is DocumentPasswordCanceledException)
        {
            return new(DocumentFileExecutionOutcome.Canceled, Exception: ex);
        }
        catch (Exception ex)
        {
            return new(DocumentFileExecutionOutcome.Failed, Exception: ex);
        }
    }

    public Task<DocumentSaveWorkflowResult> SaveCurrentPathAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        // A read-only source must never be written back to in place: report the same SaveAsRequired
        // outcome an unsaveable format does, which FreeWDocumentFileCommandSession already turns
        // into a Save-As prompt. Without this the user only learns the file is read-only when the
        // underlying write throws "access to the path is denied" -- after they have already edited.
        if (IsCurrentFileReadOnly)
            return Task.FromResult(new DocumentSaveWorkflowResult(DocumentFileExecutionOutcome.SaveAsRequired));

        if (_currentSaveTarget is { } current
            && current.Document.TryGetTarget(out var savedDocument)
            && ReferenceEquals(savedDocument, _ports.GetDocument())
            && PlatformPathIdentityComparer.Current.Equals(current.Target.Path, path))
        {
            return SaveTargetAsync(current.Target, DocumentSaveExecutionKind.Save, cancellationToken);
        }

        return _persistence.TryResolveCurrentSaveTarget(path, _ports.GetDocument(), out var target)
            ? SaveTargetAsync(target, DocumentSaveExecutionKind.Save, cancellationToken)
            : Task.FromResult(new DocumentSaveWorkflowResult(DocumentFileExecutionOutcome.SaveAsRequired));
    }

    public Task<DocumentSaveWorkflowResult> SavePathAsync(
        string path,
        int filterIndex = 0,
        DocumentSaveExecutionKind kind = DocumentSaveExecutionKind.Save,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var resolved = filterIndex == 0
            ? _persistence.TryResolveCurrentSaveTarget(path, _ports.GetDocument(), out var target)
            : _persistence.TryResolveSaveTarget(path, filterIndex, out target);
        return resolved
            ? SaveTargetAsync(target, kind, cancellationToken)
            : Task.FromResult(new DocumentSaveWorkflowResult(DocumentFileExecutionOutcome.UnsupportedFormat));
    }

    public async Task<DocumentSaveWorkflowResult> SaveTargetAsync(
        DocumentSaveTarget target,
        DocumentSaveExecutionKind kind,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        // Only guard a save that overwrites the SAME path this document's identity already tracks
        // (_lifecycle.CurrentPath). Save-As/Save-Copy to a different path -- or the first save of a
        // never-saved document, where CurrentPath is null -- has nothing to compare against, so the
        // comparer's null-safe Equals naturally turns the guard off rather than needing a separate
        // Kind check.
        var expectedLastWriteTimeUtc = PlatformPathIdentityComparer.Current.Equals(
            _lifecycle.CurrentPath,
            target.Path)
                ? _currentFileSourceLastWriteTimeUtc
                : null;

        var document = _ports.GetDocument();
        var result = await _execution.SaveAsync(new DocumentSaveExecutionRequest(
            document,
            target,
            kind,
            PrepareDocumentAsync: _ports.PrepareDocumentAsync,
            ConfirmCompatibilityAsync: _ports.ConfirmSaveCompatibilityAsync,
            ExpectedLastWriteTimeUtc: expectedLastWriteTimeUtc,
            ConfirmExternallyModifiedOverwriteAsync: _ports.ConfirmExternallyModifiedOverwriteAsync,
            CompleteSaveAsync: (savedTarget, _) =>
            {
                PublishSavedDocument(savedTarget.Path);
                document.Preserved.SourceDocxConformance = savedTarget.Adapter is DocxFileAdapter docx
                    ? docx.Conformance
                    : null;
                _currentSaveTarget = (savedTarget, new WeakReference<TextDocument>(document));
                return ValueTask.CompletedTask;
            }), cancellationToken);

        return new(result.Outcome, target, result.CompatibilityPlan, result.Exception);
    }

    /// <summary>
    /// Rebase this workflow's external-modification guard baseline for a top-level window opened
    /// via View &gt; New Window, which shares <paramref name="path"/> (CurrentPath) and dirty state
    /// with the window it was cloned from but gets its OWN <see cref="FreeWDocumentFileWorkflow"/>
    /// instance -- and therefore its own <see cref="_currentFileSourceLastWriteTimeUtc"/>, which
    /// otherwise stays at its default null forever (New Window never calls OpenPathAsync/SaveTargetAsync,
    /// the only two paths that normally set it). A null baseline makes <see cref="SaveTargetAsync"/>
    /// skip the conflict check entirely (r137-remediation2), so the new window's first save would
    /// always write straight through even if the source window saved in between. Callers pass the
    /// path this window was handed (<c>FreeWDocumentWindowPlan.CurrentPath</c>); the same on-disk
    /// write-time capture used at Open/Recover time re-establishes an equivalent baseline here.
    /// </summary>
    public void ApplyWindowState(string? path)
    {
        _currentSaveTarget = null;
        _currentFileSourceLastWriteTimeUtc =
            path is not null && File.Exists(path)
                ? File.GetLastWriteTimeUtc(path)
                : null;
        // Same reasoning for the read-only marker: a New Window clone gets its own workflow instance
        // and never runs Open, so re-probe the path it was handed instead of leaving the clone
        // editable (and its Save silently failing) on a read-only source.
        _readOnlySourcePath = FileWriteRestrictionProbe.IsWriteRestricted(path) ? path : null;
    }

    private void PublishOpenedDocument(DocumentOpenResult result, bool suppressRecentFiles)
    {
        _currentSaveTarget = null;
        _currentFileSourceLastWriteTimeUtc = result.SourceLastWriteTimeUtc;
        _readOnlySourcePath = result.IsFileSystemReadOnly ? result.SavedPath : null;

        if (result.SavedPath is null)
        {
            _lifecycle.MarkSavedWithoutPath();
            return;
        }

        _lifecycle.MarkSavedWithPath(
            result.SavedPath,
            suppressRecentFiles);
    }

    private void PublishSavedDocument(string path)
    {
        // Rebase the guard to the write this save just produced (kind == Save only -- Save Copy
        // never calls this callback, by design, since it doesn't change the document's identity).
        _currentFileSourceLastWriteTimeUtc = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
        // The write just succeeded, so this path is demonstrably writable -- clear any read-only
        // marker inherited from the source file (Save-As off a read-only original is the normal way
        // out of the read-only state).
        _readOnlySourcePath = null;
        _lifecycle.MarkSavedWithPath(
            path,
            suppressRecentFiles: false,
            () => _ports.SetCurrentFileName?.Invoke(FileName(path)));
    }

    private static string? FileName(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : Path.GetFileName(path);
}
