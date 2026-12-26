using FreeX.Core.Model;

namespace FreeX.Core.Calc;

public sealed partial class ViewportService
{
    private static IReadOnlyList<DrawingObjectBounds> BuildDrawingObjectBounds(
        Sheet sheet,
        WorkbookTheme theme,
        IReadOnlyList<RowMetric> rowMetrics,
        IReadOnlyList<ColMetric> colMetrics,
        bool includeIntersecting,
        bool showFormulas,
        uint frozenRows,
        uint frozenCols,
        SplitPaneState? splitPanes)
    {
        if (includeIntersecting && splitPanes is not null)
        {
            // The Avalonia grid places the split bands before the scrolled bands in
            // sequence. Rebuild offsets in that same order for drawing projection.
            rowMetrics = ProjectDrawingRows(rowMetrics, splitPanes.TopRows);
            colMetrics = ProjectDrawingColumns(colMetrics, splitPanes.LeftColumns);
            frozenRows = Math.Max(frozenRows, splitPanes.Row is > 0 ? splitPanes.Row.Value - 1 : 0);
            frozenCols = Math.Max(frozenCols, splitPanes.Column is > 0 ? splitPanes.Column.Value - 1 : 0);
        }

        if (!includeIntersecting || (frozenRows == 0 && frozenCols == 0))
            return BuildDrawingObjectBoundsForBand(sheet, theme, rowMetrics, colMetrics, includeIntersecting, showFormulas);

        // Each frozen band has its own sheet origin. Project the same drawing into each
        // visible band and retain the clip so scrolling content cannot cover pinned cells.
        var rowBands = rowMetrics.Where(row => row.Height > 0)
            .GroupBy(row => row.Row <= frozenRows).Select(group => group.ToArray()).ToArray();
        var colBands = colMetrics.Where(col => col.Width > 0)
            .GroupBy(col => col.Col <= frozenCols).Select(group => group.ToArray()).ToArray();
        var result = new List<DrawingObjectBounds>();
        foreach (var rows in rowBands)
        foreach (var columns in colBands)
        {
            var top = rows[0].TopOffset;
            var left = columns[0].LeftOffset;
            var height = rows[^1].TopOffset + rows[^1].Height - top;
            var width = columns[^1].LeftOffset + columns[^1].Width - left;
            var localRows = rows.Select(row => row with { TopOffset = row.TopOffset - top }).ToArray();
            var localCols = columns.Select(col => col with { LeftOffset = col.LeftOffset - left }).ToArray();
            var clip = new DrawingPaneClip(left, top, width, height);
            foreach (var drawing in BuildDrawingObjectBoundsForBand(sheet, theme, localRows, localCols, true, showFormulas))
                result.Add(drawing with { Left = drawing.Left + left, Top = drawing.Top + top, PaneClip = clip });
        }

        return result;
    }

    private static IReadOnlyList<RowMetric> ProjectDrawingRows(
        IReadOnlyList<RowMetric> main, IReadOnlyList<RowMetric>? pinned)
    {
        if (pinned is not { Count: > 0 })
            return main;
        var last = pinned[^1].Row;
        double offset = 0;
        return pinned.Concat(main.Where(row => row.Row > last)).Select(row =>
        {
            var placed = row with { TopOffset = offset };
            offset += row.Height;
            return placed;
        }).ToArray();
    }

    private static IReadOnlyList<ColMetric> ProjectDrawingColumns(
        IReadOnlyList<ColMetric> main, IReadOnlyList<ColMetric>? pinned)
    {
        if (pinned is not { Count: > 0 })
            return main;
        var last = pinned[^1].Col;
        double offset = 0;
        return pinned.Concat(main.Where(col => col.Col > last)).Select(col =>
        {
            var placed = col with { LeftOffset = offset };
            offset += col.Width;
            return placed;
        }).ToArray();
    }

