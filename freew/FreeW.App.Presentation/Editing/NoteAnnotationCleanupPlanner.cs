using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>Couples one canonical note run edit to its annotation resources. Structural plans
/// retain their original staged command sequence; they require whole-plan cleanup, not per-child
/// cleanup before a later inserted paragraph can carry the surviving annotation anchor.</summary>
public static class NoteAnnotationCleanupPlanner
{
    public static void Execute(NoteEditorPlan plan, DocumentCommandBus bus, string label)
    {
        ArgumentNullException.ThrowIfNull(plan); ArgumentNullException.ThrowIfNull(bus);
        var commands = plan.AdmittedCommands;
        if (commands.Count == 1) { CoupleLiteralEdit(plan).Execute(bus, label); return; }
        var runs = commands.OfType<NoteParagraphRunEditCommand>().ToArray();
        var affected = runs.SelectMany(command => command.AdmittedSourceRuns).ToArray();
        if (!affected.Any(run => run.CommentId is not null)) { plan.Execute(bus, label); return; }
        if (commands.Any(command => command is not IDocumentReplayRecordable { CanRecordReplay: true }))
            throw new InvalidOperationException("This note plan has no certified annotation cleanup adapter.");
        var owner = runs[0].Owner;
        plan.ExecuteWithPostPlanCommand(bus, label, new NotePlanAnnotationDeltaCommand(plan, owner, affected));
    }

    public static NoteEditorPlan CoupleLiteralEdit(NoteEditorPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var commands = plan.AdmittedCommands;
        if (commands.Count != 1 || commands[0] is not NoteParagraphRunEditCommand edit)
            return plan;
        var affected = edit.AdmittedSourceRuns.Where(run => run.FootnoteId is not null
            || run.EndnoteId is not null || run.CommentId is not null).ToArray();
        if (affected.Length == 0) return plan;
        return new NoteEditorPlan(edit.Owner, [new CanonicalNoteAnnotationCommand(edit, affected)],
            plan.CaretParagraph, plan.CaretSourceOffset, plan.CaretAtParagraphStart);
    }

    // INoteOwnedCommand preserves the binding's genuine canonical context and projection refresh.
    // No view context is fabricated and no source/replay protocol is hidden by the decoration.
    private sealed class CanonicalNoteAnnotationCommand : IDocumentCommand, INoteOwnedCommand,
        IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable
    {
        private readonly AnnotationCleanupDocumentCommand _cleanup;
        public NoteStoryOwner Owner { get; }
        internal CanonicalNoteAnnotationCommand(NoteParagraphRunEditCommand edit, IReadOnlyList<Run> affected)
        { Owner = edit.Owner; _cleanup = new AnnotationCleanupDocumentCommand(edit, affected, edit.Label); }
        private void Validate(IDocumentCommandContext context)
        {
            if (!ReferenceEquals(context.Document, Owner.Document))
                throw new InvalidOperationException("The note annotation edit has a foreign document owner.");
            Owner.Validate();
        }
        public string Label => _cleanup.Label;
        public DocumentCommandMutationKind MutationKind => _cleanup.MutationKind;
        public int EstimatedBytes => (int)Math.Min(int.MaxValue, 64L + _cleanup.EstimatedBytes);
        public bool HasEffect(IDocumentCommandContext context) { Validate(context); return _cleanup.HasEffect(context); }
        public void Apply(IDocumentCommandContext context) { Validate(context); _cleanup.Apply(context); }
        public void Revert(IDocumentCommandContext context) { Validate(context); _cleanup.Revert(context); }
        public void ValidateApplyOwnership(IDocumentCommandContext context)
        { Validate(context); ((IDocumentCommandOwnershipPreflight)_cleanup).ValidateApplyOwnership(context); }
        public void ValidateRevertOwnership(IDocumentCommandContext context)
        { Validate(context); ((IDocumentCommandOwnershipPreflight)_cleanup).ValidateRevertOwnership(context); }
        public void ValidateApplyAvailability(IDocumentCommandContext context)
        { Validate(context); ((IDocumentCommandAvailabilityPreflight)_cleanup).ValidateApplyAvailability(context); }
        public void ApplyAfterAvailabilityPreflight(IDocumentCommandContext context)
        { Validate(context); ((IDocumentCommandAvailabilityPreflight)_cleanup).ApplyAfterAvailabilityPreflight(context); }
        public bool CanRecordReplay => ((IDocumentReplayRecordable)_cleanup).CanRecordReplay;
        public void CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
        { Validate(context); ((IDocumentReplayRecordable)_cleanup).CaptureReplayOwnership(capture, context); }
        public void ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
        { Validate(context); ((IDocumentReplayRecordable)_cleanup).ValidateReplayStage(context, view, apply); }
    }
}
