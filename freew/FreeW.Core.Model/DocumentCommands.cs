using Free.Shared.Commands;

namespace FreeW.Core.Model;

/// <summary>Context a document command mutates — the document plus a redraw signal.</summary>
public interface IDocumentCommandContext
{
    TextDocument Document { get; }

    /// <summary>The active review author for revisions created by document commands.</summary>
    string? RevisionAuthor => null;
}

/// <summary>A reversible edit to a <see cref="TextDocument"/>.</summary>
public interface IDocumentCommand
{
    string Label { get; }
    int EstimatedBytes => 256;
    DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.BodyText;
    void Apply(IDocumentCommandContext context);
    void Revert(IDocumentCommandContext context);

    /// <summary>
    /// Whether executing this command would actually change the document. When false, the bus
    /// skips it entirely (no Apply, no undo entry) so a no-op edit doesn't clear the redo history
    /// or pollute the undo stack. Defaults to true — commands that can be invoked on a target
    /// where they'd do nothing (e.g. "Bring Forward" on the already-topmost floating object)
    /// override this. Mirrors FreeP's IPresentationCommand.HasEffect.
    /// </summary>
    bool HasEffect(IDocumentCommandContext context) => true;
}

/// <summary>
/// Optional source-owner checks for commands whose targets can be replaced between planning and
/// execution. Composite commands run these checks before touching any guarded transaction member.
/// This does not make arbitrary command failures or rollback failures atomic.
/// </summary>
internal interface IDocumentCommandOwnershipPreflight
{
    void ValidateApplyOwnership(IDocumentCommandContext context);
    void ValidateRevertOwnership(IDocumentCommandContext context);
}

/// <summary>Current source-lock checks, independent of child text offsets or ownership checks.</summary>
internal interface IDocumentCommandAvailabilityPreflight
{
    void ValidateApplyAvailability(IDocumentCommandContext context);
    // Called only by a composite after every child's availability has passed on the same
    // pre-transaction graph. Each child must still honor its current range/lock checks.
    void ApplyAfterAvailabilityPreflight(IDocumentCommandContext context);
}

// Invocation-local proof from trusted wrappers: admission refused before source delegation,
// or a composite completed every compensation. An arbitrary exception is not such proof.
internal interface IDocumentCommandFailureProof
{
    bool LastFailureLeftSourceUnchanged { get; }
    bool LastFailureWasCompensated => false;
}

public enum DocumentCommandMutationKind
{
    BodyText,
    BodyFormatting,
    Comment,
    FormField,
    Mixed
}

/// <summary>
/// Groups several <see cref="IDocumentCommand"/> instances into a single undoable action.
/// Applying executes the inner commands in order; reverting executes them in reverse order.
/// This makes multi-property dialog applications (e.g. the Font dialog setting family +
/// size + bold in one OK) appear as a single undo step.
/// </summary>
public sealed class CompositeDocumentCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IRecordedDocumentReplay, IDocumentCommandFailureProof
{
    private readonly string _label;
    private readonly IReadOnlyList<IDocumentCommand> _commands;
    private RecordedDocumentReplayGroup? _recordedReplay;
    private bool _lastFailureLeftSourceUnchanged;
    private bool _lastFailureWasCompensated;
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _lastFailureLeftSourceUnchanged;
    bool IDocumentCommandFailureProof.LastFailureWasCompensated => _lastFailureWasCompensated;
    IReadOnlyList<RecordedDocumentReplayStep>? IRecordedDocumentReplay.ReplaySteps => _recordedReplay?.Steps;

    // Tracks which children are currently applied and therefore must be reverted.
    // Seeded to EVERY child at construction time (not left empty) because
    // DocumentCommandBus.CommitUndoGroup builds a composite from children that were
    // already applied individually as Execute() collected them into the batch -- it
    // never calls this composite's own Apply(). Without seeding, Revert() on such a
    // composite would find an empty list and silently do nothing (a no-op "undo" that
    // leaves the document exactly as edited). Apply() below resets this list itself
    // when it actually runs, so the direct-construct-then-Execute path (e.g.
    // DocumentObjectEditingCoordinator's Resize composites) is unaffected.
    private readonly List<IDocumentCommand> _applied;

