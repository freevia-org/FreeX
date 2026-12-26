using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.DrawingInteraction;
using FreeX.App.Presentation.Drawing;
using FreeX.App.Presentation.Sparklines;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>
/// Per-edge border style for a printed cell block, mirroring the four cell border edges. Each edge
/// carries the model <see cref="BorderStyle"/> and a <see cref="PresentationRgb"/> color so a
/// renderer can draw the edge without consulting any model styling type.
/// </summary>
public readonly record struct PageBorderEdge(BorderStyle Style, PresentationRgb Color)
{
    /// <summary>An edge with no line.</summary>
    public static readonly PageBorderEdge None = new(BorderStyle.None, default);

    /// <summary>Whether this edge should be drawn.</summary>
    public bool IsVisible => Style != BorderStyle.None;
}

/// <summary>The four border edges resolved for one printed cell block.</summary>
public readonly record struct PageCellBorders(
    PageBorderEdge Top,
    PageBorderEdge Right,
    PageBorderEdge Bottom,
    PageBorderEdge Left)
{
    /// <summary>All edges absent.</summary>
    public static readonly PageCellBorders None = new(
        PageBorderEdge.None,
        PageBorderEdge.None,
        PageBorderEdge.None,
        PageBorderEdge.None);

    /// <summary>Whether any edge should be drawn.</summary>
    public bool HasAny => Top.IsVisible || Right.IsVisible || Bottom.IsVisible || Left.IsVisible;
}

/// <summary>
/// The resolved font for a printed run: family name plus weight/slant/size and color, in
/// device-independent units, carrying no platform font type.
/// </summary>
public readonly record struct PageTextFont(
    string FontFamily,
    double FontSize,
    bool Bold,
    bool Italic,
    PresentationRgb Color);

/// <summary>Horizontal placement of a run within its block.</summary>
public enum PageTextAlignment
{
    Left,
    Center,
    Right
}

/// <summary>
/// One printed cell drawn on the page: its pixel rectangle, the optional fill, the resolved display
/// text + font + horizontal alignment, the four border edges, and a vertically-centered text origin
/// (top-left of the text block, measured via the supplied text measurer) the renderer can draw from.
/// A merged cell is reported once as the anchor block, sized to span the merged region clipped to the
/// page. <see cref="Fill"/> and <see cref="Font"/>'s color already carry the cell's conditional-format
/// result merged over its raw style (see <see cref="ConditionalFormatRenderEvaluator"/>);
/// <see cref="DataBar"/>/<see cref="IconSet"/> carry the resolved data-bar/icon-set conditional format
/// (when the cell's highest-priority matching rule of that kind produced one) for preview and PDF
/// renderers to paint as separate overlays.
/// </summary>
public sealed record PageCellBlock(
    LayoutRect Bounds,
    uint Row,
    uint Column,
    PresentationRgb? Fill,
    string Text,
    PageTextFont Font,
    PageTextAlignment Alignment,
    PageCellBorders Borders,
    LayoutPoint TextOrigin,
    DataBarLayout? DataBar = null,
    IconSetResult? IconSet = null,
    bool HasValidationCircle = false)
{
    public CellGradientMaterializationPlan? FillGradient { get; init; }
    /// <summary>Resolved worksheet fill pattern and its print scale.</summary>
    public CellFillMaterializationPlan? FillPattern { get; init; }
    public double FillPatternScale { get; init; } = 1;

    /// <summary>Whether the icon gutter belongs on the right side of the cell.</summary>
    public bool IconIsRightToLeft { get; init; }
    /// <summary>The effective paragraph direction for plain cell text.</summary>
    public bool TextIsRightToLeft { get; init; }

    /// <summary>Individual outline segments for a merged cell, including style-only members.</summary>
    public IReadOnlyList<PageCellBorderSegment>? BorderSegments { get; init; }

    /// <summary>Diagonals span the full visible cell or merged rectangle.</summary>
    public IReadOnlyList<PageCellBorderSegment> DiagonalBorders { get; init; } = [];

    /// <summary>
    /// The printed layout of <see cref="Text"/> (lines, baselines, decorations, clip), planned by
    /// <see cref="PrintedCellTextLayoutPlanner"/> -- the same planner the PDF export uses -- in page
    /// pixels. Null when the cell has no text.
    /// </summary>
    public PrintedCellTextLayout? TextLayout { get; init; }
    public PrintedRichCellTextLayout? RichTextLayout { get; init; }
    public IReadOnlyList<PrintedCellTextDecoration> AccountingUnderlines { get; init; } = [];
}

