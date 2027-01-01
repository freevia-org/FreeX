using System.Text.Json.Serialization;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

public sealed partial class NativeJsonAdapter
{
    private class ChartDto
    {
        public Guid? Id { get; set; }
        public string? Name { get; set; }
        public bool Locked { get; set; } = true;
        public bool PrintObject { get; set; } = true;
        public IReadOnlyDictionary<string, string>? DrawingLockAttributes { get; set; }
        public string? DrawingLockChildrenXml { get; set; }

        /// <summary>R80-app-accessibility-a11y-5-1: see <see cref="ChartModel.AltTextTitle"/>.</summary>
        public string? AltTextTitle { get; set; }

        /// <summary>R80-app-accessibility-a11y-5-1: see <see cref="ChartModel.AltTextDescription"/>.</summary>
        public string? AltTextDescription { get; set; }
        public ChartType Type { get; set; } = ChartType.Column;
        public string? DataRange { get; set; }

        /// <summary>
        /// Name of the sheet that <see cref="DataRange"/> belongs to, when it differs from the
        /// host sheet the chart is displayed on (a cross-sheet chart). Null/absent means the data
        /// range is on the host sheet. Persisted so cross-sheet charts round-trip without losing
        /// either the chart itself or its data-source sheet identity.
        /// </summary>
        public string? DataRangeSheetName { get; set; }
        public bool IsVisible { get; set; } = true;
        public bool IsPivotChart { get; set; }
        public string? PivotSourceSheetName { get; set; }
        public string? PivotTableName { get; set; }
        public int? PivotSourceFormatId { get; set; }
        public int? PivotCacheId { get; set; }
        public int? ChartStyleId { get; set; }
        public string? PivotFormatsXml { get; set; }
        public bool Uses1904DateSystem { get; set; }
        public string? Language { get; set; }
        public ChartColorMapOverrideModel? ColorMapOverride { get; set; }
        public ChartExternalDataModel? ExternalData { get; set; }
        public ChartUserShapesModel? UserShapes { get; set; }
        public ChartManualLayoutModel? PlotAreaLayout { get; set; }
        public ChartManualLayoutModel? LegendLayout { get; set; }
        public bool RoundedCorners { get; set; }
        public ChartBlankDisplayMode BlankDisplayMode { get; set; } = ChartBlankDisplayMode.Gap;
        public bool ShowDataLabelsOverMaximum { get; set; }
        public bool AutoTitleDeleted { get; set; }
        public bool AutoTitleKept { get; set; }

