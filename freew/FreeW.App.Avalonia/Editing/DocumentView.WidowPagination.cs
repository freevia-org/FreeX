using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Re-plan at each page/column boundary, using the space left after its footnote band.
    private int PlanWidowOrphanBreak(IReadOnlyList<double> lineHeights, int startLine = 0)
    {
        var remaining = lineHeights.Count - startLine;
        if (remaining < 2 || _layoutTextAreaHeight <= 0)
            return -1;

        var posInPage = _layoutContentY % _layoutTextAreaHeight;
        var slot = (int)(_layoutContentY / _layoutTextAreaHeight);
        var pageIndex = slot / _layoutSlotsPerPage;
        var bandReservation = _footnoteBandHeightByPage.TryGetValue(pageIndex, out var bh) ? bh : 0.0;
        var effectiveHeight = Math.Max(1, CurrentSectionTextHeight - bandReservation);
        var keep = DocumentParagraphPaginationPlanner.PlanMeasuredLinesOnCurrentPage(
            lineHeights, startLine, effectiveHeight - posInPage,
            widowControl: true, atPageTop: posInPage <= 0);
        if (keep >= remaining)
            return -1;
        if (keep == 0)
        {
            _layoutContentY = NextColumnContentY(_layoutContentY);
            return PlanWidowOrphanBreak(lineHeights, startLine);
        }

        return startLine + keep;
    }
}