/// <summary>A resolved border along one constituent cell of a merged range.</summary>
public readonly record struct PageCellBorderSegment(LayoutPoint Start, LayoutPoint End, PageBorderEdge Edge);

/// <summary>A single straight gridline segment between two pixel-space endpoints.</summary>
public readonly record struct PageGridLine(LayoutPoint Start, LayoutPoint End);

/// <summary>
/// One row or column heading cell: its pixel rectangle, the centered label (the column name such as
/// "A"/"AB", or the 1-based row number), and a vertically-centered text origin. Headings are only
/// produced when print-headings is on.
/// </summary>
public sealed record PageHeadingCell(LayoutRect Bounds, string Label, LayoutPoint TextOrigin)
{
    public double FontSize { get; init; } = PageContentRenderModelBuilder.PrintFontSize;
}

/// <summary>
/// One formatted text run within a header or footer band section.  Each run carries its own styling
/// that was decoded from the Excel format-code sequence (e.g. <c>&amp;B</c> bold, <c>&amp;I</c>
/// italic, <c>&amp;"Arial,Bold"</c> font override, <c>&amp;14</c> size, <c>&amp;Krrggbb</c> color).
/// Multiple runs are concatenated left-to-right to form the visible section text.
/// </summary>
public enum HeaderFooterScript
{
    Normal,
    Superscript,
    Subscript
}

public sealed record HeaderFooterFormattedRun(
    string Text,
    bool Bold,
    bool Italic,
    bool Underline,
    bool DoubleUnderline,
    bool Strikethrough,
    string? FontName,
    double? FontSize,
    PresentationRgb? Color,
    HeaderFooterScript Script = HeaderFooterScript.Normal)
{
    public double ResolveFontSize(double defaultSize) =>
        (FontSize ?? defaultSize) * (Script == HeaderFooterScript.Normal ? 1 : 0.65);

    public double ResolveBaselineShift(double defaultSize) => Script switch
    {
        HeaderFooterScript.Superscript => (FontSize ?? defaultSize) * 0.35,
        HeaderFooterScript.Subscript => -(FontSize ?? defaultSize) * 0.2,
        _ => 0
    };
}

/// <summary>
/// One header- or footer-band run: its pixel rectangle (one of the three left/center/right thirds),
/// the plain concatenated text (for sizing / PDF overlay), the formatted sub-runs that carry
/// per-run font/style overrides from Excel format codes, the horizontal alignment within the band,
/// and a vertically-centered text origin (top-left of the text block) the renderer can draw from.
/// </summary>
public sealed record PageHeaderFooterRun(
    LayoutRect Bounds,
    string Text,
    IReadOnlyList<HeaderFooterFormattedRun> FormattedRuns,
    PageTextAlignment Alignment,
    LayoutPoint TextOrigin)
{
    public IReadOnlyList<HeaderFooterTextSpan>? TextSpans { get; init; }
}

public sealed record HeaderFooterTextSpan(
    string Text, PageTextFont Font, double X, double Baseline, double Width,
    bool Underline, bool DoubleUnderline, bool Strikethrough);

/// <summary>
/// R168-presentation-preview-headerfooter-picture-1: one header/footer <c>&amp;G</c> picture resolved
/// into page-space geometry -- the rectangle
/// <see cref="WorksheetPrintHeaderFooterGeometryPlanner.ResolvePictureBounds"/> places it in (already
/// uniformly scaled to fit its section) plus the raw encoded image bytes a renderer paints directly,
/// so no platform image-decode type leaks through the portable model. Kept separate from
/// <see cref="PagePictureBlock"/>, which models a worksheet picture and carries an object Id and crop
/// fractions that a header/footer picture has neither of.
///
/// Before this, the render model dropped header/footer pictures entirely, so the Avalonia print
/// preview -- the only print preview on Linux/macOS -- showed a sheet's header/footer TEXT but never
/// its picture, and showed an ungrown band, disagreeing with the PDF that same platform exports.
/// </summary>
public sealed record PageHeaderFooterPictureBlock(
    LayoutRect Bounds,
    byte[] ImageBytes,
    string ContentType);

