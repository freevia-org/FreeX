using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.App.Presentation.Sparklines;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private Canvas? _quickAnalysisPreviewLayer;

    private void ShowQuickAnalysisPreview(QuickAnalysisShellItemPlan item)
    {
        var plan = _quickAnalysisSession.PlanPreview(item);
        if (plan.StatusText is { } statusText)
            _statusText.Text = statusText;

        if (!plan.IsVisible || _cellAffordanceOverlay is not { } overlay)
        {
            ClearQuickAnalysisPreview(resetStatus: false);
            return;
        }

        RemoveQuickAnalysisPreviewLayer();
        var layer = new Canvas
        {
            Width = overlay.Width,
            Height = overlay.Height,
            IsHitTestVisible = false,
            ClipToBounds = true,
        };
        // Formatting and adjacent outputs operate on each selected area. Charts
        // and tables use the active range, so their previews retain that scope.
        var tablePreview = item.Action.Kind == QuickAnalysisShellActionKind.CreateTable
            ? QuickAnalysisTablePreview.Create(_session.ActiveSheet, _session.SelectedRange, _session.Workbook.Theme)
            : null;
        var areas = tablePreview is not null
            ? [(Source: tablePreview.Range, Preview: tablePreview.Range)]
            : _session.SelectedRanges.Count > 1 &&
            item.HoverPreview.PreviewKind is QuickAnalysisPreviewKind.ConditionalFormat or
                QuickAnalysisPreviewKind.Total or QuickAnalysisPreviewKind.Sparkline
            ? _session.SelectedRanges.Distinct().Select(area =>
                (Source: area, Preview: QuickAnalysisPlanner.BuildPreviewRange(area, item.HoverPreview.PreviewKind, item.HoverPreview.Route.TotalOrientation))).ToArray()
            : [(Source: _session.SelectedRange, Preview: plan.Range!.Value)];
        foreach (var area in areas)
        {
            var preview = area.Preview;
            GridRange? totalData = null;
            if (item.HoverPreview.PreviewKind == QuickAnalysisPreviewKind.Total)
            {
                var description = QuickAnalysisSelectionReader.Describe(_session.ActiveSheet, area.Source);
                if (!QuickAnalysisSelectionReader.TryGetDataRange(description, out var data))
                    continue;
                totalData = data;
                if (item.HoverPreview.Route.TotalOrientation != QuickAnalysisTotalOrientation.Row && area.Source.End.Col < CellAddress.MaxCol)
                    preview = new GridRange(new CellAddress(data.Start.Sheet, data.Start.Row, area.Source.End.Col + 1),
                        new CellAddress(data.Start.Sheet, data.End.Row, area.Source.End.Col + 1));
            }
            AddQuickAnalysisPreviewArea(layer, preview, area.Source, plan.Visual, item.HoverPreview.Route, item.Action.ChartType, totalData, tablePreview);
        }

        if (layer.Children.Count == 0)
            return;
        overlay.Children.Insert(0, layer);
        _quickAnalysisPreviewLayer = layer;
    }

    private void AddQuickAnalysisPreviewArea(
        Canvas layer, GridRange range, GridRange sourceRange, QuickAnalysisPreviewVisualKind kind,
        QuickAnalysisCommandRoute route, ChartType? chartType, GridRange? totalData, QuickAnalysisTablePreview? tablePreview)
    {
        var initialChildCount = layer.Children.Count;
        var viewport = _session.Viewport;
        var zoom = GetActiveZoomFactor();
        var showHeadings = _session.IsShowingHeadings;
        var rowHeaderWidth = showHeadings ? GetRowHeaderWidth(viewport, zoom) : 0;
        var columnHeaderHeight = showHeadings ? GetColumnHeaderHeight(viewport, zoom) : 0;
        var displayViewport = CreateQuickAnalysisDisplayViewport(viewport, zoom);
        var rows = displayViewport.RowMetrics
            .Where(metric => metric.Row >= range.Start.Row && metric.Row <= range.End.Row)
            .ToArray();
        var columns = displayViewport.ColMetrics
            .Where(metric => metric.Col >= range.Start.Col && metric.Col <= range.End.Col)
            .ToArray();
        if (rows.Length == 0 || columns.Length == 0)
            return;

        var sheet = _session.ActiveSheet;
        var conditionalPreview = QuickAnalysisConditionalPreview.Create(
            kind, sheet, range, route.ConditionalFormat, _session.Workbook.Uses1904DateSystem);
        var spans = ResolveVisibleSelectionGridSpans(range, displayViewport.RowMetrics, displayViewport.ColMetrics).ToArray();
        if (spans.Length == 0)
            return;

        // The popup is anchored to the last displayed selection. Keep preview cards near
        // that same fragment when split panes repeat the selected addresses.
        var anchorSpan = spans[^1];
        var anchorFirstRow = displayViewport.RowMetrics[anchorSpan.RowIndex];
        var anchorLastRow = displayViewport.RowMetrics[anchorSpan.RowIndex + anchorSpan.RowSpan - 1];
        var anchorFirstColumn = displayViewport.ColMetrics[anchorSpan.ColIndex];
        var anchorLastColumn = displayViewport.ColMetrics[anchorSpan.ColIndex + anchorSpan.ColSpan - 1];
        var selectionLeft = anchorFirstColumn.LeftOffset + rowHeaderWidth;
        var selectionTop = anchorFirstRow.TopOffset + columnHeaderHeight;
        var selectionRight = anchorLastColumn.LeftOffset + anchorLastColumn.Width + rowHeaderWidth;
        var selectionBottom = anchorLastRow.TopOffset + anchorLastRow.Height + columnHeaderHeight;

        // A split pane can display the same addresses in several bands, with
        // unselected cells between them. Outline each visible fragment separately.
        foreach (var span in spans)
        {
            var firstRow = displayViewport.RowMetrics[span.RowIndex];
            var lastRow = displayViewport.RowMetrics[span.RowIndex + span.RowSpan - 1];
            var firstColumn = displayViewport.ColMetrics[span.ColIndex];
            var lastColumn = displayViewport.ColMetrics[span.ColIndex + span.ColSpan - 1];
            AddPreviewRectangle(layer,
                rowHeaderWidth + firstColumn.LeftOffset,
                columnHeaderHeight + firstRow.TopOffset,
                lastColumn.LeftOffset + lastColumn.Width - firstColumn.LeftOffset,
                lastRow.TopOffset + lastRow.Height - firstRow.TopOffset,
                Brush(38, 91, 155, 213), Brush(47, 117, 181), borderThickness: 2);
        }
        var cellOverlayFill = kind switch
        {
            QuickAnalysisPreviewVisualKind.TotalFormula => Brush(70, 198, 239, 206),
            QuickAnalysisPreviewVisualKind.Table => Brush(58, 189, 215, 238),
            _ => Brushes.Transparent,
        };
        var cellOverlayBorder = kind switch
        {
            QuickAnalysisPreviewVisualKind.TotalFormula => Brush(84, 130, 53),
            QuickAnalysisPreviewVisualKind.Table => Brush(91, 155, 213),
            _ => Brushes.Transparent,
        };

        if (route.Kind == QuickAnalysisCommandKind.PivotTable)
        {
            var pivot = QuickAnalysisPivotPreview.Create(sheet, sourceRange);
            if (pivot is not null)
                AddPivotQuickAnalysisPreview(layer, pivot, selectionLeft, selectionTop, selectionBottom);
            return;
        }

        if (kind is QuickAnalysisPreviewVisualKind.ColumnChart or
            QuickAnalysisPreviewVisualKind.StackedColumnChart or
            QuickAnalysisPreviewVisualKind.LineChart or
            QuickAnalysisPreviewVisualKind.PieChart or
            QuickAnalysisPreviewVisualKind.BarChart or
            QuickAnalysisPreviewVisualKind.AreaChart or
            QuickAnalysisPreviewVisualKind.ScatterChart)
        {
            if (chartType is { } type)
                AddChartQuickAnalysisPreview(layer, type, sourceRange, selectionLeft, selectionTop, selectionRight, selectionBottom);
        }
        else if (kind is QuickAnalysisPreviewVisualKind.LineSparkline or
                 QuickAnalysisPreviewVisualKind.ColumnSparkline or
                 QuickAnalysisPreviewVisualKind.WinLossSparkline)
        {
            AddSparklineQuickAnalysisPreview(layer, kind, sourceRange, rows, columns, rowHeaderWidth, columnHeaderHeight, zoom);
        }
        else
        {
            var evaluator = totalData.HasValue ? new FormulaEvaluator() : null;
            var displayCells = kind is QuickAnalysisPreviewVisualKind.IconSet or QuickAnalysisPreviewVisualKind.ColorScale or QuickAnalysisPreviewVisualKind.Highlight or QuickAnalysisPreviewVisualKind.ClearFormat
                ? viewport.Cells.ToDictionary(cell => (cell.Row, cell.Col))
                : null;
            var highlightStyle = kind == QuickAnalysisPreviewVisualKind.Highlight ? conditionalPreview?.HighlightStyle : null;
            foreach (var row in rows)
            foreach (var column in columns)
            {
                var cellLeft = column.LeftOffset + rowHeaderWidth;
                var cellTop = row.TopOffset + columnHeaderHeight;
                var cellWidth = column.Width;
                var cellHeight = row.Height;
                var left = cellLeft + 3;
                var top = cellTop + 3;
                var width = Math.Max(0, cellWidth - 6);
                var height = Math.Max(0, cellHeight - 6);
                if ((width <= 0 || height <= 0) && kind is not (QuickAnalysisPreviewVisualKind.DataBars or QuickAnalysisPreviewVisualKind.ColorScale or QuickAnalysisPreviewVisualKind.Highlight or QuickAnalysisPreviewVisualKind.ClearFormat))
                    continue;

                var result = conditionalPreview?.Evaluate(sheet.GetValue(row.Row, column.Col)) ?? default;
                if (kind == QuickAnalysisPreviewVisualKind.ClearFormat)
                {
                    var address = new CellAddress(sheet.Id, row.Row, column.Col);
                    if (!sheet.ConditionalFormats.Any(rule => rule.Contains(address)))
                        continue;

                    var cell = _session.ResolveDisplayCellWithoutConditionalFormats(address);
                    // A conditional rule can format a blank cell with no stored cell record.
                    if (cell is null && displayCells is not null && displayCells.TryGetValue((row.Row, column.Col), out var blank))
                    {
                        var styleId = sheet.GetEffectiveStyleId(row.Row, column.Col);
                        cell = blank with
                        {
                            StyleId = styleId,
                            Style = _session.Workbook.GetStyle(styleId),
                            DisplayText = "",
                            ConditionalIcon = null,
                            ConditionalDataBar = null
                        };
                    }
                    if (cell is { } storedCell)
                    {
                        var visual = CreateCell(storedCell, row.Row, column.Col, zoom, cellWidth, cellHeight,
                            includeSelection: false, trackActiveCell: false, renderOnly: true);
                        visual.Background ??= Brushes.White;
                        Canvas.SetLeft(visual, cellLeft);
                        Canvas.SetTop(visual, cellTop);
                        layer.Children.Add(visual);
                    }
                }
                else if (kind == QuickAnalysisPreviewVisualKind.Highlight && conditionalPreview is not null)
                {
                    if (result.HighlightMatches && highlightStyle is not null)
                    {
                        var address = new CellAddress(sheet.Id, row.Row, column.Col);
                        var cell = displayCells is not null && displayCells.TryGetValue((row.Row, column.Col), out var visibleCell)
                            ? visibleCell
                            : _session.ResolveDisplayCell(address);
                        if (cell is { } displayCell)
                        {
                            var style = (displayCell.Style ?? CellStyle.Default).Clone();
                            style.FillColor = highlightStyle.FillColor;
                            style.FillThemeColor = highlightStyle.FillThemeColor;
                            style.FillPatternStyle = highlightStyle.FillPatternStyle;
                            style.GradientFill = highlightStyle.GradientFill;
                            style.FontColor = highlightStyle.FontColor;
                            style.FontThemeColor = highlightStyle.FontThemeColor;
                            style.Bold = highlightStyle.Bold;
                            var visual = CreateCell(displayCell with { Style = style }, row.Row, column.Col, zoom,
                                cellWidth, cellHeight, includeSelection: false, trackActiveCell: false, renderOnly: true);
                            Canvas.SetLeft(visual, cellLeft);
                            Canvas.SetTop(visual, cellTop);
                            layer.Children.Add(visual);
                        }
                    }
                }
                else if (kind == QuickAnalysisPreviewVisualKind.DataBars && result.DataBar is { } bar)
                {
                    var instruction = new CfDataBarRenderInstruction(
                        bar.StartFraction, bar.EndFraction, bar.FillColor, bar.Gradient, bar.Border,
                        ConditionalFormatCellRenderPlanner.DataBarHorizontalInset,
                        ConditionalFormatCellRenderPlanner.DataBarVerticalInset,
                        bar.IsNegative, bar.AxisFraction, bar.AxisColor, bar.BorderColor, bar.IsRightToLeft, bar.ShowValue);
                    var visual = CreateConditionalDataBarLayer(instruction, zoom);
                    visual.Width = cellWidth;
                    visual.Height = cellHeight;
                    Canvas.SetLeft(visual, cellLeft);
                    Canvas.SetTop(visual, cellTop);
                    layer.Children.Add(visual);
                }
                else if (kind == QuickAnalysisPreviewVisualKind.ColorScale && result.ColorScale is { } scale)
                {
                    var address = new CellAddress(sheet.Id, row.Row, column.Col);
                    var cell = displayCells is not null && displayCells.TryGetValue((row.Row, column.Col), out var visibleCell)
                        ? visibleCell
                        : _session.ResolveDisplayCell(address);
                    if (cell is { } displayCell)
                    {
                        // Paint the value and its formatting over the worksheet with the
                        // proposed fill. An opaque rectangle alone hides the value.
                        var style = (displayCell.Style ?? CellStyle.Default).Clone();
                        style.FillColor = new CellColor(scale.Fill.R, scale.Fill.G, scale.Fill.B);
                        style.FillThemeColor = null;
                        style.FillPatternStyle = CellFillPatternStyle.None;
                        style.GradientFill = null;
                        var visual = CreateCell(displayCell with { Style = style }, row.Row, column.Col,
                            zoom, cellWidth, cellHeight, includeSelection: false, trackActiveCell: false, renderOnly: true);
                        Canvas.SetLeft(visual, cellLeft);
                        Canvas.SetTop(visual, cellTop);
                        layer.Children.Add(visual);
                    }
                }
                else if (kind == QuickAnalysisPreviewVisualKind.IconSet && result.IconSet is { } iconSet)
                {
                    var address = new CellAddress(sheet.Id, row.Row, column.Col);
                    var cell = displayCells is not null && displayCells.TryGetValue((row.Row, column.Col), out var visibleCell)
                        ? visibleCell
                        : _session.ResolveDisplayCell(address);
                    if (cell is { } displayCell)
                    {
                        var previewCell = displayCell with
                        {
                            ConditionalIcon = new ConditionalFormatIcon(
                                iconSet.Style, iconSet.BucketIndex, iconSet.IconCount, iconSet.ShowValue),
                            ConditionalDataBar = null,
                            CommentDisplay = null
                        };
                        var visual = CreateCell(previewCell, row.Row, column.Col, zoom, cellWidth, cellHeight,
                            includeSelection: false, trackActiveCell: false, renderOnly: true);
                        visual.Background ??= Brushes.White;
                        Canvas.SetLeft(visual, cellLeft);
                        Canvas.SetTop(visual, cellTop);
                        layer.Children.Add(visual);
                    }
                }
                else if (kind == QuickAnalysisPreviewVisualKind.Table)
                {
                    if (tablePreview is not null)
                        AddTableQuickAnalysisPreviewCell(layer, tablePreview, sheet, row.Row, column.Col,
                            cellLeft, cellTop, cellWidth, cellHeight, zoom);
                    // PivotTable creation uses a separate destination and field layout.
                }
                else if (kind == QuickAnalysisPreviewVisualKind.TotalFormula && totalData is { } data && evaluator is not null)
                {
                    var destination = new CellAddress(sheet.Id, row.Row, column.Col);
                    var formula = QuickAnalysisTotalsPlanner.PreviewFormula(data, sourceRange, destination, route);
                    if (formula is null || _session.SelectedRanges.Any(area => area.Contains(destination)) ||
                        sheet.StructuredTables.Any(table => table.Range.Contains(destination)))
                        continue;
                    var value = evaluator.Evaluate(formula, sheet, _session.Workbook, destination);
                    var styleId = sheet.GetEffectiveStyleId(row.Row, column.Col);
                    var style = _session.Workbook.GetStyle(styleId);
                    if (route.TotalFormulaKind == QuickAnalysisTotalFormulaKind.PercentTotal)
                    {
                        style = style.Clone();
                        style.NumberFormat = QuickAnalysisTotalsPlanner.PercentTotalNumberFormat;
                    }
                    var cell = new DisplayCell(row.Row, column.Col, value,
                        NumberFormatter.Format(value, style.NumberFormat), formula, styleId, null, style);
                    var visual = CreateCell(cell, row.Row, column.Col, zoom, cellWidth, cellHeight,
                        includeSelection: false, trackActiveCell: false, renderOnly: true);
                    Canvas.SetLeft(visual, cellLeft);
                    Canvas.SetTop(visual, cellTop);
                    layer.Children.Add(visual);
                    AddPreviewRectangle(layer, cellLeft, cellTop, cellWidth, cellHeight,
                        Brushes.Transparent, cellOverlayBorder);
                }
                else if (!ReferenceEquals(cellOverlayFill, Brushes.Transparent))
                {
                    AddPreviewRectangle(layer, left, top, width, height, cellOverlayFill, cellOverlayBorder);
                }
            }
        }

        if (layer.Children.Count == initialChildCount)
        {
            AddPreviewRectangle(layer, selectionLeft + 2, selectionTop + 2,
                Math.Max(0, selectionRight - selectionLeft - 4), Math.Max(0, selectionBottom - selectionTop - 4),
                Brush(42, 0x4A, 0x90, 0xD9), Brush(0x4A, 0x90, 0xD9));
        }

    }

    private void ClearQuickAnalysisPreview(bool resetStatus = true)
    {
        var plan = _quickAnalysisSession.PlanPreviewClear(resetStatus);
        RemoveQuickAnalysisPreviewLayer();
        if (plan.ShouldResetStatus)
            _statusText.Text = StatusBarTextProvider.GetReadyText();
    }

    private void RemoveQuickAnalysisPreviewLayer()
    {
        if (_quickAnalysisPreviewLayer?.Parent is Panel parent)
            parent.Children.Remove(_quickAnalysisPreviewLayer);
        _quickAnalysisPreviewLayer = null;
    }

    private static void AddPreviewRectangle(
        Canvas canvas,
        double left,
        double top,
        double width,
        double height,
        IBrush fill,
        IBrush border,
        double borderThickness = 1)
    {
        if (width <= 0 || height <= 0)
            return;
        var rectangle = new Border
        {
            Width = width,
            Height = height,
            Background = fill,
            BorderBrush = border,
            BorderThickness = border == Brushes.Transparent ? new Thickness(0) : new Thickness(borderThickness),
        };
        Canvas.SetLeft(rectangle, left);
        Canvas.SetTop(rectangle, top);
        canvas.Children.Add(rectangle);
    }

    private void AddPivotQuickAnalysisPreview(
        Canvas layer, QuickAnalysisPivotPreview preview, double left, double top, double bottom)
    {
        if (preview.Rows.Count == 0 || layer.Width <= 0 || layer.Height <= 0)
            return;

        var accent = _session.Workbook.Theme.GetColor(WorkbookThemeColorSlot.Accent1);
        var content = new StackPanel { Spacing = 1 };
        content.Children.Add(new TextBlock
        {
            Text = UiText.Get(preview.SourceSampled ? "QuickAnalysis_PivotPreviewSampled" : "QuickAnalysis_PivotPreviewTitle"),
            FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Brushes.Black,
            Margin = new Thickness(4, 3)
        });
        foreach (var (row, index) in preview.Rows.Select((row, index) => (row, index)))
        {
            var line = new StackPanel { Orientation = global::Avalonia.Layout.Orientation.Horizontal, Spacing = 1 };
            foreach (var value in row)
            {
                line.Children.Add(new Border
                {
                    Width = 84, Height = 21,
                    Background = index == 0 ? Brush(accent.R, accent.G, accent.B) : Brushes.White,
                    Child = new TextBlock
                    {
                        Text = value, FontSize = 11, FontWeight = index == 0 ? FontWeight.Bold : FontWeight.Normal,
                        Foreground = index == 0 ? Brushes.White : Brushes.Black,
                        VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
                        Margin = new Thickness(3, 0), ClipToBounds = true
                    }
                });
            }
            content.Children.Add(line);
        }
        if (preview.OutputTruncated)
            content.Children.Add(new TextBlock { Text = UiText.Get("QuickAnalysis_PivotPreviewTruncated"), FontSize = 10, Margin = new Thickness(4, 2) });

        content.Measure(Size.Infinity);
        var natural = content.DesiredSize;
        var width = Math.Min(natural.Width + 4, layer.Width);
        var height = Math.Min(natural.Height + 4, layer.Height);
        var card = new Border
        {
            Width = width, Height = height, Background = Brushes.White,
            BorderBrush = Brush(47, 117, 181), BorderThickness = new Thickness(1),
            IsHitTestVisible = false, Child = new Viewbox { Stretch = Stretch.Uniform, Child = content }
        };
        Canvas.SetLeft(card, Math.Clamp(left, 0, Math.Max(0, layer.Width - width)));
        var preferredTop = bottom + height <= layer.Height ? bottom : top - height;
        Canvas.SetTop(card, Math.Clamp(preferredTop, 0, Math.Max(0, layer.Height - height)));
        layer.Children.Add(card);
    }

    private void AddTableQuickAnalysisPreviewCell(
        Canvas layer, QuickAnalysisTablePreview preview, Sheet sheet, uint row, uint col,
        double left, double top, double width, double height, double zoom)
    {
        if (!preview.Range.Contains(new CellAddress(sheet.Id, row, col)))
            return;

        var header = row == preview.Range.Start.Row;
        var fill = preview.Fill(row);
        var banding = preview.Banding;
        var border = banding.Border is { } color ? new CellBorder(BorderStyle.Thin, color) : (CellBorder?)null;
        // Match the style changes made by ApplyStructuredTableStyleCommand.
        var diff = header
            ? new StyleDiff(FillColor: fill, FontColor: banding.HeaderFontColor, Bold: true,
                BorderBottom: banding.HorizontalBorders ? null : border,
                BorderTop: banding.HorizontalBorders ? border : null)
            : new StyleDiff(FillColor: banding.HorizontalBorders && fill == CellColor.White ? null : fill,
                FontColor: CellColor.Black, Bold: false,
                ClearFill: banding.HorizontalBorders && fill == CellColor.White ? true : null,
                BorderTop: border, BorderRight: banding.HorizontalBorders ? null : border,
                BorderBottom: banding.HorizontalBorders && row != preview.Range.End.Row ? null : border,
                BorderLeft: banding.HorizontalBorders ? null : border);
        if (banding.HorizontalBorders && border is not null)
        {
            if (col == preview.Range.Start.Col) diff = diff with { BorderLeft = border };
            if (col == preview.Range.End.Col) diff = diff with { BorderRight = border };
        }

        var address = new CellAddress(sheet.Id, row, col);
        var value = sheet.GetValue(row, col);
        var styleId = sheet.GetEffectiveStyleId(row, col);
        var style = _session.Workbook.GetStyle(styleId);
        var cell = _session.ResolveDisplayCell(address) ??
            new DisplayCell(row, col, value, NumberFormatter.Format(value, style.NumberFormat), null, styleId, null, style);
        var visual = CreateCell(cell with { Style = diff.ApplyTo(cell.Style ?? style) }, row, col,
            zoom, width, height, includeSelection: false, trackActiveCell: false, renderOnly: true);
        Canvas.SetLeft(visual, left);
        Canvas.SetTop(visual, top);
        layer.Children.Add(visual);

        if (!header || width < 20 * zoom || height < 12 * zoom)
            return;

        // The newly created table has filter buttons on its header row.
        var buttonSize = Math.Min(14 * zoom, height - 2);
        var buttonLeft = left + width - buttonSize - 2;
        var buttonTop = top + (height - buttonSize) / 2;
        AddPreviewRectangle(layer, buttonLeft, buttonTop, buttonSize, buttonSize,
            Brushes.White, Brush(142, 153, 166), 1);
        var centerX = buttonLeft + buttonSize / 2;
        var centerY = buttonTop + buttonSize / 2;
        var pen = Brush(45, 55, 65);
        AddPreviewLine(layer, new Point(centerX - buttonSize / 4, centerY - buttonSize / 8),
            new Point(centerX, centerY + buttonSize / 8), pen, 1);
        AddPreviewLine(layer, new Point(centerX, centerY + buttonSize / 8),
            new Point(centerX + buttonSize / 4, centerY - buttonSize / 8), pen, 1);
    }

    private void AddChartQuickAnalysisPreview(
        Canvas layer, ChartType type, GridRange selection, double left, double top, double right, double bottom)
    {
        // Use the insertion source range and detached model so the preview never changes the workbook.
        var sheet = _session.ActiveSheet;
        var range = ChartInsertionPlanner.ResolveDataRange(sheet, selection);
        var chart = AddChartCommand.CreateChartModel(range, type);
        var inset = 28d;
        var plot = new PlotRect(inset, inset, chart.Width - 2 * inset, chart.Height - 2 * inset);
        var request = ChartLayoutRequestBuilder.TryBuild(chart, plot, BuildChartSourceAccessor(chart), ChartTextMeasurer,
            sheet, FreeX.App.Services.ChartSeriesNameResolver.Create(_session.Workbook, chart),
            FreeX.App.Services.ChartSeriesValueResolver.Create(_session.Workbook, chart));
        if (request is null || layer.Width <= 0 || layer.Height <= 0)
            return;

        var width = Math.Min(240, layer.Width);
        var height = Math.Min(width * chart.Height / chart.Width, layer.Height);
        width = height * chart.Width / chart.Height;
        var visual = AvaloniaChartVisualFactory.Render(chart, request, _session.Workbook.Theme, chart.Width, chart.Height);
        var preview = new Border
        {
            Width = width,
            Height = height,
            Background = Brushes.White,
            BorderBrush = Brush(47, 117, 181),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
            Child = new Viewbox { Stretch = Stretch.Fill, Child = visual.Canvas }
        };
        var x = Math.Clamp(left, 0, Math.Max(0, layer.Width - width));
        var preferredTop = bottom + height <= layer.Height ? bottom : top - height;
        var y = Math.Clamp(preferredTop, 0, Math.Max(0, layer.Height - height));
        Canvas.SetLeft(preview, x);
        Canvas.SetTop(preview, y);
        layer.Children.Add(preview);
    }

    private void AddSparklineQuickAnalysisPreview(
        Canvas canvas,
        QuickAnalysisPreviewVisualKind kind,
        GridRange sourceRange,
        IReadOnlyList<RowMetric> rows,
        IReadOnlyList<ColMetric> columns,
        double rowHeaderWidth,
        double columnHeaderHeight,
        double zoom)
    {
        if (sourceRange.End.Col >= CellAddress.MaxCol)
            return;
        // Split panes can display the destination column more than once.
        var targetColumns = columns.Where(column => column.Col == sourceRange.End.Col + 1).ToArray();
        if (targetColumns.Length == 0)
            return;

        var sheet = _session.ActiveSheet;
        var description = QuickAnalysisSelectionReader.Describe(sheet, sourceRange);
        if (!QuickAnalysisSelectionReader.TryGetDataRange(description, out var dataRows))
            return;
        if (!QuickAnalysisSparklinePlanner.TryGetDataColumns(sourceRange, description.ColumnKinds, out var firstCol, out var lastCol))
            return;

        var sparklineKind = kind switch
        {
            QuickAnalysisPreviewVisualKind.ColumnSparkline => SparklineKind.Column,
            QuickAnalysisPreviewVisualKind.WinLossSparkline => SparklineKind.WinLoss,
            _ => SparklineKind.Line
        };
        foreach (var row in rows)
        {
            if (row.Row < dataRows.Start.Row || row.Row > dataRows.End.Row)
                continue;
            var height = row.Height;
            if (height <= 0)
                continue;

            var model = new SparklineModel
            {
                DataRange = new GridRange(new CellAddress(sheet.Id, row.Row, firstCol), new CellAddress(sheet.Id, row.Row, lastCol)),
                Location = new CellAddress(sheet.Id, row.Row, sourceRange.End.Col + 1),
                Kind = sparklineKind
            };
            var values = SparklineSeriesReader.ReadSeries(_session.Workbook, sheet, model);
            foreach (var targetColumn in targetColumns)
            {
                if (targetColumn.Width <= 0)
                    continue;
                var panel = new SparklineCellPanel(values, model, zoomFactor: zoom)
                    { Width = targetColumn.Width, Height = height };
                Canvas.SetLeft(panel, targetColumn.LeftOffset + rowHeaderWidth);
                Canvas.SetTop(panel, row.TopOffset + columnHeaderHeight);
                canvas.Children.Add(panel);
            }
        }
    }

    private static void AddPreviewLine(Canvas canvas, Point start, Point end, IBrush stroke, double thickness)
    {
        canvas.Children.Add(new Line
        {
            StartPoint = start,
            EndPoint = end,
            Stroke = stroke,
            StrokeThickness = thickness,
        });
    }

}