        /// <summary>
        /// Written with <see cref="AutoTitleKept"/> since the flag means "the chart has a title element
        /// with no text", as Excel reads it. 0.9.x set the flag on every Excel chart without this field.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? AutoTitleKeptFromTitleElement { get; set; }
        public bool ShowDataInHiddenRowsAndColumns { get; set; }
        public ChartProtectionModel? Protection { get; set; }
        public ChartPrintSettingsModel? PrintSettings { get; set; }
        public Chart3DViewModel? ThreeDView { get; set; }
        public ChartSurfaceFormatDto? FloorFormat { get; set; }
        public ChartSurfaceFormatDto? SideWallFormat { get; set; }
        public ChartSurfaceFormatDto? BackWallFormat { get; set; }
        public List<ChartSurfaceBandFormatDto>? SurfaceBandFormats { get; set; }
        public bool ShowPivotChartFieldButtons { get; set; } = true;
        public bool ShowPivotChartReportFilterButtons { get; set; } = true;
        public bool ShowPivotChartAxisFieldButtons { get; set; } = true;
        public bool ShowPivotChartValueFieldButtons { get; set; } = true;
        public bool FirstRowIsHeader { get; set; } = true;
        public bool FirstColIsCategories { get; set; } = true;
        public bool SeriesInRows { get; set; }
        public string? Title { get; set; }
        public string? TitleFormula { get; set; }
        public string? TitleVerbatimXml { get; set; }
        public ChartManualLayoutModel? TitleLayout { get; set; }
        public bool TitleOverlay { get; set; }
        public double? XAxisTitleFontSize { get; set; }
        public double? XAxisTitleRotation { get; set; }
        public CellColor? XAxisTitleTextColor { get; set; }
        public ThemeColorReferenceDto? XAxisTitleTextThemeColor { get; set; }
        public string? XAxisTitleVerbatimXml { get; set; }
        public double? YAxisTitleFontSize { get; set; }
        public double? YAxisTitleRotation { get; set; }
        public CellColor? YAxisTitleTextColor { get; set; }
        public ThemeColorReferenceDto? YAxisTitleTextThemeColor { get; set; }
        public string? YAxisTitleVerbatimXml { get; set; }
        public string? XAxisTitle { get; set; }
        public ChartManualLayoutModel? XAxisTitleLayout { get; set; }
        public string? YAxisTitle { get; set; }
        public ChartManualLayoutModel? YAxisTitleLayout { get; set; }
        public bool HideXAxis { get; set; }
        public bool HideYAxis { get; set; }
        public ChartAxisPosition XAxisPosition { get; set; } = ChartAxisPosition.Bottom;
        public ChartAxisPosition YAxisPosition { get; set; } = ChartAxisPosition.Left;
        public CellColor? ChartDefaultTextColor { get; set; }
        public ThemeColorReferenceDto? ChartDefaultTextThemeColor { get; set; }
        public double ChartDefaultFontSize { get; set; } = 11;
        public CellColor? ChartTitleTextColor { get; set; }
        public ThemeColorReferenceDto? ChartTitleTextThemeColor { get; set; }
        public double ChartTitleFontSize { get; set; } = 16;
        public bool? ChartTitleBold { get; set; }
        public bool? RadarFilled { get; set; }
        public ChartLineGrouping LineGrouping { get; set; }
        public ChartBarShape BarShape { get; set; }
        public Dictionary<int, ChartBarShape>? SeriesBarShapes { get; set; }
        public bool SurfaceWireframe { get; set; }
        public CellColor? AxisTitleTextColor { get; set; }
        public ThemeColorReferenceDto? AxisTitleTextThemeColor { get; set; }
        public double AxisTitleFontSize { get; set; } = 12;
        public CellColor? ChartAreaFillColor { get; set; }
        public ThemeColorReferenceDto? ChartAreaFillThemeColor { get; set; }
        public bool? ChartAreaNoFill { get; set; }
        public CellColor? ChartAreaBorderColor { get; set; }
        public ThemeColorReferenceDto? ChartAreaBorderThemeColor { get; set; }
        public double? ChartAreaBorderThickness { get; set; }
        public bool? ChartAreaNoLine { get; set; }
        public CellColor? PlotAreaFillColor { get; set; }
        public ThemeColorReferenceDto? PlotAreaFillThemeColor { get; set; }
        public bool? PlotAreaNoFill { get; set; }
        public CellColor? PlotAreaBorderColor { get; set; }
        public ThemeColorReferenceDto? PlotAreaBorderThemeColor { get; set; }
        public double PlotAreaBorderThickness { get; set; } = 1;
        public bool? PlotAreaNoLine { get; set; }
        public CellColor? LegendTextColor { get; set; }
        public ThemeColorReferenceDto? LegendTextThemeColor { get; set; }
        public CellColor? LegendFillColor { get; set; }
        public ThemeColorReferenceDto? LegendFillThemeColor { get; set; }
        public CellColor? LegendBorderColor { get; set; }
        public ThemeColorReferenceDto? LegendBorderThemeColor { get; set; }
        public double LegendBorderThickness { get; set; }
        public double LegendFontSize { get; set; } = 12;
        public string? LegendFontFamily { get; set; }

        /// <summary>R80-app-accessibility-a11y-5-1: see <see cref="ChartModel.LegendBold"/>.</summary>
        public bool? LegendBold { get; set; }

        /// <summary>See <see cref="ChartModel.LegendItalic"/>.</summary>
        public bool? LegendItalic { get; set; }

