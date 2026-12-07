using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>
/// Keeps legacy cell/header-footer font commands tied to their captured nonvisual paragraph owner.
/// Composites can validate every owner before reverting a sibling. This does not make arbitrary
/// command failures atomic and must not hide a source command's recorded replay protocol.
/// </summary>
public sealed class ParagraphOwnerGuardedFontCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight
{
    private readonly TextDocument _document;
    private readonly ParagraphFormattingTarget _owner;
    private readonly IDocumentCommand _command;

    public ParagraphOwnerGuardedFontCommand(TextDocument document, ParagraphFormattingTarget owner, IDocumentCommand command)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(command);
        if (command is IDocumentReplayRecordable or IRecordedDocumentReplay)
            throw new ArgumentException("Recorded source commands must retain their existing replay protocol.", nameof(command));
        _document = document; _owner = owner; _command = command;
        owner.Validate(document);
    }

    public string Label => _command.Label;
    public int EstimatedBytes => (int)Math.Clamp((long)_command.EstimatedBytes + 128, 0, int.MaxValue);
    public DocumentCommandMutationKind MutationKind => _command.MutationKind;
    public bool HasEffect(IDocumentCommandContext context)
    {
        Validate(context);
        return _command.HasEffect(context);
    }

    public void Apply(IDocumentCommandContext context)
    {
        Validate(context);
        _command.Apply(context);
    }

    public void Revert(IDocumentCommandContext context)
    {
        Validate(context);
        _command.Revert(context);
    }

    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context)
    {
        Validate(context);
        if (_command is IDocumentCommandOwnershipPreflight guarded) guarded.ValidateApplyOwnership(context);
    }

    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    {
        Validate(context);
        if (_command is IDocumentCommandOwnershipPreflight guarded) guarded.ValidateRevertOwnership(context);
    }

    private void Validate(IDocumentCommandContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!ReferenceEquals(context.Document, _document))
            throw new InvalidOperationException("The font edit belongs to a different document context.");
        // Ownership is independent of current lock availability. In particular Undo must not
        // acquire a new lock-policy veto from the renderer that originally accepted the edit.
        _owner.Validate(context.Document);
    }
}