    public CompositeDocumentCommand(string label, IReadOnlyList<IDocumentCommand> commands)
    {
        _label = label;
        _commands = commands.ToArray();
        _applied = [.. _commands];
    }

    // This factory is used only for children actually applied and recorded by this bus.
    // The public constructor never manufactures a replay certificate.
    internal static CompositeDocumentCommand FromApplied(string label, IReadOnlyList<IDocumentCommand> commands)
    {
        var result = new CompositeDocumentCommand(label, commands);
        result._recordedReplay = RecordedDocumentReplayGroup.FromApplied(result._commands);
        return result;
    }

    public string Label => _label;

    public DocumentCommandMutationKind MutationKind => Classify(_commands);

    public int EstimatedBytes =>
        _commands.Count == 0 ? 0 : (int)Math.Min(int.MaxValue,
            _commands.Sum(command => (long)command.EstimatedBytes) + (_recordedReplay?.EstimatedBytes ?? 0));

    public void Apply(IDocumentCommandContext context)
    {
        _lastFailureWasCompensated = false;
        _lastFailureLeftSourceUnchanged = true;
        if (_recordedReplay is not null) _recordedReplay.Validate(context, apply: true);
        else { ValidateApplyOwnership(context); ValidateApplyAvailability(context); }
        ApplyChildren(context);
    }

    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) =>
        ApplyChildren(context);

    private void ApplyChildren(IDocumentCommandContext context)
    {
        _lastFailureWasCompensated = false;
        _lastFailureLeftSourceUnchanged = false;
        _applied.Clear();
        foreach (var cmd in _commands)
        {
            try
            {
                if (cmd is IDocumentCommandAvailabilityPreflight guarded)
                    guarded.ApplyAfterAvailabilityPreflight(context);
                else
                    cmd.Apply(context);
            }
            catch (Exception failure)
            {
                var failures = new List<Exception> { failure };
                try { cmd.Revert(context); }
                catch (Exception rollback) { failures.Add(rollback); }
                for (var index = _applied.Count - 1; index >= 0; index--)
                    try { _applied[index].Revert(context); }
                    catch (Exception rollback) { failures.Add(rollback); }
                _applied.Clear();
                _lastFailureLeftSourceUnchanged = failures.Count == 1;
                _lastFailureWasCompensated = failures.Count == 1;
                if (failures.Count > 1) throw new AggregateException("Apply and compensation failed.", failures);
                throw;
            }

            _applied.Add(cmd);
        }
    }

    public void Revert(IDocumentCommandContext context)
    {
        _lastFailureWasCompensated = false;
        _lastFailureLeftSourceUnchanged = true;
        ValidateRevertOwnership(context);
        _lastFailureLeftSourceUnchanged = false;
        RevertChildren(context);
    }

    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) =>
        ValidateApplyOwnership(context);

    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) =>
        ValidateRevertOwnership(context);

    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) =>
        ValidateApplyAvailability(context);

    private void ValidateApplyAvailability(IDocumentCommandContext context)
    {
        if (_recordedReplay is not null) { _recordedReplay.Validate(context, apply: true); return; }
        foreach (var command in _commands.OfType<IDocumentCommandAvailabilityPreflight>())
            command.ValidateApplyAvailability(context);
    }

    private void ValidateApplyOwnership(IDocumentCommandContext context)
    {
        if (_recordedReplay is not null) { _recordedReplay.Validate(context, apply: true); return; }
        foreach (var command in _commands.OfType<IDocumentCommandOwnershipPreflight>())
            command.ValidateApplyOwnership(context);
    }

    private void ValidateRevertOwnership(IDocumentCommandContext context)
    {
        if (_recordedReplay is not null) { _recordedReplay.Validate(context, apply: false); return; }
        foreach (var command in _applied.OfType<IDocumentCommandOwnershipPreflight>())
            command.ValidateRevertOwnership(context);
    }

    private void RevertChildren(IDocumentCommandContext context)
    {
        var reverted = new List<IDocumentCommand>();
        try
        {
            for (var index = _applied.Count - 1; index >= 0; index--)
            {
                _applied[index].Revert(context);
                reverted.Add(_applied[index]);
            }
        }
        catch (Exception failure)
        {
            // Normal Undo is not best-effort compensation. Restore completed siblings where
            // possible, surface every failure, and retain this entry for the bus's stack repair.
            var failures = new List<Exception> { failure };
            for (var index = reverted.Count - 1; index >= 0; index--)
                try { reverted[index].Apply(context); }
                catch (Exception compensation) { failures.Add(compensation); }
            if (failures.Count > 1) throw new AggregateException("Undo and compensation failed.", failures);
            throw;
        }
        _applied.Clear();
    }

    private static DocumentCommandMutationKind Classify(IReadOnlyList<IDocumentCommand> commands)
    {
        if (commands.Count == 0)
            return DocumentCommandMutationKind.Mixed;

        var first = commands[0].MutationKind;
        for (var i = 1; i < commands.Count; i++)
        {
            if (commands[i].MutationKind != first)
                return DocumentCommandMutationKind.Mixed;
        }

        return first;
    }
}