        /// <summary>R45-io-chart-datatable-legend-3-2: see <see cref="ChartModel.LegendPositionExplicit"/>.</summary>
        public bool? LegendPositionExplicit { get; set; }
        public List<ChartLegendEntryModel>? LegendEntries { get; set; }
        public double DoughnutHoleSize { get; set; } = 0.55;
        public ChartOfPieSplitType OfPieSplitType { get; set; }
        public double? OfPieSplitPosition { get; set; }
        public List<int>? OfPieCustomSplitPoints { get; set; }
        public int OfPieSecondPlotSize { get; set; } = 75;
        public int OfPieGapWidth { get; set; } = 100;
        public double FirstSliceAngle { get; set; }
        public int ExplodedSliceIndex { get; set; } = -1;
        public double ExplodedSliceDistance { get; set; } = 0.1;
        public List<ChartPointExplosion>? ExplodedSlices { get; set; }
        public double? XAxisMinimum { get; set; }
        public double? XAxisMaximum { get; set; }
        public double? XAxisMajorUnit { get; set; }
        public double? XAxisMinorUnit { get; set; }
        public bool XAxisLogScale { get; set; }
        public double? XAxisLogBase { get; set; }
        public bool XAxisReverseOrder { get; set; }
        public ChartDataLabelNumberFormat XAxisNumberFormat { get; set; } = ChartDataLabelNumberFormat.General;
        public string? XAxisNumberFormatCode { get; set; }
        public bool? XAxisNumberFormatSourceLinked { get; set; }
        public bool ShowXAxisMajorGridlines { get; set; }
        public bool ShowXAxisMinorGridlines { get; set; }
        public bool XAxisIsDateAxis { get; set; }
        public CellColor? XAxisMajorGridlineColor { get; set; }
        public CellColor? XAxisMinorGridlineColor { get; set; }
        public double XAxisGridlineThickness { get; set; } = 1;
        public double? XAxisMinorGridlineThickness { get; set; }
        public ChartAxisTickStyle XAxisMajorTickStyle { get; set; } = ChartAxisTickStyle.Outside;
        public ChartAxisTickStyle XAxisMinorTickStyle { get; set; } = ChartAxisTickStyle.None;
        public bool ShowXAxisLabels { get; set; } = true;
        public ChartAxisTickLabelPosition XAxisTickLabelPosition { get; set; } = ChartAxisTickLabelPosition.NextTo;
        public CellColor? XAxisLabelTextColor { get; set; }
        public ThemeColorReferenceDto? XAxisLabelTextThemeColor { get; set; }
        public double? XAxisLabelFontSize { get; set; }
        public double XAxisLabelAngle { get; set; }
        public int XAxisLabelSkip { get; set; }
        public int XAxisTickMarkSkip { get; set; }
        public int XAxisLabelOffset { get; set; } = 100;
        public bool XAxisNoMultiLevelLabels { get; set; }
        public ChartAxisLabelAlignment XAxisLabelAlignment { get; set; } = ChartAxisLabelAlignment.Center;
        public ChartDateAxisUnit? XAxisBaseTimeUnit { get; set; }
        public ChartDateAxisUnit? XAxisMajorTimeUnit { get; set; }
        public ChartDateAxisUnit? XAxisMinorTimeUnit { get; set; }
        public bool XAxisLineSuppressed { get; set; }
        public CellColor? XAxisLineColor { get; set; }
        public double XAxisLineThickness { get; set; } = 1;
        public ChartAxisCrosses XAxisCrosses { get; set; } = ChartAxisCrosses.AutoZero;
        public double? XAxisCrossesAt { get; set; }
        public ChartAxisCrossBetween? XAxisCrossBetween { get; set; }
        public ChartAxisDisplayUnit? XAxisDisplayUnit { get; set; }
        public double? XAxisCustomDisplayUnit { get; set; }
        public double? YAxisMinimum { get; set; }
        public double? YAxisMaximum { get; set; }
        public double? YAxisMajorUnit { get; set; }
        public double? YAxisMinorUnit { get; set; }
        public bool YAxisLogScale { get; set; }
        public double? YAxisLogBase { get; set; }
        public bool YAxisReverseOrder { get; set; }
        public ChartDataLabelNumberFormat YAxisNumberFormat { get; set; } = ChartDataLabelNumberFormat.General;
        public string? YAxisNumberFormatCode { get; set; }
        public bool? YAxisNumberFormatSourceLinked { get; set; }
        public bool ShowYAxisMajorGridlines { get; set; }
        public bool ShowYAxisMinorGridlines { get; set; }
        public CellColor? YAxisMajorGridlineColor { get; set; }
        public CellColor? YAxisMinorGridlineColor { get; set; }
        public double YAxisGridlineThickness { get; set; } = 1;
        public double? YAxisMinorGridlineThickness { get; set; }
        public ChartAxisTickStyle YAxisMajorTickStyle { get; set; } = ChartAxisTickStyle.Outside;
        public ChartAxisTickStyle YAxisMinorTickStyle { get; set; } = ChartAxisTickStyle.None;
        public bool ShowYAxisLabels { get; set; } = true;
        public ChartAxisTickLabelPosition YAxisTickLabelPosition { get; set; } = ChartAxisTickLabelPosition.NextTo;
        public CellColor? YAxisLabelTextColor { get; set; }
        public ThemeColorReferenceDto? YAxisLabelTextThemeColor { get; set; }
        public double? YAxisLabelFontSize { get; set; }
        public double YAxisLabelAngle { get; set; }
        public bool YAxisLineSuppressed { get; set; }
        public CellColor? YAxisLineColor { get; set; }
        public double YAxisLineThickness { get; set; } = 1;
        public ChartAxisCrosses YAxisCrosses { get; set; } = ChartAxisCrosses.AutoZero;
        public double? YAxisCrossesAt { get; set; }
        public ChartAxisCrossBetween? YAxisCrossBetween { get; set; }
        public ChartAxisDisplayUnit? YAxisDisplayUnit { get; set; }
        public double? YAxisCustomDisplayUnit { get; set; }
        public ChartDataTableModel? DataTable { get; set; }
        public int? BarGapWidth { get; set; }
        public int? BarOverlap { get; set; }
        public bool? VaryColorsByPoint { get; set; }
        public int BubbleScale { get; set; } = 100;
        public bool ShowNegativeBubbles { get; set; }
        public ChartBubbleSizeRepresents BubbleSizeRepresents { get; set; } = ChartBubbleSizeRepresents.Area;
        public StockChartSubtype StockSubtype { get; set; } = StockChartSubtype.HighLowClose;
        public List<int>? StockPriceSeriesIndexes { get; set; }
        public string? StockVolumeNameFormula { get; set; }
        public List<ChartStockDataReference>? StockDataReferences { get; set; }
        public ChartLegendPosition LegendPosition { get; set; } = ChartLegendPosition.Right;
        public bool LegendOverlay { get; set; }
        public bool ShowLegend { get; set; } = true;
        public bool ShowDataLabels { get; set; }
        public ChartDataLabelPosition DataLabelPosition { get; set; } = ChartDataLabelPosition.BestFit;
        public bool ShowDataLabelValue { get; set; } = true;
        public bool ShowDataLabelLegendKey { get; set; }
        public bool ShowDataLabelBubbleSize { get; set; }
        public bool ShowDataLabelCategoryName { get; set; }
        public bool ShowDataLabelSeriesName { get; set; }
        public bool ShowDataLabelPercentage { get; set; }
        public ChartDataLabelSeparator DataLabelSeparator { get; set; } = ChartDataLabelSeparator.Comma;
        public ChartDataLabelNumberFormat DataLabelNumberFormat { get; set; } = ChartDataLabelNumberFormat.General;
        public string? DataLabelNumberFormatCode { get; set; }
        public bool? DataLabelNumberFormatSourceLinked { get; set; }
        public bool ShowDataLabelCallouts { get; set; }
        public CellColor? DataLabelFillColor { get; set; }
        public ThemeColorReferenceDto? DataLabelFillThemeColor { get; set; }
        public CellColor? DataLabelBorderColor { get; set; }
        public ThemeColorReferenceDto? DataLabelBorderThemeColor { get; set; }
        public CellColor? DataLabelTextColor { get; set; }
        public ThemeColorReferenceDto? DataLabelTextThemeColor { get; set; }
        public double DataLabelBorderThickness { get; set; }
        public double DataLabelFontSize { get; set; } = 11;
        public double DataLabelAngle { get; set; }
        public CellColor? DataLabelLeaderLineColor { get; set; }
        public ThemeColorReferenceDto? DataLabelLeaderLineThemeColor { get; set; }
        public double DataLabelLeaderLineThickness { get; set; } = 1;
        public ChartLineDashStyle DataLabelLeaderLineDashStyle { get; set; } = ChartLineDashStyle.Solid;
        public bool ShowLinearTrendline { get; set; }
        public int? TrendlineSeriesIndex { get; set; }
        public string? TrendlineName { get; set; }
        public ChartTrendlineType TrendlineType { get; set; } = ChartTrendlineType.Linear;
        public int TrendlinePeriod { get; set; } = 2;
        public int TrendlineOrder { get; set; } = 2;
        public double? TrendlineForward { get; set; }
        public double? TrendlineBackward { get; set; }
        public double? TrendlineIntercept { get; set; }
        public bool ShowTrendlineEquation { get; set; }
        public bool ShowTrendlineRSquared { get; set; }
        public string? TrendlineLabelNumberFormatCode { get; set; }
        public bool? TrendlineLabelNumberFormatSourceLinked { get; set; }
        public ChartManualLayoutModel? TrendlineLabelLayout { get; set; }
        public CellColor? TrendlineLabelFillColor { get; set; }
        public ThemeColorReferenceDto? TrendlineLabelFillThemeColor { get; set; }
        public CellColor? TrendlineLabelBorderColor { get; set; }
        public ThemeColorReferenceDto? TrendlineLabelBorderThemeColor { get; set; }
        public double? TrendlineLabelBorderThickness { get; set; }
        public CellColor? TrendlineLabelTextColor { get; set; }
        public ThemeColorReferenceDto? TrendlineLabelTextThemeColor { get; set; }
        public double? TrendlineLabelFontSize { get; set; }
        public double? TrendlineLabelAngle { get; set; }
        public CellColor? TrendlineColor { get; set; }
        public ThemeColorReferenceDto? TrendlineThemeColor { get; set; }
        public double TrendlineThickness { get; set; } = 1.5;
        public ChartLineDashStyle TrendlineDashStyle { get; set; } = ChartLineDashStyle.Dash;
        public bool ShowErrorBars { get; set; }
        public int? ErrorBarSeriesIndex { get; set; }
        public ChartErrorBarKind ErrorBarKind { get; set; } = ChartErrorBarKind.StandardError;
        public ChartErrorBarAxisDirection ErrorBarAxisDirection { get; set; } = ChartErrorBarAxisDirection.Y;
        public ChartErrorBarDirection ErrorBarDirection { get; set; } = ChartErrorBarDirection.Both;
        public double ErrorBarValue { get; set; } = 5;
        public string? ErrorBarPlusRangeFormula { get; set; }
        public string? ErrorBarMinusRangeFormula { get; set; }
        public bool ErrorBarEndCaps { get; set; } = true;
        public CellColor? ErrorBarColor { get; set; }
        public ThemeColorReferenceDto? ErrorBarThemeColor { get; set; }
        public double ErrorBarThickness { get; set; } = 1;
        public ChartLineDashStyle ErrorBarDashStyle { get; set; } = ChartLineDashStyle.Solid;
        public bool ShowDropLines { get; set; }
        public CellColor? DropLineColor { get; set; }
        public ThemeColorReferenceDto? DropLineThemeColor { get; set; }
        public double DropLineThickness { get; set; } = 1;
        public ChartLineDashStyle DropLineDashStyle { get; set; } = ChartLineDashStyle.Solid;
        public bool ShowHighLowLines { get; set; }
        public CellColor? HighLowLineColor { get; set; }
        public ThemeColorReferenceDto? HighLowLineThemeColor { get; set; }
        public double HighLowLineThickness { get; set; } = 1;
        public ChartLineDashStyle HighLowLineDashStyle { get; set; } = ChartLineDashStyle.Solid;
        public bool ShowSeriesLines { get; set; }
        public CellColor? SeriesLineColor { get; set; }
        public ThemeColorReferenceDto? SeriesLineThemeColor { get; set; }
        public double SeriesLineThickness { get; set; } = 1;
        public ChartLineDashStyle SeriesLineDashStyle { get; set; } = ChartLineDashStyle.Solid;
        public HistogramBinningModel? HistogramBinning { get; set; }
        public List<int>? WaterfallTotalPointIndices { get; set; }
        public bool ShowUpDownBars { get; set; }
        public int? UpDownBarGapWidth { get; set; }
        public CellColor? UpBarFillColor { get; set; }
        public ThemeColorReferenceDto? UpBarFillThemeColor { get; set; }
        public CellColor? UpBarBorderColor { get; set; }
        public ThemeColorReferenceDto? UpBarBorderThemeColor { get; set; }
        public double? UpBarBorderThickness { get; set; }
        public CellColor? DownBarFillColor { get; set; }
        public ThemeColorReferenceDto? DownBarFillThemeColor { get; set; }
        public CellColor? DownBarBorderColor { get; set; }
        public ThemeColorReferenceDto? DownBarBorderThemeColor { get; set; }
        public double? DownBarBorderThickness { get; set; }
        public bool ShowSecondaryAxis { get; set; }
        public List<int>? SecondaryAxisSeriesIndexes { get; set; }

