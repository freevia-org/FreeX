namespace FreeW.Core.Model;

/// <summary>
/// A paragraph-properties edit tied to one exact source paragraph. Composites validate its owner
/// before changing any sibling, including a document-wide numbering resource. Runs stay untouched.
/// </summary>
public sealed class SourceBoundParagraphFormattingCommand : IDocumentCommand,
    IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable
{
    private readonly ParagraphFormattingTarget _target;
    private Paragraph Source => _target.Paragraph;
    private readonly ParagraphFormatting _formatting;
    private readonly string? _linkedStyleId;
    private ParagraphFormatting? _previous;
    private ParagraphFormatRevision? _previousRevision;
    private ParagraphFormatRevision? _acceptedRevision;
    private bool _revisionDecisionCaptured;
    private PreservedNumbering? _previousNumbering;
    private string? _previousStyle;
    private bool _clearedNumbering;

    /// <param name="linkedStyleId">A non-null value applies a linked style; null retains the source style.</param>
    public SourceBoundParagraphFormattingCommand(TextDocument document, int index, Paragraph source,
        ParagraphFormatting formatting, string? linkedStyleId = null)
        : this(ParagraphFormattingTarget.ForBody(document, index, source), formatting, linkedStyleId) { }

    public SourceBoundParagraphFormattingCommand(ParagraphFormattingTarget target,
        ParagraphFormatting formatting, string? linkedStyleId = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(formatting);
        _target = target; _formatting = formatting; _linkedStyleId = linkedStyleId;
        if (!target.IsCurrent) throw new InvalidOperationException("The paragraph formatting target is stale.");
    }

    bool IDocumentReplayRecordable.CanRecordReplay => _target.CanRecordReplay;
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context) =>
        _target.CaptureReplayOwnership(capture);
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply) =>
        _target.ValidateReplayStage(context.Document, view, apply);

    public string Label => "Paragraph Formatting";
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.BodyFormatting;
    public bool HasEffect(IDocumentCommandContext context)
    {
        Validate(context);
        ValidateFirstTrackedStyleChange(context);
        return Source.Formatting != _formatting
            || (_linkedStyleId is not null && Source.StyleId != _linkedStyleId);
    }

    public void Apply(IDocumentCommandContext context)
    {
        Validate(context); _target.ValidateAvailability();
        ValidateFirstTrackedStyleChange(context);
        _previous = Source.Formatting;
        _previousRevision = Source.ParagraphFormatRevision;
        _previousNumbering = Source.PreservedNumbering;
        _previousStyle = Source.StyleId;
        if (!_revisionDecisionCaptured)
        {
            var changed = _formatting != _previous || (_linkedStyleId is not null && _linkedStyleId != _previousStyle);
            _acceptedRevision = TrackedFormattingRevisionFactory.ShouldTrack(context.Document)
                && changed && _previousRevision is null
                ? TrackedFormattingRevisionFactory.ForParagraph(_previous, _previousStyle, context.RevisionAuthor)
                : _previousRevision;
            _revisionDecisionCaptured = true;
        }
        Source.Formatting = _formatting;
        Source.ParagraphFormatRevision = _acceptedRevision;
        _clearedNumbering = _previousNumbering is not null && _formatting.ListKind != _previous.ListKind;
        if (_clearedNumbering) Source.PreservedNumbering = null;
        if (_linkedStyleId is not null) Source.StyleId = _linkedStyleId;
    }

    public void Revert(IDocumentCommandContext context)
    {
        Validate(context);
        if (_previous is null) return;
        Source.Formatting = _previous;
        Source.ParagraphFormatRevision = _previousRevision;
        if (_clearedNumbering) Source.PreservedNumbering = _previousNumbering;
        if (_linkedStyleId is not null) Source.StyleId = _previousStyle;
    }

    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) => Validate(context);
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context)
    {
        Validate(context); _target.ValidateAvailability(); ValidateFirstTrackedStyleChange(context);
    }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);

    private void ValidateFirstTrackedStyleChange(IDocumentCommandContext context)
    {
        if (!_revisionDecisionCaptured && _linkedStyleId is not null && Source.StyleId != _linkedStyleId
            && TrackedFormattingRevisionFactory.ShouldTrack(context.Document)
            && Source.ParagraphFormatRevision is { PreviousStyle: null })
            throw new InvalidOperationException("The pending paragraph revision did not capture its prior style.");
    }

    private void Validate(IDocumentCommandContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _target.Validate(context.Document);
    }
}