/// <summary>
/// FreeW's undo/redo command bus. The mechanics — paired stacks, depth/byte budget, redo
/// invalidation — are the shared <see cref="UndoRedoStack{TCommand,TPayload}"/>; this bus only
/// adds the document-command apply/revert and a change notification for the view to redraw.
/// </summary>
public sealed partial class DocumentCommandBus(IDocumentCommandContext context)
{
    private const int MaxDepth = 200;
    private const int MaxBytes = 50 * 1024 * 1024;

    private readonly UndoRedoStack<IDocumentCommand, object?> _stack = new(MaxDepth, MaxBytes);
    private readonly IDocumentCommandContext _context = context;

    // Batch / undo-group support: when non-null, Execute() collects into this list
    // instead of pushing directly onto the undo stack.
    private List<IDocumentCommand>? _batch;

    // Set by BeginUndoGroup(notifyOnEachExecute: true). Most callers batch several commands that were
    // each computed against the model directly (e.g. DocumentEditingSession.ApplyMultilevelListDefinition),
    // so they neither need nor want a redraw between commands. Find & Replace's Replace All is different: each replacement
    // is found by walking the *rendered* surface via TextPointer, and the WPF host's per-edit pipeline
    // (TryApplyBodyTextInput -> CommitToModel/PlaceCaretAtModelTextOffset) only stays correct if Changed's
    // Render() runs between edits -- otherwise the next edit's CommitToModel() re-reads the stale rendered
    // surface and silently discards every replacement but the last (see FindReplaceDialog.cs ReplaceAll).
    private bool _notifyOnEachBatchedExecute;

    /// <summary>Raised after any execute/undo/redo so the view can refresh.</summary>
    public event Action? Changed;

    public bool CanUndo => HasOwnerBinding ? IsOwnerBindingCurrent && _ownerBinding!.Owner.CanUndo : _stack.CanUndo;
    public bool CanRedo => HasOwnerBinding ? IsOwnerBindingCurrent && _ownerBinding!.Owner.CanRedo : _stack.CanRedo;

    /// <summary>True while an outer caller is collecting commands into one undoable edit.</summary>
    public bool IsUndoGroupOpen => HasOwnerBinding ? _ownerBinding!.Owner.IsUndoGroupOpen : _batch is not null;

    public DocumentCommandMutationKind? NextUndoMutationKind => HasOwnerBinding
        ? IsOwnerBindingCurrent ? _ownerBinding!.Owner.NextUndoMutationKind : null
        : _stack.TryPeekUndo(out var entry) ? entry.Command.MutationKind : null;

    public DocumentCommandMutationKind? NextRedoMutationKind => HasOwnerBinding
        ? IsOwnerBindingCurrent ? _ownerBinding!.Owner.NextRedoMutationKind : null
        : _stack.TryPeekRedo(out var entry) ? entry.Command.MutationKind : null;