        /// <summary>R62-io-chart-axis-6-2: see <see cref="ChartModel.SecondaryAxisMajorUnit"/>.</summary>
        public double? SecondaryAxisMajorUnit { get; set; }

        /// <summary>See <see cref="ChartModel.SecondaryAxisMinorUnit"/>.</summary>
        public double? SecondaryAxisMinorUnit { get; set; }
        public string? SecondaryAxisTitle { get; set; }
        public ChartManualLayoutModel? SecondaryAxisTitleLayout { get; set; }
        public string? SecondaryAxisTitleVerbatimXml { get; set; }
        public double? SecondaryAxisTitleFontSize { get; set; }
        public CellColor? SecondaryAxisTitleTextColor { get; set; }
        public ThemeColorReferenceDto? SecondaryAxisTitleTextThemeColor { get; set; }
        public double? SecondaryAxisTitleRotation { get; set; }
        public double? SecondaryAxisLabelFontSize { get; set; }
        public double? SecondaryAxisLabelAngle { get; set; }
        public bool? SecondaryAxisShowLabels { get; set; }
        public ChartAxisTickLabelPosition? SecondaryAxisTickLabelPosition { get; set; }
        public bool? SecondaryAxisLineSuppressed { get; set; }
        public CellColor? SecondaryAxisLineColor { get; set; }
        public double? SecondaryAxisLineThickness { get; set; }
        public CellColor? SecondaryAxisLabelTextColor { get; set; }
        public ThemeColorReferenceDto? SecondaryAxisLabelTextThemeColor { get; set; }
        public double? SecondaryAxisMinimum { get; set; }
        public double? SecondaryAxisMaximum { get; set; }
        public ChartDataLabelNumberFormat SecondaryAxisNumberFormat { get; set; }
        public string? SecondaryAxisNumberFormatCode { get; set; }
        public bool? SecondaryAxisNumberFormatSourceLinked { get; set; }
        public bool? SecondaryAxisReverseOrder { get; set; }
        public bool? SecondaryAxisLogScale { get; set; }
        public double? SecondaryAxisLogBase { get; set; }
        public ChartAxisTickStyle? SecondaryAxisMajorTickStyle { get; set; }
        public ChartAxisTickStyle? SecondaryAxisMinorTickStyle { get; set; }
        public ChartAxisCrosses? SecondaryAxisCrosses { get; set; }
        public double? SecondaryAxisCrossesAt { get; set; }
        public ChartAxisCrossBetween? SecondaryAxisCrossBetween { get; set; }
        public ChartAxisDisplayUnit? SecondaryAxisDisplayUnit { get; set; }
        public double? SecondaryAxisCustomDisplayUnit { get; set; }
        public bool ShowSecondaryAxisDisplayUnitLabel { get; set; }
        public bool ShowXAxisDisplayUnitLabel { get; set; }
        public bool ShowYAxisDisplayUnitLabel { get; set; }

