using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private void StabilizePageRestartFootnoteMarks(double textWidth)
    {
        // A changed mark can change line wrapping, which can move the reference to another page.
        // Recompute both the marks and the note reservations against each resulting layout.
        for (var pass = 0; pass < 8; pass++)
        {
            var desired = new Dictionary<int, string>();
            foreach (var page in _doc.Footnotes.Keys.GroupBy(id => ResolveNoteReferencePage(id, footnote: true)))
            {
                var ids = page.ToArray();
                var sequences = DocumentNoteRegionPlanner.ComputeSequenceById(_doc, isFootnote: true, ids);
                foreach (var id in ids)
                {
                    var display = DocumentNoteRegionPlanner.ComputeDisplayNumber(sequences[id],
                        DocumentNoteRegionPlanner.ResolveNoteNumbering(_doc, true, id));
                    desired[id] = display.Length == 0 ? "\u200B" : display;
                }
            }
            if (desired.Count == _footnoteMarkTextById.Count
                && desired.All(pair => _footnoteMarkTextById.GetValueOrDefault(pair.Key) == pair.Value))
                return;

            _footnoteMarkTextById = desired;
            if (_surfacePlan.PageStack is not null)
                StabilizeMixedSectionLayout(textWidth, HasVisibleBodySectionPagesFields(),
                    HasVisibleBodyNumPagesFields(), HasVisibleBodyPageFields());
            else
            {
                ResetBodyLayoutArtifacts();
                RunBodyLayoutBlocks(textWidth);
                _bodyPageCount = CalculateBodyPageCount();
                StabilizeBodySectionPageLayout(textWidth, HasVisibleBodySectionPagesFields(),
                    HasVisibleBodyNumPagesFields(), HasVisibleBodyPageFields());
            }
            _contentHeight = _surfacePlan.ScrollableHeightForPages(_pageCount);
        }
    }
}
