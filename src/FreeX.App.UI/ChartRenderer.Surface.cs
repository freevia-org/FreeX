using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.UI;

public static partial class ChartRenderer
{
    private static PlotModel BuildSurfaceModel(
        ChartModel chart,
        PlotModel model,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        IReadOnlyList<string> categories,
        uint dataStartRow,
        uint endRow,
        uint dataStartCol,
        uint endCol,
        uint headerRow,
        WorkbookTheme theme)
    {
        var seriesCount = (int)Math.Min(int.MaxValue, endCol - dataStartCol + 1);
        var categoryCount = (int)Math.Min(int.MaxValue, endRow - dataStartRow + 1);
        var seriesNames = new List<string>(seriesCount);
        for (uint col = dataStartCol; col <= endCol; col++)
        {
            seriesNames.Add(chart.FirstRowIsHeader && cellLookup.TryGetValue((headerRow, col), out var header)
                ? header.DisplayText
                : $"Series {seriesNames.Count + 1}");
        }

        model.Axes.Add(CreateCenteredIndexedCategoryAxis(AxisPosition.Bottom, chart.XAxisTitle, categories));
        model.Axes.Add(CreateCenteredIndexedCategoryAxis(AxisPosition.Left, chart.YAxisTitle, seriesNames));

        var surfaceValueCapacity = categoryCount > 0 && seriesCount <= int.MaxValue / categoryCount
            ? seriesCount * categoryCount
            : 0;
        var surfaceValues = new List<(int CategoryIndex, int SeriesIndex, double Value)>(surfaceValueCapacity);
        var valuesBySeries = new List<IReadOnlyList<double?>>(seriesCount);
        var minValue = double.PositiveInfinity;
        var maxValue = double.NegativeInfinity;
        var scanSeriesIndex = 0;
        for (uint col = dataStartCol; col <= endCol; col++, scanSeriesIndex++)
        {
            var meshRow = new double?[categoryCount];
            var categoryIndex = 0;
            for (uint row = dataStartRow; row <= endRow; row++, categoryIndex++)
            {
                if (cellLookup.TryGetValue((row, col), out var cell) &&
                    TryGetChartNumericValue(cell, out var value))
                {
                    minValue = Math.Min(minValue, value);
                    maxValue = Math.Max(maxValue, value);

                    surfaceValues.Add((categoryIndex, scanSeriesIndex, value));
                    meshRow[categoryIndex] = value;
                }
            }
            valuesBySeries.Add(meshRow);
        }

        if (surfaceValues.Count == 0)
            minValue = maxValue = 0;
        else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero &&
                 surfaceValues.Count < surfaceValueCapacity)
        {
            minValue = Math.Min(minValue, 0);
            maxValue = Math.Max(maxValue, 0);
        }

        if (chart.Type is ChartType.ThreeDSurface or ChartType.ThreeDSurfaceWireframe)
        {
            var meshRows = Enumerable.Range(0, categoryCount)
                .Select(categoryIndex => (IReadOnlyList<double?>)valuesBySeries
                    .Select(series => categoryIndex < series.Count ? series[categoryIndex] : null)
                    .ToArray())
                .ToArray();
            AddThreeDSurfaceMesh(model, chart, meshRows, categories, seriesNames, minValue, maxValue, theme);
            if (chart.Type == ChartType.ThreeDSurface)
                AddThreeDSurfaceColorLegend(model, chart, theme, valueScale: SurfaceMeshPlanner.BuildValueAxisScale(minValue, maxValue, chart));
            return model;
        }

