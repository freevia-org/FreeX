using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.DrawingUI;

public sealed record TextBoxInlineEditStartPlan(
    Guid TextBoxId,
    string Text);

public sealed record TextBoxInlineEditCommandPlan(
    Guid TextBoxId,
    string Text,
    bool TextChanged,
    IWorkbookCommand? Command);

public sealed record TextBoxInlineEditCancelPlan(
    Guid TextBoxId,
    string OriginalText);

/// <summary>
/// Owns the renderer-neutral lifecycle of an in-place text-box edit. Desktop hosts retain native controls,
/// focus, layout, and command execution while this session owns edit identity, the rollback snapshot, and
/// transition planning.
/// </summary>
public sealed class TextBoxInlineEditSession
{
    private Guid? _editingTextBoxId;
    private Guid? _editingShapeId;
    private string? _originalText;

    public const string CommitCommandTitle = TextBoxInlineEditPlanner.CommitCommandTitle;

    public Guid? EditingTextBoxId => _editingTextBoxId;
    public Guid? EditingShapeId => _editingShapeId;
    public Guid? EditingObjectId => _editingTextBoxId ?? _editingShapeId;

    public bool IsActive => EditingObjectId is not null;

    public bool IsEditing(Guid textBoxId) => _editingTextBoxId == textBoxId;

    public TextBoxInlineEditStartPlan Begin(TextBoxModel textBox)
    {
        ArgumentNullException.ThrowIfNull(textBox);

        _editingTextBoxId = textBox.Id;
        _editingShapeId = null;
        _originalText = textBox.Text;
        return new TextBoxInlineEditStartPlan(textBox.Id, textBox.Text);
    }

    public void BeginShape(DrawingShapeModel shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        _editingTextBoxId = null;
        _editingShapeId = shape.Id;
        _originalText = shape.ShapeText ?? string.Empty;
    }

    public TextBoxInlineEditCommandPlan? CreateCommitPlan(
        SheetId sheetId,
        string? editedText)
    {
        if (EditingObjectId is not { } textBoxId)
            return null;

        var value = editedText ?? string.Empty;
        if (_editingShapeId is not null)
            value = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var plan = TextBoxInlineEditPlanner.CreateCommitPlan(
            _originalText,
            value);
        return new TextBoxInlineEditCommandPlan(
            textBoxId,
            plan.Text,
            plan.TextChanged,
            plan.TextChanged
                ? _editingShapeId is not null
                    ? new SetDrawingShapeTextCommand(sheetId, textBoxId, plan.Text, preserveFormatting: true)
                    : new SetTextBoxTextCommand(sheetId, textBoxId, plan.Text)
                : null);
    }

    public TextBoxInlineEditCancelPlan? CreateCancelPlan() =>
        EditingObjectId is { } textBoxId
            ? new TextBoxInlineEditCancelPlan(textBoxId, _originalText ?? string.Empty)
            : null;

    public TextBoxInlineEditKeyAction PlanKeyDown(
        TextBoxInlineEditKey key,
        bool hasModifiers) =>
        TextBoxInlineEditPlanner.PlanKeyDown(key, hasModifiers);

    public bool ShouldCommitLostFocus(
        bool editorVisible,
        bool editorHasKeyboardFocus,
        bool editorHasLogicalFocus) =>
        IsActive && TextBoxInlineEditPlanner.ShouldCommitLostFocus(
            editorVisible,
            editorHasKeyboardFocus,
            editorHasLogicalFocus);

    public void Complete()
    {
        _editingTextBoxId = null;
        _editingShapeId = null;
        _originalText = null;
    }
}
