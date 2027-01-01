using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>Notifies the gallery when a catalog edit or history operation changes the document.</summary>
    internal event Action? StyleCatalogChanged
    {
        add => _editingSession.Changed += value;
        remove => _editingSession.Changed -= value;
    }

    internal DocumentStyle? UpdateStyleToMatchSelection(string styleId)
    {
        if (IsEditingLocked)
            return null;

        var run = _pendingRunFmt ?? GetSelectionFormatting().Run;
        var (_, paragraph) = GetCaretFormatting();
        // List membership belongs to the paragraph, not to the style definition.
        paragraph = paragraph with
        {
            ListKind = ListKind.None,
            ListLevel = 0,
            ListStartOverride = null,
            ListMarkerText = null,
        };
        return MutationSession.Styles.UpdateStyleToMatch(styleId, run, paragraph);
    }

    internal DocumentStyle? ModifyGalleryStyle(string styleId, StyleDefinition definition) =>
        IsEditingLocked ? null : MutationSession.Styles.ModifyStyle(styleId, definition);

    internal DocumentStyle? SetStyleGalleryVisibility(string styleId, bool visible) =>
        IsEditingLocked ? null : MutationSession.Styles.SetGalleryVisibility(styleId, visible);
}
