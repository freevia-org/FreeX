using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record HeaderBodyMeasurement(int PhysicalPageIndex, double FlowEndDip,
        bool HasFloatingTable, int SectionIndex, int SectionRelativePage, int SectionPageCount);

    private DocumentHeaderBodyAreaStatus _headerBodyReservationStatus;
    private int _headerBodyReservationPassCount;
    internal DocumentHeaderBodyAreaStatus HeaderBodyReservationStatus => _headerBodyReservationStatus;
    internal int HeaderBodyReservationPassCount => _headerBodyReservationPassCount;

    private double AvailableBodyHeightForPage(int logicalPage, double footnoteBandDip = 0) =>
        _surfacePlan.AvailableBodyHeightDip(logicalPage, footnoteBandDip);

    private void StabilizeHeaderBodyReservation(double textWidth)
    {
        const int MaximumPasses = 8; // Resource bound; a nonconvergent layout retains its original geometry.
        _headerBodyReservationStatus = DocumentHeaderBodyAreaStatus.Unchanged;
        _headerBodyReservationPassCount = 0;
        if (!_doc.Sections.Any(section => new[] { section.HeadersFooters.Header,
            section.HeadersFooters.FirstHeader, section.HeadersFooters.EvenHeader }
                .Any(story => story is { HasContent: true })))
            return;
        var (_, authoredTopMargin, _, _) = PageLayout.MarginsDip(_doc.Page);
        for (var pass = 0; pass < MaximumPasses; pass++)
        {
            _headerBodyReservationPassCount++;
            var physical = MeasureHeaderBodyAreas();
            var desired = Enumerable.Range(0, Math.Max(1, _bodyPageCount)).Select(logical =>
            {
                var index = _footnotePhysicalPagePlan.PhysicalPageCount > 0
                    ? PhysicalPageForBodyPage(logical) : logical;
                var measurement = physical.FirstOrDefault(item => item.PhysicalPageIndex == index);
                return DocumentHeaderBodyAreaPlanner.Build(logical, authoredTopMargin,
                    _surfacePlan.TextAreaHeightDip, measurement?.FlowEndDip ?? 0,
                    measurement?.HasFloatingTable == true);
            }).ToArray();

            // Continuation-only note pages currently have one uniform capacity. Their per-fragment
            // header capacity must migrate before positive header reservations can be applied safely.
            var unsupportedContinuation = _footnotePhysicalPagePlan.Pages.Any(page =>
                page.LogicalBodyPageIndex is null && physical.Any(item =>
                    item.PhysicalPageIndex == page.PhysicalPageIndex
                    && item.FlowEndDip > authoredTopMargin));
            if (unsupportedContinuation)
            {
                RestoreOriginalHeaderBodyArea(textWidth, desired,
                    DocumentHeaderBodyAreaStatus.FootnoteContinuationUnsupported);
                return;
            }

            var sameInsets = desired.Length == _surfacePlan.HeaderBodyAreas.Count
                && desired.All(area => Math.Abs(area.TopInsetDip
                    - _surfacePlan.BodyTopInsetDip(area.LogicalPageIndex)) < .01);
            if (sameInsets || (_surfacePlan.HeaderBodyAreas.Count == 0 && desired.All(area => area.TopInsetDip == 0)))
            {
                _surfacePlan = _surfacePlan with { HeaderBodyAreas = desired };
                _headerBodyReservationStatus = StatusFor(desired);
                return;
            }
            _surfacePlan = _surfacePlan with { HeaderBodyAreas = desired };
            ReflowBodyWithHeaderArea(textWidth);
        }
        RestoreOriginalHeaderBodyArea(textWidth, _surfacePlan.HeaderBodyAreas,
            DocumentHeaderBodyAreaStatus.NonConvergent);
    }

    private static DocumentHeaderBodyAreaStatus StatusFor(IReadOnlyList<DocumentHeaderBodyAreaPlan> plans) =>
        plans.FirstOrDefault(plan => plan.Status is not (DocumentHeaderBodyAreaStatus.Unchanged
            or DocumentHeaderBodyAreaStatus.Reserved))?.Status
        ?? (plans.Any(plan => plan.Status == DocumentHeaderBodyAreaStatus.Reserved)
            ? DocumentHeaderBodyAreaStatus.Reserved : DocumentHeaderBodyAreaStatus.Unchanged);

    private void RestoreOriginalHeaderBodyArea(double textWidth,
        IReadOnlyList<DocumentHeaderBodyAreaPlan> plans, DocumentHeaderBodyAreaStatus status)
    {
        var hadReservation = _surfacePlan.HeaderBodyAreas.Any(plan => plan.TopInsetDip > 0);
        _surfacePlan = _surfacePlan with
        {
            HeaderBodyAreas = plans.Select(plan => plan with
            {
                TopInsetDip = 0, AvailableBodyHeightDip = _surfacePlan.TextAreaHeightDip, Status = status,
            }).ToArray(),
        };
        _headerBodyReservationStatus = status;
        if (hadReservation) ReflowBodyWithHeaderArea(textWidth);
    }

    private HeaderBodyMeasurement[] MeasureHeaderBodyAreas()
    {
        var measurements = new List<HeaderBodyMeasurement>();
        try
        {
            BuildHeaderFooterItems(measurements);
            return measurements.ToArray();
        }
        finally
        {
            ClearHeaderFooterTableLayout();
            _headerFooterItems.Clear();
        }
    }

    private static bool HasFloatingHeaderTable(HeaderFooter? story)
    {
        if (story is null) return false;
        IEnumerable<Table> roots = story.HasOrderedBlocks
            ? story.OrderedBlocks!.OfType<Table>()
            : story.Table is { } legacyTable ? [legacyTable] : [];
        var pending = new Stack<Table>(roots);
        var seen = new HashSet<Table>(ReferenceEqualityComparer.Instance);
        while (pending.TryPop(out var table))
        {
            if (!seen.Add(table)) continue;
            if (table.FloatingPosition is not null) return true;
            foreach (var nested in table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.NestedTables))
                pending.Push(nested);
        }
        return false;
    }

    private void ReflowBodyWithHeaderArea(double textWidth)
    {
        ResetBodyLayoutArtifacts();
        _footnoteBandHeightByPage.Clear();
        _footnoteContinuationByBodyPage.Clear();
        _footnotePhysicalPagePlan = DocumentFootnotePhysicalPagePlan.Empty;
        RunBodyLayoutBlocks(textWidth);
        _pageCount = CalculateBodyPageCount();
        _bodyPageCount = _pageCount;
        _contentHeight = _surfacePlan.ScrollableHeightForPages(_pageCount);
        if (HasVisibleBodySectionPagesFields())
        {
            StabilizeBodySectionPageLayout(textWidth);
        }
        else if (_doc.Footnotes.Count > 0)
        {
            ComputeFootnoteContinuationPlans();
            RebuildFootnotePhysicalPagePlan();
            ResetBodyLayoutArtifacts();
            RunBodyLayoutBlocks(textWidth);
            _bodyPageCount = CalculateBodyPageCount();
            RebuildFootnotePhysicalPagePlan();
            _pageCount = _footnotePhysicalPagePlan.PhysicalPageCount;
            _contentHeight = _surfacePlan.ScrollableHeightForPages(_pageCount);
        }
    }
}
