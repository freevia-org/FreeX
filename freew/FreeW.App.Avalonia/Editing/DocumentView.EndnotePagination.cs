using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record EndnotePhysicalPage(int PhysicalPageIndex, double TopDip,
        DocumentFootnoteContinuationPagePlan Content, bool HasHeading);

    private readonly List<EndnotePhysicalPage> _endnotePhysicalPages = [];
    private int _endnotePageCountFloor;
    private DocumentFootnoteLayoutFailure? _endnoteLayoutFailure;
    private string? _endnotePaginationDiagnostic;

    private void ResetPhysicalEndnotePagination()
    {
        _endnotePhysicalPages.Clear(); _endnotePageCountFloor = 0;
        _endnoteLayoutFailure = null; _endnotePaginationDiagnostic = null;
    }

    private int BodyAndFootnotePhysicalPageCount => Math.Max(1,
        Math.Max(_bodyPageCount, _footnotePhysicalPagePlan.PhysicalPageCount));

    private double EndnoteHeadingAdvance()
    {
        var format = RunFormatting.Default with { FontSizePt = NoteFontSizePt + 2, Bold = true };
        return Math.Max(1, Build(UiText.Get("Editor_Endnotes_Heading"), format).Height) + 2;
    }

    private double LastBodyInkBottom(int page)
    {
        var bottom = _surfacePlan.PageTopDip(page) + _marginTopDip;
        void Include(double y, double height)
        {
            if (PageIndexFromPageSpaceY(y + .01) == page) bottom = Math.Max(bottom, y + height);
        }
        foreach (var item in _placed.Where(item => !item.Sentinel)) Include(item.Y, item.LineHeight);
        foreach (var item in _cellHits) Include(item.Rect.Y, item.Rect.Height);
        foreach (var (rect, _, _, _) in _rects) Include(rect.Y, rect.Height);
        foreach (var item in _images) Include(item.Rect.Y, item.Rect.Height);
        foreach (var ink in BodyParagraphDecorationInkBounds())
            if(ink.PageIndex==page)bottom=Math.Max(bottom,ink.Bounds.Bottom);
        foreach (var item in _floatingImages) Include(item.Rect.Y, item.Rect.Height);
        foreach (var item in _floatingShapes) Include(item.Rect.Y, item.Rect.Height);
        foreach (var item in _floatingCharts) Include(item.Rect.Y, item.Rect.Height);
        foreach (var item in _floatingWordArts) Include(item.Rect.Y, item.Rect.Height);
        foreach (var item in _floatingSmartArts) Include(item.Rect.Y, item.Rect.Height);
        foreach (var item in _floatingGroups) Include(item.Rect.Y, item.Rect.Height);
        return bottom;
    }

    private double FootnoteBandTopOnPhysicalPage(int page, double headerTop)
    {
        var limit = double.PositiveInfinity;
        foreach (var (bodyPage, plan) in _footnoteContinuationByBodyPage)
            for (var index = 0; index < plan.Pages.Count; index++)
            {
                if (!plan.Pages[index].HasContent || PhysicalPageForFootnoteFragment(bodyPage, index) != page) continue;
                var part = plan.Pages[index];
                var bottom = _surfacePlan.PageTopDip(page) + FootnoteBottomRelativeToPage();
                var capacity = Math.Max(0, Math.Min(part.AvailableHeightDip, bottom - headerTop));
                var hasBody = _footnotePhysicalPagePlan.Pages.Any(item => item.PhysicalPageIndex == page
                    && item.LogicalBodyPageIndex is not null);
                var height = hasBody ? MeasureFootnotePage(part.Fragments, capacity).RequiredHeightDip : capacity;
                limit = Math.Min(limit, bottom - height - EndnoteAfterBodyGap);
            }
        return limit;
    }

    private void StabilizePhysicalEndnotePages(double textWidth)
    {
        const int MaximumPasses = 8;
        string? previous = null;
        for (var pass = 0; pass < MaximumPasses; pass++)
        {
            _endnotePageCountFloor = Math.Max(_pageCount, BodyAndFootnotePhysicalPageCount);
            var generation = _headerBodyReflowGeneration;
            // Headers containing page-count fields observe the candidate endnote tail too. If
            // they change body reservations, reflow first; align only newly rebuilt body geometry.
            StabilizeHeaderBodyReservation(textWidth);
            if (_headerBodyReflowGeneration != generation) ApplyPageVerticalAlignment();
            var baseCount = BodyAndFootnotePhysicalPageCount;
            var lastBasePage = baseCount - 1;
            _pageCount = Math.Max(_endnotePageCountFloor, baseCount);
            var measured = MeasureHeaderBodyAreas(includeFooters: true)
                .ToDictionary(item => item.PhysicalPageIndex);
            var tops = new Dictionary<int, double>();
            var invalidHeader = false;
            DocumentFootnotePageCapacity Capacity(int index)
            {
                var page = lastBasePage + index;
                var pageTop = _surfacePlan.PageTopDip(page);
                measured.TryGetValue(page, out var measurement);
                var area = DocumentHeaderBodyAreaPlanner.Build(page, _marginTopDip, _surfacePlan.TextAreaHeightDip,
                    measurement?.FlowEndDip ?? 0, measurement?.HasFloatingTable == true);
                if (area.Status is not (DocumentHeaderBodyAreaStatus.Unchanged or DocumentHeaderBodyAreaStatus.Reserved))
                    invalidHeader = true;
                var top = pageTop + _marginTopDip + area.TopInsetDip;
                var bottom = pageTop + _pageHeightPx - _marginBottomDip;
                if (measurement?.FooterTopDip is { } footerTop) bottom = Math.Min(bottom, pageTop + footerTop);
                if (index == 0)
                {
                    top = Math.Max(top, LastBodyInkBottom(page) + EndnoteAfterBodyGap);
                    bottom = Math.Min(bottom, FootnoteBandTopOnPhysicalPage(page, top));
                }
                tops[page] = top;
                return new(page, Math.Max(0, bottom - top));
            }

            var plan = DocumentNoteRegionPlanner.BuildEndnoteContinuation(_doc,
                _doc.Endnotes.Keys.OrderBy(id => id).ToArray(), _contentWidth, Capacity, request =>
                {
                    var heading = request.SeparatorKind == DocumentFootnoteSeparatorKind.Initial
                        && request.Capacity.PhysicalPageIndex > lastBasePage ? EndnoteHeadingAdvance() : 0;
                    var metrics = MeasureFootnotePage(request.Fragments,
                        Math.Max(0, request.Capacity.AvailableHeightDip - heading), footnote: false);
                    return new(metrics.AdvanceHeightDip + heading, metrics.InkTopDip + heading, metrics.InkBottomDip + heading);
                }, PrepareNoteCellContinuations);
            _endnotePhysicalPages.Clear();
            _endnoteLayoutFailure = plan.Failure;
            if (invalidHeader)
            {
                _endnotePaginationDiagnostic = "Endnotes cannot be exported with the current header geometry.";
                RestoreBodyPageExtent();
                return;
            }
            if (plan.Failure is not null)
            {
                RestoreBodyPageExtent();
                return;
            }
            foreach (var page in plan.Pages.Where(page => page.HasContent))
            {
                var physical = page.PageNumber - 1;
                _endnotePhysicalPages.Add(new(physical, tops[physical], page,
                    page.SeparatorKind == DocumentFootnoteSeparatorKind.Initial && physical > lastBasePage));
            }
            var total = Math.Max(baseCount, _endnotePhysicalPages.Select(page => page.PhysicalPageIndex + 1).DefaultIfEmpty(0).Max());
            var signature = string.Join(";", _endnotePhysicalPages.Select(page =>
                $"{page.PhysicalPageIndex}:{page.TopDip:R}:{page.Content.AvailableHeightDip:R}:" +
                string.Join(",", page.Content.Fragments.Select(fragment =>
                    $"{fragment.NoteId}/{fragment.TextRange?.DisplayStartUtf16}/{fragment.TextRange?.DisplayLengthUtf16}/" +
                    string.Join("+", fragment.BlockRange?.Units.Select(unit => $"{unit.FirstTableRow}:{unit.TableRowCount}:{unit.CellLineOrdinal}:{unit.PreparedAdvanceDip:R}:" +
                            string.Join("/", DocumentNoteBlockRange.LeafRanges(new[] { unit })
                                .Select(piece => $"{piece.Start}+{piece.Length}")))
                        ?? Enumerable.Empty<string>())))));
            var fullyMeasured = _endnotePhysicalPages.All(page => measured.ContainsKey(page.PhysicalPageIndex));
            var sameCount = total == _pageCount;
            _pageCount = total; _endnotePageCountFloor = total;
            if (HasVisibleBodySectionPagesFields())
            {
                var counts = ComputeBodySectionPageCounts();
                if (!_bodySectionPageCounts.SequenceEqual(counts))
                {
                    _bodySectionPageCounts = counts;
                    ReflowBodyWithHeaderArea(textWidth); ApplyPageVerticalAlignment();
                    previous = null; continue;
                }
            }
            if (sameCount && fullyMeasured && signature == previous)
            {
                _contentHeight = _surfacePlan.ScrollableHeightForPages(_pageCount);
                _endnoteExtentDip = 0;
                return;
            }
            previous = signature;
        }
        _endnotePhysicalPages.Clear();
        _endnotePaginationDiagnostic = "Endnote physical page geometry did not stabilize.";
        RestoreBodyPageExtent();
    }

    private void RestoreBodyPageExtent()
    {
        _pageCount = BodyAndFootnotePhysicalPageCount;
        _endnotePageCountFloor = _pageCount;
        _contentHeight = _surfacePlan.ScrollableHeightForPages(_pageCount);
        _endnoteExtentDip = 0;
    }

    private void EmitPhysicalEndnotePages()
    {
        if (_endnoteLayoutFailure is not null || _endnotePaginationDiagnostic is not null) return;
        var width = Math.Min(DocumentNoteRegionPlanner.FootnoteSeparatorWidthDip, _contentWidth);
        foreach (var page in _endnotePhysicalPages)
        {
            var y = page.TopDip;
            var heading = 0d;
            if (page.HasHeading)
            {
                heading = EndnoteHeadingAdvance();
                _noteItems.Add(new NoteRenderItem { Text = UiText.Get("Editor_Endnotes_Heading"),
                    Fmt = RunFormatting.Default with { FontSizePt = NoteFontSizePt + 2, Bold = true }, X = _contentLeft, Y = y });
                y += heading;
            }
            var metrics = MeasureFootnotePage(page.Content.Fragments,
                Math.Max(0, page.Content.AvailableHeightDip - heading), footnote: false);
            if (metrics.RequiredHeightDip + heading > page.Content.AvailableHeightDip)
            {
                _endnoteLayoutFailure = new(page.Content.Fragments[0].NoteId, page.PhysicalPageIndex,
                    page.Content.AvailableHeightDip, metrics.RequiredHeightDip + heading);
                return;
            }
            _noteSeparators.Add((_contentLeft, _contentLeft + width, y));
            LayoutFootnotePageContent(page.Content.Fragments, y + metrics.TopInsetDip, emitItems: true,
                availableHeightDip: Math.Max(0, page.Content.AvailableHeightDip - heading - metrics.TopInsetDip), footnote: false);
        }
    }
}
