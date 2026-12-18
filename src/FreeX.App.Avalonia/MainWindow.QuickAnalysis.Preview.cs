using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

using FreeX.App.Presentation.QuickAnalysis;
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
        var areas = _session.SelectedRanges.Count > 1 &&
            item.HoverPreview.PreviewKind is QuickAnalysisPreviewKind.ConditionalFormat or
                QuickAnalysisPreviewKind.Total or QuickAnalysisPreviewKind.Sparkline
            ? _session.SelectedRanges.Distinct().Select(area =>
                QuickAnalysisPlanner.BuildPreviewRange(area, item.HoverPreview.PreviewKind)).ToArray()
            : [plan.Range!.Value];
        foreach (var area in areas)
            AddQuickAnalysisPreviewArea(layer, area, plan.Visual);

        if (layer.Children.Count == 0)
            return;
        overlay.Children.Insert(0, layer);
        _quickAnalysisPreviewLayer = layer;
    }

    private void AddQuickAnalysisPreviewArea(Canvas layer, GridRange range, QuickAnalysisPreviewVisualKind kind)
    {
        var initialChildCount = layer.Children.Count;
        var viewport = _session.Viewport;
        var zoom = GetActiveZoomFactor();
        var showHeadings = _session.IsShowingHeadings;
        var rowHeaderWidth = showHeadings ? GetRowHeaderWidth(viewport, zoom) : 0;
        var columnHeaderHeight = showHeadings ? GetColumnHeaderHeight(viewport, zoom) : 0;
        var rows = CombineSplitRowMetrics(viewport)
            .Where(metric => metric.Row >= range.Start.Row && metric.Row <= range.End.Row)
            .ToArray();
        var columns = CombineSplitColumnMetrics(viewport)
            .Where(metric => metric.Col >= range.Start.Col && metric.Col <= range.End.Col)
            .ToArray();
        if (rows.Length == 0 || columns.Length == 0)
            return;

        var cells = viewport.Cells.ToDictionary(cell => (cell.Row, cell.Col));
        var maximumValue = 0d;
        foreach (var row in rows)
        foreach (var column in columns)
        {
            if (cells.TryGetValue((row.Row, column.Col), out var cell) && TryGetQuickAnalysisNumber(cell.RawValue, out var value))
                maximumValue = Math.Max(maximumValue, value);
        }
        var selectionLeft = columns.Min(metric => metric.LeftOffset * zoom) + rowHeaderWidth;
        var selectionTop = rows.Min(metric => metric.TopOffset * zoom) + columnHeaderHeight;
        var selectionRight = columns.Max(metric => metric.LeftOffset * zoom + GetDisplayedColumnWidth(metric, zoom)) + rowHeaderWidth;
        var selectionBottom = rows.Max(metric => metric.TopOffset * zoom + GetDisplayedRowHeight(metric, zoom)) + columnHeaderHeight;

        AddPreviewRectangle(
            layer,
            selectionLeft,
            selectionTop,
            Math.Max(0, selectionRight - selectionLeft),
            Math.Max(0, selectionBottom - selectionTop),
            Brush(38, 91, 155, 213),
            Brush(47, 117, 181),
            borderThickness: 2);
        var cellOverlayFill = kind switch
        {
            QuickAnalysisPreviewVisualKind.Highlight => Brush(96, 255, 235, 156),
            QuickAnalysisPreviewVisualKind.ClearFormat => Brush(50, 217, 217, 217),
            QuickAnalysisPreviewVisualKind.TotalFormula => Brush(70, 198, 239, 206),
            QuickAnalysisPreviewVisualKind.Table => Brush(58, 189, 215, 238),
            _ => Brushes.Transparent,
        };
        var cellOverlayBorder = kind switch
        {
            QuickAnalysisPreviewVisualKind.Highlight => Brush(191, 143, 0),
            QuickAnalysisPreviewVisualKind.ClearFormat => Brush(128, 128, 128),
            QuickAnalysisPreviewVisualKind.TotalFormula => Brush(84, 130, 53),
            QuickAnalysisPreviewVisualKind.Table => Brush(91, 155, 213),
            _ => Brushes.Transparent,
        };

        if (kind is QuickAnalysisPreviewVisualKind.ColumnChart or
            QuickAnalysisPreviewVisualKind.StackedColumnChart or
            QuickAnalysisPreviewVisualKind.LineChart or
            QuickAnalysisPreviewVisualKind.PieChart or
            QuickAnalysisPreviewVisualKind.BarChart or
            QuickAnalysisPreviewVisualKind.AreaChart or
            QuickAnalysisPreviewVisualKind.ScatterChart)
        {
            AddChartQuickAnalysisPreview(layer, kind, selectionLeft, selectionTop, selectionRight, selectionBottom);
        }
        else if (kind is QuickAnalysisPreviewVisualKind.LineSparkline or
                 QuickAnalysisPreviewVisualKind.ColumnSparkline or
                 QuickAnalysisPreviewVisualKind.WinLossSparkline)
        {
            AddSparklineQuickAnalysisPreview(layer, kind, rows, columns, zoom, rowHeaderWidth, columnHeaderHeight);
        }
        else
        {
            var motifCellIndex = 0;
            foreach (var row in rows)
            foreach (var column in columns)
            {
                var cellLeft = column.LeftOffset * zoom + rowHeaderWidth;
                var cellTop = row.TopOffset * zoom + columnHeaderHeight;
                var cellWidth = GetDisplayedColumnWidth(column, zoom);
                var cellHeight = GetDisplayedRowHeight(row, zoom);
                var left = cellLeft + 3;
                var top = cellTop + 3;
                var width = Math.Max(0, cellWidth - 6);
                var height = Math.Max(0, cellHeight - 6);
                if (width <= 0 || height <= 0)
                    continue;

                var value = 0d;
                var hasNumber = cells.TryGetValue((row.Row, column.Col), out var cell) &&
                                TryGetQuickAnalysisNumber(cell.RawValue, out value);
                var motifIndex = motifCellIndex++ % 3;
                if (!hasNumber && kind == QuickAnalysisPreviewVisualKind.DataBars)
                    continue;

                if (kind == QuickAnalysisPreviewVisualKind.DataBars && height > 2 && maximumValue > 0 && hasNumber)
                {
                    var barWidth = width * Math.Clamp(Math.Max(0, value) / maximumValue, 0, 1);
                    AddPreviewRectangle(layer, left, cellTop + 4, Math.Round(barWidth, 3), Math.Max(0, cellHeight - 8),
                        Brush(156, 91, 155, 213), Brushes.Transparent, borderThickness: 0);
                }
                else if (kind == QuickAnalysisPreviewVisualKind.ColorScale)
                {
                    AddPreviewRectangle(layer, left, top, width, height,
                        ColorScaleBrush(motifIndex), Brushes.Transparent, 0);
                }
                else if (kind == QuickAnalysisPreviewVisualKind.IconSet)
                {
                    var radius = Math.Min(width, height) / 4;
                    var icon = new Ellipse
                    {
                        Width = radius * 2,
                        Height = radius * 2,
                        Fill = IconSetBrush(motifIndex),
                    };
                    Canvas.SetLeft(icon, left + 2);
                    Canvas.SetTop(icon, top + height / 2 - radius);
                    layer.Children.Add(icon);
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

    private static void AddChartQuickAnalysisPreview(
        Canvas canvas,
        QuickAnalysisPreviewVisualKind kind,
        double left,
        double top,
        double right,
        double bottom)
    {
        var width = Math.Max(0, right - left);
        var height = Math.Max(0, bottom - top);
        if (width < 24 || height < 20)
            return;

        var chartLeft = left + Math.Min(12, width * 0.12);
        var chartTop = top + Math.Min(10, height * 0.18);
        var chartWidth = width * 0.72;
        var chartHeight = height * 0.58;
        if (chartWidth <= 0 || chartHeight <= 0)
            return;
        var chartRight = chartLeft + chartWidth;
        var chartBottom = chartTop + chartHeight;
        var axis = Brush(89, 89, 89);
        var series = Brush(170, 68, 114, 196);
        var previewPen = Brush(47, 117, 181);
        var linePoints = new (double X, double Y)[] { (0, .74), (.32, .32), (.66, .56), (1, .18) };
        var areaPoints = new (double X, double Y)[] { (0, .78), (.28, .36), (.62, .52), (1, .2) };
        var scatterPoints = new (double X, double Y)[] { (.18, .72), (.35, .42), (.55, .62), (.78, .28) };
        var columnHeights = new[] { .42, .76, .58, .9 };
        var stackedHeights = new[] { .68, .84, .58, .92 };
        var topSegments = new[] { .36, .48, .42, .31 };
        var barWidths = new[] { .48, .86, .64, .72 };
        if (kind != QuickAnalysisPreviewVisualKind.PieChart)
        {
            AddPreviewLine(canvas, new Point(chartLeft, chartBottom),
                kind == QuickAnalysisPreviewVisualKind.BarChart ? new Point(chartLeft, chartTop) : new Point(chartRight, chartBottom), axis, 1);
        }
        if (kind == QuickAnalysisPreviewVisualKind.PieChart)
        {
            var diameter = Math.Min(width, height) * 0.55;
            var center = new Point(left + Math.Min(width * .52, width - diameter / 2), top + height / 2);
            var radius = diameter / 2;
            var pie = new Ellipse { Width = diameter, Height = diameter, Fill = series };
            Canvas.SetLeft(pie, center.X - radius);
            Canvas.SetTop(pie, center.Y - radius);
            canvas.Children.Add(pie);
            var wedge = new PathFigure { StartPoint = center };
            wedge.Segments!.Add(new LineSegment { Point = new Point(center.X, center.Y - radius) });
            wedge.Segments!.Add(new ArcSegment
            {
                Point = new Point(center.X + radius * .92, center.Y + radius * .39),
                Size = new Size(radius, radius),
                SweepDirection = SweepDirection.Clockwise,
                IsLargeArc = false,
            });
            wedge.IsClosed = true;
            var wedgePath = new global::Avalonia.Controls.Shapes.Path
            {
                Data = MakePathGeometry(wedge),
                Fill = Brush(176, 237, 125, 49),
            };
            Canvas.SetLeft(wedgePath, 0);
            Canvas.SetTop(wedgePath, 0);
            canvas.Children.Add(wedgePath);

            // WPF paints the pie outline after the accent wedge so the wedge cannot cover its edge.
            var outline = new Ellipse
            {
                Width = diameter,
                Height = diameter,
                Fill = Brushes.Transparent,
                Stroke = axis,
                StrokeThickness = 1,
            };
            Canvas.SetLeft(outline, center.X - radius);
            Canvas.SetTop(outline, center.Y - radius);
            canvas.Children.Add(outline);
        }
        else if (kind is QuickAnalysisPreviewVisualKind.ColumnChart or QuickAnalysisPreviewVisualKind.StackedColumnChart)
        {
            var gap = Math.Min(5, chartWidth / 14);
            var barWidth = Math.Max(2, (chartWidth - 3 * gap) / 4);
            for (var i = 0; i < 4; i++)
            {
                var total = chartHeight * (kind == QuickAnalysisPreviewVisualKind.ColumnChart ? columnHeights[i] : stackedHeights[i]);
                var x = chartLeft + i * (barWidth + gap);
                if (kind == QuickAnalysisPreviewVisualKind.StackedColumnChart)
                {
                    var topHeight = total * topSegments[i];
                    AddPreviewRectangle(canvas, x, chartBottom - total, barWidth, topHeight, Brush(96, 255, 235, 156), Brushes.Transparent, 0);
                    AddPreviewRectangle(canvas, x, chartBottom - (total - topHeight), barWidth, total - topHeight, series, Brushes.Transparent, 0);
                }
                else
                    AddPreviewRectangle(canvas, x, chartBottom - total, barWidth, total, series, Brushes.Transparent, 0);
            }
        }
        else if (kind == QuickAnalysisPreviewVisualKind.BarChart)
        {
            var gap = Math.Min(4, chartHeight / 14);
            var barHeight = Math.Max(2, (chartHeight - 3 * gap) / 4);
            for (var i = 0; i < 4; i++)
            {
                AddPreviewRectangle(canvas, chartLeft, chartTop + i * (barHeight + gap), chartWidth * barWidths[i], barHeight, series, Brushes.Transparent, 0);
            }
        }
        else
        {
            var factors = kind == QuickAnalysisPreviewVisualKind.AreaChart ? areaPoints : kind == QuickAnalysisPreviewVisualKind.ScatterChart ? scatterPoints : linePoints;
            var points = factors.Select(factor => new Point(chartLeft + chartWidth * factor.X, chartTop + chartHeight * factor.Y)).ToArray();
            if (kind == QuickAnalysisPreviewVisualKind.AreaChart && points.Length > 0)
            {
                var areaFigure = new PathFigure { StartPoint = new Point(points[0].X, chartBottom) };
                for (var index = 1; index < points.Length; index++)
                    areaFigure.Segments!.Add(new LineSegment { Point = points[index] });
                areaFigure.Segments!.Insert(0, new LineSegment { Point = points[0] });
                areaFigure.Segments!.Add(new LineSegment { Point = new Point(points[^1].X, chartBottom) });
                areaFigure.IsClosed = true;
                canvas.Children.Add(new global::Avalonia.Controls.Shapes.Path
                {
                    Data = MakePathGeometry(areaFigure),
                    Fill = Brush(96, 68, 114, 196),
                    Stroke = previewPen,
                    StrokeThickness = 2,
                });
            }
            else if (kind == QuickAnalysisPreviewVisualKind.ScatterChart)
            {
                AddPreviewLine(canvas, new Point(chartLeft, chartTop), new Point(chartLeft, chartBottom), axis, 1);
                foreach (var point in points)
                {
                    var dot = new Ellipse { Width = 6, Height = 6, Fill = Brush(190, 112, 173, 71) };
                    Canvas.SetLeft(dot, point.X - 3);
                    Canvas.SetTop(dot, point.Y - 3);
                    canvas.Children.Add(dot);
                }
            }
            else
            {
                for (var index = 1; index < points.Length; index++)
                    AddPreviewLine(canvas, points[index - 1], points[index], previewPen, 2);
                foreach (var point in points)
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = series };
                    Canvas.SetLeft(dot, point.X - 2.5);
                    Canvas.SetTop(dot, point.Y - 2.5);
                    canvas.Children.Add(dot);
                }
            }
        }
    }

    private static PathGeometry MakePathGeometry(PathFigure figure)
    {
        var geometry = new PathGeometry();
        geometry.Figures!.Add(figure);
        return geometry;
    }

    private static void AddSparklineQuickAnalysisPreview(
        Canvas canvas,
        QuickAnalysisPreviewVisualKind kind,
        IReadOnlyList<RowMetric> rows,
        IReadOnlyList<ColMetric> columns,
        double zoom,
        double rowHeaderWidth,
        double columnHeaderHeight)
    {
        var targetColumn = columns.FirstOrDefault(column => GetDisplayedColumnWidth(column, zoom) >= 18);
        if (targetColumn is null)
            return;
        foreach (var row in rows)
        {
            var rowHeight = GetDisplayedRowHeight(row, zoom);
            if (rowHeight < 4)
                continue;
            var height = Math.Max(4, Math.Floor(rowHeight / 3));
            var left = targetColumn.LeftOffset * zoom + rowHeaderWidth + 6;
            var top = row.TopOffset * zoom + columnHeaderHeight + Math.Round((rowHeight - height) / 2);
            var plotWidth = GetDisplayedColumnWidth(targetColumn, zoom) - 12;
            var mid = top + height / 2;
            var gap = Math.Min(2, plotWidth / 8);
            var barWidth = Math.Max(1, (plotWidth - 2 * gap) / 3);
            if (kind == QuickAnalysisPreviewVisualKind.WinLossSparkline)
            {
                var halfHeight = Math.Max(2, height / 2);
                AddPreviewRectangle(canvas, left, top, barWidth, halfHeight, Brush(180, 84, 130, 53), Brushes.Transparent, 0);
                AddPreviewRectangle(canvas, left + barWidth + gap, mid, barWidth, halfHeight, Brush(180, 192, 80, 77), Brushes.Transparent, 0);
                AddPreviewRectangle(canvas, left + 2 * (barWidth + gap), top, barWidth, halfHeight, Brush(180, 84, 130, 53), Brushes.Transparent, 0);
                continue;
            }

            var color = Brush(68, 114, 196);
            if (kind == QuickAnalysisPreviewVisualKind.ColumnSparkline)
            {
                AddPreviewRectangle(canvas, left, top + height * .35, barWidth, height * .65, Brush(156, 91, 155, 213), Brushes.Transparent, 0);
                AddPreviewRectangle(canvas, left + barWidth + gap, top, barWidth, height, Brush(156, 91, 155, 213), Brushes.Transparent, 0);
                AddPreviewRectangle(canvas, left + 2 * (barWidth + gap), top + height * .55, barWidth, height * .45, Brush(156, 91, 155, 213), Brushes.Transparent, 0);
            }
            else
            {
                AddPreviewLine(canvas, new Point(left, top + height), new Point(left + plotWidth * .45, top), color, 1.5);
                AddPreviewLine(canvas, new Point(left + plotWidth * .45, top), new Point(left + plotWidth, top + height * .65), color, 1.5);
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

    private static IBrush ColorScaleBrush(int index) => Math.Abs(index % 3) switch
    {
        0 => Brush(176, 248, 105, 107),
        1 => Brush(176, 255, 235, 132),
        _ => Brush(176, 99, 190, 123),
    };

    private static IBrush IconSetBrush(int index) => Math.Abs(index % 3) switch
    {
        0 => Brush(255, 99, 190, 123),
        1 => Brush(255, 255, 192, 0),
        _ => Brush(255, 248, 105, 107),
    };

    private static bool TryGetQuickAnalysisNumber(ScalarValue? value, out double number)
    {
        switch (value)
        {
            case NumberValue numeric when double.IsFinite(numeric.Value):
                number = numeric.Value;
                return true;
            case DateTimeValue dateTime when double.IsFinite(dateTime.Value):
                number = dateTime.Value;
                return true;
            default:
                number = 0;
                return false;
        }
    }
}
