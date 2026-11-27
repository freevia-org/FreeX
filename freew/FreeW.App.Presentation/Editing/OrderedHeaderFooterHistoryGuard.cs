using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>
/// Validates ordered header/footer ownership before applying or reverting a wrapped history command.
/// Keep this outside state-restoring gesture composites, whose child Undo failures can be swallowed.
/// This preflight does not make arbitrary composite Undo failures atomic.
/// </summary>
public sealed class OrderedHeaderFooterHistoryGuard(IDocumentCommand command) : IDocumentCommand
{
    public string Label => command.Label;
    public int EstimatedBytes => command.EstimatedBytes;
    public DocumentCommandMutationKind MutationKind => command.MutationKind;
    public bool HasEffect(IDocumentCommandContext context) => command.HasEffect(context);
    public void Apply(IDocumentCommandContext context)
    {
        HeaderFooter.ValidateOrderedDocumentOwnership(context.Document);
        command.Apply(context);
    }
    public void Revert(IDocumentCommandContext context)
    {
        HeaderFooter.ValidateOrderedDocumentOwnership(context.Document);
        command.Revert(context);
    }
}
