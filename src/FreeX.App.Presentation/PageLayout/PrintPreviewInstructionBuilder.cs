using Free.Shared.Drawing.ConditionalFormatting;
using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.Text;
using FreeX.App.Presentation;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.DrawingInteraction;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Rendering;
using FreeX.App.Presentation.Sparklines;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>
/// Non-UI glue between the portable <see cref="PageContentLayout"/> and a print-preview
/// canvas. It flattens one page's ordered render instructions (page background, cell fills, gridlines,
/// per-edge cell borders, cell/chart/heading/header-footer text) into a renderer-agnostic, ordered list of
/// paint primitives (filled rectangles, line segments, positioned text runs). Renderer code only
/// turns each primitive into platform controls, so all of the layout-to-primitive math is unit-tested
/// directly without a running UI.
///
/// It also owns the page-enumeration / navigation math (page count from the pagination plan plus
/// clamped prev/next stepping) so the window's Prev/Next buttons stay in range without UI state logic.
/// </summary>

/// <summary>The kind of paint primitive a <see cref="PrintPreviewPaintInstruction"/> represents.</summary>
public enum PrintPreviewPaintKind
{
    /// <summary>A filled (and optionally unfilled) rectangle: page background or a cell fill.</summary>
    Rectangle,

    /// <summary>A single straight stroked line: a gridline or one cell-border edge.</summary>
    Line,

    /// <summary>A positioned single-line text run: cell text, a heading label, or a header/footer band.</summary>
    Text,

    /// <summary>
    /// R96-render-cf-databar-iconset-preview-1: a filled (and optionally outlined) ellipse -- the
    /// traffic-light / sign / symbol dot glyph of an icon-set conditional format, and the full-disc
    /// fallback WorkbookPdfContentBuilder's PDF path also uses for the Quarter style's pie wedge.
    /// </summary>
    Ellipse,

    /// <summary>
    /// R96-render-cf-databar-iconset-preview-1: a closed, filled (and optionally outlined) polygon --
    /// the arrow / flag / rating-bar / star icon-set glyph shapes.
    /// </summary>
    Polygon,

    /// <summary>
    /// An encoded raster image (PNG/JPEG bytes) painted into a rectangle, with optional worksheet
    /// crop fractions. A backend that cannot decode the bytes should fall back to the same neutral
    /// <see cref="PrintPreviewInstructionBuilder.PicturePlaceholderFill"/> box.
    /// </summary>
    Image,

    /// <summary>A cell-range Paste Special picture carrying a grid of copied cell snapshots.</summary>
    CellRangeSnapshot,

    /// <summary>Worksheet shape geometry, clipped to the printed grid.</summary>
    Shape,

    /// <summary>A worksheet chart object, which a platform renderer may paint as a full chart visual.</summary>
    Chart,
}

/// <summary>
/// One backend-agnostic paint primitive. Only the fields relevant to <see cref="Kind"/> are populated;
/// the rest carry their defaults. Colors are <see cref="PresentationRgb"/> so no platform color type
/// leaks through; a null <see cref="Fill"/>/<see cref="Stroke"/> means "do not paint that aspect".
/// </summary>
public sealed record PreviewTextSource(int GroupIndex, string Text, int Offset);

public readonly record struct PrintPreviewPaintInstruction(
    PrintPreviewPaintKind Kind,
    double X1,
    double Y1,
    double X2,
    double Y2,
    PresentationRgb? Fill,
    PresentationRgb? Stroke,
    double StrokeThickness,
    string Text,
    PageTextFont Font,
    PageTextAlignment Alignment,
    IReadOnlyList<LayoutPoint>? Points = null,
    byte[]? ImageBytes = null,
    string ImageContentType = "")
{
    public PageShapeBlock? ShapeBlock { get; init; }
    public PagePictureBlock? PictureBlock { get; init; }
    public PageOleObjectBlock? OleObjectBlock { get; init; }
    public PageTextBoxBlock? TextBoxBlock { get; init; }
    /// <summary>Text painted by a drawing visual that remains available for preview search and selection.</summary>
    public bool SearchOnly { get; init; }
    /// <summary>A complete paragraph that must be shaped together for bidirectional text.</summary>
    public ResolvedShapeTextParagraph? RichParagraph { get; init; }
    public bool TextRightToLeft { get; init; }
    public bool ForceBlackText { get; init; }
    public double TextScale { get; init; }
    public LayoutRect ShapeClip { get; init; }
    public PageChartBlock? ChartBlock { get; init; }
    public PictureCropRatios? ImageCrop { get; init; }
    public DrawingPictureGrid? CellRangeSnapshot { get; init; }
    public bool CellRangeSnapshotIsRightToLeft { get; init; }
    /// <summary>Dash lengths relative to the stroke thickness.</summary>
    public IReadOnlyList<double>? StrokeDash { get; init; }
    public CellGradientMaterializationPlan? CellFillGradient { get; init; }
    public CellFillMaterializationPlan? CellFillPattern { get; init; }
    public double CellFillPatternScale { get; init; }
    public bool DataBarGradient { get; init; }
    public bool DataBarIsNegative { get; init; }
    public bool DataBarIsRightToLeft { get; init; }

    /// <summary>
    /// For a printed cell-text line: the baseline's y. A renderer places the run so its font's
    /// baseline lands here (the PDF export draws the same line at the same baseline), rather than
    /// using <see cref="Top"/>, which is only the approximate top of the line box.
    /// </summary>
    public double? Baseline { get; init; }

    /// <summary>Clockwise rotation in page coordinates for a positioned text run.</summary>
    public double RotationDegrees { get; init; }

    /// <summary>
    /// When set, the text run or line is clipped to this rectangle (cell text that would otherwise
    /// cross its cell, or the empty neighbors it spills into).
    /// </summary>
    public LayoutRect? Clip { get; init; }

    public PreviewTextSource? TextSource { get; init; }
    public LayoutPoint? TextBoxRotationCenter { get; init; }
    public bool TextBoxFlipHorizontal { get; init; }
    public bool TextBoxFlipVertical { get; init; }
    public LayoutRect? TextBoxTextClip { get; init; }
    /// <summary>
    /// An encoded raster image painted into <paramref name="bounds"/>. The bytes are passed through
    /// untouched (no platform image type leaks into this model); a backend paints them with its decoder.
    /// </summary>
    public static PrintPreviewPaintInstruction Image(
        LayoutRect bounds,
        byte[] imageBytes,
        string contentType,
        PictureCropRatios? crop = null) =>
        new(
            PrintPreviewPaintKind.Image,
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            null,
            null,
            0,
            "",
            default,
            PageTextAlignment.Left,
            null,
            imageBytes,
            contentType)
        {
            ImageCrop = crop,
        };

    public static PrintPreviewPaintInstruction PictureSnapshot(
        LayoutRect bounds,
        DrawingPictureGrid grid,
        bool isRightToLeft) =>
        new(
            PrintPreviewPaintKind.CellRangeSnapshot,
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            null,
            null,
            0,
            string.Empty,
            default,
            PageTextAlignment.Left)
        {
            CellRangeSnapshot = grid,
            CellRangeSnapshotIsRightToLeft = isRightToLeft,
        };

    /// <summary>A filled/outlined rectangle from a top-left corner plus size.</summary>
    public static PrintPreviewPaintInstruction Rectangle(
        LayoutRect bounds,
        PresentationRgb? fill,
        PresentationRgb? stroke = null,
        double strokeThickness = 0) =>
        new(
            PrintPreviewPaintKind.Rectangle,
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            fill,
            stroke,
            strokeThickness,
            "",
            default,
            PageTextAlignment.Left);

    /// <summary>A filled/outlined ellipse from a top-left corner plus size.</summary>
    public static PrintPreviewPaintInstruction Ellipse(
        LayoutRect bounds,
        PresentationRgb? fill,
        PresentationRgb? stroke = null,
        double strokeThickness = 0) =>
        new(
            PrintPreviewPaintKind.Ellipse,
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            fill,
            stroke,
            strokeThickness,
            "",
            default,
            PageTextAlignment.Left);

    /// <summary>A closed, filled/outlined polygon through <paramref name="points"/>.</summary>
    public static PrintPreviewPaintInstruction Polygon(
        IReadOnlyList<LayoutPoint> points,
        PresentationRgb? fill,
        PresentationRgb? stroke = null,
        double strokeThickness = 0) =>
        new(
            PrintPreviewPaintKind.Polygon,
            0,
            0,
            0,
            0,
            fill,
            stroke,
            strokeThickness,
            "",
            default,
            PageTextAlignment.Left,
            points);

    /// <summary>A stroked line segment between two points.</summary>
    public static PrintPreviewPaintInstruction Line(
        LayoutPoint start,
        LayoutPoint end,
        PresentationRgb stroke,
        double strokeThickness) =>
        new(
            PrintPreviewPaintKind.Line,
            start.X,
            start.Y,
            end.X,
            end.Y,
            null,
            stroke,
            strokeThickness,
            "",
            default,
            PageTextAlignment.Left);

    /// <summary>A text run whose top-left origin is (<paramref name="origin"/>), laid out in a box of the given width.</summary>
    public static PrintPreviewPaintInstruction TextRun(
        LayoutPoint origin,
        double width,
        string text,
        PageTextFont font,
        PageTextAlignment alignment) =>
        new(
            PrintPreviewPaintKind.Text,
            origin.X,
            origin.Y,
            width,
            0,
            null,
            null,
            0,
            text,
            font,
            alignment);

    /// <summary>Rectangle top-left X (or line start X, or text origin X).</summary>
    public double Left => X1;

    /// <summary>Rectangle top-left Y (or line start Y, or text origin Y).</summary>
    public double Top => Y1;

    /// <summary>Rectangle width (or text box width).</summary>
    public double Width => X2;

    /// <summary>Rectangle height.</summary>
    public double Height => Y2;
}

