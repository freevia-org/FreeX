namespace FreeW.App.Presentation.DocumentView;

public enum DocumentHeaderBodyAreaStatus
{
    Unchanged,
    Reserved,
    FloatingHeaderUnsupported,
    InsufficientBodyArea,
    FootnoteContinuationUnsupported,
    NonConvergent,
}

/// <summary>A header's measured flow extent and the resulting logical body-page capacity, in DIPs.</summary>
public sealed record DocumentHeaderBodyAreaPlan(
    int LogicalPageIndex,
    double HeaderFlowEndDip,
    double TopInsetDip,
    double AvailableBodyHeightDip,
    DocumentHeaderBodyAreaStatus Status);

/// <summary>Plans body occupancy without changing authored page margins or header distance.</summary>
public static class DocumentHeaderBodyAreaPlanner
{
    public static DocumentHeaderBodyAreaPlan Build(int logicalPageIndex, double authoredTopMarginDip,
        double authoredTextHeightDip, double measuredHeaderEndRelativeToPageDip, bool hasFloatingHeaderTable = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(logicalPageIndex);
        if (!double.IsFinite(authoredTopMarginDip) || authoredTopMarginDip < 0)
            throw new ArgumentOutOfRangeException(nameof(authoredTopMarginDip));
        if (!double.IsFinite(authoredTextHeightDip) || authoredTextHeightDip <= 0)
            throw new ArgumentOutOfRangeException(nameof(authoredTextHeightDip));
        if (!double.IsFinite(measuredHeaderEndRelativeToPageDip) || measuredHeaderEndRelativeToPageDip < 0)
            throw new ArgumentOutOfRangeException(nameof(measuredHeaderEndRelativeToPageDip));

        var inset = Math.Max(0, measuredHeaderEndRelativeToPageDip - authoredTopMarginDip);
        var status = hasFloatingHeaderTable ? DocumentHeaderBodyAreaStatus.FloatingHeaderUnsupported
            : inset >= authoredTextHeightDip ? DocumentHeaderBodyAreaStatus.InsufficientBodyArea
            : inset > 0 ? DocumentHeaderBodyAreaStatus.Reserved : DocumentHeaderBodyAreaStatus.Unchanged;
        if (status != DocumentHeaderBodyAreaStatus.Reserved) inset = 0;
        return new(logicalPageIndex, measuredHeaderEndRelativeToPageDip, inset,
            authoredTextHeightDip - inset, status);
    }
}
