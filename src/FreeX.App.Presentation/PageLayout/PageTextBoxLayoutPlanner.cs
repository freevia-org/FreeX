using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>
/// Resolves worksheet text boxes into portable page-space blocks. Renderers still own platform text
/// drawing, clipping, and selectable-text overlays; this planner owns the shared print placement,
/// page inclusion, minimum size, text inset, and effective colors.
/// </summary>
public static class PageTextBoxLayoutPlanner
{
    /// <summary>Minimum printed text-box width in device-independent units, matching the desktop print renderer.</summary>
    public const double MinimumWidth = TextBoxFrameLayoutPlanner.MinimumWidth;

    /// <summary>Minimum printed text-box height in device-independent units, matching the desktop print renderer.</summary>
    public const double MinimumHeight = TextBoxFrameLayoutPlanner.MinimumHeight;

    /// <summary>Inset between a printed text-box border and its text content.</summary>
    public const double TextInset = TextBoxFrameLayoutPlanner.TextInset;

    /// <summary>Alpha used for text-box fills by the source desktop print renderer.</summary>
    public const byte FillAlpha = 242;

    /// <param name="scaleRatio">
    /// The page's resolved Scale%/Fit-to-pages ratio (see <see cref="PageContentRenderModelBuilder"/>'s
    /// own scaleRatio doc). <paramref name="gridLeft"/>/<paramref name="gridTop"/>/<paramref name="measurement"/>
    /// already carry this ratio when called from that builder, so only the text box's own intrinsic
    /// width/height/font size (unrelated to the grid measurement) need it applied here too. Defaults to
    /// 1.0 (unscaled) for the source desktop print renderer's direct call, which applies its own scale
    /// via a drawing-surface transform instead.
    /// </param>
    public static IReadOnlyList<PageTextBoxBlock> Build(
        IReadOnlyList<TextBoxModel> textBoxes,
        WorkbookTheme workbookTheme,
        IReadOnlyList<uint> pageRows,
        IReadOnlyList<uint> pageColumns,
        double gridLeft,
        double gridTop,
        PrintGridMeasurement measurement,
        double scaleRatio = 1.0,
        Sheet? sheet = null,
        IReadOnlyList<uint>? bodyRows = null,
        IReadOnlyList<uint>? bodyColumns = null,
        bool uniformGrid = false)
    {
        ArgumentNullException.ThrowIfNull(textBoxes);
        ArgumentNullException.ThrowIfNull(workbookTheme);
        ArgumentNullException.ThrowIfNull(pageRows);
        ArgumentNullException.ThrowIfNull(pageColumns);
        ArgumentNullException.ThrowIfNull(measurement);

        if (textBoxes.Count == 0 || pageRows.Count == 0 || pageColumns.Count == 0)
            return [];

        if (!double.IsFinite(scaleRatio) || scaleRatio <= 0) return [];
        bodyRows ??= pageRows;
        bodyColumns ??= pageColumns;
        if (bodyRows.Count == 0 || bodyColumns.Count == 0) return [];
        var titleRows = pageRows.Count - bodyRows.Count;
        var titleColumns = pageColumns.Count - bodyColumns.Count;
        var bodyLeft = gridLeft + measurement.ColumnOffset(titleColumns);
        var bodyTop = gridTop + measurement.RowOffset(titleRows);
        var bodyClip = new LayoutRect(bodyLeft, bodyTop,
            measurement.ColumnOffset(pageColumns.Count) - measurement.ColumnOffset(titleColumns),
            measurement.RowOffset(pageRows.Count) - measurement.RowOffset(titleRows));
        var pageColumnOffset = sheet is null || uniformGrid ? 0 : ChartAnchorGeometry.ConvertColumnOffsetToGridSpace(sheet,
            ChartAnchorGeometry.SumColumnPixels(sheet, 1, bodyColumns[0] - 1));
        var pageRowOffset = sheet is null || uniformGrid ? 0 : ChartAnchorGeometry.ConvertRowOffsetToGridSpace(sheet,
            ChartAnchorGeometry.SumRowPixels(sheet, 1, bodyRows[0] - 1));
        var rowIndexes = BuildPositionLookup(pageRows);
        var columnIndexes = BuildPositionLookup(pageColumns);
        var blocks = new List<PageTextBoxBlock>();
        foreach (var textBox in textBoxes)
        {
            if (!textBox.IsVisible || !textBox.PrintObject || textBox.Anchor.Row == 0 || textBox.Anchor.Col == 0 ||
                !double.IsFinite(textBox.Width) || !double.IsFinite(textBox.Height) ||
                !double.IsFinite(textBox.AnchorOffsetX) || !double.IsFinite(textBox.AnchorOffsetY) ||
                !double.IsFinite(textBox.RotationDegrees)) continue;

            double left, top;
            if (sheet is null)
            {
                if (!rowIndexes.TryGetValue(textBox.Anchor.Row, out var rowIndex) ||
                    !columnIndexes.TryGetValue(textBox.Anchor.Col, out var columnIndex)) continue;
                left = gridLeft + measurement.ColumnOffset(columnIndex) + textBox.AnchorOffsetX * scaleRatio;
                top = gridTop + measurement.RowOffset(rowIndex) + textBox.AnchorOffsetY * scaleRatio;
            }
            else if (uniformGrid)
            {
                left = bodyLeft + VisibleDistance(bodyColumns[0], textBox.Anchor.Col, sheet.IsColEffectivelyHidden) * measurement.ColumnWidth + textBox.AnchorOffsetX * scaleRatio;
                top = bodyTop + VisibleDistance(bodyRows[0], textBox.Anchor.Row, sheet.IsRowEffectivelyHidden) * measurement.RowHeight + textBox.AnchorOffsetY * scaleRatio;
            }
            else
            {
                var x = ChartAnchorGeometry.ConvertColumnOffsetToGridSpace(sheet,
                    ChartAnchorGeometry.SumColumnPixels(sheet, 1, textBox.Anchor.Col - 1));
                var y = ChartAnchorGeometry.ConvertRowOffsetToGridSpace(sheet,
                    ChartAnchorGeometry.SumRowPixels(sheet, 1, textBox.Anchor.Row - 1));
                left = bodyLeft + (x + textBox.AnchorOffsetX - pageColumnOffset) * scaleRatio;
                top = bodyTop + (y + textBox.AnchorOffsetY - pageRowOffset) * scaleRatio;
            }
            var titleColumn = sheet is not null && columnIndexes.TryGetValue(textBox.Anchor.Col, out var ci) && ci < titleColumns;
            var titleRow = sheet is not null && rowIndexes.TryGetValue(textBox.Anchor.Row, out var ri) && ri < titleRows;
            if (titleColumn) left = gridLeft + measurement.ColumnOffset(columnIndexes[textBox.Anchor.Col]) + textBox.AnchorOffsetX * scaleRatio;
            if (titleRow) top = gridTop + measurement.RowOffset(rowIndexes[textBox.Anchor.Row]) + textBox.AnchorOffsetY * scaleRatio;
            var clip = bodyClip;
            if (titleColumn)
                clip = clip with { X = gridLeft, Width = pageColumns[titleColumns - 1] + 1 == bodyColumns[0]
                    ? measurement.ColumnOffset(pageColumns.Count) : measurement.ColumnOffset(titleColumns) };
            if (titleRow)
                clip = clip with { Y = gridTop, Height = pageRows[titleRows - 1] + 1 == bodyRows[0]
                    ? measurement.RowOffset(pageRows.Count) : measurement.RowOffset(titleRows) };
            var layout = TextBoxFrameLayoutPlanner.CreateNormalized(new LayoutRect(
                left, top, textBox.Width * scaleRatio, textBox.Height * scaleRatio),
                MinimumWidth * scaleRatio, MinimumHeight * scaleRatio, TextInset * scaleRatio);
            var bounds = layout.Bounds;
            if (!double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom)) continue;
            var radians = textBox.RotationDegrees % 360 * Math.PI / 180;
            var halfWidth = (Math.Abs(bounds.Width * Math.Cos(radians)) + Math.Abs(bounds.Height * Math.Sin(radians))) / 2;
            var halfHeight = (Math.Abs(bounds.Width * Math.Sin(radians)) + Math.Abs(bounds.Height * Math.Cos(radians))) / 2;
            var cx = bounds.Left + bounds.Width / 2;
            var cy = bounds.Top + bounds.Height / 2;
            if (cx + halfWidth <= clip.Left || cx - halfWidth >= clip.Right ||
                cy + halfHeight <= clip.Top || cy - halfHeight >= clip.Bottom) continue;
            var fill = textBox.ResolveFillColor(workbookTheme, CellColor.White);
            var outline = textBox.GetEffectiveOutlineColor(workbookTheme, new CellColor(89, 89, 89));

            blocks.Add(new PageTextBoxBlock(
                textBox.Id,
                layout.Bounds,
                layout.TextBounds,
                textBox.Text,
                fill is { } fillColor ? PresentationRgb.FromCellColor(fillColor) : null,
                FillAlpha,
                // R91-commands-insert-object-5-1: an explicitly line-suppressed text box (e.g.
                // Excel's Insert > Text Box default) must print with no border, not the fallback gray.
                textBox.OutlineHasNoFill ? null : PresentationRgb.FromCellColor(outline),
                OutlineThickness: scaleRatio,
                new PageTextFont(
                    string.IsNullOrWhiteSpace(textBox.TextFontFamily) ? PageContentRenderModelBuilder.PrintFontFamily : textBox.TextFontFamily,
                    (double.IsFinite(textBox.TextFontSizePoints) && textBox.TextFontSizePoints > 0
                        ? textBox.TextFontSizePoints * (96.0 / 72.0)
                        : PageContentRenderModelBuilder.PrintFontSize) * scaleRatio,
                    textBox.TextBold,
                    textBox.TextItalic,
                    PresentationRgb.FromCellColor(textBox.ResolveTextColor(workbookTheme) ?? new CellColor(0, 0, 0))))
            {
                BodyClip = cx - halfWidth < clip.Left || cx + halfWidth > clip.Right ||
                    cy - halfHeight < clip.Top || cy + halfHeight > clip.Bottom ? clip : null,
                RichText = textBox.GetTextDocument() is { } document
                    ? ShapeTextStyleResolver.ResolveWithLegacyAlignment(document, workbookTheme, textBox.TextHAlign) : null,
                DefaultTextFamily = workbookTheme.MinorFontName,
                TextScale = scaleRatio,
                ForceBlackText = sheet?.PrintBlackAndWhite == true,
                RotationDegrees = textBox.RotationDegrees,
                FlipHorizontal = textBox.FlipHorizontal,
                FlipVertical = textBox.FlipVertical,
                HorizontalAlignment = textBox.TextHAlign,
                VerticalAlignment = textBox.TextVAnchor
            });
        }

        return blocks;
    }

    private static int VisibleDistance(uint origin, uint target, Func<uint, bool> isHidden)
    {
        var count = 0;
        for (var index = Math.Min(origin, target); index < Math.Max(origin, target); index++)
            if (!isHidden(index)) count++;
        return target >= origin ? count : -count;
    }

    private static IReadOnlyDictionary<uint, int> BuildPositionLookup(IReadOnlyList<uint> indexes)
    {
        var lookup = new Dictionary<uint, int>(indexes.Count);
        for (var i = 0; i < indexes.Count; i++)
            lookup[indexes[i]] = i;

        return lookup;
    }
}