    private static IReadOnlyList<DrawingObjectBounds> BuildDrawingObjectBoundsForBand(
        Sheet sheet, WorkbookTheme theme, IReadOnlyList<RowMetric> rowMetrics,
        IReadOnlyList<ColMetric> colMetrics, bool includeIntersecting, bool showFormulas)
    {
        if (sheet.DrawingShapes.Count == 0 &&
            sheet.Pictures.Count == 0 &&
            sheet.TextBoxes.Count == 0)
        {
            return [];
        }

        var projection = new DrawingAnchorProjection(sheet, rowMetrics, colMetrics, includeIntersecting, showFormulas);
        var bounds = new List<DrawingObjectBounds>(
            sheet.DrawingShapes.Count + sheet.Pictures.Count + sheet.TextBoxes.Count);
        var shapesById = BuildFirstById(sheet.DrawingShapes, static shape => shape.Id);
        var picturesById = BuildFirstById(sheet.Pictures, static picture => picture.Id);
        var textBoxesById = BuildFirstById(sheet.TextBoxes, static textBox => textBox.Id);
        foreach (var entry in DrawingObjectZOrder.GetNormalizedOrder(sheet))
        {
            switch (entry.Kind)
            {
                case SelectionPaneObjectKind.Shape when shapesById.TryGetValue(entry.Id, out var shape):
                    AddShapeBounds(shape, theme, projection, bounds);
                    break;
                case SelectionPaneObjectKind.Picture when picturesById.TryGetValue(entry.Id, out var picture):
                    AddPictureBounds(picture, projection, bounds);
                    break;
                case SelectionPaneObjectKind.TextBox when textBoxesById.TryGetValue(entry.Id, out var textBox):
                    AddTextBoxBounds(textBox, theme, projection, bounds);
                    break;
            }
        }

        return bounds;
    }

    private static Dictionary<Guid, T> BuildFirstById<T>(
        IReadOnlyList<T> items,
        Func<T, Guid> getId)
        where T : class
    {
        var byId = new Dictionary<Guid, T>(items.Count);
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            byId.TryAdd(getId(item), item);
        }