/// <summary>
/// One printed worksheet text box resolved into page-space geometry: the outer rectangle, the inner
/// text rectangle, resolved fill/outline colors, and the text/font the renderer can paint without
/// consulting the workbook model.
/// </summary>
public sealed record PageTextBoxBlock(
    Guid Id,
    LayoutRect Bounds,
    LayoutRect TextBounds,
    string Text,
    PresentationRgb? Fill,
    byte FillAlpha,
    // R91-commands-insert-object-5-1: null when the text box's line is explicitly suppressed
    // (TextBoxModel.OutlineHasNoFill) -- mirrors Fill's "no paint" convention instead of forcing a
    // border Excel never drew.
    PresentationRgb? Outline,
    double OutlineThickness,
    PageTextFont Font)
{
    public LayoutRect? BodyClip { get; init; }
    public IReadOnlyList<ResolvedShapeTextParagraph>? RichText { get; init; }
    public string? DefaultTextFamily { get; init; }
    public double TextScale { get; init; } = 1;
    public bool ForceBlackText { get; init; }
    public bool TextWrap { get; init; } = true;
    public double RotationDegrees { get; init; }
    public bool FlipHorizontal { get; init; }
    public bool FlipVertical { get; init; }
    public DrawingShapeTextHAlign HorizontalAlignment { get; init; }
    public DrawingShapeTextVAnchor VerticalAlignment { get; init; }
}

/// <summary>
/// One printed worksheet chart resolved into page-space geometry. This first portable object-layer
/// slice carries the chart object's page rectangle plus resolved chart-area colors and selectable text
/// overlays; platform renderers can paint a chart visual or a bounded placeholder without consulting
/// the worksheet for filtering or overlay placement.
/// </summary>
public sealed record PageChartBlock(
    Guid Id,
    LayoutRect Bounds,
    PresentationRgb? Fill,
    PresentationRgb Outline,
    double OutlineThickness,
    IReadOnlyList<PrintChartTextOverlayPlan> TextOverlays)
{
    /// <summary>The printable body on this page when a worksheet chart crosses a page boundary.</summary>
    public LayoutRect? BodyClip { get; init; }
}

/// <summary>
/// One printed worksheet picture (Insert &gt; Pictures, or a Paste Special &gt; Picture snapshot)
/// resolved into page-space geometry: its pixel rectangle, the crop fractions to
/// apply against the full decoded image (see <see cref="PictureCropRatios"/> -- 0.0-1.0 cut from
/// each edge, matching <c>PictureModel.CropLeft/Top/Right/Bottom</c>), and the raw encoded image
/// bytes + content type for raster pictures, or a <see cref="DrawingPictureGrid"/> for a cell-range
/// snapshot. No platform image-decode type leaks through the portable model.
/// </summary>
public sealed record PagePictureBlock(
    Guid Id,
    LayoutRect Bounds,
    PictureCropRatios Crop,
    byte[] ImageBytes,
    string ContentType)
{
    /// <summary>Cached presentation of an imported OLE object, when this block represents one.</summary>
    public OleObjectPreviewPlan? OlePreview { get; init; }
    public double RotationDegrees { get; init; }
    public bool FlipHorizontal { get; init; }
    public bool FlipVertical { get; init; }
    public LayoutRect? BodyClip { get; init; }

    /// <summary>Per-cell data for a non-linked Paste Special &gt; Picture range snapshot.</summary>
    public DrawingPictureGrid? CellRangeSnapshot { get; init; }

    /// <summary>Reading direction of the sheet containing the picture, for General-aligned snapshot text.</summary>
    public bool IsRightToLeft { get; init; }
}

/// <summary>
/// One "As displayed on sheet" comment annotation resolved into page-space geometry. The host only
/// chooses native brushes/fonts and paints the indicator triangle, box, and text.
/// </summary>
public sealed record PageDisplayedCommentBlock(
    CellCommentDisplayKind Kind,
    string Text,
    IReadOnlyList<LayoutPoint> IndicatorPoints,
    LayoutRect Bounds);