    public void Execute(IDocumentCommand command)
    {
        if (HasOwnerBinding)
        {
            RequireOwner().Execute(_ownerBinding!.Capture(command, _context));
            return;
        }
        using var transitionBoundary = BeginCommittedTransitionBoundary();
        EnsureOutsideCommandScopeCallback();
        // Skip no-op commands entirely so they don't create an empty undo entry or clear
        // a pending redo (Push() below always invalidates redo — see UndoRedoStack.Push).
        if (!command.HasEffect(_context))
            return;

        var replayBefore = _batch is not null || _commandScope is not null
            ? RecordedDocumentReplayStep.Capture(command, _context) : null;
        var sourceCommand = command;
        var applied = false;
        using var operation = BeginCommittedOperation();
        try
        {
            sourceCommand.Apply(_context);
            applied = true;
            if (replayBefore is not null)
            {
                var replayAfter = RecordedDocumentReplayStep.Capture(sourceCommand, _context)
                    ?? throw new InvalidOperationException("The applied command no longer provides its replay ownership record.");
                command = new RecordedDocumentReplayStep(sourceCommand, _context, replayBefore, replayAfter);
            }
        }
        catch (Exception exception)
        {
            // A scoped gesture must also attempt to restore a command that failed partway
            // through Apply. Recording after a successful Apply is part of that same mutation
            // region, including in an ordinary batch; no wrapper may hide the rollback source.
            var applyWasUnchanged = FailureProvesNoSourceWork(sourceCommand);
            if (sourceCommand is IDocumentCommandFailureProof { LastFailureWasCompensated: true })
                operation.CheckAcceptedSource(historyTransition: false);
            if (_commandScope is not null || applied)
            {
                try { sourceCommand.Revert(_context); }
                catch (Exception rollbackFailure)
                {
                    if (!applyWasUnchanged || !FailureProvesNoSourceWork(sourceCommand)) InvalidateCommittedSource();
                    throw new AggregateException(exception, rollbackFailure);
                }
                // A successful inverse on another context is not proof that the original source
                // was restored. Read source identity only; do not repeat owner admission callbacks.
                operation.CheckAcceptedSource(historyTransition: false);
            }
            else if (!applyWasUnchanged) InvalidateCommittedSource();
            throw;
        }
        RecordAppliedCommand(command, operation);
        for (var scope = _commandScope; scope is not null; scope = scope.ParentScope)
            InvokeCommandScopeCallback(scope.CommandApplied);
    }

    private void RecordAppliedCommand(IDocumentCommand command, CommittedOperation? sourceOperation = null)
    {
        using var operation = sourceOperation ?? BeginCommittedOperation();
        bool notify;
        try
        {
            operation.CheckAcceptedSource(historyTransition: _batch is null && _commandScope is null);
            if (_batch is not null)
            {
                _batch.Add(command);
                notify = _notifyOnEachBatchedExecute && _commandScope is null;
            }
            else if (_commandScope is not null)
            {
                _commandScope.Add(command);
                notify = false;
            }
            else
            {
                var bytes = WithCommittedPayloadBytes(command.EstimatedBytes);
                var label = command.Label;
                operation.CheckAcceptedSource();
                var position = CreateCommittedHistoryPosition();
                _stack.Push(command, bytes, position, label);
                AcceptCommittedHistoryPosition(position, apply: true);
                notify = true;
            }
        }
        catch
        {
            InvalidateCommittedSource();
            throw;
        }
        // Existing Changed observers may synchronously start a genuine independent edit.
        operation.Dispose();
        if (_batch is null && _commandScope is null)
            QueueCommittedTransition(DocumentCommittedTransitionKind.HistoryCommit);
        if (notify) Changed?.Invoke();
    }

