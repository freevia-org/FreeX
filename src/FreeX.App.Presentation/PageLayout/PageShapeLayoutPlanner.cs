using System.Globalization;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.Shapes;
using FreeX.Core.Model;
using FreeX.Core.Calc;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>Resolved shape text insets in page DIPs; null sides retain renderer defaults.</summary>
public sealed record PageShapeTextInsets(double? Left, double? Right, double? Top, double? Bottom);

public sealed record PageWordArtTextStyle(CellColor? Color, CellColor? GradientEndColor,
    CellColor? OutlineColor, double OutlineWidthPoints, bool HasNoFill, long GradientAngle = 5400000);

/// <summary>A shape's portable geometry and appearance on a print page.</summary>
public sealed record PageShapeBlock(
    Guid Id,
    LayoutRect Bounds,
    ShapeGeometry Geometry,
    DrawingShapeRenderMetadata Appearance,
    string? Text,
    PageTextFont TextFont,
    DrawingShapeTextHAlign TextHorizontalAlignment,
    DrawingShapeTextVAnchor TextVerticalAlignment,
    bool TextWrap)
{
    public LayoutRect BodyClip { get; init; }
    public IReadOnlyList<ShapeGeometry> Arrowheads { get; init; } = [];
    public bool BlackAndWhite { get; init; }
    public bool TextUnderline { get; init; }
    public DrawingObjectEffect? Effect { get; init; }
    public PageShapeTextInsets? TextInsets { get; init; }
    /// <summary>Resolves missing sides in the same page scale as authored insets.</summary>
    public Free.Shared.Drawing.TextFrameInsets EffectiveTextInsets
    {
        get
        {
            var fallback = Free.Shared.Drawing.TextFrameLayoutPlanner.DefaultTextInset * TextScale;
            return new(TextInsets?.Left ?? fallback, TextInsets?.Top ?? fallback,
                TextInsets?.Right ?? fallback, TextInsets?.Bottom ?? fallback);
        }
    }
    public IReadOnlyList<ResolvedShapeTextParagraph>? RichText { get; init; }
    public double TextScale { get; init; } = 1;
    public string? DefaultTextFamily { get; init; }
    public PageWordArtTextStyle? WordArt { get; init; }
    public IReadOnlyList<bool> WordArtParagraphDirections { get; init; } = [];
    public string? WordArtWarpPreset { get; init; }
    public IReadOnlyList<DrawingShapeAdjustValue>? WordArtWarpAdjustValues { get; init; }
}

/// <summary>Resolves printable drawing shapes into page-space geometry.</summary>
public static class PageShapeLayoutPlanner
{
    public static IReadOnlyList<PageShapeBlock> Build(
        IReadOnlyList<DrawingShapeModel> shapes,
        Sheet sheet,
        WorkbookTheme theme,
        IReadOnlyList<uint> pageRows,
        IReadOnlyList<uint> pageColumns,
        double gridLeft,
        double gridTop,
        PrintGridMeasurement measurement,
        double scaleRatio = 1,
        IReadOnlyList<uint>? bodyRows = null,
        IReadOnlyList<uint>? bodyColumns = null,
        bool uniformGrid = false)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(pageRows);
        ArgumentNullException.ThrowIfNull(pageColumns);
        ArgumentNullException.ThrowIfNull(measurement);
        ArgumentNullException.ThrowIfNull(sheet);
        if (!double.IsFinite(scaleRatio) || scaleRatio <= 0) return [];

