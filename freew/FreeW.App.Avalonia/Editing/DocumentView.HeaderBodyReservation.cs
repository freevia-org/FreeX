using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record HeaderBodyMeasurement(int PhysicalPageIndex, double FlowEndDip,
        bool HasFloatingTable, int SectionIndex, int SectionRelativePage, int SectionPageCount, double? FooterTopDip = null);
    private sealed record PhysicalHeaderBodyArea(int PhysicalPageIndex, double TopInsetDip,
        double AvailableBodyHeightDip, DocumentHeaderBodyAreaStatus Status);
    private sealed record FootnoteCapacityReference(
        IReadOnlyDictionary<int, DocumentFootnoteContinuationPlan> Continuations,
        DocumentFootnotePhysicalPagePlan PhysicalPages);
    private readonly Dictionary<int, PhysicalHeaderBodyArea> _physicalHeaderBodyAreas = new();
    private FootnoteCapacityReference? _footnoteCapacityReference;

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
            var physicalAreas = physical.Select(measurement =>
            {
                var area = DocumentHeaderBodyAreaPlanner.Build(measurement.PhysicalPageIndex,
                    authoredTopMargin, _surfacePlan.TextAreaHeightDip,
                    measurement.FlowEndDip, measurement.HasFloatingTable);
                return new PhysicalHeaderBodyArea(measurement.PhysicalPageIndex, area.TopInsetDip,
                    area.AvailableBodyHeightDip, area.Status);
            }).ToArray();
            var samePhysicalAreas = physicalAreas.Length == _physicalHeaderBodyAreas.Count
                && physicalAreas.All(area => _physicalHeaderBodyAreas.TryGetValue(area.PhysicalPageIndex, out var previous)
                    && Math.Abs(area.TopInsetDip - previous.TopInsetDip) < .01
                    && Math.Abs(area.AvailableBodyHeightDip - previous.AvailableBodyHeightDip) < .01);
            _physicalHeaderBodyAreas.Clear();
            foreach (var area in physicalAreas) _physicalHeaderBodyAreas.Add(area.PhysicalPageIndex, area);
            var desired = Enumerable.Range(0, Math.Max(1, _bodyPageCount)).Select(logical =>
            {
                var index = _footnotePhysicalPagePlan.PhysicalPageCount > 0
                    ? PhysicalPageForBodyPage(logical) : logical;
                var measurement = physical.FirstOrDefault(item => item.PhysicalPageIndex == index);
                return DocumentHeaderBodyAreaPlanner.Build(logical, authoredTopMargin,
                    _surfacePlan.TextAreaHeightDip, measurement?.FlowEndDip ?? 0,
                    measurement?.HasFloatingTable == true);
            }).ToArray();

            // These are the same unsupported header geometries as on ordinary body pages. Do not
            // silently treat a floating/overfull continuation header as an empty header.
            var unsupported = physicalAreas.FirstOrDefault(area => area.Status is not
                (DocumentHeaderBodyAreaStatus.Unchanged or DocumentHeaderBodyAreaStatus.Reserved));
            if (_footnotePhysicalPagePlan.Pages.Any(page => page.IsContinuationOnly) && unsupported is not null)
            {
                RestoreOriginalHeaderBodyArea(textWidth, desired, unsupported.Status);
                return;
            }

            var sameInsets = desired.Length == _surfacePlan.HeaderBodyAreas.Count
                && desired.All(area => Math.Abs(area.TopInsetDip
                    - _surfacePlan.BodyTopInsetDip(area.LogicalPageIndex)) < .01);
            if (_footnoteLayoutFailure is not null)
            {
                // Keep the measured header constraints. Removing them and retrying would conceal
                // an unfit note; the PDF boundary explicitly refuses this unsupported projection.
                _headerBodyReservationStatus = DocumentHeaderBodyAreaStatus.FootnoteContinuationUnsupported;
                return;
            }
            var bodyStable = sameInsets || (_surfacePlan.HeaderBodyAreas.Count == 0 && desired.All(area => area.TopInsetDip == 0));
            if (bodyStable && (_doc.Footnotes.Count == 0 || (samePhysicalAreas && FootnoteCapacitiesMatchPhysicalPages())))
            {
                _surfacePlan = _surfacePlan with { HeaderBodyAreas = desired };
                _headerBodyReservationStatus = StatusFor(desired);
                if (_headerBodyReservationStatus == DocumentHeaderBodyAreaStatus.Unchanged
                    && physicalAreas.Any(area => area.Status == DocumentHeaderBodyAreaStatus.Reserved))
                    _headerBodyReservationStatus = DocumentHeaderBodyAreaStatus.Reserved;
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
        var hadReservation = _surfacePlan.HeaderBodyAreas.Any(plan => plan.TopInsetDip > 0)
            || _physicalHeaderBodyAreas.Values.Any(plan => plan.TopInsetDip > 0);
        foreach (var (index, area) in _physicalHeaderBodyAreas.ToArray())
            _physicalHeaderBodyAreas[index] = area with
            {
                TopInsetDip = 0, AvailableBodyHeightDip = _surfacePlan.TextAreaHeightDip, Status = status,
            };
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

    private HeaderBodyMeasurement[] MeasureHeaderBodyAreas(bool includeFooters = false)
    {
        var measurements = new List<HeaderBodyMeasurement>();
        var savedCount = _pageCount;
        try
        {
            _pageCount = Math.Max(_pageCount, _endnotePageCountFloor);
            BuildHeaderFooterItems(measurements, includeFooters);
            return measurements.ToArray();
        }
        finally
        {
            _pageCount = savedCount;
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

    private int _headerBodyReflowGeneration;

    private void ReflowBodyWithHeaderArea(double textWidth)
    {
        _headerBodyReflowGeneration++;
        var previousReference = _footnoteCapacityReference;
        _footnoteCapacityReference = new(_footnoteContinuationByBodyPage.ToDictionary(pair => pair.Key, pair => pair.Value),
            _footnotePhysicalPagePlan);
        try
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
        finally { _footnoteCapacityReference = previousReference; }
    }

    private DocumentFootnotePageCapacity FootnoteCapacityForPhysicalPage(int fragmentIndex, int physicalPage)
    {
        var available = _physicalHeaderBodyAreas.TryGetValue(physicalPage, out var area)
            ? area.AvailableBodyHeightDip : _surfacePlan.TextAreaHeightDip;
        var inset = area?.TopInsetDip ?? 0;
        available = Math.Max(0, Math.Min(available,
            FootnoteBottomRelativeToPage() - _marginTopDip - inset));
        // The measured request includes its separator-to-text padding. Never fabricate a minimum
        // capacity larger than the actual header/footer-constrained page.
        return new(physicalPage, fragmentIndex == 0 ? available * .75 : available);
    }

    private bool FootnoteCapacitiesMatchPhysicalPages()
    {
        foreach (var (bodyPage, plan) in _footnoteContinuationByBodyPage)
            for (var index = 0; index < plan.Pages.Count; index++)
            {
                var physical = PhysicalPageForFootnoteFragment(bodyPage, index);
                // New pages are provisional until the next complete header measurement. A changed
                // final-fragment receiving page must likewise be allocated again at its own capacity.
                if (!_physicalHeaderBodyAreas.ContainsKey(physical)) return false;
                var capacity = FootnoteCapacityForPhysicalPage(index, physical);
                if (plan.Pages[index].PageNumber != physical + 1
                    || Math.Abs(plan.Pages[index].AvailableHeightDip - capacity.AvailableHeightDip) >= .01)
                    return false;
            }
        return true;
    }
}
