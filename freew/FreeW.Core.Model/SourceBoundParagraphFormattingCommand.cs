namespace FreeW.Core.Model;

/// <summary>
/// A paragraph-properties edit tied to one exact source paragraph. Composites validate its owner
/// before changing any sibling, including a document-wide numbering resource. Runs stay untouched.
/// </summary>
public sealed class SourceBoundParagraphFormattingCommand : IDocumentCommand,
    IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight
{
    private readonly TextDocument _document;
    private readonly int _index;
    private readonly Paragraph _source;
    private readonly ParagraphFormatting _formatting;
    private readonly string? _linkedStyleId;
    private readonly CompositeDocumentCommand _edit;

    /// <param name="linkedStyleId">A non-null value applies a linked style; null retains the source style.</param>
    public SourceBoundParagraphFormattingCommand(TextDocument document, int index, Paragraph source,
        ParagraphFormatting formatting, string? linkedStyleId = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(formatting);
        _document = document; _index = index; _source = source;
        _formatting = formatting; _linkedStyleId = linkedStyleId;
        var commands = new List<IDocumentCommand> { new SetParagraphFormattingCommand(index, formatting) };
        if (linkedStyleId is not null) commands.Add(new SetParagraphStyleCommand(index, linkedStyleId));
        _edit = new CompositeDocumentCommand("Paragraph Formatting", commands);
        ValidateSource();
    }

    public string Label => "Paragraph Formatting";
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.BodyFormatting;
    public bool HasEffect(IDocumentCommandContext context)
    {
        Validate(context);
        return _source.Formatting != _formatting
            || (_linkedStyleId is not null && _source.StyleId != _linkedStyleId);
    }

    public void Apply(IDocumentCommandContext context)
    {
        Validate(context); ValidateAvailability(); _edit.Apply(context);
    }

    public void Revert(IDocumentCommandContext context)
    {
        Validate(context); _edit.Revert(context);
    }

    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) => Validate(context);
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context)
    {
        Validate(context); ValidateAvailability();
    }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);

    private void Validate(IDocumentCommandContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!ReferenceEquals(context.Document, _document))
            throw new InvalidOperationException("The paragraph formatting edit belongs to a different document.");
        ValidateSource();
    }

    private void ValidateSource()
    {
        if (_index < 0 || _index >= _document.Blocks.Count || !ReferenceEquals(_document.Blocks[_index], _source))
            throw new InvalidOperationException("The paragraph formatting edit no longer has its original source owner.");
    }

    private void ValidateAvailability()
    {
        for (var control = _source.BlockContentControl; control is not null; control = control.Parent)
            if (IsLocked(control.LockMode)) throw Locked();
        if (_source.Runs.Any(run => run.Control is { } control && IsLocked(control.LockMode))) throw Locked();
    }

    private static bool IsLocked(ContentControlLockMode mode) =>
        mode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked;
    private static InvalidOperationException Locked() => new("The source paragraph is locked against formatting edits.");
}
