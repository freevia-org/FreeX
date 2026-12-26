namespace FreeW.Core.Model;

/// <summary>Changes one citation field and its cached result as a single undoable edit.</summary>
public sealed class SetCitationFieldOptionsCommand(
    Run run, ComplexField field, string result) : IDocumentCommand
{
    private readonly ComplexField? _previousField = run.ComplexField;
    private readonly string _previousText = run.Text;

    public string Label => "Edit Citation";

    public bool HasEffect(IDocumentCommandContext context) =>
        run.ComplexField != field || !string.Equals(run.Text, result, StringComparison.Ordinal);

    public void Apply(IDocumentCommandContext context)
    {
        run.ComplexField = field;
        run.Text = result;
    }

    public void Revert(IDocumentCommandContext context)
    {
        run.ComplexField = _previousField;
        run.Text = _previousText;
    }
}
