using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Created only after the legacy range route accepted tracking. The type fixes that policy:
    // history owns the accepted range/author/date, not a renderer or a later document's settings.
    private sealed class TrackedCellRangeDeletionEdit(int start, int end, string author, string? date)
    {
        public void Apply(Paragraph paragraph)
        {
            // Preserve the existing MarkCellsDeleted character conversion and source rebuild.
            var converted = new Paragraph();
            SetRuns(converted, ParaCells(paragraph));
            RevisionEditPlanner.DeleteRangeAsRevision(converted, start, end, author, date);
            SetRuns(paragraph, ParaCells(converted));
        }
    }
}