        var contour = ContourSurfacePlanner.Build(valuesBySeries, chart);
        if (chart.Type == ChartType.SurfaceWireframe)
        {
            foreach (var segment in contour.Lines)
            {
                var line = new OxyPlot.Annotations.PolylineAnnotation
                {
                    Color = ToOxyColor(SurfaceColorScalePlanner.ResolveBandColor(
                        segment.ColorBandIndex, new CellColor(64, 64, 64), chart, theme)) ?? OxyColors.Black,
                    StrokeThickness = 1,
                    Layer = OxyPlot.Annotations.AnnotationLayer.AboveSeries,
                };
                line.Points.Add(new DataPoint(segment.Start.X * (categoryCount - 1), segment.Start.Y * (seriesCount - 1)));
                line.Points.Add(new DataPoint(segment.End.X * (categoryCount - 1), segment.End.Y * (seriesCount - 1)));
                model.Annotations.Add(line);
            }
        }
        else if (contour.Bands.Count > 0)
        {
            foreach (var facet in contour.Bands)
            {
                var polygon = new OxyPlot.Annotations.PolygonAnnotation
                {
                    Fill = ToOxyColor(SurfaceColorScalePlanner.ResolveBandColor(
                        facet.ColorBandIndex, facet.FillColor, chart, theme)) ?? OxyColors.Transparent,
                    Stroke = OxyColors.Transparent,
                    Layer = OxyPlot.Annotations.AnnotationLayer.BelowSeries,
                };
                foreach (var point in facet.Vertices)
                    polygon.Points.Add(new DataPoint(point.X * (categoryCount - 1), point.Y * (seriesCount - 1)));
                model.Annotations.Add(polygon);
            }
        }
        else if (chart.Type == ChartType.Surface)
        {
            var surfaceSeries = new RectangleBarSeries { Title = chart.Title ?? "Surface" };
            ApplyRectangleBarFormat(surfaceSeries, GetSeriesFormat(chart, 0), theme);
            foreach (var (categoryIndex, seriesIndex, value) in surfaceValues)
                surfaceSeries.Items.Add(new RectangleBarItem(categoryIndex - 0.45, seriesIndex - 0.45,
                    categoryIndex + 0.45, seriesIndex + 0.45)
                {
                    Color = ToOxyColor(ChartRenderPolicyPlanner.ResolveSurfaceCellColor(value, minValue, maxValue)) ?? OxyColors.Transparent
                });
            model.Series.Add(surfaceSeries);
        }
        if (contour.Bands.Count > 0 && chart.ShowLegend && chart.LegendPosition != ChartLegendPosition.None)
        {
            var valueScale = SurfaceMeshPlanner.BuildValueAxisScale(minValue, maxValue, chart);
            foreach (var band in SurfaceColorScalePlanner.BuildBands(valueScale, chart).Reverse())
            {
                var color = ToOxyColor(SurfaceColorScalePlanner.ResolveBandColor(
                    band.BandIndex, band.Color, chart, theme)) ?? OxyColors.Transparent;
                if (chart.Type == ChartType.SurfaceWireframe)
                {
                    model.Series.Add(new LineSeries
                    {
                        Title = band.Label,
                        Color = color,
                        StrokeThickness = 1.5,
                        Points = { new DataPoint(0, 0), new DataPoint(0, 0) },
                    });
                }
                else
                {
                    model.Series.Add(new ScatterSeries
                    {
                        Title = band.Label,
                        MarkerType = MarkerType.Square,
                        MarkerSize = 6,
                        MarkerFill = color,
                        MarkerStroke = OxyColors.Transparent,
                        MarkerStrokeThickness = 0,
                    });
                }
            }
        }
        return model;
    }

    private static void AddThreeDSurfaceMesh(
        PlotModel model,
        ChartModel chart,
        IReadOnlyList<IReadOnlyList<double?>> values,
        IReadOnlyList<string> categories,
        IReadOnlyList<string> seriesNames,
        double minimum,
        double maximum,
        WorkbookTheme theme)
    {
        model.PlotMargins = ThreeDPlotMargins;
        model.Axes.Clear();
        var valueScale = SurfaceMeshPlanner.BuildValueAxisScale(minimum, maximum, chart);
        var axisMinimum = valueScale.Minimum;
        var axisMaximum = valueScale.Maximum;
        const double categoryFrontFraction = 0.82;
        var categoryAxis = new LinearAxis
        {
            Position = AxisPosition.Bottom,
            Title = chart.XAxisTitle,
            Minimum = 0,
            Maximum = 1,
            MinimumPadding = 0,
            MaximumPadding = 0,
            AxislineStyle = LineStyle.None,
            MajorTickSize = 0,
            MinorTickSize = 0,
            MajorGridlineStyle = LineStyle.None,
            MinorGridlineStyle = LineStyle.None,
            MajorStep = categories.Count > 1 ? categoryFrontFraction / (categories.Count - 1) : 1,
            LabelFormatter = _ => string.Empty,
        };
        var valueAxis = new LinearAxis
        {
            Position = AxisPosition.Left,
            Title = chart.YAxisTitle,
            Minimum = 0,
            Maximum = 1,
            MinimumPadding = 0,
            MaximumPadding = 0,
            AxislineStyle = LineStyle.None,
            MajorTickSize = 0,
            MinorTickSize = 0,
            MajorGridlineStyle = LineStyle.None,
            MinorGridlineStyle = LineStyle.None,
            MajorStep = valueScale.MajorStep / (axisMaximum - axisMinimum),
            LabelFormatter = _ => string.Empty,
        };
        model.Axes.Add(categoryAxis);
        model.Axes.Add(valueAxis);

        void AddSurfaceLine(SurfaceLineSegment segment, OxyColor color, double thickness, OxyPlot.Annotations.AnnotationLayer layer)
        {
            if (thickness <= 0)
                return;
            var line = new OxyPlot.Annotations.PolylineAnnotation
            {
                Color = color,
                StrokeThickness = thickness,
                LineStyle = LineStyle.Solid,
                LineJoin = OxyPlot.LineJoin.Round,
                Layer = layer,
            };
            line.Points.Add(new DataPoint(segment.Start.X, segment.Start.Y));
            line.Points.Add(new DataPoint(segment.End.X, segment.End.Y));
            model.Annotations.Add(line);
        }

        foreach (var wall in SurfaceMeshPlanner.BuildWalls(chart.ThreeDView))
        {
            var format = wall.Kind switch
            {
                SurfaceWallKind.Floor => chart.FloorFormat,
                SurfaceWallKind.Side => chart.SideWallFormat,
                SurfaceWallKind.Back => chart.BackWallFormat,
                _ => null,
            };
            if (format is null)
                continue;

            var fillColor = format.FillThemeColor?.Resolve(theme) ?? format.FillColor;
            var borderColor = format.BorderThemeColor?.Resolve(theme) ?? format.BorderColor;
            var polygon = new OxyPlot.Annotations.PolygonAnnotation
            {
                Fill = ToOxyColor(fillColor) ?? OxyColors.Transparent,
                Stroke = ToOxyColor(borderColor) ?? OxyColors.Transparent,
                StrokeThickness = borderColor is not null ? Math.Max(0, format.BorderThickness ?? 1) : 0,
                Layer = OxyPlot.Annotations.AnnotationLayer.BelowSeries,
            };
            polygon.Points.Add(new DataPoint(wall.A.X, wall.A.Y));
            polygon.Points.Add(new DataPoint(wall.B.X, wall.B.Y));
            polygon.Points.Add(new DataPoint(wall.C.X, wall.C.Y));
            polygon.Points.Add(new DataPoint(wall.D.X, wall.D.Y));
            model.Annotations.Add(polygon);
        }

        foreach (var segment in SurfaceMeshPlanner.BuildCategoryGridLines(categories.Count, chart))
            AddSurfaceLine(segment, ToOxyColor(chart.XAxisMajorGridlineColor) ?? OxyColor.FromRgb(0xDC, 0xDC, 0xDC), chart.XAxisGridlineThickness, OxyPlot.Annotations.AnnotationLayer.BelowSeries);
        var valueTicks = valueScale.GetMajorTickValues();
        var valueTickHeights = valueTicks
            .Select(value => axisMaximum == axisMinimum ? 0.5 : (value - axisMinimum) / (axisMaximum - axisMinimum))
            .ToArray();
        foreach (var segment in SurfaceMeshPlanner.BuildValueGridLines(valueTickHeights, chart))
            AddSurfaceLine(segment, ToOxyColor(chart.YAxisMajorGridlineColor) ?? OxyColor.FromRgb(0xDC, 0xDC, 0xDC), chart.YAxisGridlineThickness, OxyPlot.Annotations.AnnotationLayer.BelowSeries);

        IReadOnlyList<SurfaceLineSegment> surfaceLines = chart.Type == ChartType.ThreeDSurfaceWireframe
            ? SurfaceMeshPlanner.BuildWireframeLines(values, chart.BlankDisplayMode, axisMinimum, axisMaximum, chart.ThreeDView)
            : [];
        if (chart.Type == ChartType.ThreeDSurfaceWireframe)
        {
            foreach (var segment in surfaceLines)
                AddSurfaceLine(segment, OxyColor.FromRgb(0x59, 0x59, 0x59), 1, OxyPlot.Annotations.AnnotationLayer.BelowSeries);
        }
        else
        {
            foreach (var facet in SurfaceMeshPlanner.Build(
                         values,
                         chart.BlankDisplayMode,
                         axisMinimum,
                         axisMaximum,
                         chart.ThreeDView,
                         SurfaceColorScalePlanner.GetBandStep(valueScale),
                         chart))
            {
                var fill = ToOxyColor(SurfaceColorScalePlanner.ResolveBandColor(
                    facet.ColorBandIndex, facet.FillColor, chart, theme)) ?? OxyColors.Transparent;
                var polygon = new OxyPlot.Annotations.PolygonAnnotation
                {
                    Fill = fill,
                    Stroke = OxyColors.Transparent,
                    StrokeThickness = 0,
                    Layer = OxyPlot.Annotations.AnnotationLayer.BelowSeries,
                };
                foreach (var point in facet.Vertices)
                    polygon.Points.Add(new DataPoint(point.X, point.Y));
                model.Annotations.Add(polygon);
            }
        }

        foreach (var segment in SurfaceMeshPlanner.BuildAxisFrame(chart.ThreeDView))
            AddSurfaceLine(segment, OxyColor.FromRgb(0x59, 0x59, 0x59), 1, OxyPlot.Annotations.AnnotationLayer.AboveSeries);

        void AddAxisText(string text, LayoutPoint position)
        {
            model.Annotations.Add(new OxyPlot.Annotations.TextAnnotation
            {
                Text = text,
                TextPosition = new DataPoint(position.X, position.Y),
                TextHorizontalAlignment = OxyPlot.HorizontalAlignment.Center,
                TextVerticalAlignment = OxyPlot.VerticalAlignment.Middle,
                TextColor = OxyColor.FromRgb(64, 64, 64),
                FontSize = 10,
                Stroke = OxyColors.Transparent,
                StrokeThickness = 0,
                Background = OxyColors.Transparent,
                Padding = new OxyThickness(0),
                Layer = OxyPlot.Annotations.AnnotationLayer.AboveSeries,
            });
        }

        for (var categoryIndex = 0; categoryIndex < categories.Count; categoryIndex++)
        {
            var category = categories.Count > 1 ? categoryIndex / (double)(categories.Count - 1) : 0.5;
            AddAxisText(categories[categoryIndex], SurfaceMeshPlanner.ProjectCategoryAxisLabel(category, chart.ThreeDView));
        }

        foreach (var value in valueTicks)
        {
            var fraction = axisMaximum == axisMinimum ? 0.5 : (value - axisMinimum) / (axisMaximum - axisMinimum);
            var label = FormatValueAxisLabel(chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, value);
            AddAxisText(label, SurfaceMeshPlanner.ProjectValueAxisLabel(fraction, chart.ThreeDView));
        }

        if (seriesNames.Count > 0)
        {
            for (var seriesIndex = 0; seriesIndex < seriesNames.Count; seriesIndex++)
                AddAxisText(
                    seriesNames[seriesIndex],
                    SurfaceMeshPlanner.ProjectSeriesAxisLabel(
                        seriesNames.Count > 1 ? seriesIndex / (double)(seriesNames.Count - 1) : 0.5,
                        chart.ThreeDView));
        }
    }

    private static void AddThreeDSurfaceColorLegend(PlotModel model, ChartModel chart, WorkbookTheme theme, AxisScale valueScale)
    {
        if (!chart.ShowLegend || chart.LegendPosition == ChartLegendPosition.None)
            return;

        foreach (var band in SurfaceColorScalePlanner.BuildBands(valueScale, chart).Reverse())
        {
            model.Series.Add(new ScatterSeries
            {
                Title = band.Label,
                MarkerType = MarkerType.Square,
                MarkerSize = 6,
                MarkerFill = ToOxyColor(SurfaceColorScalePlanner.ResolveBandColor(
                    band.BandIndex, band.Color, chart, theme)) ?? OxyColors.Transparent,
                MarkerStroke = OxyColors.Transparent,
                MarkerStrokeThickness = 0,
            });
        }
    }

}
