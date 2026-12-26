using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record PresentationNotesPanePlan(
    string Text,
    PresentationNotesPagePreviewPlan Preview);

public sealed record PresentationNotesPaneMutationResult(
    bool Changed,
    PresentationNotesPanePlan Plan);

/// <summary>
/// Owns notes-pane text projection, no-op detection, and undoable note mutation.
/// Hosts retain their native text control, focus, and accessibility metadata.
/// </summary>
public sealed class PresentationNotesPaneSession
{
    private readonly Func<EditingSession> _getEditor;

    public PresentationNotesPaneSession(Func<EditingSession> getEditor)
    {
        _getEditor = getEditor ?? throw new ArgumentNullException(nameof(getEditor));
    }

    public PresentationNotesPanePlan BuildProjection()
    {
        var editor = _getEditor();
        return new PresentationNotesPanePlan(
            FormatText(editor.CurrentSlideNotes),
            PresentationNotesPagePreviewPlanner.Build(
                editor.Presentation,
                editor.CurrentSlideIndex));
    }

    public PresentationNotesPaneMutationResult ApplyText(string? text, int? caret = null)
        => ApplyTextCore(text, caret, null);

    public PresentationNotesPaneMutationResult ApplyTextChange(string? text, int offset, int removed, int added)
        => ApplyTextCore(text, null, (offset, removed, added));

    public PresentationNotesPaneMutationResult ApplySelectionText(
        string? text, string previousText, int selectionStart, int selectionEnd)
    {
        var editor = _getEditor();
        var change = SpeakerNotesTextEditPlanner.DescribeSelectionChange(
            previousText, text ?? string.Empty, selectionStart, selectionEnd);
        if (SpeakerNotesTextEditPlanner.Normalize(previousText)
            != SpeakerNotesTextEditPlanner.Normalize(FormatText(editor.CurrentSlideNotes)))
            change = null;
        return ApplyTextCore(text, null, null, change);
    }

    private PresentationNotesPaneMutationResult ApplyTextCore(
        string? text, int? caret, (int Offset, int Removed, int Added)? nativeChange,
        SpeakerNotesTextEditPlanner.Change? selectionChange = null)
    {
        var editor = _getEditor();
        var normalized = text ?? string.Empty;
        var previous = FormatText(editor.CurrentSlideNotes);
        var changed = !string.Equals(
            SpeakerNotesTextEditPlanner.Normalize(normalized),
            SpeakerNotesTextEditPlanner.Normalize(previous),
            StringComparison.Ordinal);
        if (changed)
        {
            var change = selectionChange ?? (nativeChange is { } edit
                ? SpeakerNotesTextEditPlanner.DescribeNativeChange(previous, normalized, edit.Offset, edit.Removed, edit.Added)
                : caret is { } position
                    ? SpeakerNotesTextEditPlanner.DescribeChange(previous, normalized, position)
                    : null);
            editor.SetCurrentSlideNotesText(normalized, change);
        }

        return new PresentationNotesPaneMutationResult(changed, BuildProjection());
    }

    public static string FormatText(TextBody? notes) => notes is null
        ? string.Empty
        : string.Join(
            Environment.NewLine,
            notes.Paragraphs.Select(paragraph =>
                string.Concat(paragraph.Runs.Select(run => run.Text))));
}
