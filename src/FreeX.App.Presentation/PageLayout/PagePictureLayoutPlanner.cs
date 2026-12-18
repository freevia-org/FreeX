using FreeX.App.Presentation.DrawingInteraction;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>Resolves printable pictures into page-space geometry, including pictures spanning pages.</summary>
public static class PagePictureLayoutPlanner
{
    /// <param name="scaleRatio">
    /// The page's resolved Scale%/Fit-to-pages ratio (see <see cref="PageContentRenderModelBuilder"/>'s
    /// own scaleRatio doc). <paramref name="gridLeft"/>/<paramref name="gridTop"/>/<paramref name="measurement"/>
    /// already carry this ratio when called from that builder, so only the picture's own intrinsic
    /// width/height (unrelated to the grid measurement) needs it applied here too. Defaults to 1.0
    /// (unscaled) for the source desktop print renderer's direct call, which applies its own scale via
    /// a drawing-surface transform instead.
    /// </param>
    public static IReadOnlyList<PagePictureBlock> Build(
        IReadOnlyList<PictureModel> pictures,
        IReadOnlyList<uint> pageRows,
        IReadOnlyList<uint> pageColumns,
        double gridLeft,
        double gridTop,
        PrintGridMeasurement measurement,
        double scaleRatio = 1.0,
        bool isRightToLeft = false,
        Sheet? sheet = null,
        IReadOnlyList<uint>? bodyRows = null,
        IReadOnlyList<uint>? bodyColumns = null,
        bool uniformGrid = false)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentNullException.ThrowIfNull(pageRows);
        ArgumentNullException.ThrowIfNull(pageColumns);
        ArgumentNullException.ThrowIfNull(measurement);

        if (pictures.Count == 0 || pageRows.Count == 0 || pageColumns.Count == 0)
            return [];