/// <summary>The flattened paint primitives for one preview page plus the page rectangle to size the surface.</summary>
public sealed record PrintPreviewPagePainting(
    int PageNumber,
    LayoutRect PageBounds,
    IReadOnlyList<PrintPreviewPaintInstruction> Instructions);

public static class PrintPreviewInstructionBuilder
{
    /// <summary>Stroke color for printed gridlines, matching the source print renderer's light gray.</summary>
    public static readonly PresentationRgb GridLineColor = new(208, 208, 208);

    /// <summary>Fill behind row/column headings, mirroring the page-content builder's heading band.</summary>
    public static readonly PresentationRgb HeadingFill = PageContentRenderModelBuilder.HeadingFill;
    public static readonly PresentationRgb HeadingBorder = new(211, 211, 211);

    /// <summary>Black text for headings and (default) header/footer bands.</summary>
    public static readonly PresentationRgb HeadingTextColor = new(0, 0, 0);

    /// <summary>White page background painted under every page.</summary>
    public static readonly PresentationRgb PageBackground = new(255, 255, 255);

    /// <summary>
    /// Neutral gray bounded-box fill used when a worksheet or header/footer picture has no decodable
    /// image bytes. Valid pictures are carried through the image paint primitive and rendered as images.
    /// </summary>
    public static readonly PresentationRgb PicturePlaceholderFill = new(225, 225, 225);

    /// <summary>Font used for heading labels and header/footer bands, matching the page-content builder.</summary>
    public static readonly PageTextFont BandFont = new(
        PageContentRenderModelBuilder.PrintFontFamily,
        PageContentRenderModelBuilder.PrintFontSize,
        Bold: false,
        Italic: false,
        HeadingTextColor);

    /// <summary>
    /// Flattens one page's <see cref="PageContentLayout"/> into an ordered list of paint primitives.
    /// Paint order mirrors the source print renderer: page background, heading band fills, cell fills,
    /// gridlines, cell border edges, cell text, charts, text boxes, header/footer bands, and comments.
    /// </summary>
    public static PrintPreviewPagePainting Build(WorksheetPrintPageContentPlan plan, ITextMeasurer? textMeasurer = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return Build(plan.PortableLayout, plan.Comments.PreviewInstructions, textMeasurer) with { PageBounds = plan.Transform.PageClip };
    }

    public static PrintPreviewPagePainting Build(PageContentLayout layout, ITextMeasurer? textMeasurer = null) => Build(layout, [], textMeasurer);

    private static PrintPreviewPagePainting Build(
        PageContentLayout layout,
        IReadOnlyList<PrintPreviewPaintInstruction> commentInstructions,
        ITextMeasurer? textMeasurer)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var instructions = new List<PrintPreviewPaintInstruction>();

        // 1. Page background.
        instructions.Add(PrintPreviewPaintInstruction.Rectangle(layout.PageBounds, PageBackground));

        // 2. Heading band fills (behind heading labels), painted before content like the source renderer.
        // The blank corner shares the row gutter width and column band height.
        if (layout.RowHeadings.Count > 0 && layout.ColumnHeadings.Count > 0)
        {
            var row = layout.RowHeadings[0].Bounds;
            var column = layout.ColumnHeadings[0].Bounds;
            var corner = new LayoutRect(row.Left, column.Top, row.Width, column.Height);
            instructions.Add(PrintPreviewPaintInstruction.Rectangle(corner, HeadingFill, HeadingBorder, 0.5));
        }
        foreach (var heading in layout.ColumnHeadings)
            instructions.Add(PrintPreviewPaintInstruction.Rectangle(heading.Bounds, HeadingFill, HeadingBorder, 0.5));
        foreach (var heading in layout.RowHeadings)
            instructions.Add(PrintPreviewPaintInstruction.Rectangle(heading.Bounds, HeadingFill, HeadingBorder, 0.5));

        // 3. Cell fills.
        foreach (var cell in layout.Cells)
        {
            if (cell.FillGradient is { } gradient)
                instructions.Add(PrintPreviewPaintInstruction.Rectangle(cell.Bounds, null) with { CellFillGradient = gradient });
            else if (cell.Fill is { } fill)
                instructions.Add(PrintPreviewPaintInstruction.Rectangle(cell.Bounds, fill));
            if (cell.FillPattern is { Pattern.Kind: not CellFillPatternPlanKind.None } pattern)
                AddCellFillPattern(instructions, cell.Bounds, cell.Fill, pattern, cell.FillPatternScale, cell.FillGradient is not null);
        }

