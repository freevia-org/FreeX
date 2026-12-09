using Avalonia.Controls;
using Free.Shared.AppServices;
using Free.Shared.IO;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.Model;
using FreeW.Core.IO;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private OpenDocumentFileSession? _documentSession;
    private OpenDocumentFileWindow? _documentWindow;
    private IDisposable? _documentObservation;
    private Guid _documentBindingEpoch = Guid.NewGuid();
    private bool _changingDocumentBinding;
    private bool _documentHostClosed;
    private readonly Func<string, Task<SaveChangesPrompt>>? _documentPromptOverride;
    private readonly Func<RecentFilesStore>? _documentRecentFilesFactory;
    private readonly Func<FreeWDocumentOpenPickerRequest, Task<string?>>? _documentOpenPickerOverride;
    private readonly Func<FreeWDocumentSavePickerRequest, Task<FreeWDocumentSavePickerResult?>>? _documentSavePickerOverride;
    private sealed record FileInvocation(OpenDocumentFileSession? Owner, OpenDocumentFileWindow? Window, Guid Epoch);
    private sealed class DocumentReplacementDeclinedException : OperationCanceledException { }

    private FileInvocation CaptureFileInvocation() => new(_documentSession, _documentWindow, _documentBindingEpoch);
    private bool IsFileInvocationCurrent(FileInvocation invocation) => !_documentHostClosed
        && ReferenceEquals(invocation.Owner, _documentSession) && ReferenceEquals(invocation.Window, _documentWindow)
        && invocation.Epoch == _documentBindingEpoch
        && (invocation.Owner is null || !invocation.Owner.IsDisposed && invocation.Window?.IsCurrent == true);
    private TextDocument CanonicalFileDocument => _documentSession?.Document ?? _editor.Document;

    private OpenDocumentFileSession CreateDocumentFileOwner(TextDocument document, OpenDocumentFileOrigin origin) =>
        CreateDocumentFileOwnerCore(document, origin, _documentPersistence, _createAutosaveSession);

    private static OpenDocumentFileSession CreateDocumentFileOwnerCore(TextDocument document, OpenDocumentFileOrigin origin,
        DocumentPersistenceWorkflow persistence, Func<AutosaveDocumentPorts<TextDocument>, FreeWAutosaveSession>? sessionFactory = null)
    {
        var editing = new OpenDocumentEditingSession(document); OpenDocumentAutosaveRegistration? registration = null;
        try
        {
            var owner = new OpenDocumentFileSession(editing, persistence, origin, new(
                ports => sessionFactory?.Invoke(ports) ?? new FreeWAutosaveSession(ports),
                (interval, snapshot, emergency) => registration = new(interval, snapshot, emergency)));
            try { OpenDocumentAutosaveRegistration.Bind(owner, registration!); }
            catch { owner.Dispose(); throw; }
            return owner;
        }
        catch { editing.Dispose(); throw; }
    }

    private static void PrepareFreshDocument(TextDocument document, string? path, DocumentView? configuration = null)
    {
        // Fresh load normalization precedes its first canonical baseline, never a live-owner reanchor.
        if (document.Blocks.Count == 0) document.Blocks.Add(new Paragraph());
        if (!document.UpdateFieldsOnOpen) return;
        using var preparation = new DocumentView();
        if (configuration is not null) preparation.CopyFieldPreparationViewSettingsFrom(configuration);
        preparation.LoadDocument(document);
        if (configuration is not null && double.IsFinite(configuration.Bounds.Width) && configuration.Bounds.Width > 0)
        {
            var width = configuration.Bounds.Width;
            preparation.Measure(new global::Avalonia.Size(width, double.PositiveInfinity));
            preparation.Arrange(new global::Avalonia.Rect(0, 0, width, Math.Max(1, preparation.DesiredSize.Height)));
        }
        preparation.CurrentFileName = path is null ? null : Path.GetFileName(path);
        preparation.UpdateFields();
    }

    private void AttachInitialDocumentOwner(OpenDocumentFileSession owner)
    {
        _changingDocumentBinding = true; OpenDocumentFileWindow? membership = null;
        try
        {
            membership = owner.AttachWindow(); _editor.AttachDocument(owner.Editing);
            InstallDocumentOwner(owner, membership);
        }
        catch { if (membership is not null) owner.AbandonRetiredWindow(membership); throw; }
        finally { _changingDocumentBinding = false; }
        SyncDocumentFileChrome();
    }
    private void InstallDocumentOwner(OpenDocumentFileSession owner, OpenDocumentFileWindow membership)
    {
        _documentObservation?.Dispose();
        _documentSession = owner; _documentWindow = membership; _documentBindingEpoch = Guid.NewGuid();
        _documentObservation = membership.ObserveState(_ => SyncDocumentFileChrome());
    }
    private void SyncDocumentFileChrome()
    {
        if (_documentHostClosed || _documentSession is not { IsDisposed: false } owner
            || _documentWindow?.IsCurrent != true) return;
        var state = owner.State;
        _fileWorkflow.Workflow.ApplyDocumentState(state.Path, state.IsDirty);
    }

    private async ValueTask<DocumentNativeLoadReceipt> ReplaceFreshDocumentAsync(TextDocument document, OpenDocumentFileOrigin origin,
        FileInvocation invocation, CancellationToken cancellationToken = default)
    {
        if (!IsFileInvocationCurrent(invocation) || cancellationToken.IsCancellationRequested) return DocumentNativeLoadReceipt.Declined;
        if (ReferenceEquals(document, invocation.Owner?.Document))
            throw new ArgumentException("Fresh document replacement cannot create a second authority for the live canonical object.", nameof(document));
        OpenDocumentFileSession? candidate = null; OpenDocumentFileWindow? candidateWindow = null;
        var restoreView = _editor.CaptureDocumentAttachmentRollback(); var adopted = false;
        var receipt = DocumentNativeLoadReceipt.Declined;
        try
        {
            bool Stage()
            {
                if (!IsFileInvocationCurrent(invocation)) return false;
                StopReadAloud();
                PrepareFreshDocument(document, origin.Path, _editor);
                candidate = CreateDocumentFileOwner(document, origin);
                candidateWindow = candidate.AttachWindow();
                _changingDocumentBinding = true;
                _editor.AttachDocument(candidate.Editing);
                return _editor.IsAttachedToDocument(candidate.Editing);
            }
            void Commit()
            {
                InstallDocumentOwner(candidate!, candidateWindow!);
                var accepted = CaptureFileInvocation();
                receipt = DocumentNativeLoadReceipt.Accept(() => IsFileInvocationCurrent(accepted));
            }
            void Rollback()
            {
                if (!ReferenceEquals(_documentSession, invocation.Owner) && !ReferenceEquals(_documentSession, candidate)) return;
                _changingDocumentBinding = true;
                _documentObservation?.Dispose(); _documentObservation = null;
                _documentSession = invocation.Owner; _documentWindow = invocation.Window; _documentBindingEpoch = invocation.Epoch;
                restoreView();
                if (invocation.Window?.IsCurrent == true)
                    _documentObservation = invocation.Window.ObserveState(_ => SyncDocumentFileChrome());
            }
            if (invocation.Owner is null)
            {
                try
                {
                    if (!Stage() || !IsFileInvocationCurrent(invocation) || cancellationToken.IsCancellationRequested) { Rollback(); return DocumentNativeLoadReceipt.Declined; }
                    Commit(); adopted = true;
                }
                catch { Rollback(); throw; }
            }
            else
            {
                var result = await invocation.Owner.ReplaceWindowAsync(CreateDocumentOperationHost(invocation, "opening"),
                    new(Stage, Commit, Rollback), cancellationToken);
                adopted = result.Adopted;
                if (result.Exception is not null)
                {
                    if (!adopted) throw result.Exception;
                    if (receipt.IsCurrent)
                        await _fileWorkflow.ShowFileCommandErrorAsync("The document opened, but its previous session could not be retired.", result.Exception);
                }
            }
            if (adopted && receipt.IsCurrent)
            {
                _mailMerge?.Session.EndPreview();
                if (receipt.IsCurrent)
                    ApplyViewDepthTransition(_viewSession.RestoreLiveEditor(), updateStatus: false);
            }
            return adopted ? receipt : DocumentNativeLoadReceipt.Declined;
        }
        finally
        {
            _changingDocumentBinding = false;
            if (!adopted) candidate?.Dispose();
            else if (IsVisible && candidate is not null && receipt.IsCurrent) OpenDocumentAutosaveRegistration.Start(candidate);
            SyncDocumentFileChrome();
        }
    }

    private FreeWDocumentFileWorkflow CreateNativeDocumentWorkflow(FileInvocation? captured = null)
    {
        FileInvocation Invocation() => captured ?? CaptureFileInvocation();
        return new(_fileWorkflow.Workflow, _documentPersistence, new FreeWDocumentFilePorts(
            GetDocument: () => CanonicalFileDocument,
            LoadDocumentAsync: async (document, token) =>
            {
                if (!(await ReplaceFreshDocumentAsync(document, new(), Invocation(), token)).Adopted) throw new DocumentReplacementDeclinedException();
            },
            ConfirmSaveCompatibilityAsync: (plan, _) => new(SaveCompatibilityWarningDialog.ShowAsync(this, plan)),
            ConfirmExternallyModifiedOverwriteAsync: (path, token) => _fileWorkflow.ConfirmExternallyModifiedOverwriteAsync(path, token))
        {
            CaptureLoadCurrentness = () => { var invocation = Invocation(); return () => IsFileInvocationCurrent(invocation); },
            TryLoadOpenedDocumentAsync = (result, token) => ReplaceFreshDocumentAsync(result.Document,
                new(result.SavedPath, IsReadOnly: result.IsFileSystemReadOnly, LastWriteTimeUtc: result.SourceLastWriteTimeUtc), Invocation(), token),
            TryLoadSnapshotDocumentAsync = (result, token) => ReplaceFreshDocumentAsync(result.Document,
                new(result.TargetPath, InitiallyDirty: true, IsReadOnly: result.IsFileSystemReadOnly,
                    LastWriteTimeUtc: result.TargetPath is { } path && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null), Invocation(), token),
            TryLoadImportedDocumentAsync = (result, token) => ReplaceFreshDocumentAsync(result.Document, new(InitiallyDirty: true), Invocation(), token)
        });
    }

    private FreeWDocumentFileCommandSession CreateCurrentFileCommands()
    {
        var invocation = CaptureFileInvocation(); var files = CreateNativeDocumentWorkflow(invocation);
        return new(files, new(
            CurrentPath: () => invocation.Owner?.CurrentPath,
            CurrentFileName: () => invocation.Owner?.CurrentPath is { } path ? Path.GetFileName(path) : null,
            NewAsync: async (_, load) =>
            {
                if (!IsFileInvocationCurrent(invocation)) return false;
                try { await load(); return true; } catch (DocumentReplacementDeclinedException) { return false; }
            },
            OpenAsync: async (_, picker, open) =>
            {
                if (!IsFileInvocationCurrent(invocation)) return false;
                var path = await picker();
                return IsFileInvocationCurrent(invocation) && !string.IsNullOrWhiteSpace(path) && await open(path);
            },
            SaveAsync: (_, _) => SaveCurrentDocumentOwnerAsync()),
            new(
                LoadNewDocumentAsync: async () =>
                {
                    if (!(await ReplaceFreshDocumentAsync(FreeW.App.Presentation.Documents.FreeWNewBlankDocumentFactory.Create(), new(), invocation)).Adopted)
                        throw new DocumentReplacementDeclinedException();
                },
                PickOpenPathAsync: request => _documentOpenPickerOverride?.Invoke(request) ?? PromptOpenPathAsync(request),
                PickPdfImportPathAsync: _pickPdfImportPathAsync,
                PickSaveTargetAsync: request => _documentSavePickerOverride?.Invoke(request) ?? PromptSavePathAsync(request),
                PresentFeedback: feedback => ApplyFileFeedback(feedback)), FileText);
    }

    private OpenDocumentFileOperationHost CreateDocumentOperationHost(FileInvocation invocation, string action = "closing") => new(
        invocation.Window ?? throw new InvalidOperationException("No current top-level document membership."),
        () => IsFileInvocationCurrent(invocation),
        ChooseSaveTargetAsync: token => PickDocumentOwnerTargetAsync(invocation, null, null, 0, token),
        ConfirmCompatibilityAsync: (plan, _) => new(SaveCompatibilityWarningDialog.ShowAsync(this, plan)),
        ConfirmExternalOverwriteAsync: (path, token) => _fileWorkflow.ConfirmExternallyModifiedOverwriteAsync(path, token),
        ConfirmCloseAsync: async _ => _documentPromptOverride is not null ? await _documentPromptOverride(action)
            : await AvaloniaSaveChangesDialog.ShowAsync(this, AvaloniaSaveChangesPromptText.ForDocumentAction(
                FreeWApplicationFrameDescriptor.Title.ApplicationName,
                invocation.Owner?.CurrentPath is { } path ? Path.GetFileName(path) : FileText.FallbackDisplayName, action, UiText.Get)));

    private async ValueTask<DocumentSaveTarget?> PickDocumentOwnerTargetAsync(FileInvocation invocation,
        string? suggestedName, string? preferredExtension, int preferredFilter, CancellationToken cancellationToken)
    {
        if (!IsFileInvocationCurrent(invocation) || invocation.Owner is not { } owner) return null;
        var request = new FreeWDocumentSavePickerRequest(FileText.SavePickerTitle, owner.CurrentPath,
            owner.CurrentPath is { } path ? Path.GetFileName(path) : null, suggestedName, preferredExtension)
        { PreferredFilterIndex = preferredFilter, DefaultFilterIndex = owner.GetSourceSaveFilterIndex(preferredExtension) };
        var selection = await (_documentSavePickerOverride?.Invoke(request) ?? PromptSavePathAsync(request));
        if (!IsFileInvocationCurrent(invocation) || cancellationToken.IsCancellationRequested || selection is null) return null;
        return owner.TryResolveSaveTarget(selection.Path, selection.FilterIndex > 0 ? selection.FilterIndex : preferredFilter, out var target) ? target : null;
    }

    private async Task<bool> SaveCurrentDocumentOwnerAsync()
    {
        var invocation = CaptureFileInvocation();
        if (!IsFileInvocationCurrent(invocation) || invocation.Owner is null) return false;
        return CompleteDocumentOwnerSave(invocation, await invocation.Owner.SaveAsync(CreateDocumentOperationHost(invocation)), DocumentSaveExecutionKind.Save);
    }
    private async Task<bool> SaveDocumentOwnerAsAsync(string? preferredExtension = null, int preferredFilter = 0,
        DocumentSaveExecutionKind kind = DocumentSaveExecutionKind.Save)
    {
        var invocation = CaptureFileInvocation(); if (!IsFileInvocationCurrent(invocation) || invocation.Owner is null) return false;
        var host = CreateDocumentOperationHost(invocation) with
        { ChooseSaveTargetAsync = token => PickDocumentOwnerTargetAsync(invocation, null, preferredExtension, preferredFilter, token) };
        return CompleteDocumentOwnerSave(invocation, await invocation.Owner.SaveAsAsync(host, kind), kind);
    }
    private async Task<bool> SaveDocumentOwnerPathAsync(string path, int filterIndex, DocumentSaveExecutionKind kind)
    {
        var invocation = CaptureFileInvocation();
        if (!IsFileInvocationCurrent(invocation) || invocation.Owner is not { } owner || !owner.TryResolveSaveTarget(path, filterIndex, out var target)) return false;
        return CompleteDocumentOwnerSave(invocation, await owner.SaveTargetAsync(CreateDocumentOperationHost(invocation), target, kind), kind);
    }
    private bool CompleteDocumentOwnerSave(FileInvocation invocation, OpenDocumentFileSaveResult result, DocumentSaveExecutionKind kind)
    {
        if (!IsFileInvocationCurrent(invocation)) return result.Succeeded;
        if (result.Adopted && result.Target is { } target && kind == DocumentSaveExecutionKind.Save)
            _fileWorkflow.Workflow.MarkSavedWithPath(target.Path, suppressRecentFiles: false, beforeChanged: SyncDocumentFileChrome);
        if (!IsFileInvocationCurrent(invocation)) return result.Succeeded;
        SyncDocumentFileChrome();
        if (!IsFileInvocationCurrent(invocation)) return result.Succeeded;
        return ApplyFileFeedback(FreeWDocumentFileFeedbackPlanner.PlanSave(
            new(result.Outcome, result.Target, result.CompatibilityPlan, result.Exception), kind, result.Target?.Path ?? string.Empty));
    }

    private void PresentMailMergeDocument(TextDocument document)
    {
        if (_documentSession is not { IsDisposed: false } owner || _documentWindow?.IsCurrent != true) return;
        _changingDocumentBinding = true;
        try
        {
            StopReadAloud();
            if (ReferenceEquals(document, owner.Document)) _editor.AttachDocument(owner.Editing);
            else _editor.LoadDocument(document); // transient preview only; fixed file/history/autosave owner is unchanged
        }
        finally { _changingDocumentBinding = false; SyncDocumentFileChrome(); }
    }

    private void OpenIndependentDocumentWindow(TextDocument document)
    {
        PrepareFreshDocument(document, null);
        var owner = CreateDocumentFileOwner(document, new(InitiallyDirty: true));
        try
        {
            var window = new MainWindow([], _options, _optionsStore, documentPersistence: _documentPersistence,
                suppressStartupRecoveryOffer: true, createAutosaveSession: _createAutosaveSession, documentFileSession: owner,
                promptSaveChangesAsync: _documentPromptOverride, pickDocumentOpenPathAsync: _documentOpenPickerOverride,
                pickDocumentSaveTargetAsync: _documentSavePickerOverride,
                loadDocumentRecentFilesStore: _documentRecentFilesFactory,
                quickPartLibrary: _quickParts);
            window.Show();
        }
        catch { owner.Dispose(); throw; }
    }

    private async Task<DocumentFileExecutionOutcome> RecoverDocumentCandidateAsync(AutosaveRecoveryCandidate candidate, bool useCurrent)
    {
        if (useCurrent)
        {
            var invocation = CaptureFileInvocation();
            if (!IsFileInvocationCurrent(invocation)) return DocumentFileExecutionOutcome.Canceled;
            return (await CreateNativeDocumentWorkflow(invocation).OpenSnapshotAsync(candidate.SnapshotPath, candidate.Sidecar.OriginalFilePath)).Outcome;
        }
        try
        {
            var window = await CreateRecoveredSnapshotWindowAsync(candidate.SnapshotPath, candidate.Sidecar.OriginalFilePath);
            window.Show(); window.Activate(); return DocumentFileExecutionOutcome.Succeeded;
        }
        catch (DocumentPasswordCanceledException) { return DocumentFileExecutionOutcome.Canceled; }
        catch (OperationCanceledException) { return DocumentFileExecutionOutcome.Canceled; }
        catch { return DocumentFileExecutionOutcome.Failed; }
    }

    private void OnUnscopedEditorDocumentLoaded()
    {
        if (_changingDocumentBinding || _documentHostClosed) return;
        if (_documentSession is { IsDisposed: false } current && ReferenceEquals(_editor.Document, current.Document))
        {
            _changingDocumentBinding = true;
            try { _editor.AttachDocument(current.Editing); }
            finally { _changingDocumentBinding = false; SyncDocumentFileChrome(); }
            return;
        }
        // A caller has already replaced the native document without a file operation. Preserve
        // the retired source's recovery and adopt a distinct dirty untitled source, never its path.
        var old = _documentSession; var oldWindow = _documentWindow; _changingDocumentBinding = true;
        try
        {
            _documentObservation?.Dispose(); _documentObservation = null;
            if (oldWindow is not null) old?.AbandonRetiredWindow(oldWindow);
            var owner = CreateDocumentFileOwner(_editor.Document, new(InitiallyDirty: true));
            _editor.AttachDocument(owner.Editing); InstallDocumentOwner(owner, owner.AttachWindow());
            _mailMerge?.Session.EndPreview();
            if (IsVisible) OpenDocumentAutosaveRegistration.Start(owner);
        }
        finally { _changingDocumentBinding = false; SyncDocumentFileChrome(); }
    }

    private void ReleaseNativeDocumentHost()
    {
        if (_documentHostClosed) return; _documentHostClosed = true;
        _documentObservation?.Dispose(); _documentObservation = null;
        if (_documentWindow is { } membership) _documentSession?.AbandonRetiredWindow(membership);
        _notesPane.ReleaseDocumentAttachment(); _splitEditor?.Dispose(); _editor.Dispose(); _autosave.Dispose();
    }
}
