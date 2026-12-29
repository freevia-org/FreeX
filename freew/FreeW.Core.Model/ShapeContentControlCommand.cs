namespace FreeW.Core.Model;

/// <summary>Replaces only a text-box content-control span as an undoable form-field edit.</summary>
public sealed class ReplaceShapeContentControlRunSpanCommand(
    int blockIndex, int shapeRunIndex, int paragraphIndex, int runIndex, int runCount,
    IReadOnlyList<Run> replacement, IReadOnlyList<int>? childPath = null) : IDocumentCommand
{
    private List<Run>? _previous;

    public string Label => "Edit Shape Form Field";
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.FormField;

    public bool HasEffect(IDocumentCommandContext context)
    {
        if (!TryGet(context, out _, out var paragraph)
            || !ContentControlRunSpan.IsReplaceable(paragraph, runIndex, runCount, replacement)) return false;
        return runCount != replacement.Count || !paragraph.Runs.GetRange(runIndex, runCount).SequenceEqual(replacement);
    }

    public void Apply(IDocumentCommandContext context)
    {
        if (!TryGet(context, out var shape, out var paragraph)
            || !ContentControlRunSpan.IsReplaceable(paragraph, runIndex, runCount, replacement)) return;
        _previous = ContentControlRunSpan.Replace(paragraph, runIndex, runCount, replacement);
        Sync(context, shape);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null || !TryGet(context, out var shape, out var paragraph)) return;
        ContentControlRunSpan.Replace(paragraph, runIndex, replacement.Count, _previous);
        _previous = null;
        Sync(context, shape);
    }

    private bool TryGet(IDocumentCommandContext context, out Shape shape, out Paragraph paragraph)
    {
        paragraph = null!;
        if (!ShapeTextTargetResolver.TryGetShape(context, blockIndex, shapeRunIndex, childPath, out shape)
            || paragraphIndex < 0 || paragraphIndex >= shape.TextParagraphs.Count) return false;
        paragraph = shape.TextParagraphs[paragraphIndex];
        return true;
    }

    private void Sync(IDocumentCommandContext context, Shape shape)
    {
        if (childPath is null && blockIndex >= 0 && blockIndex < context.Document.Blocks.Count
            && context.Document.Blocks[blockIndex] is Paragraph owner
            && shapeRunIndex >= 0 && shapeRunIndex < owner.Runs.Count
            && ReferenceEquals(owner.Runs[shapeRunIndex].Shape, shape))
            owner.Runs[shapeRunIndex].Text = shape.PlainText;
    }
}
