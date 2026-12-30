using System.Globalization;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal bool TryActivateAutomationNote(DocumentAccessibilityNode node)
    {
        var prefix = node.Kind switch
        {
            DocumentAccessibilityNodeKind.Footnote => "footnotes:",
            DocumentAccessibilityNodeKind.Endnote => "endnotes:",
            _ => null
        };
        if (prefix is null || !node.Id.StartsWith(prefix, StringComparison.Ordinal)
            || !int.TryParse(node.Id.AsSpan(prefix.Length), NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var id)
            || node.Id != prefix + id.ToString(CultureInfo.InvariantCulture))
            return false;

        var footnote = node.Kind == DocumentAccessibilityNodeKind.Footnote;
        if (NoteReferenceActivated is not { } activate
            || (footnote ? !_doc.Footnotes.ContainsKey(id) : !_doc.Endnotes.ContainsKey(id)))
            return false;

        // Use the same host pane and focus path as activating a note reference.
        activate(footnote, id);
        return true;
    }
}