        return byId;
    }

    private static void AddShapeBounds(
        DrawingShapeModel shape,
        WorkbookTheme theme,
        DrawingAnchorProjection projection,
        List<DrawingObjectBounds> bounds)
    {
        if (!shape.IsVisible ||
            !projection.TryCreateBounds(
                shape.Anchor,
                shape.Width,
                shape.Height,
                shape.RotationDegrees,
                out var left,
                out var top,
                out var width,
                out var height,
                shape.AnchorOffsetX,
                shape.AnchorOffsetY))
        {
            return;
        }

        bounds.Add(CreateShapeDrawingBounds(shape, theme, left, top, width, height));
    }

    /// <summary>Projects the authored object for both worksheet and clipboard rendering.</summary>
    public static DrawingObjectBounds CreateShapeDrawingBounds(
        DrawingShapeModel shape, WorkbookTheme theme, double left, double top, double width, double height)
    {
        return new DrawingObjectBounds(
            SelectionPaneObjectKind.Shape,
            shape.Id,
            GetObjectDisplayName("Shape", shape.Name),
            shape.Anchor.Row,
            shape.Anchor.Col,
            left,
            top,
            width,
            height,
            shape.RotationDegrees,
            shape.FlipHorizontal,
            shape.FlipVertical,
            ShapeKind: shape.Kind,
            FillColor: ResolveShapeFillColor(shape, theme),
            GradientFillEndColor: shape.GradientFillEndColor,
            GradientFillDirection: shape.GetEffectiveGradientFillDirection(),
            OutlineColor: ResolveShapeOutlineColor(shape, theme),
            Effect: BuildShapeEffect(shape, theme),
            OutlineWidthPoints: shape.OutlineWidthPoints,
            OutlineDash: shape.OutlineDash,
            OutlineHasNoFill: shape.OutlineHasNoFill,
            HeadArrowhead: shape.HeadArrowhead,
            TailArrowhead: shape.TailArrowhead,
            ShapeText: shape.ShapeText,
            ShapeTextFontSizePoints: shape.ShapeTextFontSizePoints,
            ShapeTextBold: shape.ShapeTextBold,
            ShapeTextItalic: shape.ShapeTextItalic,
            ShapeTextUnderline: shape.ShapeTextUnderline,
            ShapeTextColor: shape.ResolveShapeTextColor(theme),
            ShapeTextHAlign: shape.ShapeTextHAlign,
            ShapeTextVAnchor: shape.ShapeTextVAnchor,
            ShapeTextWrap: shape.ShapeTextWrap,
            IsWordArt: shape.IsWordArt,
            ShapeTextGradientEndColor: shape.ResolveShapeTextGradientEndColor(theme),
            ShapeTextOutlineColor: shape.ResolveShapeTextOutlineColor(theme),
            ShapeTextOutlineWidthPoints: shape.ShapeTextOutlineWidthPoints,
            ShapeTextHasNoFill: shape.ShapeTextHasNoFill,
            ShapeTextGradientAngle: shape.ShapeTextGradientAngle) { ShapeHasNoFill = !shape.HasFill, AdjustValues = shape.AdjustValues, WordArtWarpPreset = shape.WarpPreset, WordArtWarpAdjustValues = shape.WarpAdjustValues, ShapeTextInsets = shape.ShapeTextInsets, ShapeTextDocument = shape.ShapeTextDocument };
    }

    // Projects the authored shape effect preset into the render plan using the same parameter
    // values the WPF grid uses (shadow offset/alpha, glow color/radius, soft-edge radius). Kept here
    // so every shell renders the same approximation without re-reading the source model.
    public static DrawingObjectEffect? BuildShapeEffect(DrawingShapeModel shape, WorkbookTheme theme)
    {
        var themeEffect = shape.ResolveThemeEffectStyle(theme);
        var authored = BuildAuthoredShapeEffect(shape.GetEffectiveEffectPreset());
        if (themeEffect is null)
            return authored;

        return (authored ?? new DrawingObjectEffect(DrawingShapeEffectPreset.None)) with { ThemeEffect = themeEffect };
    }

    private static DrawingObjectEffect? BuildAuthoredShapeEffect(DrawingShapeEffectPreset preset)
    {
        return preset switch
        {
            // Outer drop shadow: 3,3 offset, ~23% black (alpha 58/255).
            DrawingShapeEffectPreset.Shadow => new DrawingObjectEffect(
                preset, OffsetX: 3, OffsetY: 3, BlurRadius: 4, Opacity: 58d / 255d, Color: new CellColor(0, 0, 0)),
            // Inner shadow approximated as a tight, low-offset dark shadow.
            DrawingShapeEffectPreset.InnerShadow => new DrawingObjectEffect(
                preset, OffsetX: 1, OffsetY: 1, BlurRadius: 3, Opacity: 70d / 255d, Color: new CellColor(0, 0, 0)),
            // Glow: accent-blue halo, no offset, larger blur (alpha 96/255, radius ~6).
            DrawingShapeEffectPreset.Glow => new DrawingObjectEffect(
                preset, BlurRadius: 6, Opacity: 96d / 255d, Color: new CellColor(91, 155, 213)),
            // Soft edges: small grey feather (alpha 54/255, radius ~8).
            DrawingShapeEffectPreset.SoftEdges => new DrawingObjectEffect(
                preset, BlurRadius: 8, Opacity: 54d / 255d, Color: new CellColor(128, 128, 128)),
            // Bevel / Reflection / 3-D rotation: carry only the preset; shells draw the geometry from
            // ShapeEffectGeometryPlanner (App.Presentation) so WPF and Avalonia match.
            DrawingShapeEffectPreset.Bevel or
            DrawingShapeEffectPreset.Reflection or
            DrawingShapeEffectPreset.ThreeDRotation => new DrawingObjectEffect(preset),
            _ => null,
        };
    }

    private static void AddPictureBounds(
        PictureModel picture,
        DrawingAnchorProjection projection,
        List<DrawingObjectBounds> bounds)
    {
        if (!picture.IsVisible ||
            !projection.TryCreateBounds(
                picture.Anchor,
                picture.Width,
                picture.Height,
                picture.RotationDegrees,
                out var left,
                out var top,
                out var width,
                out var height,
                picture.AnchorOffsetX,
                picture.AnchorOffsetY))
        {
            return;
        }

        bounds.Add(CreatePictureDrawingBounds(picture, left, top, width, height));
    }

    /// <summary>Projects a picture for worksheet and clipboard rendering.</summary>
    public static DrawingObjectBounds CreatePictureDrawingBounds(
        PictureModel picture, double left, double top, double width, double height)
    {
        return new DrawingObjectBounds(
            SelectionPaneObjectKind.Picture,
            picture.Id,
            GetObjectDisplayName("Picture", picture.Name),
            picture.Anchor.Row,
            picture.Anchor.Col,
            left,
            top,
            width,
            height,
            picture.RotationDegrees,
            picture.FlipHorizontal,
            picture.FlipVertical,
            PictureKind: picture.Kind,
            ImageBytes: picture.Kind == PictureKind.Image && picture.DisplayImageBytes is { Length: > 0 } imageBytes
                ? imageBytes.ToArray()
                : null,
            ImageContentType: picture.DisplayContentType,
            CropLeft: picture.CropLeft,
            CropTop: picture.CropTop,
            CropRight: picture.CropRight,
            CropBottom: picture.CropBottom,
            SourceRowCount: picture.SourceRowCount,
            SourceColumnCount: picture.SourceColumnCount,
            PictureCells: picture.Kind == PictureKind.CellRangeSnapshot
                ? picture.Cells.ToArray()
                : []);
    }

    private static void AddTextBoxBounds(
        TextBoxModel textBox,
        WorkbookTheme theme,
        DrawingAnchorProjection projection,
        List<DrawingObjectBounds> bounds)
    {
        if (!textBox.IsVisible ||
            !projection.TryCreateBounds(
                textBox.Anchor,
                textBox.Width,
                textBox.Height,
                textBox.RotationDegrees,
                out var left,
                out var top,
                out var width,
                out var height,
                textBox.AnchorOffsetX,
                textBox.AnchorOffsetY))
        {
            return;
        }

        bounds.Add(CreateTextBoxDrawingBounds(textBox, theme, left, top, width, height));
    }

    /// <summary>Projects the authored object for both worksheet and clipboard rendering.</summary>
    public static DrawingObjectBounds CreateTextBoxDrawingBounds(
        TextBoxModel textBox, WorkbookTheme theme, double left, double top, double width, double height)
    {
        return new DrawingObjectBounds(
            SelectionPaneObjectKind.TextBox,
            textBox.Id,
            GetObjectDisplayName("Text Box", textBox.Name),
            textBox.Anchor.Row,
            textBox.Anchor.Col,
            left,
            top,
            width,
            height,
            textBox.RotationDegrees,
            textBox.FlipHorizontal,
            textBox.FlipVertical,
            Text: textBox.Text,
            FillColor: ResolveTextBoxFillColor(textBox, theme),
            OutlineColor: ResolveTextBoxOutlineColor(textBox, theme))
        {
            TextBoxStyle = new DrawingTextBoxStyle(textBox.TextFontFamily, textBox.TextFontSizePoints,
                textBox.TextBold, textBox.TextItalic, textBox.ResolveTextColor(theme),
                textBox.TextHAlign, textBox.TextVAnchor) { TextDocument = textBox.GetTextDocument() }
        };
    }

    private sealed class DrawingAnchorProjection(
        Sheet sheet,
        IReadOnlyList<RowMetric> rows,
        IReadOnlyList<ColMetric> columns,
        bool includeIntersecting,
        bool showFormulas)
    {
        public bool TryCreateBounds(
            CellAddress anchor, double width, double height, double rotation,
            out double left, out double top, out double normalizedWidth, out double normalizedHeight,
            double offsetX = 0, double offsetY = 0)
        {
            left = top = normalizedWidth = normalizedHeight = 0;
            if (rows.Count == 0 || columns.Count == 0)
                return false;

            var hasRow = TryFindRowMetric(rows, anchor.Row, out var row);
            var hasColumn = TryFindColumnMetric(columns, anchor.Col, out var column);
            if ((!hasRow || !hasColumn) && !includeIntersecting)
                return false;

            left = hasColumn ? column.LeftOffset : columns[0].LeftOffset + ColumnDistance(columns[0].Col, anchor.Col);
            top = hasRow ? row.TopOffset : rows[0].TopOffset + RowDistance(rows[0].Row, anchor.Row);
            left += offsetX;
            top += offsetY;
            normalizedWidth = NormalizeObjectExtent(width);
            normalizedHeight = NormalizeObjectExtent(height);
            if (!includeIntersecting)
                return true;

            // Rotation can bring an object into the selected range even when its unrotated
            // rectangle is outside it. Test the axis-aligned bounds of the rotated rectangle.
            var radians = double.IsFinite(rotation) ? rotation * Math.PI / 180 : 0;
            var cos = Math.Abs(Math.Cos(radians));
            var sin = Math.Abs(Math.Sin(radians));
            var halfWidth = (normalizedWidth * cos + normalizedHeight * sin) / 2;
            var halfHeight = (normalizedWidth * sin + normalizedHeight * cos) / 2;
            var centerX = left + normalizedWidth / 2;
            var centerY = top + normalizedHeight / 2;
            var viewportRight = columns[^1].LeftOffset + columns[^1].Width;
            var viewportBottom = rows[^1].TopOffset + rows[^1].Height;
            return centerX + halfWidth > 0 && centerY + halfHeight > 0 &&
                centerX - halfWidth < viewportRight && centerY - halfHeight < viewportBottom;
        }

        private double RowDistance(uint origin, uint target)
        {
            var first = Math.Min(origin, target);
            var end = Math.Max(origin, target);
            double distance = (end - first) * sheet.DefaultRowHeight;
            foreach (var (index, height) in sheet.RowHeights)
                if (index >= first && index < end)
                    distance += height - sheet.DefaultRowHeight;
            foreach (var index in sheet.HiddenRows.Concat(sheet.FilterHiddenRows).Concat(sheet.GroupHiddenRows).Distinct())
                if (index >= first && index < end)
                    distance -= sheet.RowHeights.GetValueOrDefault(index, sheet.DefaultRowHeight);
            return target < origin ? -distance : distance;
        }

        private double ColumnDistance(uint origin, uint target)
        {
            var first = Math.Min(origin, target);
            var end = Math.Max(origin, target);
            var defaultWidth = GetDefaultColumnWidthPixels(sheet);
            double distance = (end - first) * defaultWidth;
            foreach (var (index, _) in sheet.ColumnWidths)
                if (index >= first && index < end)
                    distance += GetColumnWidthPixels(sheet, index) - defaultWidth;
            foreach (var index in sheet.HiddenCols.Concat(sheet.GroupHiddenCols).Distinct())
                if (index >= first && index < end)
                    distance -= GetColumnWidthPixels(sheet, index);
            return (target < origin ? -distance : distance) * (showFormulas ? 2 : 1);
        }
    }

    private static bool TryFindRowMetric(IReadOnlyList<RowMetric> rowMetrics, uint row, out RowMetric metric)
    {
        for (var i = 0; i < rowMetrics.Count; i++)
        {
            var candidate = rowMetrics[i];
            if (candidate.Row > row)
                break;
            if (candidate.Row == row)
            {
                metric = candidate;
                return true;
            }
        }

        metric = null!;
        return false;
    }

    private static bool TryFindColumnMetric(IReadOnlyList<ColMetric> colMetrics, uint column, out ColMetric metric)
    {
        for (var i = 0; i < colMetrics.Count; i++)
        {
            var candidate = colMetrics[i];
            if (candidate.Col > column)
                break;
            if (candidate.Col == column)
            {
                metric = candidate;
                return true;
            }
        }

        metric = null!;
        return false;
    }

    private static double NormalizeObjectExtent(double extent) =>
        double.IsFinite(extent) && extent > 0 ? extent : 1;

    private static CellColor? ResolveShapeFillColor(DrawingShapeModel shape, WorkbookTheme theme) =>
        shape.ResolveFillColor(theme, DrawingShapeModel.ResolveDefaultFillColor(theme));

    private static CellColor? ResolveShapeOutlineColor(DrawingShapeModel shape, WorkbookTheme theme) =>
        shape.GetEffectiveOutlineColor(theme, DrawingShapeModel.ResolveDefaultOutlineColor(theme));

    private static CellColor? ResolveTextBoxFillColor(TextBoxModel textBox, WorkbookTheme theme) =>
        textBox.ResolveFillColor(theme, CellColor.White);

    private static CellColor? ResolveTextBoxOutlineColor(TextBoxModel textBox, WorkbookTheme theme) =>
        textBox.OutlineHasNoFill
            ? null
            : textBox.GetEffectiveOutlineColor(theme, new CellColor(89, 89, 89));

    private static string GetObjectDisplayName(string fallback, string? name) =>
        string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
}
