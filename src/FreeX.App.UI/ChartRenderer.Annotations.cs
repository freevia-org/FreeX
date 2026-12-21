using System.Globalization;
using System.Text;
using FreeX.App.Presentation.Charts;
using OxyPlot.Axes;
using OxyPlot;
using OxyPlot.Annotations;
using FreeX.Core.Model;

namespace FreeX.App.UI;

public static partial class ChartRenderer
{
    private static void AddPivotChartFieldButtons(PlotModel model, ChartModel chart)
    {
        if (!chart.IsPivotChart || !chart.ShowPivotChartFieldButtons)
            return;

        var index = 0;
        if (chart.ShowPivotChartReportFilterButtons)
            AddPivotChartFieldButtonAnnotation(
                model,
                string.IsNullOrWhiteSpace(chart.PivotTableName) ? "PivotTable" : chart.PivotTableName,
                index++);
        if (chart.ShowPivotChartAxisFieldButtons)
            AddPivotChartFieldButtonAnnotation(model, "Axis Fields", index++);
        if (chart.ShowPivotChartValueFieldButtons)
            AddPivotChartFieldButtonAnnotation(model, "Values", index);
    }

    private static void AddPivotChartFieldButtonAnnotation(PlotModel model, string text, int index)
    {
        model.Annotations.Add(new TextAnnotation
        {
            Text = text,
            TextPosition = new DataPoint(index * 1.2, 0),
            Stroke = OxyColor.FromRgb(128, 128, 128),
            StrokeThickness = 1,
            Background = OxyColor.FromRgb(242, 242, 242),
            TextColor = OxyColor.FromRgb(64, 64, 64),
            FontSize = 10,
            Padding = new OxyThickness(4, 2, 4, 2)
        });
    }

    private static void AddChartDataTableAnnotations(
        PlotModel model,
        ChartModel chart,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        IReadOnlyList<string> categories,
        uint dataStartRow,
        uint endRow,
        uint dataStartCol,
        uint endCol,
        uint headerRow,
        WorkbookTheme theme)
    {
        if (chart.DataTable is null || model.Axes.Count == 0)
            return;

        if (ChartDataTableRowsPlanner.UsesSeriesRows(chart))
        {
            AddSeriesRowDataTable(model, chart, cellLookup, categories, dataStartRow, endRow, dataStartCol, endCol, headerRow, theme);
            return;
        }

        var outline = chart.DataTable.ShowOutline == true;
        var showHorizontal = chart.DataTable.ShowHorizontalBorder != false;
        var strokeColor = outline || showHorizontal
            ? ToOxyColor(chart.DataTable.ResolveBorderColor(theme)) ?? OxyColor.FromRgb(166, 166, 166)
            : OxyColors.Transparent;
        var strokeThickness = outline || showHorizontal
            ? GetChartDataTableBorderThickness(chart.DataTable)
            : 0;
        var background = ToOxyColor(chart.DataTable.ResolveFillColor(theme)) ?? OxyColor.FromAColor(225, OxyColors.White);
        var textColor = ToOxyColor(chart.DataTable.ResolveTextColor(theme)) ?? OxyColor.FromRgb(64, 64, 64);
        var fontSize = GetChartDataTableFontSize(chart.DataTable);
        var annotationIndex = 0;
        var textBuilder = new StringBuilder();
        if (chart.FirstRowIsHeader)
        {
            var headerCount = 0;
            for (uint col = dataStartCol; col <= endCol; col++)
            {
                if (ShouldSkipScatterXColumn(chart, col, dataStartCol))
                    continue;

                var header = cellLookup.TryGetValue((headerRow, col), out var cell) && !string.IsNullOrWhiteSpace(cell.DisplayText)
                    ? cell.DisplayText
                    : $"Series {headerCount + 1}";
                headerCount = AppendChartDataTablePart(
                    textBuilder,
                    headerCount,
                    chart.DataTable.ShowLegendKeys == true ? $"* {header}" : header);
            }

            if (headerCount > 0)
                AddChartDataTableAnnotation(
                    model,
                    textBuilder.ToString(),
                    annotationIndex++,
                    strokeColor,
                    strokeThickness,
                    background,
                    textColor,
                    fontSize);
        }

        var categoryIndex = 0;
        for (uint row = dataStartRow; row <= endRow; row++, categoryIndex++)
        {
            textBuilder.Clear();
            var partCount = AppendChartDataTablePart(
                textBuilder,
                0,
                categories.Count > categoryIndex ? categories[categoryIndex] : "");

            for (uint col = dataStartCol; col <= endCol; col++)
            {
                if (ShouldSkipScatterXColumn(chart, col, dataStartCol))
                    continue;
                partCount = AppendChartDataTablePart(
                    textBuilder,
                    partCount,
                    cellLookup.TryGetValue((row, col), out var cell) ? cell.DisplayText : "");
            }

            AddChartDataTableAnnotation(
                model,
                textBuilder.ToString(),
                annotationIndex++,
                strokeColor,
                strokeThickness,
                background,
                textColor,
                fontSize);
        }
    }

