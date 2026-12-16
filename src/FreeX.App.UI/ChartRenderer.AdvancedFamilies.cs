using System.Globalization;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Series;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.UI;

public static partial class ChartRenderer
{
    internal static PlotModel BuildParetoModel(
        ChartModel chart,
        PlotModel model,
        Dictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        List<string> categories,
        uint dataStartRow, uint endRow, uint dataStartCol,
        WorkbookTheme theme)
    {
        var totalsByLabel = new Dictionary<string, double>(StringComparer.Ordinal);
        var labels = new List<string>();
        var total = 0.0;
        for (uint r = dataStartRow; r <= endRow; r++)
        {
            if (cellLookup.TryGetValue((r, dataStartCol), out var cell) &&
                TryGetChartNumericValue(cell, out var v))
            {
                var label = (int)(r - dataStartRow) < categories.Count
                    ? categories[(int)(r - dataStartRow)]
                    : $"Item {r - dataStartRow + 1}";
                if (!totalsByLabel.ContainsKey(label))
                    labels.Add(label);
                totalsByLabel[label] = totalsByLabel.TryGetValue(label, out var current) ? current + v : v;
                total += v;
            }
        }

        var values = new List<(string Label, double Value)>(labels.Count);
        for (var i = 0; i < labels.Count; i++)
            values.Add((labels[i], totalsByLabel[labels[i]]));
        values.Sort((a, b) => b.Value.CompareTo(a.Value));
        if (values.Count == 0) return model;

        // Excel-native Pareto carries owner-linked chartEx metadata that ChartModel does not expose;
        // this renderer keeps a local approximation with aggregated bars and a percentage axis.
        var bars = new RectangleBarSeries { FillColor = OxyColor.FromRgb(68, 114, 196) };
        var cumulativeLine = new LineSeries
        {
            Color = OxyColors.OrangeRed,
            StrokeThickness = 2.0,
            MarkerType = MarkerType.Circle,
            MarkerSize = 4,
            YAxisKey = "right"
        };

        double runningSum = 0;
        for (int i = 0; i < values.Count; i++)
        {
            bars.Items.Add(new RectangleBarItem(i - 0.4, 0, i + 0.4, values[i].Value));
            runningSum += values[i].Value;
            cumulativeLine.Points.Add(new DataPoint(i, total > 0 ? 100.0 * runningSum / total : 0));
        }
        model.Series.Add(bars);
        model.Series.Add(cumulativeLine);

        var catAxis = new CategoryAxis { Position = AxisPosition.Bottom, Title = chart.XAxisTitle };
        foreach (var (label, _) in values)
            catAxis.Labels.Add(label);
        model.Axes.Add(catAxis);
        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Left,
            Title = chart.YAxisTitle?.Length > 0 ? chart.YAxisTitle : "Count",
            Minimum = 0
        });
        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Right,
            Key = "right",
            Title = "%",
            Minimum = 0,
            Maximum = 100,
            MajorStep = 20,
            LabelFormatter = value => value.ToString("0", CultureInfo.InvariantCulture) + "%"
        });

        return model;
    }

    internal static PlotModel BuildBoxAndWhiskerModel(
        ChartModel chart,
        PlotModel model,
        Dictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        List<string> categories,
        uint dataStartRow, uint endRow, uint dataStartCol, uint endCol, uint startRow,
        WorkbookTheme theme)
    {
        var boxSeries = new BoxPlotSeries
        {
            Fill = OxyColor.FromRgb(91, 155, 213),
            Stroke = OxyColor.FromRgb(31, 73, 125),
            StrokeThickness = 1.5,
            WhiskerWidth = 0.5,
            BoxWidth = 0.4,
            // Outliers are rendered in a separate series so each source column can honor its
            // own ChartEx visibility setting while the BoxPlotItem still contributes them to
            // the automatic axis range.
            OutlierType = MarkerType.None,
            ShowMeanAsDot = false,
        };
        var outlierPoints = new ScatterSeries
        {
            MarkerType = MarkerType.Circle,
            MarkerSize = 2.5,
            MarkerFill = OxyColors.Transparent,
            MarkerStroke = OxyColor.FromRgb(31, 73, 125),
            MarkerStrokeThickness = 1,
        };
        var innerPoints = new ScatterSeries
        {
            MarkerType = MarkerType.Circle,
            MarkerSize = 2.5,
            MarkerFill = OxyColors.Transparent,
            MarkerStroke = OxyColor.FromRgb(31, 73, 125),
            MarkerStrokeThickness = 1,
        };
        var meanMarkers = new ScatterSeries
        {
            MarkerType = MarkerType.Cross,
            MarkerSize = 4,
            MarkerFill = OxyColors.Transparent,
            MarkerStroke = OxyColor.FromRgb(31, 73, 125),
            MarkerStrokeThickness = 1.5,
        };
        var meanLine = new LineSeries
        {
            Color = OxyColor.FromRgb(31, 73, 125),
            StrokeThickness = 1.5,
            MarkerType = MarkerType.None,
        };

        var seriesLabels = new List<string>();
        if (chart.FirstRowIsHeader)
            for (uint col = dataStartCol; col <= endCol; col++)
            {
                var name = cellLookup.TryGetValue((startRow, col), out var h) ? h.DisplayText : $"S{col - dataStartCol + 1}";
                seriesLabels.Add(name);
            }

        int boxIndex = 0;
        for (uint col = dataStartCol; col <= endCol; col++)
        {
            var colValues = new List<double>();
            for (uint r = dataStartRow; r <= endRow; r++)
                if (cellLookup.TryGetValue((r, col), out var cell) &&
                    TryGetChartNumericValue(cell, out var v))
                    colValues.Add(v);

            var statistics = ChartRenderPolicyPlanner.PlanBoxAndWhisker(colValues, chart.QuartileMethod);
            if (statistics is not null)
            {
                var visibility = chart.BoxWhiskerSeriesVisibilities.LastOrDefault(option => option.SeriesIndex == boxIndex);
                var item = new BoxPlotItem(
                    boxIndex,
                    statistics.LowerWhisker,
                    statistics.FirstQuartile,
                    statistics.Median,
                    statistics.ThirdQuartile,
                    statistics.UpperWhisker);
                item.Mean = statistics.Mean;
                foreach (var outlier in statistics.Outliers)
                    item.Outliers.Add(outlier);

                boxSeries.Items.Add(item);

                if (visibility?.ShowOutliers ?? true)
                {
                    foreach (var outlier in statistics.Outliers)
                        outlierPoints.Points.Add(new ScatterPoint(boxIndex, outlier));
                }

                if (visibility?.ShowInnerPoints ?? false)
                {
                    foreach (var value in statistics.InnerPoints)
                        innerPoints.Points.Add(new ScatterPoint(boxIndex, value));
                }

                if (visibility?.ShowMeanMarker ?? false)
                    meanMarkers.Points.Add(new ScatterPoint(boxIndex, statistics.Mean));
                if (visibility?.ShowMeanLine ?? false)
                    meanLine.Points.Add(new DataPoint(boxIndex, statistics.Mean));
            }
            boxIndex++;
        }

        model.Series.Add(boxSeries);
        if (outlierPoints.Points.Count > 0)
            model.Series.Add(outlierPoints);
        if (innerPoints.Points.Count > 0)
            model.Series.Add(innerPoints);
        if (meanLine.Points.Count > 1)
            model.Series.Add(meanLine);
        if (meanMarkers.Points.Count > 0)
            model.Series.Add(meanMarkers);

        var catAxis = new CategoryAxis { Position = AxisPosition.Bottom, Title = chart.XAxisTitle };
        for (int i = 0; i < boxIndex; i++)
            catAxis.Labels.Add(seriesLabels.Count > i ? seriesLabels[i] : $"Series {i + 1}");
        model.Axes.Add(catAxis);
        model.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Title = chart.YAxisTitle });

        return model;
    }

    internal static PlotModel BuildTreemapModel(
        ChartModel chart,
        PlotModel model,
        Dictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        List<string> categories,
        uint dataStartRow, uint endRow, uint dataStartCol,
        WorkbookTheme theme)
    {
        var values = new List<(int PointIndex, string Label, double Value)>();
        var total = 0.0;
        for (uint r = dataStartRow; r <= endRow; r++)
        {
            if (cellLookup.TryGetValue((r, dataStartCol), out var cell) &&
                TryGetChartNumericValue(cell, out var v) && v > 0)
            {
                var label = (int)(r - dataStartRow) < categories.Count
                    ? categories[(int)(r - dataStartRow)]
                    : $"Item {r - dataStartRow + 1}";
                values.Add(((int)(r - dataStartRow), label, v));
                total += v;
            }
        }

        if (values.Count == 0) return model;

        var treemapPalette = BuildExcelSeriesPalette(theme);
        double x = 0;

        for (int i = 0; i < values.Count; i++)
        {
            double w = values[i].Value / total;
            var color = treemapPalette[i % treemapPalette.Count];
            model.Annotations.Add(new RectangleAnnotation
            {
                MinimumX = x,
                MaximumX = x + w,
                MinimumY = 0,
                MaximumY = 1,
                Fill = OxyColor.FromArgb(220, color.R, color.G, color.B),
                Stroke = OxyColors.White,
                StrokeThickness = 2
            });
            // Label in the center of each tile. Point custom labels may carry styled DrawingML runs.
            var pointIndex = values[i].PointIndex;
            var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
                format.SeriesIndex == 0 && format.PointIndex == pointIndex);
            if (pointFormat?.IsDeleted != true)
            {
                var label = pointFormat is null || string.IsNullOrEmpty(pointFormat.CustomTextXml)
                    ? values[i].Label
                    : ChartDataLabelTextPlanner.FormatDataLabel(chart, "", values[i].Label, values[i].Value, pointFormat: pointFormat);
                var runs = ChartDataLabelTextPlanner.ReadCustomDataLabelTextRuns(pointFormat);
                if (runs.Count == 0)
                {
                    model.Annotations.Add(new TextAnnotation
                    {
                        Text = label,
                        TextPosition = new DataPoint(x + w / 2, 0.5),
                        TextColor = ToOxyColor(pointFormat?.ResolveTextColor(theme)) ?? OxyColors.White,
                        FontSize = pointFormat?.FontSize ?? 10,
                        Stroke = OxyColors.Transparent,
                        Background = OxyColors.Undefined
                    });
                }
                else
                {
                    var fontSize = pointFormat?.FontSize ?? 10;
                    var textPosition = new DataPoint(x + w / 2, 0.5);
                    model.Annotations.Add(new ManualLayoutTextAnnotation
                    {
                        Text = label,
                        RichTextRuns = runs,
                        WorkbookTheme = theme,
                        FontSize = fontSize,
                        TextColor = ToOxyColor(pointFormat?.ResolveTextColor(theme)) ?? OxyColors.White,
                        TextPosition = textPosition,
                        TextHorizontalAlignment = OxyPlot.HorizontalAlignment.Center,
                        TextVerticalAlignment = OxyPlot.VerticalAlignment.Middle,
                        Stroke = OxyColors.Transparent,
                        Background = OxyColors.Undefined,
                        ManualLayout = pointFormat?.Layout is { } layout
                            ? new DataLabelManualLayoutContext(
                                layout,
                                chart.Width,
                                chart.Height,
                                label,
                                null,
                                fontSize,
                                400,
                                false,
                                default,
                                runs)
                            : null,
                    });
                }
            }
            x += w;
        }

        model.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom, IsAxisVisible = false, Minimum = 0, Maximum = 1 });
        model.Axes.Add(new LinearAxis { Position = AxisPosition.Left, IsAxisVisible = false, Minimum = 0, Maximum = 1 });

        return model;
    }

    internal static PlotModel BuildSunburstModel(
        ChartModel chart,
        PlotModel model,
        Dictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        List<string> categories,
        IReadOnlyList<IReadOnlyList<string>> categoryLevels,
        IReadOnlyList<double?>? plannedValues,
        uint dataStartRow, uint endRow, uint dataStartCol,
        WorkbookTheme theme)
    {
        if (categoryLevels.Count > 1)
            return BuildHierarchicalSunburstModel(
                chart, model, cellLookup, categories, categoryLevels, plannedValues,
                dataStartRow, endRow, dataStartCol, theme);

        var pieSeries = new PieSeries
        {
            StrokeThickness = 1.5,
            InnerDiameter = 0.35,
            StartAngle = 0,
            OutsideLabelFormat = "{0}",
            InsideLabelFormat = "",
            InsideLabelPosition = 0.6
        };

        var sunburstPalette = BuildExcelSeriesPalette(theme);
        var seriesDataLabelFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == 0);
        var points = new List<(int PointIndex, int SliceIndex, string CategoryName, double Value, ChartPointDataLabelFormat? Format, IReadOnlyList<ChartDataLabelRichRun> RichTextRuns, string LabelText)>();
        for (uint r = dataStartRow; r <= endRow; r++)
        {
            var pointIndex = (int)(r - dataStartRow);
            double v;
            if (plannedValues is not null && pointIndex < plannedValues.Count)
            {
                if (plannedValues[pointIndex] is not { } plannedValue)
                    continue;
                v = plannedValue;
            }
            else if (!cellLookup.TryGetValue((r, dataStartCol), out var cell) || !TryGetChartNumericValue(cell, out v))
            {
                continue;
            }
            if (!double.IsFinite(v) || v <= 0) continue;

            var label = (int)(r - dataStartRow) < categories.Count
                ? categories[(int)(r - dataStartRow)]
                : $"Item {r - dataStartRow + 1}";
            var sliceIndex = pieSeries.Slices.Count;
            var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
                format.SeriesIndex == 0 && format.PointIndex == pointIndex);
            var richTextRuns = ChartDataLabelTextPlanner.ReadCustomDataLabelTextRuns(pointFormat);
            var hasCustomText = !string.IsNullOrEmpty(pointFormat?.CustomTextXml);
            var labelText = hasCustomText
                ? ChartDataLabelTextPlanner.FormatDataLabel(chart, "", label, v, pointFormat: pointFormat)
                : label;
            var hasExplicitDeletion = pointFormat?.IsDeleted is not null || seriesDataLabelFormat?.IsDeleted is not null;
            var suppressLabel = hasExplicitDeletion && !ChartDataLabelTextPlanner.ShouldRenderDataLabel(chart, 0, pointIndex);
            var sliceLabel = suppressLabel
                ? ""
                : richTextRuns.Count > 0 || hasCustomText && !ChartDataLabelTextPlanner.ShouldRenderDataLabel(chart, 0, pointIndex)
                    ? ""
                    : hasCustomText ? labelText : label;
            pieSeries.Slices.Add(new PieSlice(sliceLabel, v)
            {
                Fill = sunburstPalette[sliceIndex % sunburstPalette.Count]
            });
            points.Add((pointIndex, sliceIndex, label, v, pointFormat, richTextRuns, labelText));
        }

        model.Series.Add(pieSeries);
        foreach (var point in points)
        {
            if (point.RichTextRuns.Count == 0 ||
                !ChartDataLabelTextPlanner.ShouldRenderDataLabel(chart, 0, point.PointIndex) ||
                point.LabelText.Length == 0)
            {
                continue;
            }

            var midAngle = ResolvePieSliceMidAngle(pieSeries, point.SliceIndex);
            var alignment = Math.Cos(midAngle * Math.PI / 180) > 0
                ? OxyPlot.HorizontalAlignment.Left
                : OxyPlot.HorizontalAlignment.Right;
            var pointFormat = point.Format;
            var fontSize = pointFormat?.FontSize ?? seriesDataLabelFormat?.FontSize ?? pieSeries.FontSize;
            var textColor = ToOxyColor(pointFormat?.ResolveTextColor(theme) ?? seriesDataLabelFormat?.ResolveTextColor(theme) ?? chart.ResolveDataLabelTextColor(theme))
                ?? pieSeries.TextColor;
            var borderColor = ToOxyColor(pointFormat?.ResolveBorderColor(theme) ?? seriesDataLabelFormat?.ResolveBorderColor(theme) ?? chart.ResolveDataLabelBorderColor(theme));
            var fillColor = ToOxyColor(pointFormat?.ResolveFillColor(theme) ?? seriesDataLabelFormat?.ResolveFillColor(theme) ?? chart.ResolveDataLabelFillColor(theme));
            var manualLayout = pointFormat?.Layout is { } layout
                ? new DataLabelManualLayoutContext(
                    layout,
                    chart.Width,
                    chart.Height,
                    point.LabelText,
                    pieSeries.Font,
                    fontSize,
                    pieSeries.FontWeight,
                    false,
                    default,
                    point.RichTextRuns,
                    alignment,
                    new OxyThickness(chart.ShowDataLabelCallouts ? 4 : 0))
                : null;

            model.Annotations.Add(new ManualLayoutTextAnnotation
            {
                Layer = AnnotationLayer.AboveSeries,
                Text = point.LabelText,
                RichTextRuns = point.RichTextRuns,
                WorkbookTheme = theme,
                ScreenAnchor = plotModel => ResolvePieOutsideLabelPosition(plotModel, pieSeries, point.SliceIndex),
                TextHorizontalAlignment = alignment,
                TextVerticalAlignment = OxyPlot.VerticalAlignment.Middle,
                TextColor = textColor,
                Font = pieSeries.Font,
                FontSize = fontSize,
                FontWeight = pieSeries.FontWeight,
                ManualLayout = manualLayout,
                Stroke = borderColor ?? (chart.ShowDataLabelCallouts
                    ? ToOxyColor(chart.ResolveDataLabelLeaderLineColor(theme)) ?? OxyColors.Gray
                    : OxyColors.Transparent),
                StrokeThickness = pointFormat?.BorderThickness ?? seriesDataLabelFormat?.BorderThickness ??
                    (chart.DataLabelBorderThickness > 0
                        ? chart.DataLabelBorderThickness
                        : chart.ShowDataLabelCallouts ? chart.DataLabelLeaderLineThickness : 0),
                Background = fillColor ?? (chart.ShowDataLabelCallouts
                    ? OxyColor.FromAColor(235, OxyColors.White)
                    : OxyColors.Transparent),
                TextRotation = chart.DataLabelAngle,
                Padding = new OxyThickness(chart.ShowDataLabelCallouts ? 4 : 0),
            });
        }

        return model;
    }

    private static PlotModel BuildHierarchicalSunburstModel(
        ChartModel chart,
        PlotModel model,
        Dictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        List<string> categories,
        IReadOnlyList<IReadOnlyList<string>> categoryLevels,
        IReadOnlyList<double?>? plannedValues,
        uint dataStartRow,
        uint endRow,
        uint dataStartCol,
        WorkbookTheme theme)
    {
        var values = new List<double?>(checked((int)(endRow - dataStartRow + 1)));
        for (uint row = dataStartRow; row <= endRow; row++)
        {
            var index = (int)(row - dataStartRow);
            if (plannedValues is not null && index < plannedValues.Count)
                values.Add(plannedValues[index]);
            else if (cellLookup.TryGetValue((row, dataStartCol), out var cell) && TryGetChartNumericValue(cell, out var value))
                values.Add(value);
            else
                values.Add(null);
        }

        var rings = SunburstHierarchyPlanner.BuildRings(values, categoryLevels, categories);
        var palette = BuildExcelSeriesPalette(theme);
        var seriesDataLabelFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == 0);
        var richLabels = new List<(PieSeries Series, int SliceIndex, int PointIndex, ChartPointDataLabelFormat? Format, IReadOnlyList<ChartDataLabelRichRun> Runs, string Text)>();
        var plainLabels = new List<(PieSeries Series, int SliceIndex, int PointIndex, ChartPointDataLabelFormat? Format, string Text)>();
        for (var depth = 0; depth < rings.Count; depth++)
        {
            var innerDiameter = (double)depth / rings.Count;
            var diameter = (double)(depth + 1) / rings.Count;
            var pieSeries = new PieSeries
            {
                Tag = 0,
                StrokeThickness = 1.5,
                Diameter = diameter,
                InnerDiameter = innerDiameter,
                StartAngle = 0,
                AngleSpan = 360,
                OutsideLabelFormat = "",
                InsideLabelFormat = null!,
                InsideLabelPosition = 0.5,
                InsideLabelColor = OxyColors.White,
            };

            foreach (var node in rings[depth])
            {
                var pointFormat = node.PointIndex >= 0
                    ? chart.PointDataLabelFormats.LastOrDefault(format =>
                        format.SeriesIndex == 0 && format.PointIndex == node.PointIndex)
                    : null;
                var richTextRuns = ChartDataLabelTextPlanner.ReadCustomDataLabelTextRuns(pointFormat);
                var hasCustomText = !string.IsNullOrEmpty(pointFormat?.CustomTextXml);
                var labelText = hasCustomText
                    ? ChartDataLabelTextPlanner.FormatDataLabel(chart, "", node.Label, node.Value, pointFormat: pointFormat)
                    : node.Label;
                var hasExplicitDeletion = pointFormat?.IsDeleted is not null || seriesDataLabelFormat?.IsDeleted is not null;
                var shouldRenderLabel = node.PointIndex < 0 || !hasExplicitDeletion ||
                    ChartDataLabelTextPlanner.ShouldRenderDataLabel(chart, 0, node.PointIndex);
                var sliceLabel = !shouldRenderLabel || richTextRuns.Count > 0 && node.PointIndex >= 0
                    ? ""
                    : labelText;
                var paletteIndex = node.PaletteIndex >= 0 ? node.PaletteIndex : 0;
                var fill = ResolveSunburstDepthColor(palette[paletteIndex % palette.Count], depth, rings.Count);
                if (node.PointIndex >= 0 && GetPointFillColor(chart, 0, node.PointIndex, theme) is { } pointFill)
                    fill = OxyColor.FromRgb(pointFill.R, pointFill.G, pointFill.B);
                var sliceIndex = pieSeries.Slices.Count;
                pieSeries.Slices.Add(new PieSlice(sliceLabel, node.Value) { Fill = fill });

                if (node.PointIndex >= 0 && richTextRuns.Count > 0 &&
                    shouldRenderLabel &&
                    labelText.Length > 0)
                {
                    richLabels.Add((pieSeries, sliceIndex, node.PointIndex, pointFormat, richTextRuns, labelText));
                }
                else if (shouldRenderLabel && richTextRuns.Count == 0 && labelText.Length > 0)
                {
                    plainLabels.Add((pieSeries, sliceIndex, node.PointIndex, pointFormat, labelText));
                }
            }

            model.Series.Add(pieSeries);
        }

        foreach (var point in plainLabels)
        {
            var pointFormat = point.Format;
            var fontSize = pointFormat?.FontSize ?? seriesDataLabelFormat?.FontSize ?? point.Series.FontSize;
            var textColor = ToOxyColor(pointFormat?.ResolveTextColor(theme) ?? seriesDataLabelFormat?.ResolveTextColor(theme) ?? chart.ResolveDataLabelTextColor(theme))
                ?? point.Series.InsideLabelColor;
            var borderColor = ToOxyColor(pointFormat?.ResolveBorderColor(theme) ?? seriesDataLabelFormat?.ResolveBorderColor(theme) ?? chart.ResolveDataLabelBorderColor(theme));
            var fillColor = ToOxyColor(pointFormat?.ResolveFillColor(theme) ?? seriesDataLabelFormat?.ResolveFillColor(theme) ?? chart.ResolveDataLabelFillColor(theme));
            var manualLayout = pointFormat?.Layout is { } layout
                ? new DataLabelManualLayoutContext(
                    layout, chart.Width, chart.Height, point.Text, point.Series.Font,
                    fontSize, point.Series.FontWeight, false, default,
                    TextPadding: new OxyThickness(chart.ShowDataLabelCallouts ? 4 : 0))
                : null;

            model.Annotations.Add(new ManualLayoutTextAnnotation
            {
                Layer = AnnotationLayer.AboveSeries,
                Text = point.Text,
                ScreenAnchor = plotModel => ResolvePieInsideLabelPosition(plotModel, point.Series, point.SliceIndex),
                RenderPredicate = pointFormat?.Layout is null
                    ? (plotModel, renderContext) => PieSliceLabelFits(
                        plotModel, renderContext, point.Series, point.SliceIndex, point.Text, fontSize, chart.DataLabelAngle)
                    : null,
                RenderPlainTextAtScreenAnchor = true,
                TextHorizontalAlignment = OxyPlot.HorizontalAlignment.Center,
                TextVerticalAlignment = OxyPlot.VerticalAlignment.Middle,
                TextColor = textColor,
                Font = point.Series.Font,
                FontSize = fontSize,
                FontWeight = point.Series.FontWeight,
                ManualLayout = manualLayout,
                Stroke = borderColor ?? (chart.ShowDataLabelCallouts
                    ? ToOxyColor(chart.ResolveDataLabelLeaderLineColor(theme)) ?? OxyColors.Gray
                    : OxyColors.Transparent),
                StrokeThickness = pointFormat?.BorderThickness ?? seriesDataLabelFormat?.BorderThickness ??
                    (chart.DataLabelBorderThickness > 0
                        ? chart.DataLabelBorderThickness
                        : chart.ShowDataLabelCallouts ? chart.DataLabelLeaderLineThickness : 0),
                Background = fillColor ?? (chart.ShowDataLabelCallouts
                    ? OxyColor.FromAColor(235, OxyColors.White)
                    : OxyColors.Transparent),
                TextRotation = chart.DataLabelAngle,
                Padding = new OxyThickness(chart.ShowDataLabelCallouts ? 4 : 0),
            });
        }

        foreach (var point in richLabels)
        {
            var angle = ResolvePieSliceMidAngle(point.Series, point.SliceIndex);
            var alignment = Math.Cos(angle * Math.PI / 180) > 0
                ? OxyPlot.HorizontalAlignment.Left
                : OxyPlot.HorizontalAlignment.Right;
            var fontSize = point.Format?.FontSize ?? seriesDataLabelFormat?.FontSize ?? point.Series.FontSize;
            var textColor = ToOxyColor(point.Format?.ResolveTextColor(theme) ?? seriesDataLabelFormat?.ResolveTextColor(theme) ?? chart.ResolveDataLabelTextColor(theme))
                ?? point.Series.TextColor;
            var borderColor = ToOxyColor(point.Format?.ResolveBorderColor(theme) ?? seriesDataLabelFormat?.ResolveBorderColor(theme) ?? chart.ResolveDataLabelBorderColor(theme));
            var fillColor = ToOxyColor(point.Format?.ResolveFillColor(theme) ?? seriesDataLabelFormat?.ResolveFillColor(theme) ?? chart.ResolveDataLabelFillColor(theme));
            var manualLayout = point.Format?.Layout is { } layout
                ? new DataLabelManualLayoutContext(
                    layout, chart.Width, chart.Height, point.Text, point.Series.Font, fontSize,
                    point.Series.FontWeight, false, default, point.Runs, alignment,
                    new OxyThickness(chart.ShowDataLabelCallouts ? 4 : 0))
                : null;

            model.Annotations.Add(new ManualLayoutTextAnnotation
            {
                Layer = AnnotationLayer.AboveSeries,
                Text = point.Text,
                RichTextRuns = point.Runs,
                WorkbookTheme = theme,
                ScreenAnchor = plotModel => ResolvePieOutsideLabelPosition(
                    plotModel, point.Series, point.SliceIndex),
                TextHorizontalAlignment = alignment,
                TextVerticalAlignment = OxyPlot.VerticalAlignment.Middle,
                TextColor = textColor,
                Font = point.Series.Font,
                FontSize = fontSize,
                FontWeight = point.Series.FontWeight,
                ManualLayout = manualLayout,
                Stroke = borderColor ?? (chart.ShowDataLabelCallouts
                    ? ToOxyColor(chart.ResolveDataLabelLeaderLineColor(theme)) ?? OxyColors.Gray
                    : OxyColors.Transparent),
                StrokeThickness = point.Format?.BorderThickness ?? seriesDataLabelFormat?.BorderThickness ??
                    (chart.DataLabelBorderThickness > 0
                        ? chart.DataLabelBorderThickness
                        : chart.ShowDataLabelCallouts ? chart.DataLabelLeaderLineThickness : 0),
                Background = fillColor ?? (chart.ShowDataLabelCallouts
                    ? OxyColor.FromAColor(235, OxyColors.White)
                    : OxyColors.Transparent),
                TextRotation = chart.DataLabelAngle,
                Padding = new OxyThickness(chart.ShowDataLabelCallouts ? 4 : 0),
            });
        }

        return model;
    }

    private static bool PieSliceLabelFits(
        PlotModel model,
        IRenderContext renderContext,
        PieSeries series,
        int sliceIndex,
        string text,
        double fontSize,
        double textRotationDegrees)
    {
        if (sliceIndex < 0 || sliceIndex >= series.Slices.Count)
            return false;

        var plotRadius = Math.Max(0, Math.Min(model.PlotArea.Width, model.PlotArea.Height) / 2);
        var total = series.Slices.Sum(slice => Math.Max(0, slice.Value));
        if (!(total > 0))
            return false;

        var sweep = Math.Max(0, series.Slices[sliceIndex].Value) / total * series.AngleSpan;
        var midpointAngle = ResolvePieSliceMidAngle(series, sliceIndex);
        var innerRadius = plotRadius * series.InnerDiameter;
        var outerRadius = plotRadius * series.Diameter;
        var measured = renderContext.MeasureText(text, series.Font, fontSize, series.FontWeight);
        return SunburstLabelFitPlanner.Fits(
            sweep, midpointAngle, innerRadius, outerRadius,
            new TextSize(measured.Width, measured.Height), textRotationDegrees);
    }

    private static ScreenPoint ResolvePieInsideLabelPosition(PlotModel model, PieSeries series, int sliceIndex)
    {
        var plotArea = model.PlotArea;
        var center = new ScreenPoint(
            (plotArea.Left + plotArea.Right) / 2,
            (plotArea.Top + plotArea.Bottom) / 2);
        var plotRadius = Math.Max(0, Math.Min(plotArea.Width, plotArea.Height) / 2);
        var radius = plotRadius * (series.InnerDiameter + series.Diameter) / 2;
        var angle = ResolvePieSliceMidAngle(series, sliceIndex) * Math.PI / 180;
        return new ScreenPoint(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
    }

    private static OxyColor ResolveSunburstDepthColor(OxyColor color, int depth, int ringCount)
    {
        if (ringCount <= 1 || depth <= 0)
            return color;

        var tint = Math.Min(0.55, depth * 0.16);
        return OxyColor.FromRgb(
            (byte)Math.Round(color.R + (255 - color.R) * tint),
            (byte)Math.Round(color.G + (255 - color.G) * tint),
            (byte)Math.Round(color.B + (255 - color.B) * tint));
    }

    private static double ResolvePieSliceMidAngle(PieSeries series, int sliceIndex)
    {
        var total = series.Slices.Sum(slice => slice.Value);
        if (!(total > 0) || sliceIndex < 0 || sliceIndex >= series.Slices.Count)
            return series.StartAngle;

        var angle = series.StartAngle;
        for (var index = 0; index < sliceIndex; index++)
            angle += series.Slices[index].Value / total * series.AngleSpan;

        return angle + series.Slices[sliceIndex].Value / total * series.AngleSpan / 2;
    }

    private static ScreenPoint ResolvePieOutsideLabelPosition(PlotModel model, PieSeries series, int sliceIndex)
    {
        var plotArea = model.PlotArea;
        if (!(plotArea.Width > 0) || !(plotArea.Height > 0) || sliceIndex < 0 || sliceIndex >= series.Slices.Count)
            return new ScreenPoint(plotArea.Left + plotArea.Width / 2, plotArea.Top + plotArea.Height / 2);

        var angle = ResolvePieSliceMidAngle(series, sliceIndex);
        var radians = angle * Math.PI / 180;
        var directionX = Math.Cos(radians);
        var directionY = Math.Sin(radians);
        var radius = Math.Min(plotArea.Width, plotArea.Height) / 2;
        var outerRadius = radius * (series.Diameter - series.ExplodedDistance);
        var explodedRadius = series.Slices[sliceIndex].IsExploded ? series.ExplodedDistance * radius : 0;
        var center = new ScreenPoint(
            (plotArea.Left + plotArea.Right) / 2 + explodedRadius * directionX,
            (plotArea.Top + plotArea.Bottom) / 2 + explodedRadius * directionY);
        var tickStart = new ScreenPoint(center.X + (outerRadius + series.TickDistance) * directionX,
            center.Y + (outerRadius + series.TickDistance) * directionY);
        var tickEnd = new ScreenPoint(tickStart.X + series.TickRadialLength * directionX,
            tickStart.Y + series.TickRadialLength * directionY);
        var side = Math.Sign(directionX);
        var horizontalEnd = new ScreenPoint(tickEnd.X + series.TickHorizontalLength * side, tickEnd.Y);
        return new ScreenPoint(horizontalEnd.X + series.TickLabelDistance * side, horizontalEnd.Y);
    }

    internal static PlotModel BuildFunnelModel(
        ChartModel chart,
        PlotModel model,
        Dictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        List<string> categories,
        uint dataStartRow, uint endRow, uint dataStartCol,
        WorkbookTheme theme)
    {
        var values = new List<(string Label, double Value)>();
        var maxVal = 0.0;
        for (uint r = dataStartRow; r <= endRow; r++)
        {
            if (cellLookup.TryGetValue((r, dataStartCol), out var cell) &&
                TryGetChartNumericValue(cell, out var v))
            {
                var label = (int)(r - dataStartRow) < categories.Count
                    ? categories[(int)(r - dataStartRow)]
                    : $"Stage {r - dataStartRow + 1}";
                var value = Math.Abs(v);
                values.Add((label, value));
                if (value > maxVal)
                    maxVal = value;
            }
        }

        if (values.Count == 0) return model;

        if (maxVal == 0) return model;

        var funnelPalette = BuildExcelSeriesPalette(theme);
        for (int i = 0; i < values.Count; i++)
        {
            double halfWidth = values[i].Value / maxVal * 0.45;
            double yTop = -(i);
            double yBot = -(i + 0.9);
            var color = funnelPalette[i % funnelPalette.Count];

            model.Annotations.Add(new RectangleAnnotation
            {
                MinimumX = 0.5 - halfWidth,
                MaximumX = 0.5 + halfWidth,
                MinimumY = yBot,
                MaximumY = yTop,
                Fill = OxyColor.FromArgb(210, color.R, color.G, color.B),
                Stroke = OxyColors.White,
                StrokeThickness = 1.5
            });
            model.Annotations.Add(new TextAnnotation
            {
                Text = values[i].Label,
                TextPosition = new DataPoint(0.5, yBot + 0.45),
                TextColor = OxyColors.White,
                FontSize = 10,
                Stroke = OxyColors.Transparent,
                Background = OxyColors.Undefined
            });
        }

        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Bottom,
            IsAxisVisible = false,
            Minimum = 0,
            Maximum = 1,
            Title = chart.XAxisTitle
        });
        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Left,
            IsAxisVisible = false,
            Minimum = -(values.Count + 0.1),
            Maximum = 0.5,
            Title = chart.YAxisTitle
        });

        return model;
    }
}