        public DrawingObjectHyperlink? Hyperlink { get; set; }
        public string? DataLabelSeparatorText { get; set; }
        public string? QuartileMethod { get; set; }
        public List<ChartSeriesColumnMapping>? SeriesColumnMappings { get; set; }
        public List<int>? SeriesPlotOrder { get; set; }
        public List<int>? ComboScatterSeriesIndexes { get; set; }
        public List<ChartSeriesVerbatimFormulas>? VerbatimSeriesFormulas { get; set; }
        public List<ChartEmbeddedSeriesData>? EmbeddedSeriesData { get; set; }
        public string? StockVolumeSeriesXml { get; set; }
        public string? ErrorBarPlusRangeCacheXml { get; set; }
        public string? ErrorBarMinusRangeCacheXml { get; set; }
        public List<ChartPlotGroupDataLabelsXml>? AdditionalPlotGroupDataLabels { get; set; }
        public List<ChartSeriesRawXmlEntry>? AdditionalSeriesErrorBarsXml { get; set; }
        public List<ChartSeriesRawXmlEntry>? AdditionalSeriesTrendlinesXml { get; set; }
        public List<int>? ComboLineSeriesIndexes { get; set; }
        public List<int>? ComboAreaSeriesIndexes { get; set; }
        public List<ChartSeriesFormat>? SeriesFormats { get; set; }
        public List<ChartSeriesTrendline>? SeriesTrendlines { get; set; }
        public List<ChartSeriesErrorBars>? SeriesErrorBars { get; set; }
        public List<ChartSeriesDataLabelFormat>? SeriesDataLabelFormats { get; set; }
        public List<ChartPointDataLabelFormat>? PointDataLabelFormats { get; set; }
        public List<ChartPointFillFormat>? PointFillColors { get; set; }
        public List<ChartSeriesRangeDataLabels>? SeriesRangeDataLabels { get; set; }