    /// <summary>
    /// Begins collecting subsequent <see cref="Execute"/> calls into a single undo group.
    /// Each call still applies its command immediately; the group is committed as a single
    /// <see cref="CompositeDocumentCommand"/> when <see cref="CommitUndoGroup"/> is called.
    /// Not reentrant — only one group may be open at a time.
    /// </summary>
    /// <param name="notifyOnEachExecute">
    /// When true, <see cref="Changed"/> still fires after every batched <see cref="Execute"/> (only the
    /// undo-stack push is deferred). Most batches compute every command against the model up front and
    /// don't need this, but a caller whose commands are found by re-searching the *rendered* surface
    /// between edits (e.g. Find &amp; Replace's Replace All) needs the redraw <see cref="Changed"/> would
    /// normally trigger to happen before the next command is computed.
    /// </param>
    public void BeginUndoGroup(bool notifyOnEachExecute = false)
    {
        if (HasOwnerBinding) { RequireOwner().BeginUndoGroup(notifyOnEachExecute); return; }
        using var transitionBoundary = BeginCommittedTransitionBoundary();
        EnsureOutsideCommandScopeCallback();
        if (_batch is not null)
            throw new InvalidOperationException("An undo group is already open.");
        _batchCommittedCheckpoint = CaptureCommittedCheckpoint();
        _batch = new List<IDocumentCommand>();
        _notifyOnEachBatchedExecute = notifyOnEachExecute;
    }

    /// <summary>
    /// Closes the current undo group started by <see cref="BeginUndoGroup"/> and pushes the
    /// collected commands as a single <see cref="CompositeDocumentCommand"/> onto the undo stack.
    /// If no commands were collected, nothing is pushed.
    /// </summary>
    public void CommitUndoGroup(string label)
    {
        if (HasOwnerBinding) { RequireOwner().CommitUndoGroup(label); return; }
        using var transitionBoundary = BeginCommittedTransitionBoundary();
        EnsureOutsideCommandScopeCallback();
        var batch = _batch ?? throw new InvalidOperationException("No undo group is open.");
        _batch = null;
        if (batch.Count == 0)
            return;
        using var operation = BeginCommittedOperation();
        CompositeDocumentCommand composite;
        try { composite = CompositeDocumentCommand.FromApplied(label, batch); }
        catch { InvalidateCommittedSource(); throw; }
        RecordAppliedCommand(composite, operation);
    }

    /// <summary>
    /// Closes and discards any open undo group without pushing anything onto the undo stack.
    /// Any commands already applied are NOT reverted — use this only on error paths where
    /// the caller will handle cleanup.
    /// </summary>
    public void AbortUndoGroup()
    {
        if (HasOwnerBinding) { RequireOwner().AbortUndoGroup(); return; }
        using var transitionBoundary = BeginCommittedTransitionBoundary();
        EnsureOutsideCommandScopeCallback();
        if (_batch is { Count: > 0 } && _commandScope is not null)
            _commandScope.PreserveAbortedGroup(_batch);
        else if (_batch is { Count: > 0 }) InvalidateCommittedSource();
        _batch = null;
    }

