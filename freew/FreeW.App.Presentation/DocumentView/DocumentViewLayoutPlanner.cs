using FreeW.Core.Model;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.DocumentView;

public enum DocumentViewLayoutKind
{
    PrintLayout,
    WebLayout,
    Draft
}

public sealed record DocumentViewLayoutOptions(
    double MinPrintPageWidthDip,
    double MinPrintPageHeightDip,
    double MinContentWidthDip,
    double MinPrintTextAreaHeightDip,
    double MinHorizontalGutterDip,
    double DeskPaddingDip,
    double PageGapDip,
    double WebMaxContentWidthDip,
    double WebInsetDip,
    double DraftInsetDip)
{
    public static DocumentViewLayoutOptions AvaloniaDefault { get; } = new(
        MinPrintPageWidthDip: 320,
        MinPrintPageHeightDip: 400,
        MinContentWidthDip: 120,
        MinPrintTextAreaHeightDip: 40,
        MinHorizontalGutterDip: 24,
        DeskPaddingDip: 24,
        PageGapDip: 20,
        WebMaxContentWidthDip: 1000,
        WebInsetDip: 24,
        DraftInsetDip: 16);
}

public sealed record DocumentPageMetricsPlan(
    double PageWidthDip,
    double PageHeightDip,
    double MarginLeftDip,
    double MarginTopDip,
    double MarginRightDip,
    double MarginBottomDip,
    double ContentWidthDip,
    double ContentHeightDip);

public sealed record DocumentColumnLayoutPlan(
    int Count,
    double WidthDip,
    double GapDip,
    bool LineBetween)
{
    public IReadOnlyList<double>? WidthsDip { get; init; }
    public IReadOnlyList<double>? GapsDip { get; init; }

    public double WidthAt(int column) => WidthsDip?[Math.Clamp(column, 0, Count - 1)] ?? WidthDip;

    public double GapAfter(int column) => GapsDip?[column] ?? GapDip;

    public double LeftDip(double contentLeftDip, int columnIndex)
    {
        var index = Math.Clamp(columnIndex, 0, Count - 1);
        if (WidthsDip is null && GapsDip is null)
            return contentLeftDip + index * (WidthDip + GapDip);
        for (var column = 0; column < index; column++)
            contentLeftDip += WidthAt(column) + GapAfter(column);
        return contentLeftDip;
    }

    public int ColumnAt(double x, double contentLeftDip)
    {
        for (var column = 0; column < Count - 1; column++)
            if (x < RuleDip(contentLeftDip, column))
                return column;
        return Count - 1;
    }

    public double RuleDip(double contentLeftDip, int afterColumn) =>
        LeftDip(contentLeftDip, afterColumn) + WidthAt(afterColumn) + GapAfter(afterColumn) / 2;
}

public sealed record DocumentGridlineSegment(double X1, double Y1, double X2, double Y2);

public sealed record DocumentTableCellEffectiveFillPlan(
    string? ExplicitFillHex,
    string? StyleDerivedFillSource,
    string? StyleDerivedFillHex,
    string? EffectiveFillSource,
    string? EffectiveFillHex,
    bool StyleDerivedBold,
    bool EffectiveBold)
{
    public static DocumentTableCellEffectiveFillPlan Empty { get; } = new(
        ExplicitFillHex: null,
        StyleDerivedFillSource: null,
        StyleDerivedFillHex: null,
        EffectiveFillSource: null,
        EffectiveFillHex: null,
        StyleDerivedBold: false,
        EffectiveBold: false);

    public bool HasExplicitFill => !string.IsNullOrWhiteSpace(ExplicitFillHex);
    public bool HasStyleDerivedFill => !string.IsNullOrWhiteSpace(StyleDerivedFillHex);
    public bool HasEffectiveFill => !string.IsNullOrWhiteSpace(EffectiveFillHex);
}

public sealed record DocumentTableCellLayoutPlan(
    int RowIndex,
    int CellIndex,
    int GridColumnIndex,
    int GridSpan,
    int RowSpan,
    bool IsVerticalMergeContinuation,
    string? ShadingColorHex,
    bool HasCustomBorders,
    string TextDirection,
    string VerticalAlignment,
    double? PreferredWidthDip,
    double? HeightDip)
{
    public DocumentTableCellEffectiveFillPlan EffectiveFill { get; init; } =
        DocumentTableCellEffectiveFillPlan.Empty;
}

public sealed record DocumentTablePaginationRowPlan(
    int RowIndex,
    bool IsHeaderRow,
    bool RepeatsAsHeader,
    bool AllowBreakAcrossPages,
    bool KeepTogether,
    bool IsBandedBodyRow,
    string HeightRule,
    double EstimatedHeightDip,
    int AssignedPageNumber);

public sealed record DocumentTablePaginationRenderRowPlan(
    int SourceRowIndex,
    int PageNumber,
    int VisualRowIndexOnPage,
    bool IsRepeatedHeader,
    bool StartsPlannedPage,
    double PageOffsetYDip,
    double EstimatedHeightDip);

public sealed record DocumentTablePaginationPagePlan(
    int PageNumber,
    IReadOnlyList<int> SourceRowIndexes,
    IReadOnlyList<int> RepeatedHeaderRowIndexes,
    IReadOnlyList<int> KeepTogetherRowIndexes,
    double UsedHeightDip,
    double AvailableHeightDip,
    IReadOnlyList<DocumentTablePaginationRenderRowPlan> RenderRows)
{
    public bool IncludesRepeatedHeader => RepeatedHeaderRowIndexes.Count > 0;
    public int SourceStartRowIndex => SourceRowIndexes.Count == 0 ? -1 : SourceRowIndexes.Min();
    public int SourceEndRowIndex => SourceRowIndexes.Count == 0 ? -1 : SourceRowIndexes.Max();
}

public sealed record DocumentTablePaginationPlan(
    int TableIndex,
    int EstimatedPageCount,
    double AvailableBodyHeightDip,
    double HeaderHeightDip,
    bool RepeatsHeaderRows,
    bool HasKeepTogetherRows,
    bool SplitsRowsAllowed,
    IReadOnlyList<int> HeaderRowIndexes,
    IReadOnlyList<DocumentTablePaginationRowPlan> Rows,
    IReadOnlyList<DocumentTablePaginationPagePlan> Pages);

public sealed record DocumentTableFloatingPositionPlan(
    TableHorizontalAnchor? HorizontalAnchor,
    TableVerticalAnchor? VerticalAnchor,
    double? HorizontalOffsetDip,
    double? VerticalOffsetDip,
    TableHorizontalPositionAlignment? HorizontalAlignment,
    TableVerticalPositionAlignment? VerticalAlignment,
    double? LeftFromTextDip,
    double? RightFromTextDip,
    double? TopFromTextDip,
    double? BottomFromTextDip,
    bool? AllowsOverlap);

public sealed record DocumentTableLayoutPlan(
    int TableIndex,
    int RowCount,
    int GridColumnCount,
    bool HasHeaderRow,
    bool RepeatsHeaderRow,
    bool HasBandedRows,
    bool HasBandedColumns,
    bool HasFirstColumn,
    bool HasLastColumn,
    bool HasLastRow,
    bool HasMergedCells,
    bool HasVerticalMerges,
    bool HasCellShading,
    bool HasCustomCellBorders,
    bool HasCellMargins,
    bool HasCellSpacing,
    bool HasVerticalText,
    bool HasVerticalAlignment,
    bool HasPreferredWidths,
    bool HasNamedStyle,
    bool HasFloatingTextWrap,
    DocumentTableFloatingPositionPlan? FloatingPosition,
    string Alignment,
    string AutoFit,
    string? TableStyleId,
    IReadOnlyList<double> ColumnWidthsDip,
    IReadOnlyList<DocumentTableCellLayoutPlan> Cells,
    DocumentTablePaginationPlan Pagination);

public sealed record DocumentViewSurfacePlan(
    DocumentViewLayoutKind Kind,
    double PageWidthDip,
    double PageHeightDip,
    double MarginLeftDip,
    double MarginTopDip,
    double MarginRightDip,
    double MarginBottomDip,
    double PageLeftDip,
    double ContentLeftDip,
    double ContentWidthDip,
    double TextAreaHeightDip,
    double DeskPaddingDip,
    double PageGapDip)
{
    /// <summary>
    /// Keeps the paginator's logical page coordinates vertical while the live editor projects the
    /// completed page records into a horizontal strip. This is deliberately an opt-in surface mode;
    /// print preview and the ordinary editor retain the established vertical page stack.
    /// </summary>
    public bool UsesHorizontalPageFlow { get; init; }

    /// <summary>Number of rendered page columns after live page projection; one preserves the vertical stack.</summary>
    public int PageGridColumns { get; init; } = 1;
    public DocumentPageStack? PageStack { get; init; }

    public bool UsesProjectedPageFlow =>
        IsPrintLayout && (UsesHorizontalPageFlow || PageGridColumns > 1);

    public bool IsPrintLayout => Kind == DocumentViewLayoutKind.PrintLayout;

    public double PageStrideDip => PageHeightDip + PageGapDip;

    public double HorizontalPageStrideDip => PageWidthDip + PageGapDip;

    public double RenderedPageLeftDip(int pageIndex) =>
        PageLeftDip + (UsesProjectedPageFlow
            ? (UsesHorizontalPageFlow
                ? Math.Max(0, pageIndex)
                : Math.Max(0, pageIndex) % PageGridColumns) * HorizontalPageStrideDip
            : 0);

    public double RenderedPageTopDip(int pageIndex) =>
        UsesProjectedPageFlow
            ? DeskPaddingDip + (UsesHorizontalPageFlow
                ? 0
                : Math.Max(0, pageIndex) / PageGridColumns) * PageStrideDip
            : PageTopDip(pageIndex);

    public double ScrollableWidthForPages(int pageCount, double trailingExtentDip = 0) =>
        UsesProjectedPageFlow
            ? PageLeftDip
                + (UsesHorizontalPageFlow
                    ? Math.Max(1, pageCount)
                    : Math.Min(Math.Max(1, pageCount), PageGridColumns)) * HorizontalPageStrideDip
                + DeskPaddingDip
                + Math.Max(0, trailingExtentDip)
            : trailingExtentDip;

    public double PageTopDip(int pageIndex) =>
        IsPrintLayout ? DeskPaddingDip + (PageStack?.Top(pageIndex) ?? Math.Max(0, pageIndex) * PageStrideDip) : 0;

    public double ScrollableHeightForPages(int pageCount, double trailingExtentDip = 0) =>
        IsPrintLayout
            ? (!UsesProjectedPageFlow && PageStack is { } stack
                ? stack.Top(Math.Max(1, pageCount)) + DeskPaddingDip + MarginBottomDip + Math.Max(0, trailingExtentDip)
                : (UsesProjectedPageFlow
                ? (UsesHorizontalPageFlow
                    ? 1
                    : (int)Math.Ceiling(Math.Max(1, pageCount) / (double)PageGridColumns))
                : Math.Max(1, pageCount)) * PageStrideDip
                + DeskPaddingDip + MarginBottomDip + Math.Max(0, trailingExtentDip))
            : trailingExtentDip;

    public double ContentYToPageSpaceY(double contentY, int columnCount)
    {
        if (!IsPrintLayout)
            return MarginTopDip + contentY;

        if (TextAreaHeightDip <= 0)
            return MarginTopDip + contentY;

        var safeColumnCount = Math.Max(1, columnCount);
        var slot = (int)(contentY / TextAreaHeightDip);
        var pageIndex = slot / safeColumnCount;
        var offsetWithinPage = contentY - slot * TextAreaHeightDip;
        return PageTopDip(pageIndex) + MarginTopDip + offsetWithinPage;
    }

    public int PageIndexFromPageSpaceY(double pageSpaceY)
    {
        if (!IsPrintLayout)
            return 0;

        var rel = pageSpaceY - DeskPaddingDip;
        if (rel < 0)
            return 0;

        if (PageStack is { } stack)
            return stack.PageAt(rel);
        return Math.Max(0, (int)(rel / PageStrideDip));
    }
}

public sealed record DocumentFloatingObjectPlacementPlan(
    double XDip,
    double YDip,
    int AnchorPageIndex);

public enum DocumentFloatingHandle
{
    None,
    Body,
    TopLeft,
    Top,
    TopRight,
    Left,
    Right,
    BottomLeft,
    Bottom,
    BottomRight,
}

public sealed record DocumentFloatPoint(double XDip, double YDip);

public sealed record DocumentFloatRect(double XDip, double YDip, double WidthDip, double HeightDip)
{
    public double LeftDip => XDip;
    public double TopDip => YDip;
    public double RightDip => XDip + WidthDip;
    public double BottomDip => YDip + HeightDip;
    public double CenterXDip => XDip + WidthDip / 2;
    public double CenterYDip => YDip + HeightDip / 2;

    public bool Contains(DocumentFloatPoint point) =>
        point.XDip >= LeftDip
        && point.XDip <= RightDip
        && point.YDip >= TopDip
        && point.YDip <= BottomDip;

    public DocumentFloatRect Inflate(double paddingDip) =>
        new(
            XDip - paddingDip,
            YDip - paddingDip,
            WidthDip + 2 * paddingDip,
            HeightDip + 2 * paddingDip);
}

/// <summary>
/// One composed drawing-group transform. Parent transforms are supplied from the nearest owning
/// group outward so the shared pointer/handle helpers can apply the exact same order as rendering.
/// </summary>
public sealed record DocumentFloatTransform(
    DocumentFloatRect Rect,
    double RotationAngle = 0,
    bool FlipH = false,
    bool FlipV = false);

public sealed record DocumentDropCapLayoutPlan(
    int BlockIndex,
    int RunIndex,
    DropCapPosition Position,
    string LeadingGlyph,
    int LineSpan,
    double FontSizeDip,
    double DistanceFromTextDip,
    DocumentFloatRect CapBox,
    DocumentFloatRect TextReservation,
    double BodyTextLeftInsetDip,
    double BodyTextWidthDip)
{
    public bool IsDropped => Position == DropCapPosition.Dropped;
    public bool IsInMargin => Position == DropCapPosition.InMargin;
}

public sealed record DocumentFloatingHandleRect(
    DocumentFloatingHandle Handle,
    DocumentFloatRect Rect);

public sealed record DocumentFloatingWrapExclusionZone(
    DocumentFloatRect Rect,
    ImageWrapping Wrapping,
    FloatingWrapTextSide WrapTextSide = FloatingWrapTextSide.BothSides,
    int BlockIndex = -1,
    IReadOnlyList<DocumentFloatPoint>? Polygon = null,
    int RunIndex = -1,
    FloatingWrapSpacing? WrapSpacing = null);

public sealed record DocumentFloatingWrapReservationPlan(
    DocumentFloatingObjectKind Kind,
    double WidthDip,
    double HeightDip,
    ImageWrapping Wrapping);

/// <summary>
/// Wrap geometry for a paragraph-anchored floating object, relative to the anchor paragraph's top and
/// the text column's left edge. Hosts that can position an exclusion at the authored offset (WPF
/// <c>Figure</c>) use it so text above the object keeps its full width and only the lines the object
/// actually overlaps wrap — instead of reserving the object at the anchor line itself.
/// A top-and-bottom object spans the whole column width.
/// </summary>
public sealed record DocumentParagraphAnchoredWrapPlan(
    DocumentFloatingObjectKind Kind,
    double WidthDip,
    double HeightDip,
    double ColumnOffsetDip,
    double ParagraphOffsetDip,
    ImageWrapping Wrapping,
    FloatingWrapTextSide WrapTextSide,
    IReadOnlyList<DocumentParagraphWrapRect>? Bands = null);

/// <summary>
/// A paragraph-relative wrap exclusion rectangle (DIPs from the column's left edge and the paragraph's
/// top). <see cref="BlocksWholeLine"/> marks a top-and-bottom exclusion: no text beside it.
/// </summary>
public sealed record DocumentParagraphWrapRect(
    double LeftDip,
    double WidthDip,
    double TopDip,
    double HeightDip,
    bool BlocksWholeLine,
    FloatingWrapTextSide WrapTextSide)
{
    public double BottomDip => TopDip + HeightDip;
}

/// <summary>A vertically disjoint wrap band produced from overlapping exclusions, owned by one source rect.</summary>
public sealed record DocumentParagraphWrapBand(int OwnerIndex, DocumentParagraphWrapRect Rect);

public sealed record DocumentFloatingLineExclusionPlan(
    double LeftDeltaDip,
    double RightShrinkDip);

/// <summary>
/// A left-to-right pair of usable text fragments around one square/tight float.
/// The second start is relative to the owning column's left edge.
/// </summary>
public sealed record DocumentFloatingSplitLinePlan(
    double FirstWidthDip,
    double SecondStartDeltaDip,
    double SecondWidthDip)
{
    public double EffectiveTextWidthDip => FirstWidthDip + SecondWidthDip;
}

public sealed record DocumentFloatingTextWrapLinePlan(
    double RequestedContentYDip,
    double PlannedContentYDip,
    double PageSpaceYDip,
    int ColumnIndex,
    double ColumnLeftDip,
    double ColumnWidthDip,
    double BaseTextWidthDip,
    double LeftDeltaDip,
    double RightShrinkDip,
    double EffectiveTextWidthDip,
    double? TopAndBottomExclusionBottomDip,
    DocumentFloatingSplitLinePlan? SplitLine = null)
{
    public IReadOnlyList<DocumentFloatRect>? TextFragments { get; init; }
    public bool HasLateralExclusion => LeftDeltaDip > 0 || RightShrinkDip > 0;

    public bool HasTopAndBottomAdvance =>
        TopAndBottomExclusionBottomDip is not null && PlannedContentYDip > RequestedContentYDip;

    public bool HasSplitTextFragments => SplitLine is not null;

    public double TextLeftDip(double leftInsetDip = 0) =>
        ColumnLeftDip + leftInsetDip + LeftDeltaDip;

    public double TextRightDip(double leftInsetDip = 0) =>
        TextLeftDip(leftInsetDip) + EffectiveTextWidthDip;
}

public enum DocumentFloatingObjectKind
{
    Image,
    Shape,
    Chart,
    WordArt,
    SmartArt,
    Group
}

public sealed record DocumentFloatingObjectSnapshot(
    DocumentFloatingObjectKind Kind,
    int BlockIndex,
    int RunIndex,
    DocumentFloatRect Rect,
    bool BehindText,
    int ZOrderIndex,
    ImageWrapping Wrapping,
    double RotationAngle = 0,
    bool FlipH = false,
    bool FlipV = false,
    FloatingWrapTextSide WrapTextSide = FloatingWrapTextSide.BothSides,
    FloatingWrapPolygon? WrapPolygon = null,
    FloatingWrapSpacing? WrapSpacing = null)
{
    public string TypeTag => Kind switch
    {
        DocumentFloatingObjectKind.SmartArt => "SmartArt",
        _ => Kind.ToString()
    };
}

public sealed record DocumentFloatingGroupChildSnapshot(
    DocumentFloatingObjectKind Kind,
    int ChildIndex,
    DocumentFloatRect Rect);

public static class DocumentViewLayoutPlanner
{
    public const double DefaultWrapGapDip = 9.0;
    public const double DefaultMinimumLineWidthDip = 20.0;
    private const double DefaultTableRowHeightDip = 24.0;
    private const double MinimumTableRowHeightDip = 14.0;
    private const double EstimatedTableLineHeightDip = 18.0;
    private const double EstimatedTableVerticalPaddingDip = 8.0;
    // FreeW's own document default (TextDocument.DefaultRun.FontSizePt); the fallback assumed for a
    // table cell paragraph whose runs carry no explicit FontSizePt of their own.
    private const double DefaultTableFontSizePt = 11.0;
    // A 9pt Word table character occupies roughly 7dip, i.e. ~7/9 dip per point of font size.
    private const double TableCharWidthDipPerPt = 7.0 / 9.0;

