namespace FreeW.Core.Model;

/// <summary>Edits one legacy field in a text box and keeps its drawing text mirror in sync.</summary>
public sealed class SetShapeLegacyFormFieldCommand(
    int blockIndex, int shapeRunIndex, int paragraphIndex, int textRunIndex,
    string text, LegacyFormField field, IReadOnlyList<int>? childPath = null) : IDocumentCommand
{
    private Run? _run;
    private string? _previousText;
    private ComplexField? _previousField;
    private ComplexField? _nextField;

    public string Label => "Edit Shape Form Field";
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.FormField;

    public bool HasEffect(IDocumentCommandContext context) => TryGet(context, out _, out var run)
        && (run.Text != text || !Equals(run.ComplexField!.FormField, field));

    public void Apply(IDocumentCommandContext context)
    {
        if (!TryGet(context, out var shape, out var run)) return;
        _run = run;
        _previousText = run.Text;
        _previousField = run.ComplexField;
        _nextField = _previousField! with { FormField = field };
        run.Text = text;
        run.ComplexField = _nextField;
        Sync(context, shape);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_run is null || _previousField is null || !TryGet(context, out var shape, out var run)
            || !ReferenceEquals(run.ComplexField, _nextField)) return;
        run.Text = _previousText ?? string.Empty;
        run.ComplexField = _previousField;
        Sync(context, shape);
        _run = null;
    }

    private bool TryGet(IDocumentCommandContext context, out Shape shape, out Run run)
    {
        run = null!;
        if (!ShapeTextTargetResolver.TryGetShape(context, blockIndex, shapeRunIndex, childPath, out shape)
            || paragraphIndex < 0 || paragraphIndex >= shape.TextParagraphs.Count) return false;
        var runs = shape.TextParagraphs[paragraphIndex].Runs;
        if (textRunIndex < 0 || textRunIndex >= runs.Count || runs[textRunIndex].ComplexField?.FormField is null) return false;
        run = runs[textRunIndex];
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