        // 3b. Data-bar / icon-set conditional-format overlays, painted over the cell fill and under
        // gridlines/text -- matching WorkbookPdfContentBuilder.BuildPageWithPageSetup's PDF paint order
        // (R96-render-cf-databar-iconset-1). Before this step no print-preview renderer painted
        // PageCellBlock.DataBar/IconSet at all (see that record's doc comment); the shared
        // PageContentRenderModelBuilder already computed both, so the state was silently dropped only
        // here (R96-render-cf-databar-iconset-preview-1).
        foreach (var cell in layout.Cells)
        {
            if (!layout.PrintBlackAndWhite && cell.DataBar is { } dataBar)
                AddDataBar(instructions, dataBar, cell.Bounds);
            if (!layout.PrintBlackAndWhite && cell.IconSet is { } iconSet)
                AddIconSet(instructions, iconSet, cell.Bounds, cell.IconIsRightToLeft);
        }

        // 3c. In-cell sparklines sit over the fills/conditional-format marks and under printed
        // gridlines, borders, and text, matching the desktop print renderer's cell paint order.
        foreach (var sparkline in layout.Sparklines)
            AddSparkline(instructions, sparkline, layout.PrintBlackAndWhite);

        // 4. Gridlines.
        var gridLineColor = layout.PrintBlackAndWhite ? HeadingTextColor : GridLineColor;
        foreach (var line in layout.GridLines)
            instructions.Add(PrintPreviewPaintInstruction.Line(line.Start, line.End, gridLineColor, 1));

        // 5. Cell border edges (each visible edge as its own line so clipped edges are skipped).
        foreach (var cell in layout.Cells)
            AddCellBorders(instructions, cell);

        // 6. Heading text.
        foreach (var heading in layout.ColumnHeadings)
            instructions.Add(PrintPreviewPaintInstruction.TextRun(
                heading.TextOrigin, heading.Bounds.Width, heading.Label, BandFont with { FontSize = heading.FontSize }, PageTextAlignment.Center));
        foreach (var heading in layout.RowHeadings)
            instructions.Add(PrintPreviewPaintInstruction.TextRun(
                heading.TextOrigin, heading.Bounds.Width, heading.Label, BandFont with { FontSize = heading.FontSize }, PageTextAlignment.Center));

        // 7. Cell text. The WPF print renderer draws printed cell text from the left inset,
        // so preview instructions normalize cell runs to that renderer-compatible alignment.
        foreach (var cell in layout.Cells)
        {
            if (cell.TextLayout is { } textLayout)
                AddCellTextLayout(instructions, cell, textLayout);
            else if (!string.IsNullOrEmpty(cell.Text))
                instructions.Add(PrintPreviewPaintInstruction.TextRun(
                    cell.TextOrigin, cell.Bounds.Width, cell.Text, cell.Font, PageTextAlignment.Left)
                    with { TextRightToLeft = cell.TextIsRightToLeft });
            foreach (var stroke in cell.AccountingUnderlines)
                instructions.Add(PrintPreviewPaintInstruction.Line(new(stroke.X1, stroke.Y),
                    new(stroke.X2, stroke.Y), cell.Font.Color, stroke.Thickness));
        }

        // 7b. Data Validation circles are a print-visible overlay above cell text and gridlines.
        foreach (var cell in layout.Cells)
        {
            if (!cell.HasValidationCircle)
                continue;

            instructions.Add(PrintPreviewPaintInstruction.Ellipse(
                ValidationCircleLayoutPlanner.CalculateEllipseBounds(cell.Bounds),
                fill: null,
                ValidationCircleLayoutPlanner.StrokeColor,
                ValidationCircleLayoutPlanner.StrokeThickness));
        }

        var shapes = layout.Shapes.ToDictionary(item => item.Id);
        var charts = layout.Charts.ToDictionary(item => item.Id);
        var pictures = layout.Pictures.ToDictionary(item => item.Id);
        var oleObjects = layout.OleObjects.ToDictionary(item => item.Id);
        var textBoxes = layout.TextBoxes.ToDictionary(item => item.Id);
        foreach (var entry in layout.GetDrawingOrder())
        {
            switch (entry.Kind)
            {
                case SelectionPaneObjectKind.Shape when shapes.TryGetValue(entry.Id, out var shape):
                    instructions.Add(new PrintPreviewPaintInstruction(PrintPreviewPaintKind.Shape, 0, 0, 0, 0,
                        null, null, 0, "", default, PageTextAlignment.Left) { ShapeBlock = shape, ShapeClip = shape.BodyClip });
                    AddShapeSearchText(instructions, shape, textMeasurer);
                    break;
                case SelectionPaneObjectKind.Chart when charts.TryGetValue(entry.Id, out var chart):
                    instructions.Add(new PrintPreviewPaintInstruction(
                        PrintPreviewPaintKind.Chart,
                        chart.Bounds.Left,
                        chart.Bounds.Top,
                        chart.Bounds.Width,
                        chart.Bounds.Height,
                        chart.Fill,
                        chart.Outline,
                        chart.OutlineThickness,
                        "",
                        default,
                        PageTextAlignment.Left)
                    {
                        ChartBlock = chart,
                    });
                    // Keep the backend-neutral primitives for PDF export and text search. UI
                    // renderers that support full charts can skip these when the chart succeeds.
                    instructions.Add(PrintPreviewPaintInstruction.Rectangle(
                        chart.Bounds, chart.Fill, chart.Outline, chart.OutlineThickness) with { ChartBlock = chart, Clip = chart.BodyClip });
                    foreach (var overlay in chart.TextOverlays)
                    {
                        if (!string.IsNullOrEmpty(overlay.Text))
                        {
                            var text = PrintPreviewPaintInstruction.TextRun(
                                new LayoutPoint(overlay.X, overlay.Y),
                                chart.Bounds.Width,
                                overlay.Text,
                                new PageTextFont(PrintChartTextOverlayPlanner.FontFamily, overlay.FontSize, overlay.Bold, overlay.Italic, overlay.Color),
                                PageTextAlignment.Left) with { ChartBlock = chart, Clip = chart.BodyClip };
                            if (Math.Abs(overlay.RotationDegrees) >= 0.01)
                            {
                                // Rotate around the overlay's top-left corner, as the PDF renderer does.
                                var radians = overlay.RotationDegrees * Math.PI / 180;
                                var baselineX = overlay.X - Math.Sin(radians) * overlay.FontSize;
                                var baselineY = overlay.Y + Math.Cos(radians) * overlay.FontSize;
                                text = text with
                                {
                                    X1 = baselineX,
                                    Y1 = baselineY - overlay.FontSize * PrintedCellTextLayoutPlanner.AscentRatio,
                                    Baseline = baselineY,
                                    RotationDegrees = overlay.RotationDegrees
                                };
                            }
                            instructions.Add(text);
                        }
                    }
                    break;
                case SelectionPaneObjectKind.OleObject when oleObjects.TryGetValue(entry.Id, out var ole):
                    // Cached OLE previews share the image paint path and retain their page clip.
                    instructions.Add(PrintPreviewPaintInstruction.Image(ole.Bounds, [], "application/x-ole-preview")
                        with { OleObjectBlock = ole, Clip = ole.BodyClip });
                    break;
                case SelectionPaneObjectKind.Picture when pictures.TryGetValue(entry.Id, out var picture):
                    var pictureInstruction = picture.CellRangeSnapshot is { } snapshot
                        ? PrintPreviewPaintInstruction.PictureSnapshot(picture.Bounds, snapshot, picture.IsRightToLeft)
                        : PrintPreviewPaintInstruction.Image(picture.Bounds, picture.ImageBytes, picture.ContentType, picture.Crop);
                    instructions.Add(pictureInstruction with { PictureBlock = picture });
                    break;
                case SelectionPaneObjectKind.TextBox when textBoxes.TryGetValue(entry.Id, out var textBox):
                    instructions.Add(PrintPreviewPaintInstruction.Rectangle(textBox.Bounds, textBox.Fill, textBox.Outline, textBox.OutlineThickness)
                        with { TextBoxBlock = textBox });
                    if (textBox.RichText is { } richText && textMeasurer is not null)
                        AddRichTextBoxText(instructions, textBox, richText, textMeasurer);
                    else if (!string.IsNullOrEmpty(textBox.Text))
                        instructions.Add(PrintPreviewPaintInstruction.TextRun(new LayoutPoint(textBox.TextBounds.Left, textBox.TextBounds.Top),
                            textBox.TextBounds.Width, textBox.Text,
                            textBox.ForceBlackText ? textBox.Font with { Color = new PresentationRgb(0, 0, 0) } : textBox.Font,
                            textBox.HorizontalAlignment switch
                            {
                                DrawingShapeTextHAlign.Center => PageTextAlignment.Center,
                                DrawingShapeTextHAlign.Right => PageTextAlignment.Right,
                                _ => PageTextAlignment.Left
                            }) with { TextBoxBlock = textBox });
                    break;
            }
        }