/// <summary>
/// One sparkline anchored to a printed worksheet cell. Its bounds already include the desktop
/// renderer's three-DIP cell inset; shared value and axis-scale data let each preview renderer paint
/// the same line/column/win-loss geometry and markers as the interactive grid and printed output.
/// </summary>
public sealed record PageSparklineBlock(
    SparklineModel Sparkline,
    IReadOnlyList<double> Values,
    LayoutRect Bounds,
    SparklineAxisScale AxisScale,
    IReadOnlyList<double>? DateAxisPositions = null);

/// <summary>
/// The complete, backend-agnostic content of one printed page: the page rectangle, the printable
/// area inset by margins, and ordered render instructions a renderer paints in list order (fills,
/// gridlines, the outer grid border, headings, cell text/borders, charts, pictures, text boxes, and
/// the header/footer bands). All geometry is in device-independent units (96 dpi) with origin top-left, y growing
/// downward.
/// </summary>
public sealed record PageContentLayout(
    int PageNumber,
    LayoutRect PageBounds,
    LayoutRect PrintableArea,
    LayoutRect GridBounds,
    IReadOnlyList<PageCellBlock> Cells,
    IReadOnlyList<PageGridLine> GridLines,
    IReadOnlyList<PageHeadingCell> ColumnHeadings,
    IReadOnlyList<PageHeadingCell> RowHeadings,
    IReadOnlyList<PageChartBlock> Charts,
    IReadOnlyList<PageTextBoxBlock> TextBoxes,
    IReadOnlyList<PageHeaderFooterRun> HeaderRuns,
    IReadOnlyList<PageHeaderFooterRun> FooterRuns,
    IReadOnlyList<PagePictureBlock> Pictures,
    IReadOnlyList<PageDisplayedCommentBlock> Comments,
    IReadOnlyList<PageHeaderFooterPictureBlock>? HeaderFooterPictures = null)
{
    /// <summary>Printable worksheet shapes resolved for this page.</summary>
    public IReadOnlyList<PageShapeBlock> Shapes { get; init; } = [];
    public IReadOnlyList<PageOleObjectBlock> OleObjects { get; init; } = [];
    public IReadOnlyList<PageFormControlBlock> FormControls { get; init; } = [];
    /// <summary>Back-to-front worksheet object order for the drawing layer.</summary>
    public IReadOnlyList<DrawingObjectZOrderEntry> DrawingOrder { get; init; } = [];

    /// <summary>In-cell sparklines anchored within this printed page.</summary>
    public IReadOnlyList<PageSparklineBlock> Sparklines { get; init; } = [];

    /// <summary>Page Setup > Sheet > Black and white: gridlines print black, like the PDF export.</summary>
    public bool PrintBlackAndWhite { get; init; }

    /// <summary>Returns the visible page objects in worksheet order, adding unspecified objects deterministically.</summary>
    public IReadOnlyList<DrawingObjectZOrderEntry> GetDrawingOrder()
    {
        var present = Charts.Select(item => new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Chart, item.Id))
            .Concat(Shapes.Select(item => new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, item.Id)))
            .Concat(Pictures.Select(item => new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Picture, item.Id)))
            .Concat(TextBoxes.Select(item => new DrawingObjectZOrderEntry(SelectionPaneObjectKind.TextBox, item.Id)))
            .Concat(OleObjects.Select(item => new DrawingObjectZOrderEntry(SelectionPaneObjectKind.OleObject, item.Id))).ToArray();
        var remaining = present.ToHashSet();
        var result = new List<DrawingObjectZOrderEntry>(present.Length);
        foreach (var entry in DrawingOrder.Concat(present))
            if (remaining.Remove(entry)) result.Add(entry);
        return result;
    }

    /// <summary>
    /// R168-presentation-preview-headerfooter-picture-1: the header/footer <c>&amp;G</c> pictures on
    /// this page, painted with the header/footer bands (never empty-vs-null for a consumer to
    /// distinguish -- an omitted list simply means "none on this page").
    /// </summary>
    public IReadOnlyList<PageHeaderFooterPictureBlock> HeaderFooterPictureBlocks =>
        HeaderFooterPictures ?? [];

    public bool PrintGridlines => GridLines.Count > 0;
    public bool PrintHeadings => ColumnHeadings.Count > 0 || RowHeadings.Count > 0;
}