        if (!double.IsFinite(scaleRatio) || scaleRatio <= 0) return [];
        bodyRows ??= pageRows;
        bodyColumns ??= pageColumns;
        if (bodyRows.Count == 0 || bodyColumns.Count == 0) return [];
        var titleRows = pageRows.Count - bodyRows.Count;
        var titleColumns = pageColumns.Count - bodyColumns.Count;
        var bodyLeft = gridLeft + measurement.ColumnOffset(titleColumns);
        var bodyTop = gridTop + measurement.RowOffset(titleRows);
        var bodyWidth = measurement.ColumnOffset(pageColumns.Count) - measurement.ColumnOffset(titleColumns);
        var bodyHeight = measurement.RowOffset(pageRows.Count) - measurement.RowOffset(titleRows);
        var clip = new LayoutRect(bodyLeft, bodyTop, bodyWidth, bodyHeight);
        var rowIndexes = BuildPositionLookup(pageRows);
        var columnIndexes = BuildPositionLookup(pageColumns);
        var columnPositions = new Dictionary<uint, double>();
        var rowPositions = new Dictionary<uint, double>();
        var pageColumnOffset = sheet is null || uniformGrid ? 0 : ChartAnchorGeometry.ConvertColumnOffsetToGridSpace(sheet,
            ChartAnchorGeometry.SumColumnPixels(sheet, 1, bodyColumns[0] - 1));
        var pageRowOffset = sheet is null || uniformGrid ? 0 : ChartAnchorGeometry.ConvertRowOffsetToGridSpace(sheet,
            ChartAnchorGeometry.SumRowPixels(sheet, 1, bodyRows[0] - 1));
        var blocks = new List<PagePictureBlock>();
        foreach (var picture in pictures)
        {
            if (!picture.IsVisible || !picture.PrintObject || picture.Anchor.Row == 0 || picture.Anchor.Col == 0 ||
                !double.IsFinite(picture.Width) || !double.IsFinite(picture.Height) ||
                !double.IsFinite(picture.AnchorOffsetX) || !double.IsFinite(picture.AnchorOffsetY) ||
                !double.IsFinite(picture.RotationDegrees))
                continue;

            if (picture.Kind == PictureKind.Image &&
                (picture.DisplayImageBytes is not { Length: > 0 } || string.IsNullOrEmpty(picture.DisplayContentType)))
                continue;

            if (picture.Kind == PictureKind.CellRangeSnapshot && picture.Cells.Count == 0)
                continue;

            double left, top;
            if (sheet is null)
            {
                if (!rowIndexes.TryGetValue(picture.Anchor.Row, out var rowIndex) ||
                    !columnIndexes.TryGetValue(picture.Anchor.Col, out var columnIndex)) continue;
                left = gridLeft + measurement.ColumnOffset(columnIndex) + picture.AnchorOffsetX * scaleRatio;
                top = gridTop + measurement.RowOffset(rowIndex) + picture.AnchorOffsetY * scaleRatio;
            }
            else if (uniformGrid)
            {
                left = bodyLeft + VisibleDistance(bodyColumns[0], picture.Anchor.Col, sheet.IsColEffectivelyHidden) * measurement.ColumnWidth + picture.AnchorOffsetX * scaleRatio;
                top = bodyTop + VisibleDistance(bodyRows[0], picture.Anchor.Row, sheet.IsRowEffectivelyHidden) * measurement.RowHeight + picture.AnchorOffsetY * scaleRatio;
            }
            else
            {
                if (!columnPositions.TryGetValue(picture.Anchor.Col, out var x))
                    columnPositions[picture.Anchor.Col] = x = ChartAnchorGeometry.ConvertColumnOffsetToGridSpace(sheet,
                        ChartAnchorGeometry.SumColumnPixels(sheet, 1, picture.Anchor.Col - 1));
                if (!rowPositions.TryGetValue(picture.Anchor.Row, out var y))
                    rowPositions[picture.Anchor.Row] = y = ChartAnchorGeometry.ConvertRowOffsetToGridSpace(sheet,
                        ChartAnchorGeometry.SumRowPixels(sheet, 1, picture.Anchor.Row - 1));
                left = bodyLeft + (x + picture.AnchorOffsetX - pageColumnOffset) * scaleRatio;
                top = bodyTop + (y + picture.AnchorOffsetY - pageRowOffset) * scaleRatio;
            }
            // Print titles occupy their own repeated bands. Resolve anchors in those bands
            // against the printed slots, including on pages where the body has moved on.
            var titleColumn = sheet is not null && columnIndexes.TryGetValue(picture.Anchor.Col, out var titleColumnIndex)
                && titleColumnIndex < titleColumns;
            var titleRow = sheet is not null && rowIndexes.TryGetValue(picture.Anchor.Row, out var titleRowIndex)
                && titleRowIndex < titleRows;
            if (titleColumn)
                left = gridLeft + measurement.ColumnOffset(columnIndexes[picture.Anchor.Col]) + picture.AnchorOffsetX * scaleRatio;
            if (titleRow)
                top = gridTop + measurement.RowOffset(rowIndexes[picture.Anchor.Row]) + picture.AnchorOffsetY * scaleRatio;
            var pictureClip = clip;
            if (titleColumn && pageColumns[titleColumns - 1] + 1 != bodyColumns[0])
                pictureClip = pictureClip with { X = gridLeft, Width = measurement.ColumnOffset(titleColumns) };
            else if (titleColumn)
                pictureClip = pictureClip with { X = gridLeft, Width = measurement.ColumnOffset(pageColumns.Count) };
            if (titleRow && pageRows[titleRows - 1] + 1 != bodyRows[0])
                pictureClip = pictureClip with { Y = gridTop, Height = measurement.RowOffset(titleRows) };
            else if (titleRow)
                pictureClip = pictureClip with { Y = gridTop, Height = measurement.RowOffset(pageRows.Count) };
            var bounds = new LayoutRect(left, top, Math.Max(1, picture.Width * scaleRatio), Math.Max(1, picture.Height * scaleRatio));
            if (!double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) ||
                !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom)) continue;
            var radians = picture.RotationDegrees % 360 * Math.PI / 180;
            var rotatedWidth = Math.Abs(bounds.Width * Math.Cos(radians)) + Math.Abs(bounds.Height * Math.Sin(radians));
            var rotatedHeight = Math.Abs(bounds.Width * Math.Sin(radians)) + Math.Abs(bounds.Height * Math.Cos(radians));
            var centerX = bounds.Left + bounds.Width / 2;
            var centerY = bounds.Top + bounds.Height / 2;
            if (centerX + rotatedWidth / 2 <= pictureClip.Left || centerX - rotatedWidth / 2 >= pictureClip.Right ||
                centerY + rotatedHeight / 2 <= pictureClip.Top || centerY - rotatedHeight / 2 >= pictureClip.Bottom) continue;

            var block = new PagePictureBlock(
                picture.Id,
                bounds,
                new PictureCropRatios(picture.CropLeft, picture.CropTop, picture.CropRight, picture.CropBottom),
                picture.Kind == PictureKind.Image ? picture.DisplayImageBytes! : [],
                picture.Kind == PictureKind.Image ? picture.DisplayContentType! : string.Empty)
            {
                RotationDegrees = picture.RotationDegrees,
                FlipHorizontal = picture.FlipHorizontal,
                FlipVertical = picture.FlipVertical,
                BodyClip = centerX - rotatedWidth / 2 < pictureClip.Left || centerX + rotatedWidth / 2 > pictureClip.Right ||
                    centerY - rotatedHeight / 2 < pictureClip.Top || centerY + rotatedHeight / 2 > pictureClip.Bottom ? pictureClip : null
            };
            if (picture.Kind == PictureKind.CellRangeSnapshot)
            {
                block = block with
                {
                    CellRangeSnapshot = new DrawingPictureGrid(
                        Math.Max(1, picture.SourceRowCount),
                        Math.Max(1, picture.SourceColumnCount),
                        picture.Cells.ToArray()),
                    IsRightToLeft = isRightToLeft,
                };
            }
            blocks.Add(block);
        }

        return blocks;
    }

    private static int VisibleDistance(uint origin, uint target, Func<uint, bool> isHidden)
    {
        var count = 0;
        for (var index = Math.Min(origin, target); index < Math.Max(origin, target); index++)
            if (!isHidden(index)) count++;
        return target < origin ? -count : count;
    }

    private static IReadOnlyDictionary<uint, int> BuildPositionLookup(IReadOnlyList<uint> indexes)
    {
        var lookup = new Dictionary<uint, int>(indexes.Count);
        for (var i = 0; i < indexes.Count; i++)
            lookup[indexes[i]] = i;

        return lookup;
    }
}