    /// <summary>
    /// Reverts every command already applied in the current undo group, closes the group, and leaves no
    /// history entry. Every revert is attempted even when an earlier one fails. A complete restoration is
    /// silent; an incomplete restoration raises <see cref="Changed"/> so renderers can show the surviving
    /// state. Returned exceptions are ordered by rollback attempt, followed by notification failures.
    ///
    /// r178: the silence is DELIBERATE and pinned by tests -- a fully restored model is byte-for-byte
    /// what subscribers last saw, so waking them would be spurious churn. It does NOT hold for a
    /// caller that rendered DURING the group (BeginUndoGroup(notifyOnEachExecute: true)): its surface
    /// is ahead of the model, not level with it, and it must refresh itself after rolling back. See
    /// WpfFindReplaceCommandHost.ReplaceAll.
    /// </summary>
    public IReadOnlyList<Exception> RollbackUndoGroup()
    {
        if (HasOwnerBinding) return RequireOwner().RollbackUndoGroup();
        using var transitionBoundary = BeginCommittedTransitionBoundary();
        EnsureOutsideCommandScopeCallback();
        var batch = _batch ?? throw new InvalidOperationException("No undo group is open.");
        var checkpoint = _batchCommittedCheckpoint;
        using var operation = BeginCommittedOperation();
        _batch = null;
        var failures = new List<Exception>();
        for (var i = batch.Count - 1; i >= 0; i--)
        {
            try
            {
                batch[i].Revert(_context);
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        if (failures.Count > 0) InvalidateCommittedSource();
        else if (checkpoint is { } original) RestoreCommittedCheckpoint(original, batch.Count > 0);
        operation.Dispose();
        FlushCommittedUncertainty();

        if (failures.Count > 0)
            NotifyChangedBestEffort(failures);

        return failures;
    }

    private void NotifyChangedBestEffort(List<Exception> failures)
    {
        if (Changed is not { } changed)
            return;

        foreach (var subscriber in changed.GetInvocationList().Cast<Action>())
        {
            try
            {
                subscriber();
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }
    }

    public bool Undo()
    {
        if (HasOwnerBinding) return RequireOwner().Undo();
        using var transitionBoundary = BeginCommittedTransitionBoundary();
        EnsureHistoryTransitionIsAllowed();
        if (!_stack.CanUndo)
            return false;
        var interleavedAppliedGroup = _batch is { Count: > 0 };
        using var operation = BeginCommittedOperation();
        var entry = _stack.PopUndo();
        try
        {
            entry.Command.Revert(_context);
        }
        catch
        {
            if (entry.Command is IDocumentCommandFailureProof { LastFailureWasCompensated: true })
                operation.CheckAcceptedSource(historyTransition: false);
            if (!FailureProvesNoSourceWork(entry.Command)) InvalidateCommittedSource();
            // Revert threw mid-undo: PopUndo already moved the entry onto the redo
            // stack, so without this the entry would be stranded there while the
            // document may be left half-reverted -- a later Undo() call would see a
            // shorter/wrong undo stack. RollbackPopUndo restores the entry to the top
            // of the undo stack (and removes it from the redo stack), matching
            // FreeX's CommandBus.Undo safety net so the stacks stay consistent even
            // though this attempt failed.
            _stack.RollbackPopUndo(entry);
            throw;
        }

        // A grouped command may have captured the state preceding this unrelated history replay.
        // Its later inverse is no longer proof of either old position. Keep the legacy replay,
        // stacks and notifications, but never offer those identities as a clean-state witness.
        if (interleavedAppliedGroup) InvalidateCommittedSource(advanceSequence: false);
        operation.CheckAcceptedSource();
        if (entry.Payload is CommittedHistoryPosition position) AcceptCommittedHistoryPosition(position, apply: false);
        else { InvalidateCommittedSource(advanceSequence: false); AdvanceCommittedSequence(); }
        operation.Dispose();
        QueueCommittedTransition(DocumentCommittedTransitionKind.Undo);
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (HasOwnerBinding) return RequireOwner().Redo();
        using var transitionBoundary = BeginCommittedTransitionBoundary();
        EnsureHistoryTransitionIsAllowed();
        if (!_stack.CanRedo)
            return false;
        var interleavedAppliedGroup = _batch is { Count: > 0 };
        using var operation = BeginCommittedOperation();
        var entry = _stack.PopRedo();
        try
        {
            entry.Command.Apply(_context);
        }
        catch
        {
            if (entry.Command is IDocumentCommandFailureProof { LastFailureWasCompensated: true })
                operation.CheckAcceptedSource(historyTransition: false);
            if (!FailureProvesNoSourceWork(entry.Command)) InvalidateCommittedSource();
            // Apply threw mid-redo: PopRedo already removed the entry from the redo
            // stack, so without this the entry would be lost entirely. PushRedo
            // restores it so the user can retry, matching FreeX's CommandBus.Redo
            // safety net.
            _stack.PushRedo(entry);
            throw;
        }

        _stack.PushWithoutClearingRedo(entry);
        if (interleavedAppliedGroup) InvalidateCommittedSource(advanceSequence: false);
        operation.CheckAcceptedSource();
        if (entry.Payload is CommittedHistoryPosition position) AcceptCommittedHistoryPosition(position, apply: true);
        else { InvalidateCommittedSource(advanceSequence: false); AdvanceCommittedSequence(); }
        operation.Dispose();
        QueueCommittedTransition(DocumentCommittedTransitionKind.Redo);
        Changed?.Invoke();
        return true;
    }
}