    private static int AppendChartDataTablePart(StringBuilder builder, int partCount, string text)
    {
        if (partCount > 0)
            builder.Append(" | ");

        builder.Append(text);
        return partCount + 1;
    }

    private static void AddChartDataTableAnnotation(
        PlotModel model,
        string text,
        int index,
        OxyColor strokeColor,
        double strokeThickness,
        OxyColor background,
        OxyColor textColor,
        double fontSize)
    {
        model.Annotations.Add(new TextAnnotation
        {
            Text = text,
            TextPosition = new DataPoint(0, -1 - index),
            TextHorizontalAlignment = OxyPlot.HorizontalAlignment.Left,
            TextVerticalAlignment = OxyPlot.VerticalAlignment.Middle,
            Stroke = strokeColor,
            StrokeThickness = strokeThickness,
            Background = background,
            TextColor = textColor,
            FontSize = fontSize,
            Padding = new OxyThickness(4, 2, 4, 2)
        });
    }

    private static double GetChartDataTableBorderThickness(ChartDataTableModel dataTable)
    {
        if (dataTable.BorderThickness is not { } thickness || !double.IsFinite(thickness))
            return 1;

        return Math.Clamp(thickness, 0, 20);
    }

    private static double GetChartDataTableFontSize(ChartDataTableModel dataTable)
    {
        if (dataTable.FontSize is not { } fontSize || !double.IsFinite(fontSize))
            return 9;

        return Math.Clamp(fontSize, 1, 96);
    }

