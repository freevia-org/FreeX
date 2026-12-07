using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private AsciiCellDeletionEdit CaptureAsciiCellDeletion(int offset)
    {
        var tracked = TrackChangesEnabled;
        return new(offset, tracked, RevisionAuthor, tracked ? _editingSession.RevisionDateXmlForEdit() : null);
    }

    // The legacy collapsed-cell route keeps its character conversion and tracked-deletion policy,
    // but accepted history owns only this payload, never a renderer or a later document's policy.
    private sealed class AsciiCellDeletionEdit(int offset, bool tracked, string author, string? date)
    {
        public bool Tracked => tracked;
        public string Author => author;

        public void Apply(Paragraph paragraph)
        {
            var cells = ParaCells(paragraph);
            if (tracked)
            {
                var converted = new Paragraph();
                SetRuns(converted, cells);
                RevisionEditPlanner.DeleteRangeAsRevision(converted, offset, offset + 1, author, date);
                SetRuns(paragraph, ParaCells(converted));
                return;
            }
            if (offset < cells.Count)
                cells.RemoveAt(offset);
            SetRuns(paragraph, cells);
        }
    }
}