        bodyRows ??= pageRows;
        bodyColumns ??= pageColumns;
        if (bodyRows.Count == 0 || bodyColumns.Count == 0) return [];
        var titleRows = pageRows.Count - bodyRows.Count;
        var titleColumns = pageColumns.Count - bodyColumns.Count;
        var bodyLeft = gridLeft + measurement.ColumnOffset(titleColumns);
        var bodyTop = gridTop + measurement.RowOffset(titleRows);
        var bodyWidth = measurement.ColumnOffset(titleColumns + bodyColumns.Count) - measurement.ColumnOffset(titleColumns);
        var bodyHeight = measurement.RowOffset(titleRows + bodyRows.Count) - measurement.RowOffset(titleRows);
        var titleRowIndexes = new Dictionary<uint, int>();
        var titleColumnIndexes = new Dictionary<uint, int>();
        for (var index = 0; index < titleRows; index++) titleRowIndexes[pageRows[index]] = index;
        for (var index = 0; index < titleColumns; index++) titleColumnIndexes[pageColumns[index]] = index;
        var pageColumnOffset = uniformGrid ? 0 : ChartAnchorGeometry.ConvertColumnOffsetToGridSpace(sheet,
            ChartAnchorGeometry.SumColumnPixels(sheet, 1, bodyColumns[0] - 1));
        var pageRowOffset = uniformGrid ? 0 : ChartAnchorGeometry.ConvertRowOffsetToGridSpace(sheet,
            ChartAnchorGeometry.SumRowPixels(sheet, 1, bodyRows[0] - 1));
        var result = new List<PageShapeBlock>();
        var columnPositions = new Dictionary<uint, double>();
        var rowPositions = new Dictionary<uint, double>();
        foreach (var shape in shapes)
        {
            if (!shape.IsVisible || !shape.PrintObject || shape.Anchor.Row == 0 || shape.Anchor.Col == 0 ||
                !double.IsFinite(shape.Width) || !double.IsFinite(shape.Height) ||
                !double.IsFinite(shape.AnchorOffsetX) || !double.IsFinite(shape.AnchorOffsetY) ||
                !double.IsFinite(shape.RotationDegrees))
                continue;
            var width = Math.Max(0, shape.Width);
            var height = Math.Max(0, shape.Height);
            // Print titles repeat on every page. Anchor shapes in those bands to the
            // printed title slots, independently of the current page's body origin.
            var titleColumn = titleColumnIndexes.TryGetValue(shape.Anchor.Col, out var titleColumnIndex);
            var titleRow = titleRowIndexes.TryGetValue(shape.Anchor.Row, out var titleRowIndex);
            double x;
            double y;
            if (titleColumn)
                x = gridLeft + measurement.ColumnOffset(titleColumnIndex) + shape.AnchorOffsetX * scaleRatio;
            else if (uniformGrid)
                x = bodyLeft + VisibleDistance(bodyColumns[0], shape.Anchor.Col, sheet.IsColEffectivelyHidden) * measurement.ColumnWidth + shape.AnchorOffsetX * scaleRatio;
            else
            {
                if (!columnPositions.TryGetValue(shape.Anchor.Col, out var columnPosition))
                {
                    var anchor = ChartAnchorGeometry.SumColumnPixels(sheet, 1, shape.Anchor.Col - 1);
                    columnPositions[shape.Anchor.Col] = columnPosition = ChartAnchorGeometry.ConvertColumnOffsetToGridSpace(sheet, anchor);
                }
                x = bodyLeft + (columnPosition + shape.AnchorOffsetX - pageColumnOffset) * scaleRatio;
            }
            if (titleRow)
                y = gridTop + measurement.RowOffset(titleRowIndex) + shape.AnchorOffsetY * scaleRatio;
            else if (uniformGrid)
                y = bodyTop + VisibleDistance(bodyRows[0], shape.Anchor.Row, sheet.IsRowEffectivelyHidden) * measurement.RowHeight + shape.AnchorOffsetY * scaleRatio;
            else
            {
                if (!rowPositions.TryGetValue(shape.Anchor.Row, out var rowPosition))
                {
                    var anchor = ChartAnchorGeometry.SumRowPixels(sheet, 1, shape.Anchor.Row - 1);
                    rowPositions[shape.Anchor.Row] = rowPosition = ChartAnchorGeometry.ConvertRowOffsetToGridSpace(sheet, anchor);
                }
                y = bodyTop + (rowPosition + shape.AnchorOffsetY - pageRowOffset) * scaleRatio;
            }
            var bounds = new LayoutRect(x, y, width * scaleRatio, height * scaleRatio);
            var clip = new LayoutRect(bodyLeft, bodyTop, bodyWidth, bodyHeight);
            if (titleColumn)
                clip = clip with { X = gridLeft, Width = pageColumns[titleColumns - 1] + 1 == bodyColumns[0]
                    ? measurement.ColumnOffset(pageColumns.Count) : measurement.ColumnOffset(titleColumns) };
            if (titleRow)
                clip = clip with { Y = gridTop, Height = pageRows[titleRows - 1] + 1 == bodyRows[0]
                    ? measurement.RowOffset(pageRows.Count) : measurement.RowOffset(titleRows) };
            if (!double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) ||
                !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) ||
                !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom)) continue;
            // Conservative rotated AABB: retain every shape that could intersect the body clip.
            var radians = shape.RotationDegrees * Math.PI / 180;
            var rotatedWidth = Math.Abs(bounds.Width * Math.Cos(radians)) + Math.Abs(bounds.Height * Math.Sin(radians));
            var rotatedHeight = Math.Abs(bounds.Width * Math.Sin(radians)) + Math.Abs(bounds.Height * Math.Cos(radians));
            var centerX = bounds.Left + bounds.Width / 2;
            var centerY = bounds.Top + bounds.Height / 2;
            if (!double.IsFinite(rotatedWidth) || !double.IsFinite(rotatedHeight) ||
                !double.IsFinite(centerX) || !double.IsFinite(centerY)) continue;
            if (centerX + rotatedWidth / 2 < clip.Left || centerX - rotatedWidth / 2 > clip.Right ||
                centerY + rotatedHeight / 2 < clip.Top || centerY - rotatedHeight / 2 > clip.Bottom)
                continue;
            var appearance = DrawingObjectRenderMetadataPlanner.ResolveDrawingShapeRenderMetadata(shape, theme);
            var thickness = appearance.Outline.ThicknessDip * scaleRatio;
            if (!double.IsFinite(thickness)) continue;
            appearance = appearance with { Outline = appearance.Outline with { ThicknessDip = thickness } };
            var textColor = shape.ResolveShapeTextColor(theme) ?? ShapeTextStyleResolver.DefaultTextColor(
                shape.ResolveFillColor(theme, DrawingShapeModel.ResolveDefaultFillColor(theme)));
            var fontSize = double.IsFinite(shape.ShapeTextFontSizePoints) && shape.ShapeTextFontSizePoints > 0
                ? shape.ShapeTextFontSizePoints * (96.0 / 72.0) : PageContentRenderModelBuilder.PrintFontSize;
            if (!double.IsFinite(fontSize * scaleRatio)) continue;
            result.Add(new PageShapeBlock(shape.Id, bounds,
                ShapeGeometryBuilder.Build(shape.Kind, bounds, ResolveAdjustments(shape.AdjustValues)),
                appearance, shape.ShapeText,
                new PageTextFont((shape.IsWordArt ? ShapeTextStyleResolver.ResolveWordArtFont(shape.ShapeTextDocument, theme) : null)
                    ?? PageContentRenderModelBuilder.PrintFontFamily, fontSize * scaleRatio,
                    shape.ShapeTextBold, shape.ShapeTextItalic, PresentationRgb.FromCellColor(textColor)),
                shape.ShapeTextHAlign, shape.ShapeTextVAnchor, shape.ShapeTextWrap)
            {
                BodyClip = clip,
                Arrowheads = BuildArrowheads(shape, bounds, appearance, scaleRatio),
                BlackAndWhite = sheet.PrintBlackAndWhite,
                Effect = ScaleEffect(ViewportService.BuildShapeEffect(shape, theme), scaleRatio, sheet.PrintBlackAndWhite),
                TextUnderline = shape.ShapeTextUnderline,
                RichText = !shape.IsWordArt && shape.ShapeTextDocument is { } document
                    ? ShapeTextStyleResolver.Resolve(document, theme, baseAlignment: shape.ShapeTextHAlign) : null,
                TextScale = scaleRatio,
                DefaultTextFamily = theme.MinorFontName,
                WordArtParagraphDirections = shape.IsWordArt && shape.ShapeTextDocument is { } wordArtDocument
                    ? ShapeTextStyleResolver.Resolve(wordArtDocument, theme).SelectMany(p =>
                        Enumerable.Repeat(p.RightToLeft, 1 + string.Concat(p.Inlines.Select(i =>
                            i.Kind == DrawingShapeTextInlineKind.Break ? "\n" : i.Text))
                            .Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Count(c => c == '\n'))).ToArray() : [],
                WordArtWarpPreset = shape.WarpPreset,
                WordArtWarpAdjustValues = shape.WarpAdjustValues,
                WordArt = shape.IsWordArt ? new PageWordArtTextStyle(
                    shape.ResolveShapeTextColor(theme), shape.ResolveShapeTextGradientEndColor(theme),
                    shape.ResolveShapeTextOutlineColor(theme), shape.ShapeTextOutlineWidthPoints,
                    shape.ShapeTextHasNoFill, shape.ShapeTextGradientAngle) : null,
                TextInsets = shape.ShapeTextInsets is { } insets ? new PageShapeTextInsets(
                    insets.Left / 9525d * scaleRatio, insets.Right / 9525d * scaleRatio,
                    insets.Top / 9525d * scaleRatio, insets.Bottom / 9525d * scaleRatio) : null
            });
        }
        return result;
    }

    private static int VisibleDistance(uint origin, uint target, Func<uint, bool> isHidden)
    {
        var lower = Math.Min(origin, target);
        var upper = Math.Max(origin, target);
        var count = 0;
        for (var index = lower; index < upper; index++)
            if (!isHidden(index)) count++;
        return target < origin ? -count : count;
    }

    private static IReadOnlyList<ShapeGeometry> BuildArrowheads(DrawingShapeModel shape, LayoutRect bounds, DrawingShapeRenderMetadata appearance, double scaleRatio)
    {
        if (!appearance.IsLineLike || !appearance.Outline.HasOutline || !appearance.HasArrowheads) return [];
        var (start, end, direction) = ArrowheadGeometry.LineEndpoints(bounds.Left, bounds.Top, bounds.Width, bounds.Height,
            false, false, shape.Kind);
        var result = new List<ShapeGeometry>(2);
        Add(shape.HeadArrowhead, start, direction + Math.PI);
        Add(shape.TailArrowhead, end, direction);
        return result;

        void Add(DrawingArrowhead? arrow, LayoutPoint tip, double angle)
        {
            if (arrow?.IsPresent != true) return;
            if (arrow.Type == DrawingArrowheadType.Oval)
            {
                var (localCenter, localRadius) = ArrowheadGeometry.OvalCenter(arrow, new LayoutPoint(0, 0), angle, appearance.Outline.ThicknessDip / scaleRatio);
                var center = new LayoutPoint(tip.X + localCenter.X * scaleRatio, tip.Y + localCenter.Y * scaleRatio);
                var radius = localRadius * scaleRatio;
                result.Add(ShapeGeometryBuilder.Build(DrawingShapeKind.Ellipse,
                    new LayoutRect(center.X - radius, center.Y - radius, radius * 2, radius * 2)));
                return;
            }
            var points = ArrowheadGeometry.PolygonPoints(arrow, new LayoutPoint(0, 0), angle, appearance.Outline.ThicknessDip / scaleRatio)
                .Select(point => new LayoutPoint(tip.X + point.X * scaleRatio, tip.Y + point.Y * scaleRatio)).ToArray();
            if (points.Length >= 3)
                result.Add(new ShapeGeometry([new ShapeContour(points[0], points.Skip(1).Select(ShapeSegment.LineTo).ToArray(), true, true)]));
        }
    }

    private static DrawingObjectEffect? ScaleEffect(DrawingObjectEffect? effect, double scale, bool blackAndWhite)
    {
        if (effect is null) return null;
        var theme = effect.ThemeEffect;
        return effect with
        {
            Color = blackAndWhite && effect.Color is not null ? new CellColor(0, 0, 0) : effect.Color,
            OffsetX = effect.OffsetX * scale,
            OffsetY = effect.OffsetY * scale,
            BlurRadius = effect.BlurRadius * scale,
            ThemeEffect = theme is null ? null : theme with
            {
                GlowColor = blackAndWhite && theme.GlowColor is not null ? new CellColor(0, 0, 0) : theme.GlowColor,
                ShadowOffsetX = theme.ShadowOffsetX * scale,
                ShadowOffsetY = theme.ShadowOffsetY * scale,
                GlowRadius = theme.GlowRadius * scale,
                SoftEdgeRadius = theme.SoftEdgeRadius * scale,
                InnerShadowOffsetX = theme.InnerShadowOffsetX * scale,
                InnerShadowOffsetY = theme.InnerShadowOffsetY * scale,
                InnerShadowBlurRadius = theme.InnerShadowBlurRadius * scale,
                ReflectionDistance = theme.ReflectionDistance * scale
            }
        };
    }

    private static IReadOnlyDictionary<string, double>? ResolveAdjustments(IReadOnlyList<DrawingShapeAdjustValue>? values)
    {
        if (values is null || values.Count == 0) return null;
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            var formula = value.Formula.AsSpan().Trim();
            if (formula.StartsWith("val ".AsSpan(), StringComparison.OrdinalIgnoreCase) &&
                double.TryParse(formula[4..], NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
                result[value.Name] = number;
        }
        return result;
    }
}