        foreach (var control in layout.FormControls)
            instructions.AddRange(PrintFormControlPlanner.BuildInstructions(control, layout.PrintBlackAndWhite));

        // 11. Header / footer bands -- pictures first, then the band text beside them.
        // R168-presentation-preview-headerfooter-picture-1: the render model used to drop header/
        // footer pictures entirely, so this preview showed the band's text and nothing else. Unlike
        // the worksheet-picture step above, these are painted as the real image: the bounds come from
        // the same shared planner the print and PDF paths use, so the preview shows what will print.
        foreach (var picture in layout.HeaderFooterPictureBlocks)
            instructions.Add(PrintPreviewPaintInstruction.Image(
                picture.Bounds, picture.ImageBytes, picture.ContentType));

        foreach (var run in layout.HeaderRuns.Concat(layout.FooterRuns))
            AddHeaderFooterText(instructions, run);

        // Comments are painted over the worksheet and its other drawing layers.
        instructions.AddRange(commentInstructions);
        return new PrintPreviewPagePainting(layout.PageNumber, layout.PageBounds, instructions);
    }

    /// <summary>Gray (96,96,96) icon-set outline stroke, matching WorkbookPdfContentBuilder's CfIconOutlineColor.</summary>
    private static readonly PresentationRgb CfIconOutlineColor = new(96, 96, 96);

    /// <summary>Opaque white, used for the icon glyphs' white overlay strokes/fills.</summary>
    private static readonly PresentationRgb CfIconWhite = new(255, 255, 255);

    private static readonly CellColor SparklineDefaultSeriesColor = new(33, 115, 70);
    private static readonly CellColor SparklineDefaultNegativeColor = new(192, 0, 0);
    private static readonly CellColor SparklineDefaultAxisColor = new(0, 0, 0);
    private static readonly CellColor SparklineDefaultHighColor = new(216, 0, 0);
    private static readonly CellColor SparklineDefaultLowColor = new(216, 0, 0);
    private static readonly CellColor SparklineDefaultFirstColor = new(33, 115, 70);
    private static readonly CellColor SparklineDefaultLastColor = new(33, 115, 70);

    /// <summary>
    /// Draws one cell's data bar into its cell rect, reusing the same portable
    /// <see cref="ConditionalDataBarLayoutPlanner"/> geometry WorkbookPdfContentBuilder's PDF path draws
    /// with (R96-render-cf-databar-iconset-1) so the preview bar matches the PDF bar exactly. Does
    /// nothing if the bar would be empty.
    /// </summary>
    /// <summary>
    /// Emits a cell's printed text the way the PDF export draws it: one run per wrapped line at its
    /// planned baseline, the underline/strikethrough strokes, and the clip when the text would
    /// otherwise cross its cell.
    /// </summary>
    private static void AddHeaderFooterText(List<PrintPreviewPaintInstruction> instructions, PageHeaderFooterRun run)
    {
        if (run.TextSpans is not { } spans)
        {
            instructions.Add(PrintPreviewPaintInstruction.TextRun(
                run.TextOrigin, run.Bounds.Width, run.Text, BandFont, run.Alignment));
            return;
        }

        foreach (var span in spans)
        {
            instructions.Add(PrintPreviewPaintInstruction.TextRun(
                new LayoutPoint(span.X, span.Baseline - span.Font.FontSize * PrintedCellTextLayoutPlanner.AscentRatio),
                span.Width, span.Text, span.Font, PageTextAlignment.Left) with { Baseline = span.Baseline });
            var thickness = Math.Max(0.5, span.Font.FontSize / 16);
            void Decoration(double y) => instructions.Add(PrintPreviewPaintInstruction.Line(
                new(span.X, y), new(span.X + span.Width, y), span.Font.Color, thickness));
            if (span.Underline || span.DoubleUnderline)
            {
                Decoration(span.Baseline + span.Font.FontSize * 0.1);
                if (span.DoubleUnderline)
                    Decoration(span.Baseline + span.Font.FontSize * 0.1 + thickness * 2.5);
            }
            if (span.Strikethrough)
                Decoration(span.Baseline - span.Font.FontSize * 0.3);
        }
    }

    private static void AddSparkline(List<PrintPreviewPaintInstruction> instructions, PageSparklineBlock block, bool blackAndWhite)
    {
        PresentationRgb PrintColor(CellColor color) =>
            blackAndWhite ? new PresentationRgb(0, 0, 0) : PresentationRgb.FromCellColor(color);

        var model = block.Sparkline;
        var values = block.Values;
        var bounds = block.Bounds;
        if (values.Count == 0)
            return;

        var series = model.SeriesColor ?? SparklineDefaultSeriesColor;
        if (model.ShowAxis && SparklineAxisLinePlanner.ResolveY(model.Kind, values, bounds,
                block.AxisScale.Minimum, block.AxisScale.Maximum) is { } axisY)
            instructions.Add(PrintPreviewPaintInstruction.Line(new(bounds.Left, axisY), new(bounds.Right, axisY),
                PrintColor(model.AxisColor ?? SparklineDefaultAxisColor), 0.75) with { Clip = bounds });

        if (model.Kind == SparklineKind.Line)
        {
            var line = SparklineLayoutEngine.CalculateLineLayout(model, values, bounds,
                block.AxisScale.Minimum, block.AxisScale.Maximum, block.DateAxisPositions);
            var color = PrintColor(series);
            var thickness = (model.LineWeight ?? 0.75) * (96.0 / 72.0);
            foreach (var segment in line.Segments)
                instructions.Add(PrintPreviewPaintInstruction.Line(segment.Start, segment.End, color, thickness) with { Clip = bounds });
            if (line.SinglePoint is { } point)
                AddSparklineDot(instructions, point, 1.5, color, bounds);
            var points = SparklineLayoutEngine.GetLinePoints(model, values, bounds,
                block.AxisScale.Minimum, block.AxisScale.Maximum, block.DateAxisPositions);
            var markerColors = SparklineLineMarkerColorPlanner.Resolve(model, values);
            foreach (var (index, pointAt) in points)
            {
                if (markerColors[index] is { } markerColor)
                    AddSparklineDot(instructions, pointAt, 2, PrintColor(markerColor), bounds);
            }
            return;
        }

        var negative = model.ShowNegativePoints ? model.NegativeColor ?? SparklineDefaultNegativeColor : series;
        var colors = SparklineColumnColorPlanner.ResolveBarColors(model, values, series, negative,
            model.HighPointColor ?? SparklineDefaultHighColor, model.LowPointColor ?? SparklineDefaultLowColor,
            model.FirstPointColor ?? SparklineDefaultFirstColor, model.LastPointColor ?? SparklineDefaultLastColor);
        var bars = SparklineLayoutEngine.CalculateColumnLayout(
            model, values, bounds, block.AxisScale.MaximumAbsolute, block.DateAxisPositions,
            block.AxisScale.Minimum, block.AxisScale.Maximum);
        for (var i = 0; i < Math.Min(bars.Bars.Count, colors.Count); i++)
            if (bars.Bars[i].Rect.Height > 0)
                instructions.Add(PrintPreviewPaintInstruction.Rectangle(bars.Bars[i].Rect, PrintColor(colors[i])));
    }

    private static void AddSparklineDot(List<PrintPreviewPaintInstruction> instructions, LayoutPoint point,
        double radius, PresentationRgb color, LayoutRect clip) =>
        instructions.Add(PrintPreviewPaintInstruction.Ellipse(
            new LayoutRect(point.X - radius, point.Y - radius, radius * 2, radius * 2), color) with { Clip = clip });

    private static void AddShapeSearchText(List<PrintPreviewPaintInstruction> instructions, PageShapeBlock shape, ITextMeasurer? measurer)
    {
        if (string.IsNullOrWhiteSpace(shape.Text)) return;
        var inset = shape.WordArt is null ? shape.EffectiveTextInsets : new Free.Shared.Drawing.TextFrameInsets(0, 0, 0, 0);
        var bounds = shape.Bounds;
        var textBounds = new LayoutRect(bounds.Left + inset.Left, bounds.Top + inset.Top,
            Math.Max(0, bounds.Width - inset.Left - inset.Right), Math.Max(0, bounds.Height - inset.Top - inset.Bottom));
        var box = new PageTextBoxBlock(shape.Id, bounds, textBounds, shape.Text, null, 0, null, 0, shape.TextFont)
        {
            BodyClip = shape.BodyClip, RichText = shape.RichText, DefaultTextFamily = shape.DefaultTextFamily,
            TextScale = shape.TextScale, ForceBlackText = shape.BlackAndWhite, TextWrap = shape.TextWrap,
            RotationDegrees = shape.Appearance.Transform.RotationDegrees,
            HorizontalAlignment = shape.TextHorizontalAlignment, VerticalAlignment = shape.TextVerticalAlignment
        };
        if (shape.RichText is { } rich && measurer is not null)
            // The painted shape uses 11 pt for runs without an explicit size. Match that
            // size when laying out the transparent selection layer.
            AddRichTextBoxText(instructions, box, rich, measurer, searchOnly: true,
                defaultFontSize: 11 * (96d / 72) * box.TextScale);
        else
            instructions.Add(PrintPreviewPaintInstruction.TextRun(new(textBounds.Left, textBounds.Top),
                textBounds.Width, shape.Text, shape.TextFont, shape.TextHorizontalAlignment switch
                {
                    DrawingShapeTextHAlign.Center => PageTextAlignment.Center,
                    DrawingShapeTextHAlign.Right => PageTextAlignment.Right,
                    _ => PageTextAlignment.Left
                }) with { TextBoxBlock = box, SearchOnly = true });
    }

    private static void AddRichTextBoxText(List<PrintPreviewPaintInstruction> instructions,
        PageTextBoxBlock box, IReadOnlyList<ResolvedShapeTextParagraph> paragraphs, ITextMeasurer measurer,
        bool searchOnly = false, double? defaultFontSize = null)
    {
        var bounds = box.TextBounds;
        var font = new PageTextFont(box.DefaultTextFamily ?? box.Font.FontFamily, defaultFontSize ?? 12 * box.TextScale,
            false, false, new PresentationRgb(0, 0, 0));
        var lines = ShapeRichTextLayout.Layout(paragraphs, font, box.TextScale, bounds.Width, box.TextWrap, measurer);
        var height = lines.Sum(line => line.Height);
        var y = bounds.Top + (box.VerticalAlignment switch
        {
            DrawingShapeTextVAnchor.Middle => Math.Max(0, (bounds.Height - height) / 2),
            DrawingShapeTextVAnchor.Bottom => Math.Max(0, bounds.Height - height),
            _ => 0
        });
        // Position complete paragraphs for bidi shaping. Splitting them into separately
        // painted runs loses the ordering of embedded words and numbers.
        if (paragraphs.Any(p => p.RightToLeft || p.Inlines.Any(i => i.Text.Any(c =>
                c is >= '\u0590' and <= '\u08ff' or >= '\ufb1d' and <= '\ufdff' or >= '\ufe70' and <= '\ufeff'))))
        {
            var groupIndex = instructions.Count;
            var sourceOffset = 0;
            var centerPoint = new LayoutPoint(box.Bounds.Left + box.Bounds.Width / 2, box.Bounds.Top + box.Bounds.Height / 2);
            foreach (var paragraph in paragraphs)
            {
                var paragraphText = string.Concat(paragraph.Inlines.Select(i =>
                    i.Kind == DrawingShapeTextInlineKind.Break ? "\n" : i.Text));
                var paragraphLines = ShapeRichTextLayout.Layout([paragraph], font, box.TextScale, bounds.Width, box.TextWrap, measurer);
                var paragraphHeight = paragraphLines.Sum(line => line.Height);
                if (y >= bounds.Bottom) break;
                if (paragraphText.Length > 0 && paragraphLines.Count > 0)
                {
                    var baseline = y + paragraphLines[0].Baseline;
                    instructions.Add(PrintPreviewPaintInstruction.TextRun(new(bounds.Left, y), bounds.Width, paragraphText,
                        box.ForceBlackText ? font with { Color = new PresentationRgb(0, 0, 0) } : font,
                        PageTextAlignment.Left) with
                    {
                        RichParagraph = paragraph,
                        TextSource = new(groupIndex, box.Text, sourceOffset),
                        Baseline = baseline,
                        RotationDegrees = box.RotationDegrees,
                        TextBoxRotationCenter = centerPoint,
                        TextBoxFlipHorizontal = box.FlipHorizontal,
                        TextBoxFlipVertical = box.FlipVertical,
                        TextBoxTextClip = bounds,
                        Clip = box.BodyClip,
                        ForceBlackText = box.ForceBlackText,
                        TextScale = box.TextScale,
                        SearchOnly = searchOnly
                    });
                }
                sourceOffset += paragraphText.Length + 1;
                y += paragraphHeight;
            }
            return;
        }
        var group = instructions.Count;
        var offset = 0;
        var center = new LayoutPoint(box.Bounds.Left + box.Bounds.Width / 2, box.Bounds.Top + box.Bounds.Height / 2);
        foreach (var line in lines)
        {
            if (y >= bounds.Bottom) break;
            var x = bounds.Left + (line.Alignment switch
            {
                DrawingShapeTextHAlign.Center => Math.Max(0, (bounds.Width - line.Width) / 2),
                DrawingShapeTextHAlign.Right => Math.Max(0, bounds.Width - line.Width),
                _ => 0
            });
            foreach (var run in line.Runs)
            {
                var sourceOffset = box.Text.IndexOf(run.Text, offset, StringComparison.Ordinal);
                if (sourceOffset >= 0) offset = sourceOffset + run.Text.Length;
                if (run.Visible && run.Text.Length > 0)
                {
                    var baseline = y + line.Baseline - run.BaselineShift;
                    var runFont = box.ForceBlackText ? run.Font with { Color = new PresentationRgb(0, 0, 0) } : run.Font;
                    instructions.Add(PrintPreviewPaintInstruction.TextRun(new(x, baseline - run.Font.FontSize * PrintedCellTextLayoutPlanner.AscentRatio),
                        run.Width, run.Text, runFont, PageTextAlignment.Left) with
                    {
                        Baseline = baseline,
                        TextSource = sourceOffset >= 0 ? new(group, box.Text, sourceOffset) : null,
                        RotationDegrees = box.RotationDegrees,
                        TextBoxRotationCenter = center,
                        TextBoxFlipHorizontal = box.FlipHorizontal,
                        TextBoxFlipVertical = box.FlipVertical,
                        TextBoxTextClip = bounds,
                        Clip = box.BodyClip,
                        SearchOnly = searchOnly
                    });
                    if (!searchOnly && run.Underline && run.Width > 0)
                    {
                        var underlineY = baseline + run.Font.FontSize * 0.1;
                        LayoutPoint Rotate(LayoutPoint point)
                        {
                            var radians = box.RotationDegrees * Math.PI / 180;
                            var dx = point.X - center.X;
                            var dy = point.Y - center.Y;
                            return new(center.X + dx * Math.Cos(radians) - dy * Math.Sin(radians),
                                center.Y + dx * Math.Sin(radians) + dy * Math.Cos(radians));
                        }
                        instructions.Add(PrintPreviewPaintInstruction.Line(Rotate(new(x, underlineY)),
                            Rotate(new(Math.Min(bounds.Right, x + run.Width), underlineY)),
                            runFont.Color, Math.Max(0.5, run.Font.FontSize / 16)) with { Clip = box.BodyClip });
                        if (run.DoubleUnderline)
                        {
                            var secondY = underlineY + Math.Max(1, run.Font.FontSize * 0.12);
                            instructions.Add(PrintPreviewPaintInstruction.Line(Rotate(new(x, secondY)),
                                Rotate(new(Math.Min(bounds.Right, x + run.Width), secondY)),
                                runFont.Color, Math.Max(0.5, run.Font.FontSize / 16)) with { Clip = box.BodyClip });
                        }
                    }
                }
                x += run.Width;
            }
            y += line.Height;
        }
    }

    private static void AddCellTextLayout(
        List<PrintPreviewPaintInstruction> instructions,
        PageCellBlock cell,
        PrintedCellTextLayout textLayout)
    {
        var firstInstruction = instructions.Count;
        if (cell.RichTextLayout is { } rich)
        {
            foreach (var span in rich.Spans)
            {
                instructions.Add(PrintPreviewPaintInstruction.TextRun(
                    new LayoutPoint(span.X, span.Baseline - span.Font.FontSize * PrintedCellTextLayoutPlanner.AscentRatio),
                    span.Width, span.Text, span.Font, PageTextAlignment.Left) with
                {
                    Baseline = span.Baseline,
                    Clip = rich.Clip,
                    TextSource = new(firstInstruction, rich.SourceText, span.SourceOffset),
                    TextRightToLeft = span.RightToLeft
                });
                var thickness = Math.Max(0.5, span.Font.FontSize / 16);
                var underlined = span.Underline || span.DoubleUnderline;
                if (underlined || span.Strikethrough)
                {
                    var y = span.Baseline + span.Font.FontSize * (underlined ? 0.1 : -0.3);
                    instructions.Add(PrintPreviewPaintInstruction.Line(new(span.X, y), new(span.X + span.Width, y),
                        span.Font.Color, thickness) with { Clip = rich.Clip });
                }
                if (span.DoubleUnderline)
                {
                    var y = span.Baseline + span.Font.FontSize * 0.1 + thickness * 2.5;
                    instructions.Add(PrintPreviewPaintInstruction.Line(new(span.X, y), new(span.X + span.Width, y),
                        span.Font.Color, thickness) with { Clip = rich.Clip });
                }
                if (underlined && span.Strikethrough)
                {
                    var y = span.Baseline - span.Font.FontSize * 0.3;
                    instructions.Add(PrintPreviewPaintInstruction.Line(new(span.X, y), new(span.X + span.Width, y),
                        span.Font.Color, thickness) with { Clip = rich.Clip });
                }
            }
            RotateCellInstructions(instructions, firstInstruction, rich.Rotation);
            return;
        }

        var font = cell.Font with { FontSize = textLayout.FontSize };
        // Wrapped lines share their original cell text for preview search. Some layouts
        // synthesize text, such as overflow hashes or Fill repetitions, so verify the mapping.
        var offsets = new List<int>();
        var nextOffset = 0;
        if (textLayout.Lines.Count > 1)
        {
            foreach (var line in textLayout.Lines)
            {
                var offset = cell.Text.IndexOf(line.Text, nextOffset, StringComparison.Ordinal);
                if (offset < 0) { offsets.Clear(); break; }
                offsets.Add(offset);
                nextOffset = offset + line.Text.Length;
            }
        }
        var lineIndex = 0;
        foreach (var line in textLayout.Lines)
        {
            instructions.Add(PrintPreviewPaintInstruction.TextRun(
                    new LayoutPoint(line.X, line.Baseline - (textLayout.FontSize * PrintedCellTextLayoutPlanner.AscentRatio)),
                    line.Width,
                    line.Text,
                    font,
                    PageTextAlignment.Left) with
            {
                Baseline = line.Baseline,
                Clip = textLayout.Clip,
                TextRightToLeft = cell.TextIsRightToLeft,
                TextSource = offsets.Count == textLayout.Lines.Count ? new(firstInstruction, cell.Text, offsets[lineIndex]) : null
            });
            lineIndex++;
        }

        foreach (var decoration in textLayout.Decorations)
        {
            instructions.Add(PrintPreviewPaintInstruction.Line(
                    new LayoutPoint(decoration.X1, decoration.Y),
                    new LayoutPoint(decoration.X2, decoration.Y),
                    cell.Font.Color,
                    decoration.Thickness) with
            {
                Clip = textLayout.Clip,
            });
        }
        RotateCellInstructions(instructions, firstInstruction, textLayout.Rotation);
    }

    private static void RotateCellInstructions(List<PrintPreviewPaintInstruction> instructions, int start,
        PrintedCellTextRotation? rotation)
    {
        if (rotation is null) return;
        for (var i = start; i < instructions.Count; i++)
        {
            var item = instructions[i];
            if (item.Kind == PrintPreviewPaintKind.Text && item.Baseline is { } baseline)
            {
                var point = rotation.Transform(new LayoutPoint(item.X1, baseline));
                instructions[i] = item with
                {
                    X1 = point.X, Y1 = point.Y - item.Font.FontSize * PrintedCellTextLayoutPlanner.AscentRatio,
                    Baseline = point.Y, RotationDegrees = rotation.Degrees
                };
            }
            else if (item.Kind == PrintPreviewPaintKind.Line)
            {
                var a = rotation.Transform(new LayoutPoint(item.X1, item.Y1));
                var b = rotation.Transform(new LayoutPoint(item.X2, item.Y2));
                instructions[i] = item with { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y };
            }
        }
    }

    private static void AddCellFillPattern(List<PrintPreviewPaintInstruction> instructions, LayoutRect bounds,
        PresentationRgb? background, CellFillMaterializationPlan fill, double scale, bool overlayGradient)
    {
        if (fill.PatternColor is not { } foreground || bounds.Width <= 0 || bounds.Height <= 0 || scale <= 0)
            return;
        // A solid background can be preblended. A gradient needs a translucent overlay.
        if (fill.Pattern.Kind == CellFillPatternPlanKind.Opacity && !overlayGradient)
        {
            var back = background is { } color ? new CellColor(color.R, color.G, color.B) : CellColor.White;
            instructions.Add(PrintPreviewPaintInstruction.Rectangle(bounds,
                PresentationRgb.FromCellColor(CellFillPatternPlanner.Blend(back, foreground, fill.Pattern.Opacity))));
            return;
        }

        instructions.Add(PrintPreviewPaintInstruction.Rectangle(bounds, null) with
        {
            CellFillPattern = fill,
            CellFillPatternScale = scale
        });
    }

    private static void AddDataBar(List<PrintPreviewPaintInstruction> instructions, DataBarLayout dataBar, LayoutRect bounds)
    {
        if (ConditionalDataBarLayoutPlanner.Plan(dataBar.StartFraction, dataBar.EndFraction) is not { } bar)
            return;

        var innerWidth = Math.Max(0.0, bounds.Width - (2 * bar.HorizontalInset));
        var innerHeight = Math.Max(0.0, bounds.Height - (2 * bar.VerticalInset));
        var barWidth = bar.FractionWidth * innerWidth;
        if (innerWidth <= 0 || innerHeight <= 0 || barWidth <= 0)
            return;

        var barLeft = bounds.Left + bar.HorizontalInset + (bar.Start * innerWidth);
        var barTop = bounds.Top + bar.VerticalInset;
        instructions.Add(PrintPreviewPaintInstruction.Rectangle(
            new LayoutRect(barLeft, barTop, barWidth, innerHeight), dataBar.FillColor,
            dataBar.Border ? dataBar.BorderColor ?? dataBar.FillColor : null,
            dataBar.Border ? 0.75 : 0) with
        {
            DataBarGradient = dataBar.Gradient,
            DataBarIsNegative = dataBar.IsNegative,
            DataBarIsRightToLeft = dataBar.IsRightToLeft,
        });
        if (dataBar.AxisFraction is > 0 and < 1)
        {
            var axisX = bounds.Left + bar.HorizontalInset + dataBar.AxisFraction * innerWidth;
            instructions.Add(PrintPreviewPaintInstruction.Line(new(axisX, barTop), new(axisX, barTop + innerHeight),
                dataBar.AxisColor ?? new PresentationRgb(0, 0, 0), 1));
        }
    }

    /// <summary>
    /// Draws one cell's icon-set glyph into its cell rect, reusing the same portable
    /// <see cref="ConditionalIconCellLayoutPlanner"/>/<see cref="ConditionalIconGlyphGeometry"/> geometry
    /// WorkbookPdfContentBuilder's PDF path draws with (R96-render-cf-databar-iconset-1), so the preview
    /// glyph matches the PDF glyph. Pie wedges and clipped stars use polygon geometry.
    /// </summary>
    private static void AddIconSet(List<PrintPreviewPaintInstruction> instructions, IconSetResult iconSet, LayoutRect bounds, bool isRightToLeft)
    {
        var cellLayout = ConditionalIconCellLayoutPlanner.CalculateCellLayout(
            bounds.Left, bounds.Top, bounds.Width, bounds.Height, iconSet.ShowValue, isRightToLeft);
        if (cellLayout.IconSize <= 0)
            return;

        var iconColor = ResolveIconColor(iconSet.Style, iconSet.BucketIndex, iconSet.IconCount);
        var glyphKind = ConditionalIconGlyphResolver.ResolveGlyphKind(iconSet.Style);
        var isAlternateVariant = ConditionalIconGlyphResolver.IsAlternateGlyphVariant(iconSet.Style);
        var glyphOps = ConditionalIconGlyphGeometry.Build(
            glyphKind, iconSet.BucketIndex, iconSet.IconCount,
            cellLayout.IconLeft, cellLayout.IconTop, cellLayout.IconSize, cellLayout.IconSize, isAlternateVariant);

        AddIconGlyphOps(instructions, glyphOps, iconColor);
    }

    private static PresentationRgb ResolveIconColor(string style, int bucketIndex, int iconCount)
    {
        var hex = ConditionalIconGlyphResolver.ResolveIconColor(style, bucketIndex, iconCount);
        return ColorInputParser.TryParseHexColor(hex, out var parsed) && parsed is { } color
            ? new PresentationRgb(color.R, color.G, color.B)
            : CfIconOutlineColor;
    }

    /// <summary>
    /// Converts one glyph's neutral <see cref="CfGlyphOp"/> primitives (already emitted in the layout's
    /// own absolute page coordinate space, since <see cref="ConditionalIconGlyphGeometry.Build"/> was
    /// called with the glyph's real page-space origin) into preview paint instructions. Unlike
    /// WorkbookPdfContentBuilder's PDF equivalent, no y-flip is needed here -- both this layout space and
    /// <see cref="CfGlyphOp"/>'s space are top-left-origin/y-down.
    /// </summary>
    private static void AddIconGlyphOps(
        List<PrintPreviewPaintInstruction> instructions, IReadOnlyList<CfGlyphOp> glyphOps, PresentationRgb iconColor)
    {
        const double outlineWidth = 0.5;
        const double whiteThinWidth = 0.75;
        const double whiteMediumWidth = 0.9;

        PresentationRgb? ResolveFill(CfGlyphFill fill) => fill switch
        {
            CfGlyphFill.Icon => iconColor,
            CfGlyphFill.White => CfIconWhite,
            _ => null,
        };

        (PresentationRgb? Color, double Width) ResolveStroke(CfGlyphStroke stroke) => stroke switch
        {
            CfGlyphStroke.Outline => (CfIconOutlineColor, outlineWidth),
            CfGlyphStroke.WhiteThin => (CfIconWhite, whiteThinWidth),
            CfGlyphStroke.WhiteMedium => (CfIconWhite, whiteMediumWidth),
            _ => (null, 0.0),
        };

        foreach (var op in glyphOps)
        {
            switch (op.Kind)
            {
                case CfGlyphPrimitiveKind.Ellipse:
                {
                    var fillColor = ResolveFill(op.Fill);
                    var (strokeColor, strokeWidth) = ResolveStroke(op.Stroke);
                    var bounds = new LayoutRect(
                        op.Center.X - op.RadiusX, op.Center.Y - op.RadiusY, op.RadiusX * 2, op.RadiusY * 2);
                    instructions.Add(PrintPreviewPaintInstruction.Ellipse(bounds, fillColor, strokeColor, strokeWidth));
                    break;
                }
                case CfGlyphPrimitiveKind.Line:
                {
                    var (strokeColor, strokeWidth) = ResolveStroke(op.Stroke);
                    if (strokeColor is { } sc && op.Points.Count >= 2)
                        instructions.Add(PrintPreviewPaintInstruction.Line(op.Points[0], op.Points[1], sc, strokeWidth));
                    break;
                }
                case CfGlyphPrimitiveKind.Box:
                {
                    var fillColor = ResolveFill(op.Fill);
                    var (strokeColor, strokeWidth) = ResolveStroke(op.Stroke);
                    instructions.Add(PrintPreviewPaintInstruction.Rectangle(op.Rect, fillColor, strokeColor, strokeWidth));
                    break;
                }
                case CfGlyphPrimitiveKind.Polygon:
                case CfGlyphPrimitiveKind.Polyline:
                {
                    if (op.Points.Count < 2)
                        break;

                    if (op.Kind == CfGlyphPrimitiveKind.Polyline)
                    {
                        // Open, unfilled stroke: decompose into individual line segments -- this preview
                        // has no dedicated open-polyline paint kind (only closed/filled Polygon).
                        var (strokeColor, strokeWidth) = ResolveStroke(op.Stroke);
                        if (strokeColor is { } sc)
                            for (var i = 0; i < op.Points.Count - 1; i++)
                                instructions.Add(PrintPreviewPaintInstruction.Line(op.Points[i], op.Points[i + 1], sc, strokeWidth));
                        break;
                    }

                    var fillColor = ResolveFill(op.Fill);
                    var (polyStrokeColor, polyStrokeWidth) = ResolveStroke(op.Stroke);
                    instructions.Add(PrintPreviewPaintInstruction.Polygon(op.Points, fillColor, polyStrokeColor, polyStrokeWidth));
                    break;
                }
                case CfGlyphPrimitiveKind.Pie:
                {
                    var points = ConditionalIconGlyphGeometry.FlattenPie(op);
                    if (points.Count >= 3)
                        instructions.Add(PrintPreviewPaintInstruction.Polygon(points, iconColor, null, 0));
                    break;
                }
                case CfGlyphPrimitiveKind.StarFillFraction:
                {
                    var fill = ConditionalIconGlyphGeometry.ClipStarFill(op);
                    if (fill.Count >= 3)
                        instructions.Add(PrintPreviewPaintInstruction.Polygon(fill, iconColor, null, 0));
                    instructions.Add(PrintPreviewPaintInstruction.Polygon(op.Points, null, CfIconOutlineColor, outlineWidth));
                    break;
                }
            }
        }
    }

    private static void AddCellBorders(ICollection<PrintPreviewPaintInstruction> instructions, PageCellBlock cell)
    {
        foreach (var diagonal in cell.DiagonalBorders)
            AddEdge(instructions, diagonal.Start.X, diagonal.Start.Y, diagonal.End.X, diagonal.End.Y, diagonal.Edge);
        if (cell.BorderSegments is { } segments)
        {
            foreach (var segment in segments)
                AddEdge(instructions, segment.Start.X, segment.Start.Y, segment.End.X, segment.End.Y, segment.Edge);
            return;
        }

        var borders = cell.Borders;
        if (!borders.HasAny)
            return;

        var b = cell.Bounds;
        if (borders.Top.IsVisible)
            AddEdge(instructions, b.Left, b.Top, b.Right, b.Top, borders.Top);
        if (borders.Bottom.IsVisible)
            AddEdge(instructions, b.Left, b.Bottom, b.Right, b.Bottom, borders.Bottom);
        if (borders.Left.IsVisible)
            AddEdge(instructions, b.Left, b.Top, b.Left, b.Bottom, borders.Left);
        if (borders.Right.IsVisible)
            AddEdge(instructions, b.Right, b.Top, b.Right, b.Bottom, borders.Right);
    }

    private static void AddEdge(
        ICollection<PrintPreviewPaintInstruction> instructions,
        double x1, double y1, double x2, double y2, PageBorderEdge edge)
    {
        if (edge.Style == BorderStyle.Double)
        {
            var lines = CellBorderVisualPlanner.PlanDoubleEdge(x1, y1, x2, y2, 1, 1);
            void Add(CellBorderLinePrimitive line) => instructions.Add(PrintPreviewPaintInstruction.Line(
                new(line.X1, line.Y1), new(line.X2, line.Y2), edge.Color, 1));
            Add(lines.First);
            if (lines.HasSecond)
                Add(lines.Second);
            return;
        }

        var plan = CellBorderVisualPlanner.Plan(edge.Style);
        instructions.Add(PrintPreviewPaintInstruction.Line(
            new(x1, y1), new(x2, y2), edge.Color, BorderThickness(edge.Style)) with
        {
            StrokeDash = plan.DashArray
        });
    }

    /// <summary>Maps a model border style to a stroke thickness in device-independent pixels.</summary>
    public static double BorderThickness(BorderStyle style) =>
        style switch
        {
            BorderStyle.Thick => 3,
            BorderStyle.Medium or BorderStyle.MediumDashed or BorderStyle.MediumDashDot
                or BorderStyle.MediumDashDotDot or BorderStyle.SlantDashDot => 2,
            BorderStyle.Double => 2,
            BorderStyle.None => 0,
            _ => 1,
        };

    /// <summary>Whether a model border style is drawn as a dashed stroke.</summary>
    public static bool IsDashed(BorderStyle style) =>
        CellBorderVisualPlanner.Plan(style).DashArray is not null;
}

