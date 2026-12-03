namespace FreeW.Core.Model;

/// <summary>Reads the raw seed for an explicit paragraph-mark formatting edit, without resolving styles.</summary>
public static class ParagraphMarkFormatting
{
    /// <summary>True when the paragraph has no text, atomic content, or run content-control owner.</summary>
    public static bool IsOrdinaryEmpty(Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        return paragraph.Runs.All(run =>
            run.Text.Length == 0 && !StoryParagraphRunEditPlanner.IsAtomic(run) && run.Control is null);
    }

    /// <summary>
    /// Whether empty text may use the raw paragraph-mark seed for typing. A note-side reference
    /// mark is an anchor, not a character-style or formatting prototype; other atomic content
    /// and content-control owners retain their existing insertion rules.
    /// </summary>
    public static bool CanUseRawSeedForTyping(Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        return IsOrdinaryEmpty(paragraph)
            || (paragraph.Runs.Any(run => run.NoteReferenceMark is not null)
                && paragraph.Runs.All(run => run.Text.Length == 0 && run.Control is null
                    && !StoryParagraphRunEditPlanner.HasOtherAtomicContent(run)));
    }

    public static RunFormatting GetRawSeed(Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        return paragraph.MarkFormatting ?? (paragraph.Runs.Count > 0 && IsOrdinaryEmpty(paragraph)
                ? paragraph.Runs[^1].Formatting : RunFormatting.Default);
    }
}

/// <summary>Changes one source-owned raw paragraph-mark slot as a reversible formatting edit.</summary>
public sealed class SetParagraphMarkFormattingCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight
{
    private readonly TextDocument _expectedDocument;
    private readonly Paragraph _source;
    private readonly Func<TextDocument, Paragraph?> _resolve;
    private readonly RunFormatting _after;
    private RunFormatting? _before;
    private bool _captured;

    public SetParagraphMarkFormattingCommand(
        TextDocument expectedDocument,
        Paragraph source,
        Func<TextDocument, Paragraph?> resolve,
        RunFormatting after)
    {
        ArgumentNullException.ThrowIfNull(expectedDocument);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(resolve);
        ArgumentNullException.ThrowIfNull(after);
        _expectedDocument = expectedDocument;
        _source = source;
        _resolve = resolve;
        _after = after;
    }

    public string Label => "Character Formatting";
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.BodyFormatting;

    public bool HasEffect(IDocumentCommandContext context)
    {
        Validate(context);
        return _source.MarkFormatting != _after;
    }

    public void Apply(IDocumentCommandContext context)
    {
        Validate(context);
        _before = _source.MarkFormatting;
        _captured = true;
        _source.MarkFormatting = _after;
    }

    public void Revert(IDocumentCommandContext context)
    {
        ValidateDocument(context);
        if (!_captured) return;
        ValidateSource();
        _source.MarkFormatting = _before;
    }

    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context);

    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    {
        ValidateDocument(context);
        if (_captured) ValidateSource();
    }

    private void Validate(IDocumentCommandContext context)
    {
        ValidateDocument(context);
        ValidateSource();
    }

    private void ValidateDocument(IDocumentCommandContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!ReferenceEquals(context.Document, _expectedDocument))
            throw new InvalidOperationException("The selected paragraph mark belongs to a different document.");
    }

    private void ValidateSource()
    {
        if (!ReferenceEquals(_resolve(_expectedDocument), _source))
            throw new InvalidOperationException("The selected paragraph mark no longer belongs to its formatting target.");
    }
}
