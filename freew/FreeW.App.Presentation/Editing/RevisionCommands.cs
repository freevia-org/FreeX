using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>Uses the shared model snapshot for review mutations on both desktop hosts.</summary>
internal abstract class RevisionResolveCommandBase : IDocumentCommand, IDocumentReplayRecordable, IDocumentCommandFailureProof
{
    private RevisionReplayOwnership? _replayOwnership;
    private RevisionResolutionCommand.IRevisionSnapshot? _snapshot;
    // This is the actual shared snapshot list, not a second capture of the document.
    private IReadOnlyList<RevisionResolutionCommand.ParagraphSnapshot>? _paragraphSnapshots;
    private bool _lastFailureLeftSourceUnchanged;
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _lastFailureLeftSourceUnchanged;

    public abstract string Label { get; }
    public int EstimatedBytes => _snapshot?.EstimatedBytes ?? 256;
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.Mixed;
    public bool WasResolved { get; private set; }
    protected virtual IReadOnlyList<Paragraph>? TargetParagraphs(TextDocument document) => null;
    protected abstract bool CanResolve(TextDocument document);
    protected abstract bool Resolve(TextDocument document);
    protected virtual RevisionEntry? ParagraphPropertiesHistoryTarget => null;
    protected virtual RevisionEntry? GroupedRevisionHistoryTarget => null;
    protected virtual bool ResolvesAllProperties => false;

    private void ValidateParagraphPropertiesHistoryTarget(TextDocument document, bool apply)
    {
        if (ParagraphPropertiesHistoryTarget is not { } entry) return;
        _lastFailureLeftSourceUnchanged = true;
        if (!RevisionList.IsParagraphPropertiesHistoryTargetCurrent(document, entry, apply))
            throw new InvalidOperationException("The paragraph-properties revision lost its original source owner or pending metadata.");
        _lastFailureLeftSourceUnchanged = false;
    }
    public bool HasEffect(IDocumentCommandContext context) => CanResolve(context.Document);

    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context) =>
        (_replayOwnership ??= new(context.Document, includeParagraphPropertiesOwners: ParagraphPropertiesHistoryTarget is not null
            || ResolvesAllProperties && RevisionList.GroupedPropertiesOwners(context.Document).Count != 0
            || RevisionList.GroupedRevisionShapes(context.Document).Count != 0)).Capture(capture, context);

    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply) =>
        (_replayOwnership ?? throw DocumentOwnershipView.Stale()).ValidateStage(context, view);

    public void Apply(IDocumentCommandContext context)
    {
        _lastFailureLeftSourceUnchanged = false;
        ValidateParagraphPropertiesHistoryTarget(context.Document, apply: true);
        if (GroupedRevisionHistoryTarget is { } grouped)
        {
            _lastFailureLeftSourceUnchanged = true;
            if (!RevisionList.IsGroupedRevisionHistoryTargetCurrent(context.Document, grouped))
                throw new InvalidOperationException("The grouped revision lost its original source or edit availability.");
            _lastFailureLeftSourceUnchanged = false;
        }
        WasResolved = false;
        _snapshot = null;
        _paragraphSnapshots = null;
        if (!CanResolve(context.Document)) return;
        var snapshot = RevisionResolutionCommand.CaptureSnapshot(context.Document, TargetParagraphs(context.Document), ParagraphPropertiesHistoryTarget, ResolvesAllProperties);
        WasResolved = Resolve(context.Document);
        if (!WasResolved) return;
        snapshot.SealAfterResolution();
        _snapshot = snapshot;
        _paragraphSnapshots = snapshot.ParagraphSnapshots;
    }

    public void Revert(IDocumentCommandContext context)
    {
        _lastFailureLeftSourceUnchanged = false;
        if (!WasResolved || _snapshot is null || _paragraphSnapshots is null) return;
        ValidateParagraphPropertiesHistoryTarget(context.Document, apply: false);
        _snapshot.Restore(context.Document);
        _snapshot = null;
        _paragraphSnapshots = null;
        WasResolved = false;
    }
}

internal sealed class AcceptAllRevisionsCommand : RevisionResolveCommandBase
{
    public override string Label => "Accept All Changes";
    protected override bool ResolvesAllProperties => true;

    protected override bool CanResolve(TextDocument document) =>
        TrackChanges.HasResolvableRevisions(document, accept: true);

    protected override bool Resolve(TextDocument document) => TrackChanges.Resolve(document, accept: true) > 0;
}

internal sealed class RejectAllRevisionsCommand : RevisionResolveCommandBase
{
    public override string Label => "Reject All Changes";
    protected override bool ResolvesAllProperties => true;

    protected override bool CanResolve(TextDocument document) =>
        TrackChanges.HasResolvableRevisions(document, accept: false);

    protected override bool Resolve(TextDocument document) => TrackChanges.Resolve(document, accept: false) > 0;
}

internal sealed class ResolveOneRevisionCommand(
    RevisionTargetDecision target,
    RevisionResolutionAction action) : RevisionResolveCommandBase
{
    protected override RevisionEntry? ParagraphPropertiesHistoryTarget =>
        target.Entry.Target == RevisionEntryTarget.ParagraphProperties ? target.Entry : null;
    protected override RevisionEntry? GroupedRevisionHistoryTarget => target.Entry.GroupedWitness is null ? null : target.Entry;

    public override string Label => action == RevisionResolutionAction.Accept
        ? "Accept Change"
        : "Reject Change";

    protected override IReadOnlyList<Paragraph>? TargetParagraphs(TextDocument document)
    {
        if (target.Entry.Target == RevisionEntryTarget.ParagraphProperties) return [target.Entry.Paragraph];
        if (target.Entry.GroupedWitness is not null) return null; // Shared full snapshot retains the exact group/shape owners.
        if (target.Entry.Run is null) return null;
        var paragraph = target.Entry.Paragraph;
        if (target.Entry.Run is { } run
            && RevisionList.FindMovePairParagraph(document, run) is { } pairParagraph
            && !ReferenceEquals(pairParagraph, paragraph))
        {
            return [paragraph, pairParagraph];
        }

        return [paragraph];
    }

    protected override bool CanResolve(TextDocument document) => target.IsCurrent(document)
        && RevisionList.CanResolve(document, target.Entry, action == RevisionResolutionAction.Accept);

    protected override bool Resolve(TextDocument document) => target.TryApply(document, action);
}

internal sealed class MarkRevisionRangeCommand(
    int blockIndex,
    int startOffset,
    int endOffset,
    RevisionKind kind,
    string author,
    string? dateXml) : IDocumentCommand
{
    private List<Run>? _savedRuns;

    public string Label => kind == RevisionKind.Deleted ? "Mark Deletion" : "Mark Insertion";

    public void Apply(IDocumentCommandContext context)
    {
        if (kind == RevisionKind.None
            || context.Document.Blocks.ElementAtOrDefault(blockIndex) is not Paragraph paragraph)
        {
            return;
        }

        var savedRuns = paragraph.Runs
            .Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text))
            .ToList();
        if (!RevisionEditPlanner.MarkRevisionRange(
                paragraph,
                startOffset,
                endOffset,
                kind,
                author,
                dateXml))
        {
            return;
        }

        _savedRuns = savedRuns;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_savedRuns is null
            || context.Document.Blocks.ElementAtOrDefault(blockIndex) is not Paragraph paragraph)
        {
            return;
        }

        paragraph.Runs.Clear();
        paragraph.Runs.AddRange(_savedRuns);
        _savedRuns = null;
    }
}