/// <summary>
/// Page-enumeration / navigation math for the print-preview window: the page count comes from the
/// pagination plan, and prev/next stepping is clamped into range so the window never asks the page
/// builder for an out-of-range index. Pure value logic, unit-tested without a UI.
/// </summary>
public readonly record struct PrintPreviewPageNavigator(int PageCount, int CurrentIndex)
{
    /// <summary>Creates a navigator over <paramref name="pageCount"/> pages positioned at the first page.</summary>
    public static PrintPreviewPageNavigator Create(int pageCount) =>
        new(Math.Max(0, pageCount), 0);

    /// <summary>Whether there is at least one page to show.</summary>
    public bool HasPages => PageCount > 0;

    /// <summary>The 1-based page number of the current page (1 when there are no pages).</summary>
    public int CurrentPageNumber => HasPages ? CurrentIndex + 1 : 1;

    /// <summary>Whether a previous page exists (so the Prev button should be enabled).</summary>
    public bool CanGoPrevious => CurrentIndex > 0;

    /// <summary>Whether a next page exists (so the Next button should be enabled).</summary>
    public bool CanGoNext => CurrentIndex < PageCount - 1;

    /// <summary>Returns a navigator one page earlier, clamped to the first page.</summary>
    public PrintPreviewPageNavigator Previous() =>
        this with { CurrentIndex = Math.Max(0, CurrentIndex - 1) };

    /// <summary>Returns a navigator one page later, clamped to the last page.</summary>
    public PrintPreviewPageNavigator Next() =>
        this with { CurrentIndex = Math.Min(Math.Max(0, PageCount - 1), CurrentIndex + 1) };

    /// <summary>Returns a navigator positioned at <paramref name="index"/>, clamped into range.</summary>
    public PrintPreviewPageNavigator JumpTo(int index) =>
        this with { CurrentIndex = HasPages ? Math.Clamp(index, 0, PageCount - 1) : 0 };

    /// <summary>"Page X of N" caption for the navigation label.</summary>
    public string Caption => $"Page {CurrentPageNumber} of {Math.Max(1, PageCount)}";
}