    /// <summary>
    /// Excel's series-by-category data table (every category chart): one row per plotted series,
    /// named in a column left of the plot, and one column per category under the category axis,
    /// whose labels the header row replaces. Drawn by <see cref="ChartDataTableAnnotation"/> with
    /// the geometry the macOS/Linux renderer and the PDF export use.
    /// </summary>
    private static void AddSeriesRowDataTable(
        PlotModel model,
        ChartModel chart,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        IReadOnlyList<string> categories,
        uint dataStartRow,
        uint endRow,
        uint dataStartCol,
        uint endCol,
        uint headerRow,
        WorkbookTheme theme)
    {
        var table = chart.DataTable!;
        var showKeys = table.ShowLegendKeys == true;
        var pointCount = (int)(endRow - dataStartRow + 1);
        var header = new List<string>(pointCount + 1) { string.Empty };
        for (var point = 0; point < pointCount; point++)
            header.Add(point < categories.Count ? categories[point] : (point + 1).ToString(CultureInfo.CurrentCulture));

        var rows = new List<IReadOnlyList<string>> { header };
        var legendKeys = new Dictionary<int, int>();
        for (uint col = dataStartCol; col <= endCol; col++)
        {
            if (ShouldSkipScatterXColumn(chart, col, dataStartCol) || !ShouldRenderColumnAsSeries(chart, col, dataStartCol, endCol))
                continue;

            var seriesIndex = GetSeriesIndex(chart, col, dataStartCol, endCol);
            var name = chart.FirstRowIsHeader && cellLookup.TryGetValue((headerRow, col), out var headerCell) &&
                       !string.IsNullOrWhiteSpace(headerCell.DisplayText)
                ? headerCell.DisplayText
                : $"Series {seriesIndex + 1}";
            var row = new List<string>(pointCount + 1) { showKeys ? $"* {name}" : name };
            for (uint dataRow = dataStartRow; dataRow <= endRow; dataRow++)
                row.Add(cellLookup.TryGetValue((dataRow, col), out var cell) ? cell.DisplayText : string.Empty);
            if (showKeys)
                legendKeys[rows.Count] = seriesIndex;
            rows.Add(row);
        }

        if (rows.Count < 2)
            return;

        var outline = table.ShowOutline != false;
        var horizontal = table.ShowHorizontalBorder != false;
        var vertical = table.ShowVerticalBorder != false;
        var anyBorder = outline || horizontal || vertical;
        var fontSize = GetChartDataTableFontSize(table);
        var measurer = WpfChartTextMeasurer.Instance;
        var rowHeight = Math.Max(14, measurer.Measure("Ag", model.DefaultFont, fontSize, false, false).Height + 5);
        var chartHeight = chart.Height > 0 ? chart.Height : 288;
        var tableHeight = Math.Min(rows.Count * rowHeight, chartHeight * 0.45);
        rowHeight = tableHeight / rows.Count;

        // The category axis whose labels the header row replaces: a horizontal axis at the bottom
        // of a vertical-category chart. Horizontal bar (and axis-less) charts keep their bottom
        // labels and put the table under them.
        var categoryAxis = ChartDataTableRowsPlanner.AlignsToCategoryAxis(chart)
            ? model.Axes.FirstOrDefault(axis => axis.Position == AxisPosition.Bottom && IsCategoryAxis(chart, axis))
            : null;
        var bottomAxis = categoryAxis ?? model.Axes.FirstOrDefault(axis => axis.Position == AxisPosition.Bottom);
        var topOffset = 0.0;
        if (categoryAxis is not null)
        {
            categoryAxis.TextColor = OxyColors.Transparent;
            categoryAxis.MajorTickSize = 0;
            categoryAxis.MinorTickSize = 0;
        }
        else if (bottomAxis is not null)
        {
            topOffset = Math.Max(0, bottomAxis.MajorTickSize) +
                        measurer.Measure("0", bottomAxis.Font ?? model.DefaultFont, bottomAxis.FontSize > 0 ? bottomAxis.FontSize : model.DefaultFontSize, false, false).Height + 4;
        }

        // Excel moves the bottom axis title below the table; draw it there instead of in OxyPlot's
        // axis band, which the table now occupies.
        var axisTitle = bottomAxis?.Title;
        var titleHeight = 0.0;
        if (bottomAxis is not null && !string.IsNullOrWhiteSpace(axisTitle))
        {
            titleHeight = measurer.Measure(axisTitle, bottomAxis.TitleFont ?? model.DefaultFont,
                bottomAxis.TitleFontSize > 0 ? bottomAxis.TitleFontSize : model.DefaultFontSize, false, false).Height + 6;
            bottomAxis.Title = null;
        }

        var margins = model.PlotMargins;
        model.PlotMargins = new OxyThickness(margins.Left, margins.Top, margins.Right, topOffset + tableHeight + titleHeight + 1);

        // The series names sit left of the plot, under the value axis labels; widen the left
        // padding when they need more room than the value labels already give them.
        var nameWidth = ChartDataTableLayoutPlanner.MeasureSeriesNameColumn(rows, legendKeys, fontSize, measurer, model.DefaultFont);
        var valueLabelWidth = rows.Skip(1).SelectMany(row => row.Skip(1))
            .Select(text => measurer.Measure(text, model.DefaultFont, model.DefaultFontSize, false, false).Width)
            .DefaultIfEmpty(0).Max() + 8;
        var extraLeft = Math.Min(Math.Max(0, nameWidth - valueLabelWidth), (chart.Width > 0 ? chart.Width : 480) * 0.4);
        if (extraLeft > 0)
            model.Padding = new OxyThickness(model.Padding.Left + extraLeft, model.Padding.Top, model.Padding.Right, model.Padding.Bottom);

        model.Annotations.Add(new ChartDataTableAnnotation
        {
            Rows = rows,
            LegendKeys = legendKeys,
            RowHeight = rowHeight,
            TopOffset = topOffset,
            FontSize = fontSize,
            Fill = ToOxyColor(table.ResolveFillColor(theme)) ?? OxyColor.FromAColor(225, OxyColors.White),
            TextColor = ToOxyColor(table.ResolveTextColor(theme)) ?? OxyColor.FromRgb(64, 64, 64),
            Stroke = anyBorder ? ToOxyColor(table.ResolveBorderColor(theme)) ?? OxyColor.FromRgb(166, 166, 166) : OxyColors.Transparent,
            StrokeThickness = anyBorder ? GetChartDataTableBorderThickness(table) : 0,
            ShowOutline = outline,
            ShowHorizontalBorder = horizontal,
            ShowVerticalBorder = vertical,
            AxisTitle = axisTitle,
            AxisTitleFont = bottomAxis?.TitleFont,
            AxisTitleFontSize = bottomAxis is { TitleFontSize: > 0 } ? bottomAxis.TitleFontSize : model.DefaultFontSize,
            AxisTitleFontWeight = bottomAxis?.TitleFontWeight ?? FontWeights.Normal,
            AxisTitleColor = bottomAxis is not null && !bottomAxis.TitleColor.IsAutomatic() ? bottomAxis.TitleColor : OxyColors.Black,
        });
    }
}