    public static DocumentPageMetricsPlan BuildPageMetrics(PageSettings page)
    {
        ArgumentNullException.ThrowIfNull(page);

        var (pageWidthDip, pageHeightDip) = PageLayout.PageSizeDip(page);
        var (marginLeftDip, marginTopDip, marginRightDip, marginBottomDip) = PageLayout.MarginsDip(page);
        var (contentWidthDip, contentHeightDip) = PageLayout.ContentAreaDip(page);
        return new DocumentPageMetricsPlan(
            pageWidthDip,
            pageHeightDip,
            marginLeftDip,
            marginTopDip,
            marginRightDip,
            marginBottomDip,
            contentWidthDip,
            contentHeightDip);
    }

    public static DocumentViewSurfacePlan BuildSurfacePlan(
        PageSettings page,
        DocumentViewLayoutKind kind,
        double availableWidthDip,
        DocumentViewLayoutOptions? options = null,
        bool collapsePageBoundaries = false)
    {
        ArgumentNullException.ThrowIfNull(page);

        options ??= DocumentViewLayoutOptions.AvaloniaDefault;
        var width = double.IsFinite(availableWidthDip) && availableWidthDip > 0
            ? availableWidthDip
            : options.MinPrintPageWidthDip;

        return kind switch
        {
            DocumentViewLayoutKind.PrintLayout => BuildPrintSurfacePlan(page, width, options, collapsePageBoundaries),
            DocumentViewLayoutKind.WebLayout => BuildWebSurfacePlan(width, options),
            DocumentViewLayoutKind.Draft => BuildDraftSurfacePlan(width, options),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
        };
    }

    public static DocumentColumnLayoutPlan BuildColumnPlan(
        PageSettings page,
        double contentWidthDip,
        bool usePageColumns)
    {
        ArgumentNullException.ThrowIfNull(page);

        var columns = usePageColumns ? Math.Max(1, page.ColumnCount) : 1;
        if (columns <= 1)
            return new DocumentColumnLayoutPlan(1, contentWidthDip, 0, false);

        var gapDip = Math.Max(0, PageLayout.PointsToDip(page.ColumnSpacingPt));
        if (page.ColumnWidthsPt is { } widths && widths.Count == columns
            && widths.All(width => double.IsFinite(width) && width > 0))
        {
            var gaps = page.ColumnGapsPt is { } authoredGaps && authoredGaps.Count == columns - 1
                && authoredGaps.All(gap => double.IsFinite(gap) && gap >= 0)
                ? authoredGaps.Select(PageLayout.PointsToDip).ToArray()
                : Enumerable.Repeat(gapDip, columns - 1).ToArray();
            var gapTotal = gaps.Sum();
            var maxGaps = Math.Max(0, contentWidthDip - columns);
            if (gapTotal > maxGaps && gapTotal > 0)
            {
                var scale = maxGaps / gapTotal;
                gaps = gaps.Select(gap => gap * scale).ToArray();
                gapTotal = gaps.Sum();
            }
            var widthTotal = Math.Max(columns, contentWidthDip - gapTotal);
            var sum = widths.Sum();
            return new DocumentColumnLayoutPlan(columns, widthTotal / columns, gapTotal / (columns - 1),
                page.ColumnsLineBetween)
            {
                WidthsDip = widths.Select(width => width / sum * widthTotal).ToArray(),
                GapsDip = gaps,
            };
        }

        var columnWidthDip = (contentWidthDip - (columns - 1) * gapDip) / columns;

        return new DocumentColumnLayoutPlan(
            columns,
            Math.Max(1, columnWidthDip),
            gapDip,
            page.ColumnsLineBetween);
    }

    public static DocumentDropCapLayoutPlan? BuildDropCapLayoutPlan(
        Paragraph paragraph,
        int blockIndex,
        double paragraphLeftDip,
        double paragraphTopDip,
        double textWidthDip,
        double defaultLineHeightDip)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        if (paragraph.DropCap is not { } intent)
            return null;

        var runIndex = paragraph.Runs.FindIndex(run => run.Text.Length > 0);
        if (runIndex < 0)
            return null;

        var safeTextWidth = Math.Max(DefaultMinimumLineWidthDip, textWidthDip);
        var lineSpan = Math.Max(1, intent.LineSpan);
        var lineHeight = Math.Max(1, defaultLineHeightDip);
        var fontSizeDip = RoundDip(PageLayout.PointsToDip(Math.Max(1, intent.SizePt)));
        var distanceDip = RoundDip(PageLayout.PointsToDip(Math.Max(0, intent.DistanceFromTextPt)));
        var capHeightDip = RoundDip(Math.Max(fontSizeDip, lineHeight * lineSpan));
        var capWidthDip = RoundDip(Math.Max(lineHeight, fontSizeDip * 0.62));
        var reservationHeightDip = RoundDip(lineHeight * lineSpan);

        var (capX, bodyInset, reservationX, reservationWidth) = intent.Position switch
        {
            DropCapPosition.InMargin => (
                paragraphLeftDip - capWidthDip - distanceDip,
                0.0,
                paragraphLeftDip - capWidthDip - distanceDip,
                capWidthDip + distanceDip),
            _ => (
                paragraphLeftDip,
                capWidthDip + distanceDip,
                paragraphLeftDip,
                capWidthDip + distanceDip)
        };
        var bodyWidth = Math.Max(DefaultMinimumLineWidthDip, safeTextWidth - bodyInset);