        /// <summary>R82-io-chart-series-5-1: see <see cref="ChartModel.SeriesOrderOverrides"/>.</summary>
        public List<ChartSeriesOrderOverride>? SeriesOrderOverrides { get; set; }

        /// <summary>R103-io-chart-series-tx-1: see <see cref="ChartModel.SeriesNameOverrides"/>.</summary>
        public List<ChartSeriesNameOverride>? SeriesNameOverrides { get; set; }

        /// <summary>R82-io-chart-series-5-2: see <see cref="ChartModel.MultiLevelCategoryXml"/>.</summary>
        public List<ChartSeriesRawXmlEntry>? MultiLevelCategoryXml { get; set; }

        /// <summary>R82-io-chart-series-5-3: see <see cref="ChartModel.PointMarkerFormats"/>.</summary>
        public List<ChartPointMarkerFormat>? PointMarkerFormats { get; set; }
        public bool UseComboLineForSecondarySeries { get; set; }
        public double Left { get; set; } = 50;
        public double Top { get; set; } = 50;
        public double Width { get; set; } = 400;
        public double Height { get; set; } = 300;
        public ChartDrawingAnchorKind DrawingAnchorKind { get; set; } = ChartDrawingAnchorKind.Absolute;
        public ChartDrawingAnchorEditAs? DrawingAnchorEditAs { get; set; }
    }

    private sealed class ChartSurfaceFormatDto
    {
        public bool NoFill { get; set; }
        public CellColor? FillColor { get; set; }
        public ThemeColorReferenceDto? FillThemeColor { get; set; }
        public CellColor? BorderColor { get; set; }
        public ThemeColorReferenceDto? BorderThemeColor { get; set; }
        public double? BorderThickness { get; set; }
    }

    private sealed class ChartSurfaceBandFormatDto
    {
        public int Index { get; set; }
        public ChartSurfaceFormatDto? Format { get; set; }
    }
}