        return new DocumentDropCapLayoutPlan(
            blockIndex,
            runIndex,
            intent.Position,
            System.Globalization.StringInfo.GetNextTextElement(paragraph.Runs[runIndex].Text),
            lineSpan,
            fontSizeDip,
            distanceDip,
            new DocumentFloatRect(RoundDip(capX), RoundDip(paragraphTopDip), capWidthDip, capHeightDip),
            new DocumentFloatRect(
                RoundDip(reservationX),
                RoundDip(paragraphTopDip),
                RoundDip(reservationWidth),
                reservationHeightDip),
            RoundDip(bodyInset),
            RoundDip(bodyWidth));
    }

    public static IReadOnlyList<DocumentGridlineSegment> BuildGridlines(
        DocumentViewSurfacePlan surface,
        int pageCount,
        double stepDip)
    {
        ArgumentNullException.ThrowIfNull(surface);

        if (!surface.IsPrintLayout || pageCount <= 0 || stepDip <= 0)
            return [];

        var lines = new List<DocumentGridlineSegment>();
        var areaLeft = surface.ContentLeftDip;
        var areaRight = surface.ContentLeftDip + surface.ContentWidthDip;
        for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
        {
            var pageTop = surface.PageTopDip(pageIndex);
            var areaTop = pageTop + surface.MarginTopDip;
            var areaBottom = pageTop + surface.PageHeightDip - surface.MarginBottomDip;

            for (var y = areaTop; y <= areaBottom + 0.01; y += stepDip)
                lines.Add(new DocumentGridlineSegment(areaLeft, y, areaRight, y));

            for (var x = areaLeft; x <= areaRight + 0.01; x += stepDip)
                lines.Add(new DocumentGridlineSegment(x, areaTop, x, areaBottom));
        }

        return lines;
    }

    public static IReadOnlyList<double> BuildRulerTicks(DocumentViewSurfacePlan surface, double tickStepDip)
    {
        ArgumentNullException.ThrowIfNull(surface);

        if (!surface.IsPrintLayout || tickStepDip <= 0)
            return [];

        var ticks = new List<double>();
        for (var x = surface.PageLeftDip; x <= surface.PageLeftDip + surface.PageWidthDip + 0.01; x += tickStepDip)
            ticks.Add(x);
        return ticks;
    }

    public static IReadOnlyList<DocumentTableLayoutPlan> BuildTableLayoutPlans(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var plans = new List<DocumentTableLayoutPlan>();
        for (var blockIndex = 0; blockIndex < document.Blocks.Count; blockIndex++)
        {
            if (document.Blocks[blockIndex] is Table table)
            {
                var leadingContentHeightDip = EstimateLeadingContentHeightDip(document, blockIndex);
                plans.Add(BuildTableLayoutPlan(
                    table,
                    plans.Count,
                    document.Page,
                    leadingContentHeightDip));
            }
        }

        return plans;
    }

    public static double EstimateLeadingContentHeightDip(TextDocument document, int sourceBlockIndex)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (sourceBlockIndex <= 0)
            return 0;

        var context = LeadingHeightContext.Create(document);
        var height = 0.0;
        var pageHasNote = false;
        foreach (var block in document.Blocks.Take(sourceBlockIndex))
        {
            if (block is Paragraph paragraph)
                context.Accumulate(paragraph, ref height, ref pageHasNote);
        }

        return context.Finish(height, pageHasNote
            || (sourceBlockIndex < document.Blocks.Count && LeadingHeightContext.HasNoteReference(document.Blocks[sourceBlockIndex])));
    }

    /// <summary>
    /// <see cref="EstimateLeadingContentHeightDip"/> for every block index at once (element <c>i</c> equals the
    /// estimate for block <c>i</c>; the array has one extra trailing element), in a single pass over the
    /// document instead of one pass per table.
    /// </summary>
    public static double[] EstimateLeadingContentHeightsDip(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var result = new double[document.Blocks.Count + 1];
        var context = LeadingHeightContext.Create(document);
        var height = 0.0;
        var pageHasNote = false;
        for (var index = 1; index < result.Length; index++)
        {
            if (document.Blocks[index - 1] is Paragraph paragraph)
                context.Accumulate(paragraph, ref height, ref pageHasNote);
            result[index] = context.Finish(
                height,
                pageHasNote || (index < document.Blocks.Count && LeadingHeightContext.HasNoteReference(document.Blocks[index])));
        }

        return result;
    }

    private readonly struct LeadingHeightContext
    {
        private readonly double _dipPerPoint;
        private readonly double _defaultFontSizeDip;
        private readonly int _charsPerColumnLine;
        private readonly bool _hasFootnotes;
        private readonly TextDocument _document;

        private LeadingHeightContext(
            TextDocument document,
            double dipPerPoint,
            double defaultFontSizeDip,
            int charsPerColumnLine,
            bool hasFootnotes)
        {
            _document = document;
            _dipPerPoint = dipPerPoint;
            _defaultFontSizeDip = defaultFontSizeDip;
            _charsPerColumnLine = charsPerColumnLine;
            _hasFootnotes = hasFootnotes;
        }

        public static LeadingHeightContext Create(TextDocument document)
        {
            var dipPerPoint = PageLayout.PointsToDip(1);
            var defaultFontSizeDip = Math.Max(8, document.DefaultRun.FontSizePt ?? 11) * dipPerPoint;
            var columnCount = Math.Max(1, document.Page.ColumnCount);
            var charsPerColumnLine = columnCount == 1
                ? 92
                : Math.Max(
                    16,
                    (int)Math.Floor(
                        BuildColumnPlan(
                            document.Page,
                            PageLayout.ContentAreaDip(document.Page).Width,
                            usePageColumns: true).WidthDip
                        / Math.Max(4.5, defaultFontSizeDip * 0.50)));
            return new LeadingHeightContext(document, dipPerPoint, defaultFontSizeDip, charsPerColumnLine, document.Footnotes.Count > 0);
        }

        /// <summary>True when the block (a paragraph, or a table's cell paragraphs) carries a footnote/endnote reference.</summary>
        public static bool HasNoteReference(Block block) => block switch
        {
            Paragraph paragraph => paragraph.Runs.Any(run => run.FootnoteId is not null || run.EndnoteId is not null),
            Table table => table.Rows.Any(row => row.Cells.Any(cell =>
                cell.Paragraphs.Any(paragraph =>
                    paragraph.Runs.Any(run => run.FootnoteId is not null || run.EndnoteId is not null)))),
            _ => false,
        };

        public void Accumulate(Paragraph paragraph, ref double height, ref bool pageHasNote)
        {
            var dipPerPoint = _dipPerPoint;
            var defaultFontSizeDip = _defaultFontSizeDip;
            // Line pitch and spacing come from the paragraph's full style cascade: a heading whose exact
            // line height and space-after live on its style (and its based-on chain) is far taller than the
            // direct formatting alone says, and underestimating the lead let a table plan one page too many rows.
            var fmt = DocumentParagraphFormattingResolver.Resolve(_document, paragraph);

            // Only the content on the table's own (first) page counts as leading content: a forced page
            // boundary (page-break-before, a page-break run, or a section break that starts a new page)
            // moves everything before it onto earlier pages. Summing the whole document prefix here made a
            // table that follows a cover page look like it started with no room left, so it was split far
            // too early and left the page it begins on mostly empty.
            if (fmt.PageBreakBefore)
            {
                height = 0;
                pageHasNote = false;
            }

            // A collapsed spacer still applies its page-break-before property.
            if (DocumentParagraphPaginationPlanner.IsCollapsedHiddenMarkParagraph(_document, paragraph))
                return;

            var charsPerLine = paragraph.StyleId?.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) == true
                ? Math.Max(16, (int)Math.Round(_charsPerColumnLine * 0.78))
                : _charsPerColumnLine;
            var lineCount = Math.Max(1, (int)Math.Ceiling(
                Math.Max(1, paragraph.PlainText.Length) / (double)charsPerLine));
            var lineHeightDip = fmt.LineRule switch
            {
                LineSpacingRule.Exact or LineSpacingRule.AtLeast when fmt.LineHeightPt > 0
                    => fmt.LineHeightPt * dipPerPoint,
                _ => defaultFontSizeDip * Math.Max(1, fmt.LineSpacing)
            };
            height += lineCount * lineHeightDip
                + fmt.SpaceBeforePt * dipPerPoint
                + fmt.SpaceAfterPt * dipPerPoint;

            if (paragraph.StyleId?.Equals("Heading1", StringComparison.OrdinalIgnoreCase) == true)
                height += defaultFontSizeDip * 0.6;

            // A page-break run starts the NEXT page at the paragraph's remaining text: restart the tally
            // with this paragraph's own height, since the text after the break lives on the new page.
            // A page-type section break (the break FOLLOWING this paragraph) empties the new page.
            pageHasNote |= HasNoteReference(paragraph);
            if (paragraph.Runs.Any(run => run.IsPageBreak))
            {
                height = lineCount * lineHeightDip + fmt.SpaceAfterPt * dipPerPoint;
                pageHasNote = HasNoteReference(paragraph);
            }
            if (paragraph.SectionBreak?.BreakKind is SectionBreakKind.NextPage or SectionBreakKind.EvenPage or SectionBreakKind.OddPage)
            {
                height = 0;
                pageHasNote = false;
            }
        }

        public double Finish(double height, bool pageHasNote)
        {
            // The page renderer reserves a bottom band for detached footnote bodies. Keep this shared
            // pagination contract aligned with that first-page reservation -- but only for a page that
            // actually carries a note reference: a page of a footnoted document without one has no band,
            // and reserving it anyway pushed a table's last rows onto an extra page.
            if (_hasFootnotes && pageHasNote)
                height += 80;

            return Math.Max(0, height);
        }
    }

    public static DocumentTableLayoutPlan BuildTableLayoutPlan(
        Table table,
        int tableIndex = 0,
        PageSettings? page = null,
        double firstPageLeadingContentHeightDip = 0)
    {
        ArgumentNullException.ThrowIfNull(table);

        var rowCount = table.Rows.Count;
        var gridColumnCount = Math.Max(table.ColumnWidthsPt.Count, TableGridProjection.TableWidth(table));
        var cells = new List<DocumentTableCellLayoutPlan>();
        var hasMergedCells = false;
        var hasVerticalMerges = false;
        var hasCellShading = false;
        var hasCustomCellBorders = false;
        var hasCellMargins = table.DefaultCellMargins is not null;
        var hasVerticalText = false;
        var hasVerticalAlignment = false;
        var hasPreferredWidths = table.PreferredWidthPt is not null || table.ColumnWidthsPt.Count > 0;

        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            var row = table.Rows[rowIndex];
            foreach (var projected in TableGridProjection.ProjectRow(row))
            {
                var cell = projected.Cell;
                var cellIndex = projected.CellIndex;
                var gridColumnIndex = projected.StartColumn;
                var gridSpan = projected.Span;
                var rowSpan = cell.VerticalMerge == VerticalMergeState.Restart
                    ? CountVerticalMergeSpan(table, rowIndex, gridColumnIndex)
                    : 1;
                var isVerticalContinuation = cell.VerticalMerge == VerticalMergeState.Continue;

                hasMergedCells |= gridSpan > 1 || rowSpan > 1;
                hasVerticalMerges |= cell.VerticalMerge != VerticalMergeState.None;
                hasCellShading |= !string.IsNullOrWhiteSpace(cell.ShadingColorHex);
                hasCustomCellBorders |= cell.Borders is { IsEmpty: false };
                hasCellMargins |= cell.Margins is not null;
                hasVerticalText |= cell.TextDirection != CellTextDirection.Horizontal;
                hasVerticalAlignment |= cell.VerticalAlignment != TableCellVerticalAlignment.Top;
                hasPreferredWidths |= cell.WidthPt is > 0 || row.HeightPt is > 0;

                cells.Add(new DocumentTableCellLayoutPlan(
                    rowIndex,
                    cellIndex,
                    gridColumnIndex,
                    gridSpan,
                    rowSpan,
                    isVerticalContinuation,
                    NormalizeHexColorOrNull(cell.ShadingColorHex),
                    cell.Borders is { IsEmpty: false },
                    cell.TextDirection.ToString(),
                    cell.VerticalAlignment.ToString(),
                    cell.WidthPt is > 0 ? RoundDip(PageLayout.PointsToDip(cell.WidthPt.Value)) : null,
                    row.HeightPt is > 0 ? RoundDip(PageLayout.PointsToDip(row.HeightPt.Value)) : null)
                {
                    EffectiveFill = BuildTableCellEffectiveFillPlan(
                        table,
                        rowIndex,
                        cellIndex,
                        gridColumnIndex,
                        gridSpan,
                        gridColumnCount)
                });
            }
        }

        return new DocumentTableLayoutPlan(
            Math.Max(0, tableIndex),
            rowCount,
            gridColumnCount,
            table.Formatting.HeaderRow,
            table.Formatting.RepeatHeaderRow,
            table.Formatting.BandedRows,
            table.Formatting.BandedColumns,
            table.Formatting.FirstColumn,
            table.Formatting.LastColumn,
            table.Formatting.LastRow,
            hasMergedCells,
            hasVerticalMerges,
            hasCellShading,
            hasCustomCellBorders,
            hasCellMargins,
            table.CellSpacingPt is > 0,
            hasVerticalText,
            hasVerticalAlignment,
            hasPreferredWidths,
            !string.IsNullOrWhiteSpace(table.TableStyleId),
            table.TextWrapping,
            BuildTableFloatingPositionPlan(table),
            table.Alignment.ToString(),
            table.AutoFit.ToString(),
            table.TableStyleId,
            table.ColumnWidthsPt
                .Take(Math.Max(0, gridColumnCount))
                .Select(width => RoundDip(PageLayout.PointsToDip(Math.Max(0, width))))
                .ToList(),
            cells,
            BuildTablePaginationPlan(
                table,
                page ?? new PageSettings(),
                tableIndex,
                firstPageLeadingContentHeightDip));
    }

    public static DocumentTableFloatingPositionPlan? BuildTableFloatingPositionPlan(Table table)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table.FloatingPosition is not { } position)
            return null;

        return new DocumentTableFloatingPositionPlan(
            position.HorizontalAnchor,
            position.VerticalAnchor,
            PointsToRoundedDip(position.HorizontalOffsetPt),
            PointsToRoundedDip(position.VerticalOffsetPt),
            position.HorizontalAlignment,
            position.VerticalAlignment,
            PointsToRoundedDip(position.LeftFromTextPt),
            PointsToRoundedDip(position.RightFromTextPt),
            PointsToRoundedDip(position.TopFromTextPt),
            PointsToRoundedDip(position.BottomFromTextPt),
            table.FloatingTableAllowsOverlap);
    }

    public static DocumentFloatingObjectPlacementPlan BuildFloatingTablePlacement(
        DocumentViewSurfacePlan surface,
        double anchorContentYDip,
        int columnCount,
        double tableWidthDip,
        double tableHeightDip,
        DocumentTableFloatingPositionPlan position,
        double? textAnchorLeftDip = null,
        double? textAnchorWidthDip = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(position);

        var safeTableWidth = Math.Max(0, tableWidthDip);
        var safeTableHeight = Math.Max(0, tableHeightDip);
        var anchorPageIndex = surface.IsPrintLayout && surface.TextAreaHeightDip > 0
            ? Math.Max(0, (int)(anchorContentYDip / surface.TextAreaHeightDip) / Math.Max(1, columnCount))
            : 0;
        var pageTop = surface.IsPrintLayout ? surface.PageTopDip(anchorPageIndex) : 0;
        var paragraphY = surface.ContentYToPageSpaceY(anchorContentYDip, columnCount);
        var textLeft = textAnchorLeftDip ?? surface.ContentLeftDip;
        var textWidth = Math.Max(0, textAnchorWidthDip ?? surface.ContentWidthDip);

        var (horizontalLeft, horizontalWidth) = position.HorizontalAnchor switch
        {
            TableHorizontalAnchor.Page => (surface.PageLeftDip, surface.PageWidthDip),
            TableHorizontalAnchor.Margin => (surface.ContentLeftDip, surface.ContentWidthDip),
            _ => (textLeft, textWidth)
        };
        var x = position.HorizontalAlignment switch
        {
            TableHorizontalPositionAlignment.Center => horizontalLeft + (horizontalWidth - safeTableWidth) / 2,
            TableHorizontalPositionAlignment.Right => horizontalLeft + horizontalWidth - safeTableWidth,
            TableHorizontalPositionAlignment.Inside => anchorPageIndex % 2 == 0
                ? horizontalLeft
                : horizontalLeft + horizontalWidth - safeTableWidth,
            TableHorizontalPositionAlignment.Outside => anchorPageIndex % 2 == 0
                ? horizontalLeft + horizontalWidth - safeTableWidth
                : horizontalLeft,
            TableHorizontalPositionAlignment.Left => horizontalLeft,
            _ => horizontalLeft + (position.HorizontalOffsetDip ?? 0)
        };

        var (verticalTop, verticalHeight) = position.VerticalAnchor switch
        {
            TableVerticalAnchor.Page => (pageTop, surface.PageHeightDip),
            TableVerticalAnchor.Margin => (
                pageTop + surface.MarginTopDip,
                Math.Max(0, surface.PageHeightDip - surface.MarginTopDip - surface.MarginBottomDip)),
            _ => (paragraphY, 0)
        };
        var y = position.VerticalAlignment switch
        {
            TableVerticalPositionAlignment.Center => verticalTop + (verticalHeight - safeTableHeight) / 2,
            TableVerticalPositionAlignment.Bottom => verticalTop + verticalHeight - safeTableHeight,
            TableVerticalPositionAlignment.Inside => anchorPageIndex % 2 == 0
                ? verticalTop
                : verticalTop + verticalHeight - safeTableHeight,
            TableVerticalPositionAlignment.Outside => anchorPageIndex % 2 == 0
                ? verticalTop + verticalHeight - safeTableHeight
                : verticalTop,
            TableVerticalPositionAlignment.Top or TableVerticalPositionAlignment.Inline => verticalTop,
            _ => verticalTop + (position.VerticalOffsetDip ?? 0)
        };

        return new DocumentFloatingObjectPlacementPlan(RoundDip(x), RoundDip(y), anchorPageIndex);
    }

    public static DocumentTableCellEffectiveFillPlan BuildTableCellEffectiveFillPlan(
        Table table,
        int rowIndex,
        int cellIndex,
        int gridColumnIndex,
        int gridSpan,
        int gridColumnCount)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (rowIndex < 0 || rowIndex >= table.Rows.Count)
            return DocumentTableCellEffectiveFillPlan.Empty;
        if (cellIndex < 0 || cellIndex >= table.Rows[rowIndex].Cells.Count)
            return DocumentTableCellEffectiveFillPlan.Empty;

        var cell = table.Rows[rowIndex].Cells[cellIndex];
        return BuildTableCellEffectiveFillPlan(
            NormalizeHexColorOrNull(cell.ShadingColorHex),
            table.TableStyleId,
            table.Formatting,
            rowIndex,
            table.Rows.Count,
            gridColumnIndex,
            Math.Max(1, gridSpan),
            Math.Max(0, gridColumnCount));
    }

    public static DocumentTableCellEffectiveFillPlan BuildTableCellEffectiveFillPlan(
        DocumentTableLayoutPlan table,
        DocumentTableCellLayoutPlan cell)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(cell);

        return BuildTableCellEffectiveFillPlan(
            NormalizeHexColorOrNull(cell.ShadingColorHex),
            table.TableStyleId,
            BuildTableFormatting(table),
            cell.RowIndex,
            Math.Max(0, table.RowCount),
            cell.GridColumnIndex,
            TableGridProjection.NormalizeSpan(cell.GridSpan),
            Math.Max(0, table.GridColumnCount));
    }

    private static DocumentTableCellEffectiveFillPlan BuildTableCellEffectiveFillPlan(
        string? explicitFillHex,
        string? tableStyleId,
        TableFormatting formatting,
        int rowIndex,
        int rowCount,
        int gridColumnIndex,
        int gridSpan,
        int gridColumnCount)
    {
        var styleFillSource = (string?)null;
        var styleFillHex = (string?)null;
        var styleDerivedBold = false;

        var catalogStyle = tableStyleId is { Length: > 0 }
            ? DocumentTableStyle.FindById(tableStyleId)
            : null;
        if (catalogStyle is not null)
        {
            var isFirstColumn = gridColumnIndex == 0;
            var isLastColumn = gridColumnCount > 0
                && gridColumnIndex + Math.Max(1, gridSpan) >= gridColumnCount;
            var (fillHex, bold) = catalogStyle.ResolveCellStyle(
                rowIndex,
                Math.Max(0, rowCount),
                isFirstColumn,
                isLastColumn,
                formatting);
            styleFillHex = NormalizeHexColorOrNull(fillHex);
            styleDerivedBold = bold;
            if (styleFillHex is not null)
                styleFillSource = ResolveStyleDerivedCellFillSource(
                    formatting,
                    rowIndex,
                    Math.Max(0, rowCount),
                    gridColumnIndex,
                    Math.Max(1, gridSpan),
                    gridColumnCount,
                    isFirstColumn,
                    isLastColumn);
        }

        var legacyFillSource = (string?)null;
        var legacyFillHex = (string?)null;
        var isHeaderRow = formatting.HeaderRow && rowIndex == 0;
        var isBandedRow = formatting.BandedRows
            && !isHeaderRow
            && TableBanding.IsBandedBodyRow(rowIndex, formatting.HeaderRow);
        if (catalogStyle is null)
        {
            if (isHeaderRow)
            {
                legacyFillSource = "legacy-header-row";
                legacyFillHex = LegacyHeaderRowFillHex;
            }
            else if (isBandedRow)
            {
                legacyFillSource = "legacy-banded-row";
                legacyFillHex = LegacyBandedRowFillHex;
            }
        }

        var effectiveFillSource = (string?)null;
        var effectiveFillHex = (string?)null;
        if (explicitFillHex is not null)
        {
            effectiveFillSource = "explicit-cell";
            effectiveFillHex = explicitFillHex;
        }
        else if (styleFillHex is not null)
        {
            effectiveFillSource = styleFillSource;
            effectiveFillHex = styleFillHex;
        }
        else if (legacyFillHex is not null)
        {
            effectiveFillSource = legacyFillSource;
            effectiveFillHex = legacyFillHex;
        }

        return new DocumentTableCellEffectiveFillPlan(
            ExplicitFillHex: explicitFillHex,
            StyleDerivedFillSource: styleFillSource,
            StyleDerivedFillHex: styleFillHex,
            EffectiveFillSource: effectiveFillSource,
            EffectiveFillHex: effectiveFillHex,
            StyleDerivedBold: styleDerivedBold,
            EffectiveBold: styleDerivedBold || (catalogStyle is null && isHeaderRow));
    }

    private static string ResolveStyleDerivedCellFillSource(
        TableFormatting formatting,
        int rowIndex,
        int rowCount,
        int gridColumnIndex,
        int gridSpan,
        int gridColumnCount,
        bool isFirstColumn,
        bool isLastColumn)
    {
        if (formatting.HeaderRow && rowIndex == 0)
            return "style-derived-header";
        if (formatting.LastRow && rowIndex == Math.Max(0, rowCount - 1))
            return "style-derived-last-row";
        if (formatting.FirstColumn && isFirstColumn)
            return "style-derived-first-column";
        if (formatting.LastColumn && isLastColumn)
            return "style-derived-last-column";
        if (formatting.BandedRows && TableBanding.BodyRowIndex(rowIndex, formatting.HeaderRow) >= 0)
            return "style-derived-banded-row";

        return "style-derived-cell";
    }

    private static TableFormatting BuildTableFormatting(DocumentTableLayoutPlan table) =>
        new()
        {
            HeaderRow = table.HasHeaderRow,
            RepeatHeaderRow = table.RepeatsHeaderRow,
            BandedRows = table.HasBandedRows,
            BandedColumns = table.HasBandedColumns,
            FirstColumn = table.HasFirstColumn,
            LastColumn = table.HasLastColumn,
            LastRow = table.HasLastRow
        };

    public const string LegacyHeaderRowFillHex = "#D9E2F3";
    public const string LegacyBandedRowFillHex = "#F2F2F2";

    /// <summary>
    /// Resolves a direct table-cell paragraph to its zero-based page offset from the table's first
    /// physical page using the same row-pagination plan consumed by both renderers. A nested-table
    /// paragraph resolves through its owning outer row; this remains correct unless that nested table
    /// itself spans multiple pages, which neither renderer currently models independently.
    /// </summary>
    public static int? ResolveTableParagraphPageOffset(
        TextDocument document,
        int blockIndex,
        TableParagraphAddress? tableParagraph)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (tableParagraph is not { } address
            || blockIndex < 0
            || blockIndex >= document.Blocks.Count
            || document.Blocks[blockIndex] is not Table table
            || address.RowIndex < 0
            || address.RowIndex >= table.Rows.Count)
        {
            return null;
        }

        var pagination = BuildTablePaginationPlan(
            table,
            document.Page,
            blockIndex,
            EstimateLeadingContentHeightDip(document, blockIndex));
        var page = pagination.Pages.FirstOrDefault(candidate =>
            candidate.SourceRowIndexes.Contains(address.RowIndex));
        return page is null ? null : Math.Max(0, page.PageNumber - 1);
    }

    /// <summary>Returns the number of planned physical pages occupied by a top-level table block.</summary>
    public static int ResolveTablePageSpan(TextDocument document, int blockIndex)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (blockIndex < 0
            || blockIndex >= document.Blocks.Count
            || document.Blocks[blockIndex] is not Table table)
        {
            return 1;
        }

        return Math.Max(1, BuildTablePaginationPlan(
            table,
            document.Page,
            blockIndex,
            EstimateLeadingContentHeightDip(document, blockIndex)).EstimatedPageCount);
    }

    public static DocumentTablePaginationPlan BuildTablePaginationPlan(
        Table table,
        PageSettings page,
        int tableIndex = 0,
        double firstPageLeadingContentHeightDip = 0)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(page);

        var (_, contentHeightDip) = PageLayout.ContentAreaDip(page);
        var availableBodyHeightDip = RoundDip(Math.Max(MinimumTableRowHeightDip, contentHeightDip));
        // The leading estimate is the height of everything since the last forced page boundary, which may
        // span many pages. It is a crude character-count guess, so once it reaches a whole page it says
        // nothing reliable about where on its page the table starts. Subtracting it left no room on page 1,
        // so the first row was planned alone and every later row forced onto a new page even where Word
        // (and the real layout) fits the table in the page. Treat such a start as unknown (top of page) and
        // let the real paginator place the table; only a table taller than a page is planned across pages.
        var leadingOnTablePageDip = Math.Max(0, firstPageLeadingContentHeightDip);
        if (availableBodyHeightDip > 0 && leadingOnTablePageDip >= availableBodyHeightDip)
            leadingOnTablePageDip = 0;
        var firstPageAvailableBodyHeightDip = RoundDip(Math.Max(
            MinimumTableRowHeightDip,
            availableBodyHeightDip - leadingOnTablePageDip));
        // A repeating header can span any number of leading, contiguous rows (e.g. a title row plus a
        // column-labels row), not just row 0: each row's own IsRepeatingHeader flag drives this, with
        // row 0 also honouring the table-level RepeatHeaderRow convenience flag for callers (ribbon/
        // dialog) that only toggle that single flag. Word stops repeating at the first row that doesn't
        // carry the flag, so take the leading run rather than every flagged row in the table.
        bool RepeatsAsHeaderRow(int index) =>
            table.Rows[index].IsRepeatingHeader || (index == 0 && table.Formatting.RepeatHeaderRow);
        var headerRowIndexes = Enumerable.Range(0, table.Rows.Count)
            .TakeWhile(RepeatsAsHeaderRow)
            .ToArray();
        var headerRowSet = headerRowIndexes.ToHashSet();
        var paginationColumnWidthsDip = ResolvePaginationColumnWidths(table, page);
        var estimatedHeights = EstimateTableRowHeightsDip(table, paginationColumnWidthsDip);
        var headerHeightDip = RoundDip(headerRowIndexes.Sum(index => estimatedHeights[index]));

        var pageRows = new List<DocumentTablePaginationPagePlan>();
        var assignedPages = new int[table.Rows.Count];
        var currentRows = new List<int>();
        var currentKeepRows = new List<int>();
        var currentUsed = 0.0;
        var currentPageNumber = 1;
        var repeatedHeaderRows = Array.Empty<int>();
        var pageAvailable = availableBodyHeightDip;

        void StartPage(int pageNumber)
        {
            currentPageNumber = pageNumber;
            currentRows.Clear();
            currentKeepRows.Clear();
            repeatedHeaderRows = pageNumber > 1 && headerRowIndexes.Length > 0
                ? headerRowIndexes
                : [];
            currentUsed = repeatedHeaderRows.Sum(index => estimatedHeights[index]);
            pageAvailable = pageNumber == 1
                ? firstPageAvailableBodyHeightDip
                : availableBodyHeightDip;
        }

        void FinishPage()
        {
            if (currentRows.Count == 0)
                return;

            var renderRows = new List<DocumentTablePaginationRenderRowPlan>();
            var pageOffset = 0.0;
            void AddRenderRow(int rowIndex, bool isRepeatedHeader)
            {
                if (rowIndex < 0 || rowIndex >= estimatedHeights.Length)
                    return;

                renderRows.Add(new DocumentTablePaginationRenderRowPlan(
                    rowIndex,
                    currentPageNumber,
                    renderRows.Count,
                    isRepeatedHeader,
                    currentPageNumber > 1 && renderRows.Count == 0,
                    RoundDip(pageOffset),
                    estimatedHeights[rowIndex]));
                pageOffset += estimatedHeights[rowIndex];
            }

            foreach (var headerRowIndex in repeatedHeaderRows)
                AddRenderRow(headerRowIndex, isRepeatedHeader: true);
            foreach (var sourceRowIndex in currentRows)
                AddRenderRow(sourceRowIndex, isRepeatedHeader: false);

            pageRows.Add(new DocumentTablePaginationPagePlan(
                currentPageNumber,
                currentRows.ToList(),
                repeatedHeaderRows.ToList(),
                currentKeepRows.ToList(),
                RoundDip(currentUsed),
                pageAvailable,
                renderRows));
        }

        StartPage(1);
        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            var row = table.Rows[rowIndex];
            var height = estimatedHeights[rowIndex];
            var wouldOverflow = currentRows.Count > 0 && currentUsed + height > pageAvailable;
            if (wouldOverflow)
            {
                FinishPage();
                StartPage(currentPageNumber + 1);
            }

            currentRows.Add(rowIndex);
            assignedPages[rowIndex] = currentPageNumber;
            currentUsed += height;
            if (!row.AllowBreakAcrossPages)
                currentKeepRows.Add(rowIndex);
        }
        FinishPage();

        var rowPlans = table.Rows
            .Select((row, rowIndex) => new DocumentTablePaginationRowPlan(
                rowIndex,
                table.Formatting.HeaderRow && rowIndex == 0,
                headerRowSet.Contains(rowIndex),
                row.AllowBreakAcrossPages,
                !row.AllowBreakAcrossPages,
                table.Formatting.BandedRows && TableBanding.IsBandedBodyRow(rowIndex, table.Formatting.HeaderRow),
                row.HeightRule.ToString(),
                estimatedHeights[rowIndex],
                table.Rows.Count == 0 ? 1 : Math.Max(1, assignedPages[rowIndex])))
            .ToList();

        return new DocumentTablePaginationPlan(
            Math.Max(0, tableIndex),
            Math.Max(1, pageRows.Count),
            availableBodyHeightDip,
            headerHeightDip,
            headerRowIndexes.Length > 0,
            table.Rows.Any(row => !row.AllowBreakAcrossPages),
            table.Rows.Any(row => row.AllowBreakAcrossPages),
            headerRowIndexes,
            rowPlans,
            pageRows);
    }

    public static DocumentFloatingObjectPlacementPlan BuildFloatingObjectPlacement(
        DocumentViewSurfacePlan surface,
        double anchorContentYDip,
        int columnCount,
        FloatingPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(placement);

        return BuildFloatingObjectPlacement(
            surface,
            anchorContentYDip,
            columnCount,
            placement.HorizontalAnchor,
            placement.HorizontalOffsetPt,
            placement.VerticalAnchor,
            placement.VerticalOffsetPt);
    }

    public static DocumentFloatingObjectPlacementPlan BuildFloatingObjectPlacement(
        DocumentViewSurfacePlan surface,
        double anchorContentYDip,
        int columnCount,
        HorizontalAnchor horizontalAnchor,
        double horizontalOffsetPt,
        VerticalAnchor verticalAnchor,
        double verticalOffsetPt)
    {
        ArgumentNullException.ThrowIfNull(surface);

        var horizontalOffsetDip = PageLayout.PointsToDip(horizontalOffsetPt);
        var verticalOffsetDip = PageLayout.PointsToDip(verticalOffsetPt);
        var anchorPageIndex = surface.IsPrintLayout && surface.TextAreaHeightDip > 0
            ? Math.Max(0, (int)(anchorContentYDip / surface.TextAreaHeightDip) / Math.Max(1, columnCount))
            : 0;
        var anchorPageTopDip = surface.IsPrintLayout ? surface.PageTopDip(anchorPageIndex) : 0;
        var paragraphYDip = surface.ContentYToPageSpaceY(anchorContentYDip, columnCount);

        var xDip = horizontalAnchor switch
        {
            HorizontalAnchor.Page => surface.PageLeftDip + horizontalOffsetDip,
            HorizontalAnchor.Margin => surface.ContentLeftDip + horizontalOffsetDip,
            _ => surface.ContentLeftDip + horizontalOffsetDip,
        };

        var yDip = verticalAnchor switch
        {
            VerticalAnchor.Paragraph => paragraphYDip + verticalOffsetDip,
            VerticalAnchor.Margin => anchorPageTopDip + surface.MarginTopDip + verticalOffsetDip,
            VerticalAnchor.Page => anchorPageTopDip + verticalOffsetDip,
            _ => paragraphYDip + verticalOffsetDip,
        };

        return new DocumentFloatingObjectPlacementPlan(xDip, yDip, anchorPageIndex);
    }

    public static IReadOnlyList<DocumentFloatingObjectSnapshot> BuildFloatingObjectSnapshots(
        TextDocument document,
        DocumentViewSurfacePlan surface,
        int columnCount,
        double anchorContentYDip = 0)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(surface);

        var snapshots = new List<DocumentFloatingObjectSnapshot>();
        for (var blockIndex = 0; blockIndex < document.Blocks.Count; blockIndex++)
        {
            if (document.Blocks[blockIndex] is not Paragraph paragraph)
                continue;

            snapshots.AddRange(BuildFloatingObjectSnapshots(
                paragraph,
                blockIndex,
                anchorContentYDip,
                surface,
                columnCount));
        }

        return snapshots;
    }

    public static IReadOnlyList<DocumentFloatingObjectSnapshot> BuildFloatingObjectSnapshots(
        Paragraph paragraph,
        int blockIndex,
        double anchorContentYDip,
        DocumentViewSurfacePlan surface,
        int columnCount)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        ArgumentNullException.ThrowIfNull(surface);

        var snapshots = new List<DocumentFloatingObjectSnapshot>();
        for (var runIndex = 0; runIndex < paragraph.Runs.Count; runIndex++)
        {
            var run = paragraph.Runs[runIndex];
            if (run.Image is { IsFloating: true } image)
            {
                AddSnapshot(
                    snapshots,
                    DocumentFloatingObjectKind.Image,
                    blockIndex,
                    runIndex,
                    surface,
                    anchorContentYDip,
                    columnCount,
                    image.WidthPt,
                    image.HeightPt,
                    defaultWidthPt: 120,
                    defaultHeightPt: 80,
                    image.Wrapping,
                    image.WrapTextSide,
                    image.ZOrderIndex,
                    image.HorizontalAnchor,
                    image.HorizontalOffsetPt,
                    image.VerticalAnchor,
                    image.VerticalOffsetPt,
                    image.RotationAngle,
                    image.FlipH,
                    image.FlipV,
                    image.WrapPolygon,
                    image.WrapSpacing);
            }
            else if (run.Shape is { IsFloating: true, Placement: { } shapePlacement } shape)
            {
                AddSnapshot(
                    snapshots,
                    DocumentFloatingObjectKind.Shape,
                    blockIndex,
                    runIndex,
                    surface,
                    anchorContentYDip,
                    columnCount,
                    shape.WidthPt,
                    shape.HeightPt,
                    defaultWidthPt: 120,
                    defaultHeightPt: 80,
                    shapePlacement,
                    shape.RotationAngle,
                    shape.FlipH,
                    shape.FlipV);
            }
            else if (run.Chart is { IsFloating: true, Placement: { } chartPlacement } chart)
            {
                AddSnapshot(
                    snapshots,
                    DocumentFloatingObjectKind.Chart,
                    blockIndex,
                    runIndex,
                    surface,
                    anchorContentYDip,
                    columnCount,
                    chart.WidthPt,
                    chart.HeightPt,
                    defaultWidthPt: 360,
                    defaultHeightPt: 216,
                    chartPlacement);
            }
            else if (run.WordArt is { IsFloating: true, Placement: { } wordArtPlacement } wordArt)
            {
                AddSnapshot(
                    snapshots,
                    DocumentFloatingObjectKind.WordArt,
                    blockIndex,
                    runIndex,
                    surface,
                    anchorContentYDip,
                    columnCount,
                    EstimateWordArtWidthPt(wordArt),
                    EstimateWordArtHeightPt(wordArt),
                    defaultWidthPt: 72,
                    defaultHeightPt: 40,
                    wordArtPlacement,
                    wordArt.RotationAngle,
                    wordArt.FlipH,
                    wordArt.FlipV);
            }
            else if (run.SmartArt is { IsFloating: true, Placement: { } smartArtPlacement } smartArt)
            {
                AddSnapshot(
                    snapshots,
                    DocumentFloatingObjectKind.SmartArt,
                    blockIndex,
                    runIndex,
                    surface,
                    anchorContentYDip,
                    columnCount,
                    smartArt.WidthPt,
                    smartArt.HeightPt,
                    defaultWidthPt: 468,
                    defaultHeightPt: 216,
                    smartArtPlacement);
            }
            // FB4: a drawing group whose Placement is null -- the model documents it as always non-null,
            // but defensive callers still have to survive one -- threw a NullReferenceException out of
            // layout, taking the whole measure pass with it. It stays a selectable floating object (its
            // handles must still appear); the size/anchor COMMIT is what declines, since there is no
            // placement to carry the anchor delta onto.
            else if (run.DrawingGroup is { } group)
            {
                var groupPlacement = group.Placement ?? new FloatingPlacement();
                AddSnapshot(
                    snapshots,
                    DocumentFloatingObjectKind.Group,
                    blockIndex,
                    runIndex,
                    surface,
                    anchorContentYDip,
                    columnCount,
                    group.WidthPt,
                    group.HeightPt,
                    defaultWidthPt: 144,
                    defaultHeightPt: 72,
                    groupPlacement,
                    group.RotationAngle,
                    group.FlipH,
                    group.FlipV);
            }
        }

        return snapshots;
    }

    public static IReadOnlyList<DocumentFloatingObjectSnapshot> BuildFloatingObjectDrawOrder(
        IEnumerable<DocumentFloatingObjectSnapshot> snapshots,
        bool behindText)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        return snapshots
            .Where(snapshot => snapshot.BehindText == behindText)
            .OrderBy(snapshot => snapshot.ZOrderIndex)
            .ThenBy(snapshot => snapshot.BlockIndex)
            .ThenBy(snapshot => snapshot.RunIndex)
            .ToList();
    }

    public static DocumentFloatingObjectSnapshot? HitTestFloatingObject(
        IEnumerable<DocumentFloatingObjectSnapshot> snapshots,
        DocumentFloatPoint point)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        return snapshots
            .Where(snapshot => snapshot.Rect.Contains(
                UnTransformPoint(point, snapshot.Rect, snapshot.RotationAngle, snapshot.FlipH, snapshot.FlipV)))
            .OrderBy(snapshot => snapshot.BehindText ? 1 : 0)
            .ThenByDescending(snapshot => snapshot.ZOrderIndex)
            .ThenByDescending(snapshot => snapshot.BlockIndex)
            .ThenByDescending(snapshot => snapshot.RunIndex)
            .FirstOrDefault();
    }

    /// <summary>
    /// Maps a SCREEN/page-space <paramref name="point"/> into the LOCAL (un-rotated, un-flipped) frame
    /// of a floating object whose visible bounds are <paramref name="rect"/> rotated by
    /// <paramref name="rotationAngle"/> degrees and flipped per <paramref name="flipH"/>/<paramref name="flipV"/>,
    /// all about the rect's own centre. Mirrors the render transform applied in DrawFloatingShape
    /// (translate to centre, flip, rotate, translate back) — this is that transform's inverse, so the
    /// returned point can be tested against the plain axis-aligned <paramref name="rect"/> with
    /// <see cref="DocumentFloatRect.Contains"/>. Rotation and flip are both self-inverse (flip is its own
    /// inverse; rotating by -angle undoes +angle), so the inverse is applied in reverse order: undo the
    /// rotation first, then undo the flip.
    /// </summary>
    public static DocumentFloatPoint UnTransformPoint(
        DocumentFloatPoint point,
        DocumentFloatRect rect,
        double rotationAngle,
        bool flipH,
        bool flipV)
    {
        if (rotationAngle == 0 && !flipH && !flipV)
            return point;

        var cx = rect.CenterXDip;
        var cy = rect.CenterYDip;
        var x = point.XDip - cx;
        var y = point.YDip - cy;

        if (rotationAngle != 0)
        {
            // Undo the render's +rotationAngle by rotating the point by -rotationAngle.
            var rad = -rotationAngle * Math.PI / 180.0;
            var cos = Math.Cos(rad);
            var sin = Math.Sin(rad);
            (x, y) = (x * cos - y * sin, x * sin + y * cos);
        }

        // Undo the render's flip(s) — flip is applied before rotation when drawing, so it is undone
        // after un-rotating here (reverse order of the forward transform).
        if (flipH) x = -x;
        if (flipV) y = -y;

        return new DocumentFloatPoint(x + cx, y + cy);
    }

    public static IReadOnlyList<DocumentFloatingWrapExclusionZone> BuildFloatingWrapExclusionZones(
        IEnumerable<DocumentFloatingObjectSnapshot> snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        return snapshots
            .Select(snapshot => BuildSnapshotWrapZone(snapshot))
            .OfType<DocumentFloatingWrapExclusionZone>()
            .ToList();
    }

    private static DocumentFloatingWrapExclusionZone? BuildSnapshotWrapZone(DocumentFloatingObjectSnapshot snapshot)
    {
        var zone = BuildWrapExclusionZone(snapshot.Rect, snapshot.Wrapping, snapshot.WrapTextSide);
        if (zone is null)
            return null;

        var spacing = snapshot.Wrapping is ImageWrapping.Tight or ImageWrapping.Through ? snapshot.WrapSpacing : null;
        zone = zone with { BlockIndex = snapshot.BlockIndex, RunIndex = snapshot.RunIndex, WrapSpacing = spacing,
            Rect = ExpandWrapRect(zone.Rect, spacing) };
        if (snapshot.Wrapping is not (ImageWrapping.Tight or ImageWrapping.Through) || snapshot.WrapPolygon is not { Points.Count: >= 3 } polygon
            || snapshot.Rect.WidthDip <= 0 || snapshot.Rect.HeightDip <= 0
            || !double.IsFinite(snapshot.RotationAngle))
            return zone;

        var rect = snapshot.Rect;
        var cx = rect.LeftDip + rect.WidthDip / 2;
        var cy = rect.TopDip + rect.HeightDip / 2;
        var radians = snapshot.RotationAngle * Math.PI / 180;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var points = polygon.Points.Select(point =>
        {
            var x = (point.X / 21600.0 - 0.5) * rect.WidthDip * (snapshot.FlipH ? -1 : 1);
            var y = (point.Y / 21600.0 - 0.5) * rect.HeightDip * (snapshot.FlipV ? -1 : 1);
            return new DocumentFloatPoint(cx + x * cos - y * sin, cy + x * sin + y * cos);
        }).ToArray();
        if (points.Any(point => !double.IsFinite(point.XDip) || !double.IsFinite(point.YDip)))
            return zone;

        var left = points.Min(point => point.XDip);
        var top = points.Min(point => point.YDip);
        var right = points.Max(point => point.XDip);
        var bottom = points.Max(point => point.YDip);
        if (right <= left || bottom <= top)
            return zone;
        return zone with { Rect = ExpandWrapRect(new DocumentFloatRect(left, top, right - left, bottom - top), spacing),
            Polygon = points };
    }

    private static double WrapDistanceDip(uint emu) => emu / 9525.0;

    private static DocumentFloatRect ExpandWrapRect(DocumentFloatRect rect, FloatingWrapSpacing? spacing)
    {
        if (spacing is null)
            return rect;
        var left = WrapDistanceDip(spacing.Left);
        var top = WrapDistanceDip(spacing.Top);
        return new DocumentFloatRect(rect.LeftDip - left, rect.TopDip - top,
            rect.WidthDip + left + WrapDistanceDip(spacing.Right),
            rect.HeightDip + top + WrapDistanceDip(spacing.Bottom));
    }

    // Tight wrapping uses the outer envelope of the contour over the entire line band.
    private static DocumentFloatRect? WrapRectForLine(DocumentFloatingWrapExclusionZone zone, double top, double bottom)
    {
        var rect = zone.Rect;
        if (rect.BottomDip <= top || rect.TopDip >= bottom)
            return null;
        if (zone.Polygon is not { Count: >= 3 } points)
            return rect;

        var lineTop = top;
        var lineBottom = bottom;
        if (zone.WrapSpacing is { } spacing)
        {
            top -= WrapDistanceDip(spacing.Bottom);
            bottom += WrapDistanceDip(spacing.Top);
        }
        var left = double.PositiveInfinity;
        var right = double.NegativeInfinity;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            var dy = b.YDip - a.YDip;
            if (Math.Abs(dy) < 1e-9)
            {
                if (a.YDip >= top && a.YDip <= bottom)
                {
                    left = Math.Min(left, Math.Min(a.XDip, b.XDip));
                    right = Math.Max(right, Math.Max(a.XDip, b.XDip));
                }
                continue;
            }

            var t0 = Math.Max(0, Math.Min((top - a.YDip) / dy, (bottom - a.YDip) / dy));
            var t1 = Math.Min(1, Math.Max((top - a.YDip) / dy, (bottom - a.YDip) / dy));
            if (t0 > t1)
                continue;
            var x0 = a.XDip + t0 * (b.XDip - a.XDip);
            var x1 = a.XDip + t1 * (b.XDip - a.XDip);
            left = Math.Min(left, Math.Min(x0, x1));
            right = Math.Max(right, Math.Max(x0, x1));
        }

        return right >= left ? new DocumentFloatRect(left - WrapDistanceDip(zone.WrapSpacing?.Left ?? 0), lineTop,
            right - left + WrapDistanceDip(zone.WrapSpacing?.Left ?? 0) + WrapDistanceDip(zone.WrapSpacing?.Right ?? 0),
            lineBottom - lineTop) : null;
    }

    public static IReadOnlyList<DocumentFloatingGroupChildSnapshot> BuildFloatingGroupChildSnapshots(
        DrawingGroup group,
        DocumentFloatRect groupRect)
    {
        ArgumentNullException.ThrowIfNull(group);

        var children = new List<DocumentFloatingGroupChildSnapshot>();
        for (var childIndex = 0; childIndex < group.Children.Count; childIndex++)
        {
            if (!TryGetFloatingKind(group.Children[childIndex], out var kind))
                continue;

            var (offsetXPt, offsetYPt) = childIndex < group.ChildOffsets.Count
                ? group.ChildOffsets[childIndex]
                : (0.0, 0.0);
            var widthDip = PageLayout.PointsToDip(group.ChildWidthPt(childIndex));
            var heightDip = PageLayout.PointsToDip(group.ChildHeightPt(childIndex));
            children.Add(new DocumentFloatingGroupChildSnapshot(
                kind,
                childIndex,
                new DocumentFloatRect(
                    groupRect.XDip + PageLayout.PointsToDip(offsetXPt),
                    groupRect.YDip + PageLayout.PointsToDip(offsetYPt),
                    widthDip,
                    heightDip)));
        }

        return children;
    }

    public static DocumentViewSurfacePlan BuildFloatingOverlaySurfacePlan(
        PageSettings page,
        bool printLayout,
        double plainInsetDip)
    {
        ArgumentNullException.ThrowIfNull(page);

        var metrics = BuildPageMetrics(page);
        if (printLayout)
        {
            return new DocumentViewSurfacePlan(
                DocumentViewLayoutKind.PrintLayout,
                metrics.PageWidthDip,
                metrics.PageHeightDip,
                metrics.MarginLeftDip,
                metrics.MarginTopDip,
                metrics.MarginRightDip,
                metrics.MarginBottomDip,
                PageLeftDip: 0,
                ContentLeftDip: metrics.MarginLeftDip,
                metrics.ContentWidthDip,
                metrics.ContentHeightDip,
                DeskPaddingDip: 0,
                PageGapDip: 0);
        }

        var inset = Math.Max(0, plainInsetDip);
        return new DocumentViewSurfacePlan(
            DocumentViewLayoutKind.WebLayout,
            metrics.PageWidthDip,
            double.MaxValue / 2,
            MarginLeftDip: inset,
            MarginTopDip: inset,
            MarginRightDip: inset,
            MarginBottomDip: inset,
            PageLeftDip: 0,
            ContentLeftDip: inset,
            metrics.ContentWidthDip,
            double.MaxValue / 2,
            DeskPaddingDip: 0,
            PageGapDip: 0);
    }

    public static DocumentFloatingWrapExclusionZone? BuildWrapExclusionZone(
        DocumentFloatRect pageSpaceRect,
        ImageWrapping wrapping,
        FloatingWrapTextSide wrapTextSide = FloatingWrapTextSide.BothSides)
    {
        return wrapping is ImageWrapping.Square or ImageWrapping.Tight or ImageWrapping.Through or ImageWrapping.TopAndBottom
            ? new DocumentFloatingWrapExclusionZone(pageSpaceRect, wrapping, wrapTextSide)
            : null;
    }

    public static DocumentFloatingWrapReservationPlan? BuildFloatingWrapReservation(
        Run run,
        double? topAndBottomReservationWidthDip = null)
    {
        ArgumentNullException.ThrowIfNull(run);

        if (run.Image is { IsFloating: true } image)
            return BuildFloatingWrapReservation(
                DocumentFloatingObjectKind.Image,
                image.WidthPt,
                image.HeightPt,
                defaultWidthPt: 120,
                defaultHeightPt: 80,
                image.Wrapping,
                topAndBottomReservationWidthDip);

        if (run.Shape is { IsFloating: true, Placement: { } shapePlacement } shape)
            return BuildFloatingWrapReservation(
                DocumentFloatingObjectKind.Shape,
                shape.WidthPt,
                shape.HeightPt,
                defaultWidthPt: 120,
                defaultHeightPt: 80,
                shapePlacement.Wrapping,
                topAndBottomReservationWidthDip);

        if (run.Chart is { IsFloating: true, Placement: { } chartPlacement } chart)
            return BuildFloatingWrapReservation(
                DocumentFloatingObjectKind.Chart,
                chart.WidthPt,
                chart.HeightPt,
                defaultWidthPt: 360,
                defaultHeightPt: 216,
                chartPlacement.Wrapping,
                topAndBottomReservationWidthDip);

        if (run.WordArt is { IsFloating: true, Placement: { } wordArtPlacement } wordArt)
            return BuildFloatingWrapReservation(
                DocumentFloatingObjectKind.WordArt,
                EstimateWordArtWidthPt(wordArt),
                EstimateWordArtHeightPt(wordArt),
                defaultWidthPt: 72,
                defaultHeightPt: 40,
                wordArtPlacement.Wrapping,
                topAndBottomReservationWidthDip);

        if (run.SmartArt is { IsFloating: true, Placement: { } smartArtPlacement } smartArt)
            return BuildFloatingWrapReservation(
                DocumentFloatingObjectKind.SmartArt,
                smartArt.WidthPt,
                smartArt.HeightPt,
                defaultWidthPt: 468,
                defaultHeightPt: 216,
                smartArtPlacement.Wrapping,
                topAndBottomReservationWidthDip);

        if (run.DrawingGroup is { } group)
            return BuildFloatingWrapReservation(
                DocumentFloatingObjectKind.Group,
                group.WidthPt,
                group.HeightPt,
                defaultWidthPt: 144,
                defaultHeightPt: 72,
                group.Placement.Wrapping,
                topAndBottomReservationWidthDip);

        return null;
    }

    /// <summary>
    /// Resolves the wrap exclusion of a paragraph-anchored, column/margin-relative floating object that
    /// wraps text (square, tight or top-and-bottom) in a single-column section. Returns null for every
    /// other placement (page/margin-relative vertical frames, page-relative horizontal frames, negative
    /// offsets, multi-column pages, wrapNone objects), which keep their existing reservation.
    /// </summary>
    public static DocumentParagraphAnchoredWrapPlan? BuildParagraphAnchoredWrapPlan(Run run, PageSettings page)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(page);

        if (page.ColumnCount > 1)
            return null;

        DocumentFloatingObjectKind kind;
        double widthPt, heightPt;
        FloatingPlacement? placement = null;
        switch (run)
        {
            case { Image: { IsFloating: true } image }:
                (kind, widthPt, heightPt) = (DocumentFloatingObjectKind.Image, image.WidthPt, image.HeightPt);
                break;
            case { Shape: { IsFloating: true, Placement: { } shapePlacement } shape }:
                (kind, widthPt, heightPt, placement) =
                    (DocumentFloatingObjectKind.Shape, shape.WidthPt, shape.HeightPt, shapePlacement);
                break;
            case { Chart: { IsFloating: true, Placement: { } chartPlacement } chart }:
                (kind, widthPt, heightPt, placement) =
                    (DocumentFloatingObjectKind.Chart, chart.WidthPt, chart.HeightPt, chartPlacement);
                break;
            case { WordArt: { IsFloating: true, Placement: { } wordArtPlacement } wordArt }:
                (kind, widthPt, heightPt, placement) = (DocumentFloatingObjectKind.WordArt,
                    EstimateWordArtWidthPt(wordArt), EstimateWordArtHeightPt(wordArt), wordArtPlacement);
                break;
            case { SmartArt: { IsFloating: true, Placement: { } smartArtPlacement } smartArt }:
                (kind, widthPt, heightPt, placement) =
                    (DocumentFloatingObjectKind.SmartArt, smartArt.WidthPt, smartArt.HeightPt, smartArtPlacement);
                break;
            case { DrawingGroup: { Placement: { } groupPlacement } group }:
                (kind, widthPt, heightPt, placement) =
                    (DocumentFloatingObjectKind.Group, group.WidthPt, group.HeightPt, groupPlacement);
                break;
            default:
                return null;
        }

        var floatingImage = run.Image;
        var wrapping = placement?.Wrapping ?? floatingImage!.Wrapping;
        var side = placement?.WrapTextSide ?? floatingImage!.WrapTextSide;
        var horizontalAnchor = placement?.HorizontalAnchor ?? floatingImage!.HorizontalAnchor;
        var horizontalOffsetPt = placement?.HorizontalOffsetPt ?? floatingImage!.HorizontalOffsetPt;
        var verticalAnchor = placement?.VerticalAnchor ?? floatingImage!.VerticalAnchor;
        var verticalOffsetPt = placement?.VerticalOffsetPt ?? floatingImage!.VerticalOffsetPt;

        if (wrapping is not (ImageWrapping.Square or ImageWrapping.Tight or ImageWrapping.Through or ImageWrapping.TopAndBottom)
            || verticalAnchor != VerticalAnchor.Paragraph
            || horizontalAnchor is not (HorizontalAnchor.Margin or HorizontalAnchor.Column)
            || widthPt <= 0
            || heightPt <= 0
            || verticalOffsetPt < 0
            || double.IsNaN(horizontalOffsetPt)
            || double.IsNaN(verticalOffsetPt))
        {
            return null;
        }

        var columnWidthDip = BuildFloatingWrapReservationTextWidthDip(page);
        var heightDip = PageLayout.PointsToDip(heightPt);
        var paragraphOffsetDip = PageLayout.PointsToDip(verticalOffsetPt);
        var horizontalDip = PageLayout.PointsToDip(horizontalOffsetPt);
        IReadOnlyList<DocumentParagraphWrapRect>? bands = null;
        if (wrapping is ImageWrapping.Tight or ImageWrapping.Through)
        {
            var polygon = placement?.WrapPolygon ?? floatingImage?.WrapPolygon;
            var spacing = placement?.WrapSpacing ?? floatingImage?.WrapSpacing;
            var (rotation, flipH, flipV) = run switch
            {
                { Image: { } image } => (image.RotationAngle, image.FlipH, image.FlipV),
                { Shape: { } shape } => (shape.RotationAngle, shape.FlipH, shape.FlipV),
                { WordArt: { } art } => (art.RotationAngle, art.FlipH, art.FlipV),
                _ => (0d, false, false)
            };
            // WPF's native Figure reserves a rectangle. Use the transformed contour envelope,
            // including authored distances, rather than the untransformed picture bounds.
            var snapshot = new DocumentFloatingObjectSnapshot(kind, -1, -1,
                new DocumentFloatRect(0, 0, PageLayout.PointsToDip(widthPt), heightDip),
                false, 0, wrapping, rotation, flipH, flipV, side, polygon, spacing);
            if (BuildSnapshotWrapZone(snapshot) is { } zone)
            {
                bands = BuildParagraphContourBands(zone, horizontalDip, paragraphOffsetDip, columnWidthDip);
                horizontalDip += zone.Rect.LeftDip;
                paragraphOffsetDip += zone.Rect.TopDip;
                heightDip = zone.Rect.HeightDip;
                widthPt = zone.Rect.WidthDip * 72 / 96;
            }
        }
        // An object that overhangs the column's right edge keeps its left edge (that is where text
        // wraps); only the part inside the column can exclude text, so the band is trimmed there.
        var columnOffsetDip = Math.Clamp(
            horizontalDip,
            0,
            Math.Max(0, columnWidthDip - 1));
        var widthDip = Math.Max(1, Math.Min(PageLayout.PointsToDip(widthPt), columnWidthDip - columnOffsetDip));
        return new DocumentParagraphAnchoredWrapPlan(
            kind,
            widthDip,
            heightDip,
            columnOffsetDip,
            paragraphOffsetDip,
            wrapping,
            side,
            bands);
    }

    // Native WPF Figures can only exclude rectangles. Slice a simple contour into bounded,
    // conservative bands using the same full-band projection as the line-layout planner.
    // A through-opening needs multiple horizontal exclusions at the same Y, which WPF Figures
    // cannot represent without displacing each other; retain the envelope in that case.
    private static IReadOnlyList<DocumentParagraphWrapRect>? BuildParagraphContourBands(
        DocumentFloatingWrapExclusionZone zone, double xOffset, double yOffset, double columnWidth)
    {
        if (zone.Polygon is not { Count: >= 3 and <= 128 } rawPolygon)
            return null;
        var polygon = rawPolygon.Where((point, index) => index == 0 || point != rawPolygon[index - 1]).ToList();
        if (polygon.Count > 1 && polygon[0] == polygon[^1])
            polygon.RemoveAt(polygon.Count - 1);
        if (polygon.Count < 3 || !IsSimpleContour(polygon))
            return null;

        var rect = zone.Rect;
        if (!double.IsFinite(rect.HeightDip) || rect.HeightDip < 1 || !double.IsFinite(columnWidth) || columnWidth <= 0)
            return null;

        var count = (int)Math.Clamp(Math.Ceiling(rect.HeightDip / 12), 1, 64);
        var edges = Enumerable.Range(0, count + 1)
            .Select(i => rect.TopDip + rect.HeightDip * i / count)
            .Concat(polygon.SelectMany(p => new[]
            {
                p.YDip - WrapDistanceDip(zone.WrapSpacing?.Top ?? 0),
                p.YDip + WrapDistanceDip(zone.WrapSpacing?.Bottom ?? 0),
            }).Where(y => y > rect.TopDip && y < rect.BottomDip))
            .Distinct().OrderBy(y => y).ToArray();
        if (edges.Length > 130)
            return null;
        // WPF cannot represent sub-DIP Figure heights. Keep the larger adjacent slab instead.
        var safeEdges = new List<double> { edges[0] };
        foreach (var edge in edges.Skip(1).SkipLast(1))
            if (edge - safeEdges[^1] >= 1 && edges[^1] - edge >= 1)
                safeEdges.Add(edge);
        safeEdges.Add(edges[^1]);

        var result = new List<DocumentParagraphWrapRect>();
        for (var i = 0; i + 1 < safeEdges.Count; i++)
        {
            var top = safeEdges[i];
            var bottom = safeEdges[i + 1];
            if (bottom - top < 0.01 || WrapRectForLine(zone, top, bottom) is not { } extent)
                continue;

            if (zone.Wrapping == ImageWrapping.Through)
            {
                var leftPadding = WrapDistanceDip(zone.WrapSpacing?.Left ?? 0);
                var rightPadding = WrapDistanceDip(zone.WrapSpacing?.Right ?? 0);
                var intervals = ProjectPolygonBand(polygon,
                        top - WrapDistanceDip(zone.WrapSpacing?.Bottom ?? 0),
                        bottom + WrapDistanceDip(zone.WrapSpacing?.Top ?? 0))
                    .OrderBy(interval => interval.Left).ToList();
                var right = double.NegativeInfinity;
                foreach (var interval in intervals)
                {
                    if (double.IsFinite(right) && interval.Left - leftPadding > right + 0.01)
                        return null;
                    right = Math.Max(right, interval.Right + rightPadding);
                }
            }

            var left = Math.Clamp(xOffset + extent.LeftDip, 0, columnWidth);
            var rightEdge = Math.Clamp(xOffset + extent.RightDip, 0, columnWidth);
            if (rightEdge - left < 1)
                continue;
            var band = new DocumentParagraphWrapRect(left, rightEdge - left, yOffset + top, bottom - top,
                false, zone.WrapTextSide);
            if (result.Count > 0 && result[^1] is var previous
                && Math.Abs(previous.BottomDip - band.TopDip) < 0.01
                && Math.Abs(previous.LeftDip - band.LeftDip) < 0.01
                && Math.Abs(previous.WidthDip - band.WidthDip) < 0.01)
                result[^1] = previous with { HeightDip = band.BottomDip - previous.TopDip };
            else
                result.Add(band);
        }
        return result.Count > 1 ? result : null;
    }

    private static bool IsSimpleContour(IReadOnlyList<DocumentFloatPoint> points)
    {
        static double Cross(DocumentFloatPoint a, DocumentFloatPoint b, DocumentFloatPoint c) =>
            (b.XDip - a.XDip) * (c.YDip - a.YDip) - (b.YDip - a.YDip) * (c.XDip - a.XDip);
        static bool Overlaps(double a, double b, double c, double d) =>
            Math.Max(Math.Min(a, b), Math.Min(c, d)) <= Math.Min(Math.Max(a, b), Math.Max(c, d)) + 1e-8;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            for (var j = i + 2; j < points.Count; j++)
            {
                if ((j + 1) % points.Count == i)
                    continue;
                var c = points[j];
                var d = points[(j + 1) % points.Count];
                if (Overlaps(a.XDip, b.XDip, c.XDip, d.XDip) && Overlaps(a.YDip, b.YDip, c.YDip, d.YDip)
                    && Cross(a, b, c) * Cross(a, b, d) <= 0 && Cross(c, d, a) * Cross(c, d, b) <= 0)
                    return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Word lets the wrap exclusions of objects anchored in one paragraph overlap vertically (a square
    /// object beside — or inside the band of — a top-and-bottom one), and text wraps around their union
    /// line by line. A host whose exclusions may not share a vertical band (WPF's page layout pushes a
    /// figure below every figure placed before it whose band it overlaps, even side by side) needs the
    /// exclusions re-cut into vertically disjoint bands: each elementary band between two exclusion edges
    /// spans the union of the rects covering it, blocks the whole line when any of them does, and keeps a
    /// one-sided wrap only when every covering rect agrees. Returns null when no two rects overlap
    /// vertically, so the original exclusions stay untouched. A rect that is entirely covered by
    /// earlier rects owns no band.
    /// </summary>
    public static IReadOnlyList<DocumentParagraphWrapBand>? BuildVerticallyDisjointParagraphWrapBands(
        IReadOnlyList<DocumentParagraphWrapRect> rects)
    {
        ArgumentNullException.ThrowIfNull(rects);
        const double epsilon = 0.01;

        var overlaps = false;
        for (var i = 0; i < rects.Count && !overlaps; i++)
        {
            for (var j = i + 1; j < rects.Count; j++)
            {
                if (rects[i].TopDip < rects[j].BottomDip - epsilon && rects[j].TopDip < rects[i].BottomDip - epsilon)
                {
                    overlaps = true;
                    break;
                }
            }
        }

        if (!overlaps)
            return null;

        var edges = rects
            .SelectMany(rect => new[] { rect.TopDip, rect.BottomDip })
            .OrderBy(edge => edge)
            .ToList();
        var distinctEdges = new List<double>();
        foreach (var edge in edges)
        {
            if (distinctEdges.Count == 0 || edge - distinctEdges[^1] > epsilon)
                distinctEdges.Add(edge);
        }

        var bands = new List<DocumentParagraphWrapBand>();
        for (var k = 0; k + 1 < distinctEdges.Count; k++)
        {
            var top = distinctEdges[k];
            var bottom = distinctEdges[k + 1];
            var covering = Enumerable.Range(0, rects.Count)
                .Where(index => rects[index].TopDip <= top + epsilon && rects[index].BottomDip >= bottom - epsilon)
                .ToList();
            if (covering.Count == 0)
                continue;

            var left = covering.Min(index => rects[index].LeftDip);
            var right = covering.Max(index => rects[index].LeftDip + rects[index].WidthDip);
            var blocksWholeLine = covering.Any(index => rects[index].BlocksWholeLine);
            var firstSide = rects[covering[0]].WrapTextSide;
            var side = covering.All(index => rects[index].WrapTextSide == firstSide)
                ? firstSide
                : FloatingWrapTextSide.BothSides;
            var owner = covering[0];

            if (bands.Count > 0
                && bands[^1] is { OwnerIndex: var lastOwner, Rect: var last }
                && lastOwner == owner
                && Math.Abs(last.BottomDip - top) <= epsilon
                && Math.Abs(last.LeftDip - left) <= epsilon
                && Math.Abs(last.LeftDip + last.WidthDip - right) <= epsilon
                && last.BlocksWholeLine == blocksWholeLine
                && last.WrapTextSide == side)
            {
                bands[^1] = bands[^1] with { Rect = last with { HeightDip = bottom - last.TopDip } };
                continue;
            }

            bands.Add(new DocumentParagraphWrapBand(
                owner,
                new DocumentParagraphWrapRect(left, right - left, top, bottom - top, blocksWholeLine, side)));
        }

        return bands;
    }

    public static double BuildFloatingWrapReservationTextWidthDip(PageSettings page)
    {
        ArgumentNullException.ThrowIfNull(page);

        var metrics = BuildPageMetrics(page);
        if (page.ColumnCount <= 1)
            return metrics.ContentWidthDip;

        return BuildColumnPlan(page, metrics.ContentWidthDip, usePageColumns: true).WidthDip;
    }

    private static DocumentFloatingWrapReservationPlan? BuildFloatingWrapReservation(
        DocumentFloatingObjectKind kind,
        double widthPt,
        double heightPt,
        double defaultWidthPt,
        double defaultHeightPt,
        ImageWrapping wrapping,
        double? topAndBottomReservationWidthDip)
    {
        if (wrapping is not (ImageWrapping.Square or ImageWrapping.Tight or ImageWrapping.Through or ImageWrapping.TopAndBottom))
            return null;

        var resolvedWidthPt = widthPt > 0 ? widthPt : defaultWidthPt;
        var resolvedHeightPt = heightPt > 0 ? heightPt : defaultHeightPt;
        var widthDip = wrapping == ImageWrapping.TopAndBottom && topAndBottomReservationWidthDip is > 0
            ? topAndBottomReservationWidthDip.Value
            : PageLayout.PointsToDip(resolvedWidthPt);

        // WPF represents the wrap reservation as a transparent Floater. Raster images using square
        // or tight wrapping need their authored height in that floater so WPF has a vertical band
        // around which paragraph lines can flow; a zero-height placeholder lets the overlay image
        // paint over text. Complex drawing objects retain the established overlay-only behavior until
        // their own flow geometry is baselined. Top-and-bottom always reserves its authored height.
        var reservationHeightDip = wrapping == ImageWrapping.TopAndBottom || kind == DocumentFloatingObjectKind.Image
            ? PageLayout.PointsToDip(resolvedHeightPt)
            : 0;

        return new DocumentFloatingWrapReservationPlan(
            kind,
            Math.Max(1, widthDip),
            reservationHeightDip,
            wrapping);
    }

    public static DocumentFloatingLineExclusionPlan BuildSquareTightWrapExclusion(
        IEnumerable<DocumentFloatingWrapExclusionZone> zones,
        double lineTopDip,
        double lineHeightDip,
        double columnLeftDip,
        double columnWidthDip,
        double wrapGapDip = DefaultWrapGapDip,
        double minimumLineWidthDip = DefaultMinimumLineWidthDip)
    {
        ArgumentNullException.ThrowIfNull(zones);

        var lineBottomDip = lineTopDip + lineHeightDip;
        var columnRightDip = columnLeftDip + columnWidthDip;
        var maxLeftDeltaDip = 0.0;
        var maxRightShrinkDip = 0.0;

        foreach (var zone in zones)
        {
            if (zone.Wrapping == ImageWrapping.TopAndBottom)
                continue;

            if (WrapRectForLine(zone, lineTopDip, lineBottomDip) is not { } rect)
                continue;

            if (rect.RightDip <= columnLeftDip || rect.LeftDip >= columnRightDip)
                continue;
            var gap = zone.WrapSpacing is null ? wrapGapDip : 0;

            var freeLeftDip = rect.LeftDip - columnLeftDip;
            var freeRightDip = columnRightDip - rect.RightDip;
            if (freeLeftDip < minimumLineWidthDip && freeRightDip < minimumLineWidthDip)
                continue;

            if (zone.WrapTextSide == FloatingWrapTextSide.Left)
            {
                var shrinkToDip = Math.Max(
                    columnLeftDip + minimumLineWidthDip,
                    rect.LeftDip - gap);
                maxRightShrinkDip = Math.Max(maxRightShrinkDip, columnRightDip - shrinkToDip);
            }
            else if (zone.WrapTextSide == FloatingWrapTextSide.Right)
            {
                var pushToDip = Math.Min(
                    columnRightDip - minimumLineWidthDip,
                    rect.RightDip + gap);
                maxLeftDeltaDip = Math.Max(maxLeftDeltaDip, pushToDip - columnLeftDip);
            }
            else if (freeLeftDip >= freeRightDip)
            {
                var shrinkToDip = columnRightDip - Math.Max(
                    rect.LeftDip - gap,
                    columnLeftDip + minimumLineWidthDip);
                maxRightShrinkDip = Math.Max(maxRightShrinkDip, shrinkToDip);
            }
            else
            {
                var pushToDip = Math.Min(
                    rect.RightDip + gap,
                    columnRightDip - minimumLineWidthDip) - columnLeftDip;
                maxLeftDeltaDip = Math.Max(maxLeftDeltaDip, pushToDip);
            }
        }

        var totalShrinkDip = maxLeftDeltaDip + maxRightShrinkDip;
        var maxShrinkDip = Math.Max(0, columnWidthDip - minimumLineWidthDip);
        if (totalShrinkDip > maxShrinkDip && totalShrinkDip > 0)
        {
            var scale = maxShrinkDip / totalShrinkDip;
            maxLeftDeltaDip *= scale;
            maxRightShrinkDip *= scale;
        }

        return new DocumentFloatingLineExclusionPlan(maxLeftDeltaDip, maxRightShrinkDip);
    }

    public static DocumentFloatingSplitLinePlan? BuildBothSidesSplitLinePlan(
        IEnumerable<DocumentFloatingWrapExclusionZone> zones,
        double lineTopDip,
        double lineHeightDip,
        double columnLeftDip,
        double baseTextWidthDip,
        double wrapGapDip = DefaultWrapGapDip,
        double minimumLineWidthDip = DefaultMinimumLineWidthDip)
    {
        ArgumentNullException.ThrowIfNull(zones);

        var columnRightDip = columnLeftDip + Math.Max(0, baseTextWidthDip);
        var lineBottomDip = lineTopDip + Math.Max(1, lineHeightDip);
        var active = zones
            .Select(zone => (Zone: zone, Rect: WrapRectForLine(zone, lineTopDip, lineBottomDip)))
            .Where(zone =>
                zone.Zone.Wrapping is ImageWrapping.Square or ImageWrapping.Tight or ImageWrapping.Through
                && zone.Rect is { } rect
                && rect.RightDip > columnLeftDip
                && rect.LeftDip < columnRightDip)
            .ToList();

        // Multiple contemporaneous exclusions need a full interval solver. Keep the established
        // one-fragment behavior until that can be represented without dropping text.
        if (active.Count != 1 || active[0].Zone.WrapTextSide != FloatingWrapTextSide.BothSides)
            return null;

        var rect = active[0].Rect!;
        var gap = active[0].Zone.WrapSpacing is null ? wrapGapDip : 0;
        var firstRightDip = Math.Clamp(rect.LeftDip - gap, columnLeftDip, columnRightDip);
        var secondLeftDip = Math.Clamp(rect.RightDip + gap, columnLeftDip, columnRightDip);
        var firstWidthDip = firstRightDip - columnLeftDip;
        var secondWidthDip = columnRightDip - secondLeftDip;
        if (firstWidthDip < minimumLineWidthDip || secondWidthDip < minimumLineWidthDip)
            return null;

        return new DocumentFloatingSplitLinePlan(
            firstWidthDip,
            secondLeftDip - columnLeftDip,
            secondWidthDip);
    }

    public static DocumentFloatingTextWrapLinePlan BuildFloatingTextWrapLinePlan(
        IEnumerable<DocumentFloatingWrapExclusionZone> zones,
        DocumentViewSurfacePlan surface,
        double currentContentYDip,
        double lineContentYDip,
        double lineHeightDip,
        double contentLeftDip,
        int columnCount,
        double columnWidthDip,
        double columnGapDip,
        double baseTextWidthDip,
        double wrapGapDip = DefaultWrapGapDip,
        double minimumLineWidthDip = DefaultMinimumLineWidthDip,
        DocumentColumnLayoutPlan? columnPlan = null,
        Func<double, int>? columnAtContentY = null)
    {
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(surface);

        var zoneList = zones as IReadOnlyList<DocumentFloatingWrapExclusionZone>
            ?? zones.ToList();
        var safeColumnCount = Math.Max(1, columnCount);
        var safeColumnWidthDip = Math.Max(0, columnWidthDip);
        var safeColumnGapDip = Math.Max(0, columnGapDip);
        var safeLineHeightDip = Math.Max(1, lineHeightDip);
        var minimumWidthDip = Math.Max(1, minimumLineWidthDip);
        var safeBaseTextWidthDip = double.IsFinite(baseTextWidthDip)
            ? Math.Max(minimumWidthDip, baseTextWidthDip)
            : minimumWidthDip;
        var requestedContentYDip = double.IsFinite(lineContentYDip)
            ? Math.Max(0, lineContentYDip)
            : 0;
        var plannedContentYDip = requestedContentYDip;
        var mutableCurrentContentYDip = double.IsFinite(currentContentYDip)
            ? Math.Max(0, currentContentYDip)
            : requestedContentYDip;
        double? appliedTopAndBottomBottomDip = null;

        for (var guard = 0; guard < 200; guard++)
        {
            var pageSpaceYDip = surface.ContentYToPageSpaceY(plannedContentYDip, safeColumnCount);
            var exclusionBottomDip = BuildTopAndBottomWrapExclusionBottom(
                zoneList,
                pageSpaceYDip,
                safeLineHeightDip,
                contentLeftDip,
                safeColumnCount,
                safeColumnWidthDip,
                safeColumnGapDip,
                minimumWidthDip,
                columnPlan);
            if (exclusionBottomDip is null)
                break;

            var targetContentYDip = BuildContentYAfterTopAndBottomWrapExclusion(
                surface,
                mutableCurrentContentYDip,
                plannedContentYDip,
                exclusionBottomDip.Value,
                safeColumnCount);
            if (!double.IsFinite(targetContentYDip) || targetContentYDip <= mutableCurrentContentYDip)
                break;

            appliedTopAndBottomBottomDip = exclusionBottomDip.Value;
            mutableCurrentContentYDip = targetContentYDip;
            plannedContentYDip = targetContentYDip;
        }

        var safeTextAreaHeightDip = Math.Max(1, surface.TextAreaHeightDip);
        var slot = Math.Max(0, (int)(plannedContentYDip / safeTextAreaHeightDip));
        var columnIndex = columnAtContentY?.Invoke(plannedContentYDip)
            ?? (safeColumnCount > 1 ? slot % safeColumnCount : 0);
        var columnLeftDip = columnPlan?.LeftDip(contentLeftDip, columnIndex)
            ?? contentLeftDip + columnIndex * (safeColumnWidthDip + safeColumnGapDip);
        if (columnPlan is not null)
            safeColumnWidthDip = columnPlan.WidthAt(columnIndex);
        var plannedPageSpaceYDip = surface.ContentYToPageSpaceY(plannedContentYDip, safeColumnCount);
        var lateral = BuildSquareTightWrapExclusion(
            zoneList,
            plannedPageSpaceYDip,
            safeLineHeightDip,
            columnLeftDip,
            safeColumnWidthDip,
            wrapGapDip,
            minimumWidthDip);
        var effectiveTextWidthDip = Math.Max(
            minimumWidthDip,
            safeBaseTextWidthDip - lateral.LeftDeltaDip - lateral.RightShrinkDip);
        var splitLine = BuildBothSidesSplitLinePlan(
            zoneList,
            plannedPageSpaceYDip,
            safeLineHeightDip,
            columnLeftDip,
            safeBaseTextWidthDip,
            wrapGapDip,
            minimumWidthDip);

        var fragments = BuildThroughTextFragments(zoneList, plannedPageSpaceYDip, safeLineHeightDip,
            columnLeftDip, safeBaseTextWidthDip, wrapGapDip, minimumWidthDip);
        return new DocumentFloatingTextWrapLinePlan(
            requestedContentYDip,
            plannedContentYDip,
            plannedPageSpaceYDip,
            columnIndex,
            columnLeftDip,
            safeColumnWidthDip,
            safeBaseTextWidthDip,
            lateral.LeftDeltaDip,
            lateral.RightShrinkDip,
            effectiveTextWidthDip,
            appliedTopAndBottomBottomDip,
            splitLine) { TextFragments = fragments };
    }

    // Through wrapping permits text in concave openings. Project each horizontal slab of the
    // polygon over the full line height, then subtract the occupied intervals from the column.
    public static IReadOnlyList<DocumentFloatRect>? BuildThroughTextFragments(
        IReadOnlyList<DocumentFloatingWrapExclusionZone> zones, double top, double height,
        double columnLeft, double columnWidth, double gap, double minimumWidth)
    {
        var bottom = top + Math.Max(1, height);
        if (!zones.Any(z => z.Wrapping == ImageWrapping.Through
            && z.Rect.BottomDip > top && z.Rect.TopDip < bottom))
            return null;

        var columnRight = columnLeft + Math.Max(0, columnWidth);
        var occupied = new List<(double Left, double Right)>();
        foreach (var zone in zones)
        {
            if (zone.Wrapping is not (ImageWrapping.Square or ImageWrapping.Tight or ImageWrapping.Through or ImageWrapping.TopAndBottom)
                || WrapRectForLine(zone, top, bottom) is not { } extent)
                continue;
            if (zone.Wrapping == ImageWrapping.TopAndBottom)
                return Array.Empty<DocumentFloatRect>();

            var intervals = zone.Wrapping == ImageWrapping.Through && zone.Polygon is { Count: >= 3 } polygon
                ? ProjectPolygonBand(polygon, top - WrapDistanceDip(zone.WrapSpacing?.Bottom ?? 0),
                        bottom + WrapDistanceDip(zone.WrapSpacing?.Top ?? 0))
                    .Select(i => (Left: i.Left - WrapDistanceDip(zone.WrapSpacing?.Left ?? 0),
                        Right: i.Right + WrapDistanceDip(zone.WrapSpacing?.Right ?? 0))).ToList()
                : new List<(double Left, double Right)> { (extent.LeftDip, extent.RightDip) };
            if (intervals.Count == 0)
                continue;
            var zoneGap = zone.WrapSpacing is null ? gap : 0;

            if (zone.WrapTextSide != FloatingWrapTextSide.BothSides)
            {
                var left = intervals.Min(i => i.Left);
                var right = intervals.Max(i => i.Right);
                var useLeft = zone.WrapTextSide == FloatingWrapTextSide.Left
                    || (zone.WrapTextSide == FloatingWrapTextSide.Largest
                        && left - columnLeft >= columnRight - right);
                occupied.Add(useLeft ? (left - zoneGap, columnRight) : (columnLeft, right + zoneGap));
            }
            else
            {
                occupied.AddRange(intervals.Select(i => (i.Left - zoneGap, i.Right + zoneGap)));
            }
        }

        var result = new List<DocumentFloatRect>();
        var cursor = columnLeft;
        foreach (var interval in occupied.OrderBy(i => i.Left))
        {
            var left = Math.Clamp(interval.Left, columnLeft, columnRight);
            var right = Math.Clamp(interval.Right, columnLeft, columnRight);
            if (left - cursor >= minimumWidth)
                result.Add(new DocumentFloatRect(cursor, top, left - cursor, bottom - top));
            cursor = Math.Max(cursor, right);
        }
        if (columnRight - cursor >= minimumWidth)
            result.Add(new DocumentFloatRect(cursor, top, columnRight - cursor, bottom - top));
        return result;
    }

    private static List<(double Left, double Right)> ProjectPolygonBand(
        IReadOnlyList<DocumentFloatPoint> points, double top, double bottom)
    {
        var edges = points.Select(p => p.YDip).Where(y => y > top && y < bottom)
            .Append(top).Append(bottom).Distinct().OrderBy(y => y).ToArray();
        var intervals = new List<(double Left, double Right)>();
        for (var slab = 0; slab + 1 < edges.Length; slab++)
        {
            var y0 = edges[slab];
            var y1 = edges[slab + 1];
            var mid = (y0 + y1) / 2;
            var crossings = new List<(double Mid, double Start, double End)>();
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                if (mid <= Math.Min(a.YDip, b.YDip) || mid >= Math.Max(a.YDip, b.YDip))
                    continue;
                double XAt(double y) => a.XDip + (y - a.YDip) * (b.XDip - a.XDip) / (b.YDip - a.YDip);
                crossings.Add((XAt(mid), XAt(y0), XAt(y1)));
            }
            crossings.Sort((a, b) => a.Mid.CompareTo(b.Mid));
            for (var i = 0; i + 1 < crossings.Count; i += 2)
            {
                var a = crossings[i];
                var b = crossings[i + 1];
                intervals.Add((Math.Min(a.Start, a.End), Math.Max(b.Start, b.End)));
            }
        }
        return intervals;
    }

    public static double? BuildTopAndBottomWrapExclusionBottom(
        IEnumerable<DocumentFloatingWrapExclusionZone> zones,
        double lineTopDip,
        double lineHeightDip,
        double contentLeftDip,
        int columnCount,
        double columnWidthDip,
        double columnGapDip,
        double minimumSideWidthDip = DefaultMinimumLineWidthDip,
        DocumentColumnLayoutPlan? columnPlan = null)
    {
        ArgumentNullException.ThrowIfNull(zones);

        var lineBottomDip = lineTopDip + lineHeightDip;
        var safeColumnCount = Math.Max(1, columnCount);
        var safeColumnWidthDip = Math.Max(0, columnWidthDip);
        var safeColumnGapDip = Math.Max(0, columnGapDip);
        var maxBottomDip = (double?)null;

        foreach (var zone in zones)
        {
            if (WrapRectForLine(zone, lineTopDip, lineBottomDip) is not { } rect)
                continue;

            if (zone.Wrapping == ImageWrapping.TopAndBottom)
            {
                maxBottomDip = Math.Max(maxBottomDip ?? double.MinValue, zone.Rect.BottomDip);
                continue;
            }

            var columnIndex = 0;
            var columnStrideDip = safeColumnWidthDip + safeColumnGapDip;
            if (safeColumnCount > 1 && columnStrideDip > 0)
            {
                columnIndex = Math.Clamp(
                    (int)Math.Round((rect.LeftDip - contentLeftDip) / columnStrideDip),
                    0,
                    safeColumnCount - 1);
            }

            if (columnPlan is not null)
                columnIndex = columnPlan.ColumnAt(rect.LeftDip, contentLeftDip);
            var columnLeftDip = columnPlan?.LeftDip(contentLeftDip, columnIndex)
                ?? contentLeftDip + columnIndex * columnStrideDip;
            var width = columnPlan?.WidthAt(columnIndex) ?? safeColumnWidthDip;
            var freeLeftDip = rect.LeftDip - columnLeftDip;
            var freeRightDip = columnLeftDip + width - rect.RightDip;
            if (freeLeftDip < minimumSideWidthDip && freeRightDip < minimumSideWidthDip)
            {
                if (zone.Wrapping == ImageWrapping.Through
                    && BuildThroughTextFragments([zone], lineTopDip, lineHeightDip, columnLeftDip, width,
                        DefaultWrapGapDip, minimumSideWidthDip) is { Count: > 0 })
                    continue;
                maxBottomDip = Math.Max(maxBottomDip ?? double.MinValue, zone.Rect.BottomDip);
            }
        }

        return maxBottomDip;
    }

    public static double BuildContentYAfterTopAndBottomWrapExclusion(
        DocumentViewSurfacePlan surface,
        double currentContentYDip,
        double peekContentYDip,
        double exclusionBottomDip,
        int columnCount)
    {
        ArgumentNullException.ThrowIfNull(surface);

        var safeColumnCount = Math.Max(1, columnCount);
        var safeTextAreaHeightDip = Math.Max(1, surface.TextAreaHeightDip);
        var slot = (int)(peekContentYDip / safeTextAreaHeightDip);
        var pageIndex = safeColumnCount > 1 ? slot / safeColumnCount : slot;
        var pageTopDip = surface.IsPrintLayout ? surface.PageTopDip(pageIndex) : 0;
        var offsetInPageDip = exclusionBottomDip - pageTopDip - surface.MarginTopDip;
        var clampedOffsetDip = Math.Clamp(offsetInPageDip, 0, safeTextAreaHeightDip);
        var lastSlotOnPage = (pageIndex + 1) * safeColumnCount - 1;
        var targetContentYDip = lastSlotOnPage * safeTextAreaHeightDip + clampedOffsetDip;
        return Math.Max(currentContentYDip, targetContentYDip);
    }

    /// <summary>
    /// Builds the eight resize-handle squares (corners + edge midpoints) for a selection
    /// <paramref name="rect"/>. When <paramref name="rotationAngle"/> is non-zero or
    /// <paramref name="flipH"/>/<paramref name="flipV"/> is set, each handle's centre point is carried
    /// through the SAME forward transform DrawFloatingShape uses to render the object (flip about the
    /// rect centre, then rotate by <paramref name="rotationAngle"/>, both about the rect centre) so the
    /// drawn handle sits on the VISIBLE rotated/flipped corner instead of the plain axis-aligned one.
    /// The <see cref="DocumentFloatingHandle"/> tag stays the model-space corner it represents (e.g.
    /// <see cref="DocumentFloatingHandle.TopLeft"/> is always the model's top-left corner, wherever it is
    /// now drawn) — hit-testing against these transformed rects is what lets a click on the visible
    /// corner resolve to the correct model handle.
    /// </summary>
    public static IReadOnlyList<DocumentFloatingHandleRect> BuildFloatingHandleRects(
        DocumentFloatRect rect,
        double handleSizeDip,
        double rotationAngle = 0,
        bool flipH = false,
        bool flipV = false)
    {
        var sizeDip = Math.Max(0, handleSizeDip);
        var halfDip = sizeDip / 2;
        var x = new[] { rect.LeftDip, rect.CenterXDip, rect.RightDip };
        var y = new[] { rect.TopDip, rect.CenterYDip, rect.BottomDip };
        var map = new[,]
        {
            { DocumentFloatingHandle.TopLeft, DocumentFloatingHandle.Top, DocumentFloatingHandle.TopRight },
            { DocumentFloatingHandle.Left, DocumentFloatingHandle.None, DocumentFloatingHandle.Right },
            { DocumentFloatingHandle.BottomLeft, DocumentFloatingHandle.Bottom, DocumentFloatingHandle.BottomRight },
        };

        var handles = new List<DocumentFloatingHandleRect>(capacity: 8);
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                var handle = map[row, col];
                if (handle == DocumentFloatingHandle.None)
                    continue;

                var (px, py) = TransformPoint(x[col], y[row], rect, rotationAngle, flipH, flipV);
                handles.Add(new DocumentFloatingHandleRect(
                    handle,
                    new DocumentFloatRect(
                        px - halfDip,
                        py - halfDip,
                        sizeDip,
                        sizeDip)));
            }
        }

        return handles;
    }

    /// <summary>
    /// Applies the forward render transform (flip about the rect centre, then rotate by
    /// <paramref name="rotationAngle"/> degrees, both about <paramref name="rect"/>'s centre) to a single
    /// model-space point. This is the exact inverse of <see cref="UnTransformPoint"/> and mirrors the
    /// matrix DrawFloatingShape builds: translate to centre, flip, rotate, translate back.
    /// </summary>
    public static DocumentFloatPoint TransformPoint(
        DocumentFloatPoint point,
        DocumentFloatRect rect,
        double rotationAngle,
        bool flipH,
        bool flipV)
    {
        var (x, y) = TransformPoint(point.XDip, point.YDip, rect, rotationAngle, flipH, flipV);
        return new DocumentFloatPoint(x, y);
    }

    private static (double X, double Y) TransformPoint(
        double xDip,
        double yDip,
        DocumentFloatRect rect,
        double rotationAngle,
        bool flipH,
        bool flipV)
    {
        if (rotationAngle == 0 && !flipH && !flipV)
            return (xDip, yDip);

        var cx = rect.CenterXDip;
        var cy = rect.CenterYDip;
        var x = xDip - cx;
        var y = yDip - cy;

        if (flipH) x = -x;
        if (flipV) y = -y;

        if (rotationAngle != 0)
        {
            var rad = rotationAngle * Math.PI / 180.0;
            var cos = Math.Cos(rad);
            var sin = Math.Sin(rad);
            (x, y) = (x * cos - y * sin, x * sin + y * cos);
        }

        return (x + cx, y + cy);
    }

    /// <summary>Maps a page-space delta into the local axes of a rotated/flipped object.</summary>
    public static DocumentFloatPoint UnTransformVector(
        DocumentFloatPoint vector,
        double rotationAngle,
        bool flipH,
        bool flipV)
    {
        var x = vector.XDip;
        var y = vector.YDip;
        if (rotationAngle != 0)
        {
            var radians = -rotationAngle * Math.PI / 180.0;
            var cos = Math.Cos(radians);
            var sin = Math.Sin(radians);
            (x, y) = (x * cos - y * sin, x * sin + y * cos);
        }

        if (flipH) x = -x;
        if (flipV) y = -y;
        return new DocumentFloatPoint(x, y);
    }

    /// <summary>Applies a child transform followed by parent transforms nearest-to-outer.</summary>
    public static DocumentFloatPoint TransformPointThroughGroupChain(
        DocumentFloatPoint point,
        DocumentFloatRect childRect,
        double childRotationAngle,
        bool childFlipH,
        bool childFlipV,
        IReadOnlyList<DocumentFloatTransform> parentTransforms)
    {
        var transformed = TransformPoint(
            point,
            childRect,
            childRotationAngle,
            childFlipH,
            childFlipV);
        foreach (var parent in parentTransforms)
            transformed = TransformPoint(
                transformed,
                parent.Rect,
                parent.RotationAngle,
                parent.FlipH,
                parent.FlipV);
        return transformed;
    }

    /// <summary>Maps a screen point back through parent transforms and then the child transform.</summary>
    public static DocumentFloatPoint UnTransformPointThroughGroupChain(
        DocumentFloatPoint point,
        DocumentFloatRect childRect,
        double childRotationAngle,
        bool childFlipH,
        bool childFlipV,
        IReadOnlyList<DocumentFloatTransform> parentTransforms)
    {
        var transformed = point;
        for (var index = parentTransforms.Count - 1; index >= 0; index--)
        {
            var parent = parentTransforms[index];
            transformed = UnTransformPoint(
                transformed,
                parent.Rect,
                parent.RotationAngle,
                parent.FlipH,
                parent.FlipV);
        }

        return UnTransformPoint(
            transformed,
            childRect,
            childRotationAngle,
            childFlipH,
            childFlipV);
    }

    /// <summary>Maps a screen-space delta into the selected child's local axes.</summary>
    public static DocumentFloatPoint UnTransformVectorThroughGroupChain(
        DocumentFloatPoint vector,
        IReadOnlyList<DocumentFloatTransform> parentTransforms)
    {
        var transformed = vector;
        for (var index = parentTransforms.Count - 1; index >= 0; index--)
        {
            var parent = parentTransforms[index];
            transformed = UnTransformVector(
                transformed,
                parent.RotationAngle,
                parent.FlipH,
                parent.FlipV);
        }
        return transformed;
    }

    public static IReadOnlyList<DocumentFloatingHandleRect> BuildFloatingGroupChildHandleRectsThroughGroupChain(
        DocumentFloatRect childRect,
        double handleSizeDip,
        double childRotationAngle,
        bool childFlipH,
        bool childFlipV,
        IReadOnlyList<DocumentFloatTransform> parentTransforms)
    {
        // Build raw model-space handle centres, then apply the leaf and ancestor transforms once.
        // Applying the leaf transform here and again through the composed helper moves handles away
        // from the rendered corners for rotated or flipped nested children.
        return BuildFloatingHandleRects(
                childRect,
                handleSizeDip)
            .Select(handle =>
            {
                var center = TransformPointThroughGroupChain(
                    new DocumentFloatPoint(handle.Rect.CenterXDip, handle.Rect.CenterYDip),
                    childRect,
                    childRotationAngle,
                    childFlipH,
                    childFlipV,
                    parentTransforms);
                return new DocumentFloatingHandleRect(
                    handle.Handle,
                    new DocumentFloatRect(
                        center.XDip - handle.Rect.WidthDip / 2,
                        center.YDip - handle.Rect.HeightDip / 2,
                        handle.Rect.WidthDip,
                        handle.Rect.HeightDip));
            })
            .ToList();
    }

    public static DocumentFloatingHandle HitTestFloatingGroupChildHandleThroughGroupChain(
        DocumentFloatRect childRect,
        DocumentFloatPoint point,
        double handleSizeDip,
        double hitPaddingDip,
        double childRotationAngle,
        bool childFlipH,
        bool childFlipV,
        IReadOnlyList<DocumentFloatTransform> parentTransforms)
    {
        foreach (var handle in BuildFloatingGroupChildHandleRectsThroughGroupChain(
            childRect,
            handleSizeDip,
            childRotationAngle,
            childFlipH,
            childFlipV,
            parentTransforms))
        {
            if (handle.Rect.Inflate(Math.Max(0, hitPaddingDip)).Contains(point))
                return handle.Handle;
        }

        // FB4: no handle under the pointer, but a point INSIDE the child is a body grab -- the same
        // fallback HitTestFloatingHandle makes for a top-level object. Without it a selected group child
        // could only ever be dragged by one of its eight corner/edge handles: pressing anywhere in its
        // middle resolved to None, so the ordinary "grab it and move it" gesture did nothing at all.
        return ContainsFloatingGroupChildPointThroughGroupChain(
            childRect,
            point,
            childRotationAngle,
            childFlipH,
            childFlipV,
            parentTransforms)
            ? DocumentFloatingHandle.Body
            : DocumentFloatingHandle.None;
    }

    public static bool ContainsFloatingGroupChildPointThroughGroupChain(
        DocumentFloatRect childRect,
        DocumentFloatPoint point,
        double childRotationAngle,
        bool childFlipH,
        bool childFlipV,
        IReadOnlyList<DocumentFloatTransform> parentTransforms)
    {
        var corners = new[]
        {
            new DocumentFloatPoint(childRect.LeftDip, childRect.TopDip),
            new DocumentFloatPoint(childRect.RightDip, childRect.TopDip),
            new DocumentFloatPoint(childRect.RightDip, childRect.BottomDip),
            new DocumentFloatPoint(childRect.LeftDip, childRect.BottomDip)
        }
        .Select(corner => TransformPointThroughGroupChain(
            corner,
            childRect,
            childRotationAngle,
            childFlipH,
            childFlipV,
            parentTransforms))
        .ToArray();

        var inside = false;
        for (var index = 0; index < corners.Length; index++)
        {
            var next = corners[(index + 1) % corners.Length];
            var crosses = (corners[index].YDip > point.YDip) != (next.YDip > point.YDip);
            if (crosses
                && point.XDip < (next.XDip - corners[index].XDip)
                    * (point.YDip - corners[index].YDip)
                    / (next.YDip - corners[index].YDip)
                    + corners[index].XDip)
                inside = !inside;
        }
        return inside;
    }

    public static DocumentFloatRect BuildFloatingGroupChildMoveRectThroughGroupChain(
        DocumentFloatRect childRect,
        DocumentFloatPoint pointerDown,
        DocumentFloatPoint pointer,
        IReadOnlyList<DocumentFloatTransform> parentTransforms)
    {
        var localDown = UnTransformPointThroughGroupChain(
            pointerDown,
            childRect,
            0,
            false,
            false,
            parentTransforms);
        var localPointer = UnTransformPointThroughGroupChain(
            pointer,
            childRect,
            0,
            false,
            false,
            parentTransforms);
        return BuildFloatingMoveRect(childRect, localDown, localPointer);
    }

    public static DocumentFloatRect BuildFloatingGroupChildResizeRectThroughGroupChain(
        DocumentFloatRect childRect,
        DocumentFloatingHandle handle,
        DocumentFloatPoint pointer,
        bool preserveAspect,
        double minimumSizeDip,
        double childRotationAngle,
        bool childFlipH,
        bool childFlipV,
        IReadOnlyList<DocumentFloatTransform> parentTransforms)
    {
        var localPointer = UnTransformPointThroughGroupChain(
            pointer,
            childRect,
            0,
            false,
            false,
            parentTransforms);
        return BuildFloatingResizeRect(
            childRect,
            handle,
            localPointer,
            preserveAspect,
            minimumSizeDip,
            childRotationAngle,
            childFlipH,
            childFlipV);
    }

    public static IReadOnlyList<DocumentFloatingHandleRect> BuildFloatingGroupChildHandleRects(
        DocumentFloatRect groupRect,
        DocumentFloatRect childRect,
        double handleSizeDip,
        double childRotationAngle = 0,
        bool childFlipH = false,
        bool childFlipV = false,
        double groupRotationAngle = 0,
        bool groupFlipH = false,
        bool groupFlipV = false)
    {
        return BuildFloatingHandleRects(childRect, handleSizeDip,
                childRotationAngle, childFlipH, childFlipV)
            .Select(handle =>
            {
                var center = new DocumentFloatPoint(
                    handle.Rect.CenterXDip,
                    handle.Rect.CenterYDip);
                var transformed = TransformPoint(
                    new DocumentFloatPoint(center.XDip, center.YDip),
                    groupRect,
                    groupRotationAngle,
                    groupFlipH,
                    groupFlipV);
                return new DocumentFloatingHandleRect(
                    handle.Handle,
                    new DocumentFloatRect(
                        transformed.XDip - handle.Rect.WidthDip / 2,
                        transformed.YDip - handle.Rect.HeightDip / 2,
                        handle.Rect.WidthDip,
                        handle.Rect.HeightDip));
            })
            .ToList();
    }

    public static DocumentFloatingHandle HitTestFloatingGroupChildHandle(
        DocumentFloatRect groupRect,
        DocumentFloatRect childRect,
        DocumentFloatPoint point,
        double handleSizeDip,
        double hitPaddingDip,
        double childRotationAngle = 0,
        bool childFlipH = false,
        bool childFlipV = false,
        double groupRotationAngle = 0,
        bool groupFlipH = false,
        bool groupFlipV = false)
    {
        var groupLocalPoint = UnTransformPoint(point, groupRect,
            groupRotationAngle, groupFlipH, groupFlipV);
        return HitTestFloatingHandle(childRect, groupLocalPoint, handleSizeDip,
            hitPaddingDip, childRotationAngle, childFlipH, childFlipV);
    }

    /// <summary>Tests a pointer against the visible child polygon using the group render transforms.</summary>
    public static bool ContainsFloatingGroupChildPoint(
        DocumentFloatRect groupRect,
        DocumentFloatRect childRect,
        DocumentFloatPoint point,
        double childRotationAngle = 0,
        bool childFlipH = false,
        bool childFlipV = false,
        double groupRotationAngle = 0,
        bool groupFlipH = false,
        bool groupFlipV = false)
    {
        var corners = new[]
        {
            new DocumentFloatPoint(childRect.LeftDip, childRect.TopDip),
            new DocumentFloatPoint(childRect.RightDip, childRect.TopDip),
            new DocumentFloatPoint(childRect.RightDip, childRect.BottomDip),
            new DocumentFloatPoint(childRect.LeftDip, childRect.BottomDip)
        }
        .Select(corner => TransformPoint(corner, childRect,
            childRotationAngle, childFlipH, childFlipV))
        .Select(corner => TransformPoint(corner, groupRect,
            groupRotationAngle, groupFlipH, groupFlipV))
        .ToArray();

        var inside = false;
        for (var index = 0; index < corners.Length; index++)
        {
            var next = corners[(index + 1) % corners.Length];
            var crosses = (corners[index].YDip > point.YDip) != (next.YDip > point.YDip);
            if (crosses
                && point.XDip < (next.XDip - corners[index].XDip)
                    * (point.YDip - corners[index].YDip)
                    / (next.YDip - corners[index].YDip)
                    + corners[index].XDip)
                inside = !inside;
        }

        return inside;
    }

    public static DocumentFloatRect BuildFloatingGroupChildMoveRect(
        DocumentFloatRect groupRect,
        DocumentFloatRect childRect,
        DocumentFloatPoint pointerDown,
        DocumentFloatPoint pointer,
        double groupRotationAngle = 0,
        bool groupFlipH = false,
        bool groupFlipV = false)
    {
        var localDown = UnTransformPoint(pointerDown, groupRect,
            groupRotationAngle, groupFlipH, groupFlipV);
        var localPointer = UnTransformPoint(pointer, groupRect,
            groupRotationAngle, groupFlipH, groupFlipV);
        return BuildFloatingMoveRect(childRect, localDown, localPointer);
    }

    public static DocumentFloatRect BuildFloatingGroupChildResizeRect(
        DocumentFloatRect groupRect,
        DocumentFloatRect childRect,
        DocumentFloatingHandle handle,
        DocumentFloatPoint pointer,
        bool preserveAspect,
        double minimumSizeDip,
        double childRotationAngle = 0,
        bool childFlipH = false,
        bool childFlipV = false,
        double groupRotationAngle = 0,
        bool groupFlipH = false,
        bool groupFlipV = false)
    {
        var groupLocalPointer = UnTransformPoint(pointer, groupRect,
            groupRotationAngle, groupFlipH, groupFlipV);
        return BuildFloatingResizeRect(childRect, handle, groupLocalPointer,
            preserveAspect, minimumSizeDip,
            childRotationAngle, childFlipH, childFlipV);
    }

    public static DocumentFloatingHandle HitTestFloatingHandle(
        DocumentFloatRect selectionRect,
        DocumentFloatPoint point,
        double handleSizeDip,
        double hitPaddingDip,
        double rotationAngle = 0,
        bool flipH = false,
        bool flipV = false)
    {
        foreach (var handleRect in BuildFloatingHandleRects(selectionRect, handleSizeDip, rotationAngle, flipH, flipV))
        {
            if (handleRect.Rect.Inflate(Math.Max(0, hitPaddingDip)).Contains(point))
                return handleRect.Handle;
        }

        var localPoint = UnTransformPoint(point, selectionRect, rotationAngle, flipH, flipV);
        return selectionRect.Contains(localPoint)
            ? DocumentFloatingHandle.Body
            : DocumentFloatingHandle.None;
    }

    public static DocumentFloatRect BuildFloatingMoveRect(
        DocumentFloatRect baseRect,
        DocumentFloatPoint pointerDown,
        DocumentFloatPoint pointer)
    {
        var dxDip = pointer.XDip - pointerDown.XDip;
        var dyDip = pointer.YDip - pointerDown.YDip;
        return new DocumentFloatRect(
            baseRect.XDip + dxDip,
            baseRect.YDip + dyDip,
            baseRect.WidthDip,
            baseRect.HeightDip);
    }

    /// <summary>
    /// Computes the resized axis-aligned rect for a handle drag, working entirely in the floating
    /// object's OWN (model) frame so the result composes correctly with rotation/flip at render time.
    /// When <paramref name="rotationAngle"/> and/or <paramref name="flipH"/>/<paramref name="flipV"/> are
    /// set, <paramref name="pointer"/> (a SCREEN/page-space point) is first mapped into that local frame
    /// via <see cref="UnTransformPoint"/> — the inverse of DrawFloatingShape's render transform — so the
    /// object grows along its OWN axes instead of the screen axes, and the opposite (anchored) corner in
    /// LOCAL space stays fixed (which is also the correct anchor once the caller re-applies the
    /// rotation/flip for rendering). The returned rect is in the SAME local frame as <paramref
    /// name="baseRect"/>. Rotation/flip default to zero/false so existing unrotated callers are unaffected.
    /// </summary>
    public static DocumentFloatRect BuildFloatingResizeRect(
        DocumentFloatRect baseRect,
        DocumentFloatingHandle handle,
        DocumentFloatPoint pointer,
        bool preserveAspect,
        double minimumSizeDip,
        double rotationAngle = 0,
        bool flipH = false,
        bool flipV = false)
    {
        var localPointer = UnTransformPoint(pointer, baseRect, rotationAngle, flipH, flipV);

        var minimumDip = Math.Max(0, minimumSizeDip);
        var leftDip = baseRect.LeftDip;
        var topDip = baseRect.TopDip;
        var rightDip = baseRect.RightDip;
        var bottomDip = baseRect.BottomDip;

        var movesLeft = handle is DocumentFloatingHandle.TopLeft
            or DocumentFloatingHandle.Left
            or DocumentFloatingHandle.BottomLeft;
        var movesRight = handle is DocumentFloatingHandle.TopRight
            or DocumentFloatingHandle.Right
            or DocumentFloatingHandle.BottomRight;
        var movesTop = handle is DocumentFloatingHandle.TopLeft
            or DocumentFloatingHandle.Top
            or DocumentFloatingHandle.TopRight;
        var movesBottom = handle is DocumentFloatingHandle.BottomLeft
            or DocumentFloatingHandle.Bottom
            or DocumentFloatingHandle.BottomRight;

        if (movesLeft)
            leftDip = Math.Min(localPointer.XDip, rightDip - minimumDip);
        if (movesRight)
            rightDip = Math.Max(localPointer.XDip, leftDip + minimumDip);
        if (movesTop)
            topDip = Math.Min(localPointer.YDip, bottomDip - minimumDip);
        if (movesBottom)
            bottomDip = Math.Max(localPointer.YDip, topDip + minimumDip);

        var widthDip = rightDip - leftDip;
        var heightDip = bottomDip - topDip;
        var isCorner = handle is DocumentFloatingHandle.TopLeft
            or DocumentFloatingHandle.TopRight
            or DocumentFloatingHandle.BottomLeft
            or DocumentFloatingHandle.BottomRight;

        if (preserveAspect && isCorner && baseRect.WidthDip > 0 && baseRect.HeightDip > 0)
        {
            var ratio = baseRect.WidthDip / baseRect.HeightDip;
            if (widthDip / baseRect.WidthDip >= heightDip / baseRect.HeightDip)
                heightDip = widthDip / ratio;
            else
                widthDip = heightDip * ratio;

            widthDip = Math.Max(minimumDip, widthDip);
            heightDip = Math.Max(minimumDip, heightDip);
            if (movesLeft)
                leftDip = rightDip - widthDip;
            else
                rightDip = leftDip + widthDip;

            if (movesTop)
                topDip = bottomDip - heightDip;
            else
                bottomDip = topDip + heightDip;
        }

        return new DocumentFloatRect(
            leftDip,
            topDip,
            Math.Max(minimumDip, rightDip - leftDip),
            Math.Max(minimumDip, bottomDip - topDip));
    }

    private static void AddSnapshot(
        ICollection<DocumentFloatingObjectSnapshot> snapshots,
        DocumentFloatingObjectKind kind,
        int blockIndex,
        int runIndex,
        DocumentViewSurfacePlan surface,
        double anchorContentYDip,
        int columnCount,
        double widthPt,
        double heightPt,
        double defaultWidthPt,
        double defaultHeightPt,
        FloatingPlacement placement,
        double rotationAngle = 0,
        bool flipH = false,
        bool flipV = false)
    {
        AddSnapshot(
            snapshots,
            kind,
            blockIndex,
            runIndex,
            surface,
            anchorContentYDip,
            columnCount,
            widthPt,
            heightPt,
            defaultWidthPt,
            defaultHeightPt,
            placement.Wrapping,
            placement.WrapTextSide,
            placement.ZOrderIndex,
            placement.HorizontalAnchor,
            placement.HorizontalOffsetPt,
            placement.VerticalAnchor,
            placement.VerticalOffsetPt,
            rotationAngle,
            flipH,
            flipV,
                placement.WrapPolygon,
                placement.WrapSpacing);
    }

    private static void AddSnapshot(
        ICollection<DocumentFloatingObjectSnapshot> snapshots,
        DocumentFloatingObjectKind kind,
        int blockIndex,
        int runIndex,
        DocumentViewSurfacePlan surface,
        double anchorContentYDip,
        int columnCount,
        double widthPt,
        double heightPt,
        double defaultWidthPt,
        double defaultHeightPt,
        ImageWrapping wrapping,
        FloatingWrapTextSide wrapTextSide,
        int zOrderIndex,
        HorizontalAnchor horizontalAnchor,
        double horizontalOffsetPt,
        VerticalAnchor verticalAnchor,
        double verticalOffsetPt,
        double rotationAngle = 0,
        bool flipH = false,
        bool flipV = false,
        FloatingWrapPolygon? wrapPolygon = null,
        FloatingWrapSpacing? wrapSpacing = null)
    {
        var placement = BuildFloatingObjectPlacement(
            surface,
            anchorContentYDip,
            columnCount,
            horizontalAnchor,
            horizontalOffsetPt,
            verticalAnchor,
            verticalOffsetPt);
        var widthDip = PageLayout.PointsToDip(widthPt > 0 ? widthPt : defaultWidthPt);
        var heightDip = PageLayout.PointsToDip(heightPt > 0 ? heightPt : defaultHeightPt);

        snapshots.Add(new DocumentFloatingObjectSnapshot(
            kind,
            blockIndex,
            runIndex,
            new DocumentFloatRect(placement.XDip, placement.YDip, widthDip, heightDip),
            wrapping == ImageWrapping.Behind,
            zOrderIndex,
            wrapping,
            rotationAngle,
            flipH,
            flipV,
            wrapTextSide,
            wrapPolygon,
            wrapSpacing));
    }

    private static double EstimateWordArtWidthPt(WordArt wordArt) =>
        wordArt.WidthPt is > 0 ? wordArt.WidthPt.Value
            : Math.Max(72, wordArt.FontSizePt * Math.Max(1, wordArt.Text.Length) * 0.62);

    private static double EstimateWordArtHeightPt(WordArt wordArt) =>
        wordArt.HeightPt is > 0 ? wordArt.HeightPt.Value
            : Math.Max(40, wordArt.FontSizePt * 1.6);

    private static bool TryGetFloatingKind(object modelObject, out DocumentFloatingObjectKind kind)
    {
        kind = modelObject switch
        {
            InlineImage => DocumentFloatingObjectKind.Image,
            Shape => DocumentFloatingObjectKind.Shape,
            Chart => DocumentFloatingObjectKind.Chart,
            WordArt => DocumentFloatingObjectKind.WordArt,
            SmartArt => DocumentFloatingObjectKind.SmartArt,
            DrawingGroup => DocumentFloatingObjectKind.Group,
            _ => default
        };

        return modelObject is InlineImage or Shape or Chart or WordArt or SmartArt or DrawingGroup;
    }

    private static double[] ResolvePaginationColumnWidths(Table table, PageSettings page)
    {
        var columnCount = Math.Max(1, TableGridProjection.TableWidth(table));
        var (availableWidthDip, _) = PageLayout.ContentAreaDip(page);
        var tableWidthDip = TableColumnLayoutPlanner.ResolveTableWidthDip(table);
        if (tableWidthDip <= 0)
            tableWidthDip = availableWidthDip;

        return TableColumnLayoutPlanner.AllocateColumnWidths(
            table,
            columnCount,
            Math.Min(Math.Max(0, availableWidthDip), Math.Max(0, tableWidthDip)));
    }

    private static double EstimateTableRowHeightDip(
        Table table,
        TableRow row,
        IReadOnlyList<double> columnWidthsDip)
    {
        var textHeight = EstimateTableRowTextHeightDip(table, row, columnWidthsDip);
        return ResolveAuthoredTableRowHeightDip(row, textHeight);
    }

    /// <summary>
    /// r171: the ONE place that decides whether an authored row height
    /// (<see cref="TableRow.HeightPt"/>/<see cref="TableRow.HeightRule"/>) overrides a row's measured
    /// content height, or merely floors it -- <see cref="TableRowHeightRule.Exact"/> fixes the row at
    /// the authored height regardless of <paramref name="contentHeightDip"/> (content may clip, mirroring
    /// Word), even below the usual layout minimum; <see cref="TableRowHeightRule.AtLeast"/> and the no-authored-height case both take the
    /// larger of the authored height (0 when absent) and the content height, floored at
    /// <see cref="DefaultTableRowHeightDip"/>.
    /// <para>
    /// Both callers that estimate a table row's height for page-layout purposes -- this planner's own
    /// pagination pass (<see cref="EstimateTableRowHeightDip"/>, which measures content via a fast
    /// line-count heuristic) and the print-preview change-bar estimator
    /// (<c>PrintLayout.EstimateChangeBarTableHeightDip</c> in FreeW.App.Host/PrintPreviewWindow.cs,
    /// which measures content with a real WPF <c>Typeface</c> because it never hosts a live
    /// pagination pass) -- must funnel through this one method for the authored-height decision itself.
    /// r170 shared the cell-margin and row-floor rules but left the print-preview estimator re-deriving
    /// this decision on its own, so it never saw an authored <c>Exact</c> row height at all; this closes
    /// that gap by making both content-measurement strategies feed the same decision (freew-print-layout
    /// meta F2).
    /// </para>
    /// </summary>
    public static double ResolveAuthoredTableRowHeightDip(TableRow row, double contentHeightDip)
    {
        ArgumentNullException.ThrowIfNull(row);

        var authoredHeight = row.HeightPt is { } heightPt && heightPt > 0
            ? PageLayout.PointsToDip(heightPt)
            : 0;

        return row.HeightRule == TableRowHeightRule.Exact && authoredHeight > 0
            ? authoredHeight
            : RoundDip(Math.Max(DefaultTableRowHeightDip, Math.Max(authoredHeight, contentHeightDip)));
    }

    private static double EstimateTableRowTextHeightDip(
        Table table,
        TableRow row,
        IReadOnlyList<double> columnWidthsDip)
    {
        if (row.Cells.Count == 0)
            return DefaultTableRowHeightDip;

        var maxContentHeight = TableGridProjection.ProjectRow(row)
            .Select(projected =>
            {
                var span = TableGridProjection.SpanWithinWidth(projected, columnWidthsDip.Count);
                var widthDip = Enumerable.Range(projected.StartColumn, span)
                    .Where(column => column >= 0 && column < columnWidthsDip.Count)
                    .Sum(column => columnWidthsDip[column]);
                return EstimateTableCellContentHeightDip(
                    table,
                    projected.Cell,
                    Math.Max(0, widthDip));
            })
            .DefaultIfEmpty(DefaultTableRowHeightDip)
            .Max();
        return ApplyTableRowHeightFloorDip(maxContentHeight);
    }

    /// <summary>
    /// A cell's estimated content height: its own paragraph text plus, recursively, the height of any
    /// tables nested directly inside it (<see cref="TableCell.NestedTables"/>). A row containing a cell
    /// whose only substantial content is a nested table must still contribute that nested table's full
    /// height to the row estimate that drives page-break placement -- otherwise the row is estimated far
    /// too short and the break lands in the wrong place.
    /// </summary>
    private static double EstimateTableCellContentHeightDip(
        Table table,
        TableCell cell,
        double cellWidthDip)
    {
        var contentWidthDip = ResolveTableCellContentWidthDip(table, cell, cellWidthDip);
        double textHeightDip;
        if (cell.Paragraphs.Count > 0 && cell.Paragraphs.All(IsExactLineParagraph))
        {
            // Every paragraph pins its line pitch ("exactly N pt"), so the row is exactly its lines times
            // that pitch plus the paragraphs' own space before/after (the last space-after stays inside the
            // cell, as in Word) -- not the 18 DIP/line + 8 DIP gutter guess that is calibrated for
            // natural-height text and would size a 17pt-exact / 6pt-after TOC row at 26 instead of 30.7 DIP,
            // packing the planned page piece with more rows than physically fit.
            var margins = cell.Margins ?? table.DefaultCellMargins ?? TableCellMargins.Default;
            textHeightDip = PageLayout.PointsToDip(Math.Max(0, margins.TopPt) + Math.Max(0, margins.BottomPt));
            foreach (var paragraph in cell.Paragraphs)
            {
                var paragraphLines = EstimateParagraphLineCount(
                    paragraph, contentWidthDip, ResolveEffectiveFontSizePt(paragraph));
                textHeightDip += PageLayout.PointsToDip(
                    paragraphLines * paragraph.Formatting.LineHeightPt
                    + Math.Max(0, paragraph.Formatting.SpaceBeforePt)
                    + Math.Max(0, paragraph.Formatting.SpaceAfterPt));
            }
        }
        else
        {
            var lines = Math.Max(1, cell.Paragraphs.Sum(paragraph =>
                EstimateParagraphLineCount(paragraph, contentWidthDip, ResolveEffectiveFontSizePt(paragraph))));
            textHeightDip = AddTableCellVerticalPaddingDip(
                table, cell, lines * EstimatedTableLineHeightDip);
        }
        var nestedTablesHeightDip = cell.NestedTables.Sum(nested =>
            EstimateTableHeightDip(nested, Math.Max(12, contentWidthDip)));
        return textHeightDip + nestedTablesHeightDip;
    }

    /// <summary>
    /// r170: a table cell's usable text width -- its allocated width less the authored (or table
    /// default) left/right cell margins. Public because the print preview's change-bar band
    /// estimator (PrintPreviewWindow.cs) must wrap cell text at the SAME width this planner does;
    /// it previously wrapped at the full column width and so under-estimated every row.
    /// </summary>
    public static double ResolveTableCellContentWidthDip(Table table, TableCell cell, double cellWidthDip)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(cell);

        var margins = cell.Margins ?? table.DefaultCellMargins ?? TableCellMargins.Default;
        var horizontalPaddingDip = PageLayout.PointsToDip(
            Math.Max(0, margins.LeftPt) + Math.Max(0, margins.RightPt));
        return Math.Max(12, cellWidthDip - horizontalPaddingDip);
    }

    /// <summary>
    /// r170: adds the cell's vertical padding (authored top/bottom margins, never less than the
    /// default gutter) to a cell text height. Companion to
    /// <see cref="ResolveTableCellContentWidthDip"/>; see that summary for why it is public.
    /// Omitting it cost roughly 1.3-1.6 DIP per row, which compounds to about 140 DIP -- a third of
    /// a page -- over a hundred-row table, and moved every change bar after it.
    /// </summary>
    public static double AddTableCellVerticalPaddingDip(Table table, TableCell cell, double textHeightDip)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(cell);

        var margins = cell.Margins ?? table.DefaultCellMargins ?? TableCellMargins.Default;
        var verticalPaddingDip = PageLayout.PointsToDip(
            Math.Max(0, margins.TopPt) + Math.Max(0, margins.BottomPt));
        return textHeightDip + Math.Max(EstimatedTableVerticalPaddingDip, verticalPaddingDip);
    }

    /// <summary>
    /// r170: the minimum height a table row is estimated at, shared with the print preview for the
    /// same reason as the two helpers above.
    /// </summary>
    public static double ApplyTableRowHeightFloorDip(double rowHeightDip) =>
        Math.Max(MinimumTableRowHeightDip, rowHeightDip);

    private static double EstimateTableHeightDip(Table table, double availableWidthDip)
    {
        var widths = TableColumnLayoutPlanner.AllocateColumnWidths(
            table,
            Math.Max(1, TableGridProjection.TableWidth(table)),
            availableWidthDip);
        return EstimateTableRowHeightsDip(table, widths).Sum();
    }

    /// <summary>
    /// Per-row estimated heights with vertical merges handled as Word lays them out: a merged cell's
    /// content height is shared by the rows it spans (its deficit over those rows' own heights lands on
    /// the last spanned row), instead of inflating the restart row by the whole merged content.
    /// </summary>
    private static double[] EstimateTableRowHeightsDip(Table table, IReadOnlyList<double> columnWidthsDip)
    {
        var heights = new double[table.Rows.Count];
        var spanning = new List<(int Row, int Span, double Content)>();
        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            var row = table.Rows[rowIndex];
            var projectedCells = TableGridProjection.ProjectRow(row).ToList();
            if (row.Cells.Count == 0 || !projectedCells.Any(p => p.Cell.VerticalMerge == VerticalMergeState.Restart
                && CountVerticalMergeSpan(table, rowIndex, p.StartColumn) > 1))
            {
                heights[rowIndex] = EstimateTableRowHeightDip(table, row, columnWidthsDip);
                continue;
            }

            var maxContent = 0.0;
            foreach (var projected in projectedCells)
            {
                var span = TableGridProjection.SpanWithinWidth(projected, columnWidthsDip.Count);
                var widthDip = Enumerable.Range(projected.StartColumn, span)
                    .Where(column => column >= 0 && column < columnWidthsDip.Count)
                    .Sum(column => columnWidthsDip[column]);
                var content = EstimateTableCellContentHeightDip(table, projected.Cell, Math.Max(0, widthDip));
                var rowSpan = projected.Cell.VerticalMerge == VerticalMergeState.Restart
                    ? CountVerticalMergeSpan(table, rowIndex, projected.StartColumn)
                    : 1;
                if (rowSpan > 1)
                    spanning.Add((rowIndex, rowSpan, content));
                else
                    maxContent = Math.Max(maxContent, content);
            }
            heights[rowIndex] = ResolveAuthoredTableRowHeightDip(
                row, ApplyTableRowHeightFloorDip(maxContent));
        }

        // Rows are final before sharing: a spanning cell only adds height when it outgrows its rows.
        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            if (heights[rowIndex] == 0)
                heights[rowIndex] = EstimateTableRowHeightDip(table, table.Rows[rowIndex], columnWidthsDip);
        }
        foreach (var (row, span, content) in spanning)
        {
            var last = Math.Min(table.Rows.Count - 1, row + span - 1);
            var covered = 0.0;
            for (var i = row; i <= last; i++)
                covered += heights[i];
            // Exact rows cannot absorb a merged cell's overflow. Grow the last
            // flexible row instead; an all-exact span clips the excess content.
            while (last >= row && table.Rows[last] is { HeightRule: TableRowHeightRule.Exact, HeightPt: > 0 })
                last--;
            if (content > covered && last >= row)
                heights[last] = RoundDip(heights[last] + content - covered);
        }

        return heights;
    }

    /// <summary>
    /// The font size (in points) this pagination estimate should assume for a table cell paragraph.
    /// Tables carry no reference back to their owning <see cref="TextDocument"/>, so this can only see
    /// each run's own direct <see cref="RunFormatting.FontSizePt"/> -- it cannot walk a paragraph/table
    /// style chain or the document's default run the way <see cref="DocumentRunFormattingResolver"/>
    /// does. Falling back to <see cref="DefaultTableFontSizePt"/> (FreeW's own document default, see
    /// <see cref="TextDocument.DefaultRun"/>) rather than silently assuming a smaller size keeps an
    /// untouched default-styled table's estimate from undercounting wrapped lines. Takes the largest
    /// explicit size among the paragraph's runs so a bigger font (a styled header cell, for instance)
    /// widens the assumed character width instead of being averaged away by smaller neighbouring runs.
    /// </summary>
    private static bool IsExactLineParagraph(Paragraph paragraph) =>
        paragraph.Formatting is { LineRule: LineSpacingRule.Exact, LineHeightPt: > 0 };

    private static double ResolveEffectiveFontSizePt(Paragraph paragraph)
    {
        var largestExplicitSizePt = 0.0;
        foreach (var run in paragraph.Runs)
        {
            var sizePt = run.Formatting.FontSizePt ?? 0;
            if (sizePt > largestExplicitSizePt)
                largestExplicitSizePt = sizePt;
        }

        return largestExplicitSizePt > 0 ? largestExplicitSizePt : DefaultTableFontSizePt;
    }

    private static int EstimateParagraphLineCount(Paragraph paragraph, double contentWidthDip, double fontSizePt)
    {
        var text = paragraph.PlainText;
        if (string.IsNullOrEmpty(text))
            return 1;

        var explicitLines = text.Count(ch => ch == '\n') + 1;
        // A 9pt Word table character occupies roughly 7dip (TableCharWidthDipPerPt = 7/9), so scale that
        // per-character width by the paragraph's own font size rather than assuming every cell is set in
        // 9pt: FreeW's own document default is 11pt (TextDocument.DefaultRun), and an unscaled 9pt-shaped
        // estimate undercounts wrapped lines -- and diverges further still for a larger font -- on
        // virtually every real table. Use the authored grid width so the pagination plan agrees with both
        // hosts when a narrow cell wraps before a page boundary.
        // Expanded character spacing (w:spacing, e.g. the 3pt letter-spacing on a UN document's contents lines)
        // adds its full advance to every character, so a spaced line carries far fewer characters per row.
        var spacingPt = 0.0;
        foreach (var run in paragraph.Runs)
            spacingPt = Math.Max(spacingPt, run.Formatting.CharacterSpacingPt);
        var scriptFactor = ScriptCharWidthFactor(text);
        // Calibration (UN Arabic contents table, 8.5pt with 3pt spacing): Word holds ~95 characters on a full
        // 601 DIP line, i.e. the connected Arabic glyphs themselves average only ~2.3 DIP, about half the
        // unspaced estimate, once the spacing advance is counted separately.
        if (spacingPt > 0 && scriptFactor < 1.0)
            scriptFactor *= 0.5;
        var charWidthDip = Math.Max(2.0, fontSizePt * TableCharWidthDipPerPt * scriptFactor)
            + PageLayout.PointsToDip(spacingPt);
        var charsPerLine = Math.Max(1, (int)Math.Floor(Math.Max(12, contentWidthDip) / charWidthDip));
        var wrappedLines = Math.Max(1, (int)Math.Ceiling(text.Length / (double)charsPerLine));
        return Math.Max(explicitLines, wrappedLines);
    }

    /// <summary>
    /// Arabic-script and Hebrew text runs roughly 0.6x as wide per character as the Latin text the
    /// per-character table estimate is calibrated for (joined letterforms, no wide capitals). Without this a
    /// one-line Persian/Arabic cell was estimated as two lines, so a table page piece looked ~2x too tall
    /// and was split early, stranding its last row alone on the next page.
    /// </summary>
    private static double ScriptCharWidthFactor(string text)
    {
        var rightToLeft = 0;
        var letters = 0;
        foreach (var ch in text)
        {
            if (!char.IsLetter(ch))
                continue;
            letters++;
            if (ch is >= '֐' and <= 'ࣿ' or >= 'יִ' and <= '﷿' or >= 'ﹰ' and <= '﻿')
                rightToLeft++;
        }

        return letters > 0 && rightToLeft * 2 > letters ? 0.65 : 1.0;
    }

    private static int CountVerticalMergeSpan(Table table, int restartRow, int gridColumn)
    {
        var span = 1;
        for (var rowIndex = restartRow + 1; rowIndex < table.Rows.Count; rowIndex++)
        {
            var continuation = TableGridProjection.At(table.Rows[rowIndex], gridColumn)?.Cell;
            if (continuation?.VerticalMerge == VerticalMergeState.Continue)
                span++;
            else
                break;
        }

        return span;
    }

    private static string? NormalizeHexColorOrNull(string? hex) =>
        string.IsNullOrWhiteSpace(hex) ? null : NormalizeHexColor(hex);

    private static string NormalizeHexColor(string hex)
    {
        var value = hex.Trim();
        if (value.StartsWith('#'))
            value = value[1..];
        if (value.Length == 8)
            value = value[2..];

        return value.Length == 6
            ? "#" + value.ToUpperInvariant()
            : value;
    }

    private static double RoundDip(double value) =>
        double.IsFinite(value) ? Math.Round(value, 3, MidpointRounding.AwayFromZero) : 0;

    private static double? PointsToRoundedDip(double? value) =>
        value is { } points ? RoundDip(PageLayout.PointsToDip(points)) : null;

    private static DocumentViewSurfacePlan BuildPrintSurfacePlan(
        PageSettings page,
        double availableWidthDip,
        DocumentViewLayoutOptions options,
        bool collapsePageBoundaries)
    {
        var pageWidthDip = Math.Max(options.MinPrintPageWidthDip, PageLayout.PointsToDip(page.WidthPt));
        var pageHeightDip = Math.Max(options.MinPrintPageHeightDip, PageLayout.PointsToDip(page.HeightPt));
        var (marginLeftDip, marginTopDip, marginRightDip, marginBottomDip) = PageLayout.MarginsDip(page);
        var pageLeftDip = Math.Max(options.MinHorizontalGutterDip, (availableWidthDip - pageWidthDip) / 2);
        var contentWidthDip = Math.Max(options.MinContentWidthDip, pageWidthDip - marginLeftDip - marginRightDip);
        var textAreaHeightDip = Math.Max(options.MinPrintTextAreaHeightDip, pageHeightDip - marginTopDip - marginBottomDip);
        var displayedPageHeightDip = collapsePageBoundaries ? textAreaHeightDip : pageHeightDip;
        var displayedMarginTopDip = collapsePageBoundaries ? 0 : marginTopDip;
        var displayedMarginBottomDip = collapsePageBoundaries ? 0 : marginBottomDip;
        var displayedPageGapDip = collapsePageBoundaries ? 0 : options.PageGapDip;

        return new DocumentViewSurfacePlan(
            DocumentViewLayoutKind.PrintLayout,
            pageWidthDip,
            displayedPageHeightDip,
            marginLeftDip,
            displayedMarginTopDip,
            marginRightDip,
            displayedMarginBottomDip,
            pageLeftDip,
            pageLeftDip + marginLeftDip,
            contentWidthDip,
            textAreaHeightDip,
            options.DeskPaddingDip,
            displayedPageGapDip);
    }

    private static DocumentViewSurfacePlan BuildWebSurfacePlan(
        double availableWidthDip,
        DocumentViewLayoutOptions options)
    {
        var columnWidthDip = Math.Min(availableWidthDip - 2 * options.WebInsetDip, options.WebMaxContentWidthDip);
        var pageWidthDip = Math.Max(options.MinPrintPageWidthDip, columnWidthDip);
        var contentWidthDip = Math.Max(options.MinContentWidthDip, columnWidthDip);

        return new DocumentViewSurfacePlan(
            DocumentViewLayoutKind.WebLayout,
            pageWidthDip,
            double.MaxValue / 2,
            0,
            options.WebInsetDip,
            0,
            options.WebInsetDip,
            options.WebInsetDip,
            options.WebInsetDip,
            contentWidthDip,
            double.MaxValue / 2,
            options.DeskPaddingDip,
            options.PageGapDip);
    }

    private static DocumentViewSurfacePlan BuildDraftSurfacePlan(
        double availableWidthDip,
        DocumentViewLayoutOptions options)
    {
        return new DocumentViewSurfacePlan(
            DocumentViewLayoutKind.Draft,
            Math.Max(options.MinPrintPageWidthDip, availableWidthDip - options.DraftInsetDip),
            double.MaxValue / 2,
            0,
            options.DraftInsetDip,
            0,
            options.DraftInsetDip,
            options.DraftInsetDip,
            options.DraftInsetDip,
            Math.Max(options.MinContentWidthDip, availableWidthDip - options.DraftInsetDip * 2),
            double.MaxValue / 2,
            options.DeskPaddingDip,
            options.PageGapDip);
    }
}
