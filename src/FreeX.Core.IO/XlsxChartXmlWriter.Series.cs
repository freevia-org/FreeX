using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static partial class XlsxChartXmlWriter
{
    private static readonly XNamespace Chart2012Ns = "http://schemas.microsoft.com/office/drawing/2012/chart";
    private const string DataLabelsRangeExtUri = "{02D57815-91ED-43cb-92C2-25804820EDAC}";

    /// <summary>
    /// Re-emits a series' "Value From Cells" data labels (<c>c15:datalabelsRange</c>) under the
    /// series <c>c:extLst</c>, round-tripping the source formula and cached point strings. Returns
    /// null when the series has no captured definition or the definition is empty.
    /// </summary>
    private static XElement? ToRangeDataLabelsExtXml(ChartSeriesMetadataLookup? metadataLookup, int seriesIndex, XNamespace chartNs)
    {
        var definition = metadataLookup?.GetRangeDataLabels(seriesIndex);
        if (definition is null)
            return null;

        var points = (definition.Points ?? [])
            .Where(point => point.PointIndex >= 0)
            .OrderBy(point => point.PointIndex)
            .ToList();
        if (string.IsNullOrEmpty(definition.Formula) && definition.PointCount is null && points.Count == 0)
            return null;

        var pointCount = definition.PointCount ?? points.Count;

        var dlblRangeCache = new XElement(Chart2012Ns + "dlblRangeCache",
            new XElement(Chart2012Ns + "ptCount", new XAttribute("val", pointCount)));
        foreach (var point in points)
        {
            dlblRangeCache.Add(new XElement(Chart2012Ns + "pt",
                new XAttribute("idx", point.PointIndex),
                new XElement(Chart2012Ns + "v", point.Text)));
        }

        var dataLabelsRange = new XElement(Chart2012Ns + "datalabelsRange");
        if (!string.IsNullOrEmpty(definition.Formula))
            dataLabelsRange.Add(new XElement(Chart2012Ns + "f", definition.Formula));
        dataLabelsRange.Add(dlblRangeCache);

        return new XElement(chartNs + "extLst",
            new XElement(chartNs + "ext",
                new XAttribute("uri", DataLabelsRangeExtUri),
                new XAttribute(XNamespace.Xmlns + "c15", Chart2012Ns.NamespaceName),
                dataLabelsRange));
    }

    /// <summary>
    /// R41-io-chart-errorbars-trendline-3-2: re-emits any extra &lt;c:errBars&gt; captured for this
    /// series beyond the one modeled by the scalar ErrorBar* properties (e.g. the paired X/Y set
    /// Excel writes when both horizontal and vertical error bars are configured), so they survive
    /// an open/save round-trip verbatim. See <see cref="ChartModel.AdditionalSeriesErrorBarsXml"/>.
    /// </summary>
    private static IEnumerable<XElement> ToAdditionalErrorBarsXml(
        ChartModel chart, int seriesIndex, XNamespace chartNs, XNamespace drawingNs)
    {
        foreach (var entry in chart.SeriesErrorBars.Where(entry => entry.SeriesIndex == seriesIndex).Skip(1))
        {
            if (entry.PreservedXml is { } xml)
            {
                yield return XElement.Parse(ChartErrorBarXmlEditor.Update(xml, entry));
                continue;
            }
            var projection = chart.ShallowClone();
            entry.ApplyTo(projection);
            yield return ToErrorBarsElement(projection, chartNs, drawingNs);
        }
        foreach (var entry in chart.AdditionalSeriesErrorBarsXml.Where(entry => entry.SeriesIndex == seriesIndex))
            if (TryParseChartXml(entry.RawXml) is { } element)
                yield return element;
    }

    /// <summary>
    /// R41-io-chart-errorbars-trendline-3-3: re-emits any extra &lt;c:trendline&gt; captured for
    /// this series beyond the one modeled by the scalar Trendline* properties (a second trendline
    /// on this series, or the first trendline on any series other than
    /// <see cref="ChartModel.TrendlineSeriesIndex"/>), so it survives an open/save round-trip
    /// verbatim instead of being silently dropped. See
    /// <see cref="ChartModel.AdditionalSeriesTrendlinesXml"/>.
    /// </summary>
    private static IEnumerable<XElement> ToAdditionalTrendlinesXml(ChartModel chart, int seriesIndex) =>
        chart.AdditionalSeriesTrendlinesXml
            .Where(entry => entry.SeriesIndex == seriesIndex)
            .Select(entry => TryParseChartXml(entry.RawXml))
            .OfType<XElement>();

    /// <summary>
    /// Orientation-aware geometry for positional series-range computation. A "strip" is one series
    /// line of <see cref="ChartModel.DataRange"/> — a column by default, a row when
    /// <see cref="ChartModel.SeriesInRows"/> (Excel's "Switch Row/Column") — and the point axis runs
    /// perpendicular to it. Series names come from the strip's cell at <see cref="HeaderPoint"/>;
    /// categories come from the strip at <see cref="CategoryStrip"/>.
    /// </summary>
    private readonly struct ChartSeriesStripLayout
    {
        public required bool SeriesInRows { get; init; }
        public required uint FirstValueStrip { get; init; }
        public required uint LastStrip { get; init; }
        public required uint CategoryStrip { get; init; }
        public required uint FirstDataPoint { get; init; }
        public required uint LastPoint { get; init; }
        public required uint HeaderPoint { get; init; }
    }

    private static ChartSeriesStripLayout GetSeriesStripLayout(ChartModel chart) =>
        chart.SeriesInRows
            ? new ChartSeriesStripLayout
            {
                SeriesInRows = true,
                FirstValueStrip = chart.FirstColIsCategories ? chart.DataRange.Start.Row + 1 : chart.DataRange.Start.Row,
                LastStrip = chart.DataRange.End.Row,
                CategoryStrip = chart.DataRange.Start.Row,
                FirstDataPoint = chart.FirstRowIsHeader ? chart.DataRange.Start.Col + 1 : chart.DataRange.Start.Col,
                LastPoint = chart.DataRange.End.Col,
                HeaderPoint = chart.DataRange.Start.Col,
            }
            : new ChartSeriesStripLayout
            {
                SeriesInRows = false,
                FirstValueStrip = chart.FirstColIsCategories ? chart.DataRange.Start.Col + 1 : chart.DataRange.Start.Col,
                LastStrip = chart.DataRange.End.Col,
                CategoryStrip = chart.DataRange.Start.Col,
                FirstDataPoint = chart.FirstRowIsHeader ? chart.DataRange.Start.Row + 1 : chart.DataRange.Start.Row,
                LastPoint = chart.DataRange.End.Row,
                HeaderPoint = chart.DataRange.Start.Row,
            };

    /// <summary>Formula for one series strip's data points (a column strip or a row strip).</summary>
    private static string FormatStripRange(ChartSeriesStripLayout layout, string sheetName, uint strip) =>
        layout.SeriesInRows
            ? FormatSheetRange(sheetName, strip, layout.FirstDataPoint, strip, layout.LastPoint)
            : FormatSheetRange(sheetName, layout.FirstDataPoint, strip, layout.LastPoint, strip);

    /// <summary>Formula for a strip's series-name (header) cell.</summary>
    private static string FormatStripHeaderCell(ChartSeriesStripLayout layout, string sheetName, uint strip) =>
        layout.SeriesInRows
            ? FormatSheetRange(sheetName, strip, layout.HeaderPoint, strip, layout.HeaderPoint)
            : FormatSheetRange(sheetName, layout.HeaderPoint, strip, layout.HeaderPoint, strip);

    private static IEnumerable<XElement> BuildChartSeries(
        ChartModel chart,
        Workbook workbook,
        Sheet sheet,
        XNamespace chartNs,
        XNamespace drawingNs,
        Func<int, bool>? includeSeries = null,
        bool forceLineShapeProperties = false)
    {
        var layout = GetSeriesStripLayout(chart);
        var verbatimLookup = ChartSeriesVerbatimFormulaLookup.Create(chart);
        var formatLookup = ChartSeriesFormatLookup.Create(chart);
        var dataPointFormatLookup = ChartDataPointFormatLookup.Create(chart);
        var metadataLookup = ChartSeriesMetadataLookup.Create(chart);
        var categoryRange = chart.FirstColIsCategories
            ? FormatStripRange(layout, sheet.Name, layout.CategoryStrip)
            : null;
        var categoryIsNumeric = chart.FirstColIsCategories &&
            IsCategoryRangeNumeric(sheet, layout);
        var categoryStripValues = chart.FirstColIsCategories
            ? GetStripPointValues(sheet, layout, layout.CategoryStrip)
            : null;

        var literalSeries = LiteralSeriesIndexes(chart);
        foreach (var (strip, seriesIndex) in GetChartSeriesStripSequence(chart, layout))
        {
            if (includeSeries is not null && !includeSeries(seriesIndex))
                continue;

            var verbatim = GetVerbatimFormulas(verbatimLookup, seriesIndex);
            var literal = literalSeries.Contains(seriesIndex)
                ? chart.EmbeddedSeriesData!.First(entry => entry.SeriesIndex == seriesIndex)
                : null;
            var valueRange = verbatim?.ValFormula
                ?? FormatStripRange(layout, sheet.Name, strip);
            var effectiveCategoryRange = verbatim?.CatFormula ?? categoryRange;
            // R103-io-chart-series-verbatim-cache: when the category formula itself was unparsable
            // (named range/multi-area/external link), the numRef-vs-strRef choice must follow the
            // SOURCE cache's own root element name, not the recomputed heuristic — the recomputed
            // heuristic reflects live worksheet data that has no relation to the verbatim range, and
            // choosing the wrong ref type here would nest a captured <c:numCache> inside a <c:strRef>
            // (or vice versa), which is schema-invalid.
            XElement? verbatimCategoryCache = null;
            var effectiveCategoryIsNumeric = categoryIsNumeric;
            if (verbatim?.CatFormula is not null)
            {
                verbatimCategoryCache = ResolveVerbatimCategoryCacheXml(workbook, sheet.Id, verbatim.CatFormula, verbatim.CatCacheXml, chartNs, out var catIsNumeric);
                effectiveCategoryIsNumeric = catIsNumeric;
            }
            var valueCache = verbatim?.ValFormula is null
                ? BuildNumCacheXml(GetStripPointValues(sheet, layout, strip), GetStripNumberFormatCode(workbook, sheet, layout, strip), chartNs)
                : ResolveVerbatimValueCacheXml(workbook, sheet.Id, verbatim.ValFormula, verbatim.ValCacheXml, chartNs);
            var categoryCache = verbatim?.CatFormula is not null
                ? verbatimCategoryCache
                : (categoryStripValues is not null
                    ? (effectiveCategoryIsNumeric
                        ? BuildNumCacheXml(categoryStripValues, GetStripNumberFormatCode(workbook, sheet, layout, layout.CategoryStrip), chartNs)
                        : BuildStrCacheXml(categoryStripValues, chartNs))
                    : null);

            var txElement = ResolveSeriesTitleXml(metadataLookup, chart, sheet, layout, strip, seriesIndex, chartNs, verbatim?.TxFormula, workbook, verbatim?.TxCacheXml);

            yield return new XElement(chartNs + "ser",
                new XElement(chartNs + "idx", new XAttribute("val", seriesIndex)),
                new XElement(chartNs + "order", new XAttribute("val", GetSeriesOrder(metadataLookup, seriesIndex))),
                txElement,
                chart.Type is ChartType.Line or ChartType.ThreeDLine || forceLineShapeProperties
                    ? ToSeriesLineShapeProperties(formatLookup, seriesIndex, chartNs, drawingNs)
                    : ToSeriesShapeProperties(formatLookup, seriesIndex, chartNs, drawingNs),
                chart.Type is ChartType.Line or ChartType.ThreeDLine || forceLineShapeProperties
                    ? ToSeriesMarkerXml(chart, formatLookup, seriesIndex, chartNs, drawingNs, forceLineShapeProperties)
                    : null,
                ToSeriesInvertIfNegativeXml(chart, formatLookup, seriesIndex, chartNs),
                ToDataPointsXml(chart, dataPointFormatLookup, seriesIndex, chartNs, drawingNs),
                ToPointDataLabelsXml(chart, seriesIndex, chartNs, drawingNs),
                ToTrendlineXml(chart, seriesIndex, chartNs, drawingNs),
                ToAdditionalTrendlinesXml(chart, seriesIndex),
                ToErrorBarsXml(chart, seriesIndex, chartNs, drawingNs),
                ToAdditionalErrorBarsXml(chart, seriesIndex, chartNs, drawingNs),
                literal is not null
                    ? LiteralCategoriesXml(literal, chartNs)
                    : ToVerbatimMultiLevelCategoryXml(metadataLookup, seriesIndex)
                        ?? ToCategoryRangeXml(effectiveCategoryRange, effectiveCategoryIsNumeric, chartNs, categoryCache),
                literal is not null
                    ? new XElement(chartNs + "val", NumericLiteralXml(literal.Values, chartNs))
                    : new XElement(chartNs + "val",
                        new XElement(chartNs + "numRef",
                            new XElement(chartNs + "f", valueRange),
                            valueCache)),
                // R133-io-chart-radar-stale-smooth: gated on forceLineShapeProperties (the same
                // flag the marker/spPr branch above already keys off) AND chart.Type != Radar,
                // rather than on a standalone chart.Type allowlist. Two hazards, not one:
                //   1. forceLineShapeProperties is true for Radar too (it shares line-style
                //      marker/spPr handling above), but CT_RadarSer has no <c:smooth> child at
                //      all -- only CT_LineSer (Line/ThreeDLine, and the stockChart <c:ser> built
                //      by CreateStockPlotChart) does. A bare "chart.Type is ... or
                //      ChartType.Stock" check does not exclude Radar by itself, so the Type!=Radar
                //      guard is still required alongside forceLineShapeProperties.
                //   2. chart.Type stays ChartType.Stock for BOTH series CreateStockPlotChart
                //      writes -- e.g. VolumeHighLowClose/VolumeOpenHighLowClose subtypes pair a
                //      <c:barChart> (the volume series, via CreateStockVolumeBarChart, CT_BarSer --
                //      also has no <c:smooth>) with the <c:stockChart> (CT_LineSer). A bare
                //      chart.Type check cannot tell those two <c:ser> emissions apart and would
                //      wrongly emit <c:smooth> into the volume <c:barChart> series too. Gating on
                //      forceLineShapeProperties instead is correct here because
                //      CreateStockVolumeBarChart is the ONLY BuildChartSeries caller that leaves it
                //      at its default (false) for a Stock chart -- CreateStockPlotChart always
                //      passes true.
                // Either hazard alone would leave a series with a stale Smooth flag from a prior
                // Line/ThreeDLine/Scatter chart type (e.g. a chart type change that never ran
                // through SetChartLayoutCommand's model-side ClampSeriesFormat, or a model
                // constructed directly) producing a schema-invalid file Excel has to repair.
                forceLineShapeProperties && chart.Type is not ChartType.Radar
                    ? ToSeriesSmoothXml(formatLookup, seriesIndex, chartNs)
                    : null,
                ToSeriesBarShapeXml(chart, seriesIndex, chartNs),
                ToRangeDataLabelsExtXml(metadataLookup, seriesIndex, chartNs));
        }
    }

    /// <summary>
    /// R16-chart-datasource-editing-3: yields the (column, chart-XML series index) pairs to emit as
    /// <c>&lt;c:ser&gt;</c> elements. When <see cref="ChartModel.SeriesColumnMappings"/> is
    /// authoritative (populated and every mapped column lies within the strip span — mirrors
    /// ChartRenderer.SeriesFormatting.HasAuthoritativeSeriesColumns) it is the source of truth: a
    /// worksheet column inside <see cref="ChartModel.DataRange"/> that was deselected from the chart
    /// (and so has no entry) is skipped instead of being re-emitted as a phantom series, and kept
    /// columns use their original chart-XML idx (the key <see cref="ChartModel.SeriesFormats"/> and
    /// friends are indexed by) instead of a freshly recomputed position. Otherwise falls back to the
    /// legacy positional scan of every column in the strip span.
    /// </summary>
    private static IEnumerable<(uint Strip, int SeriesIndex)> GetChartSeriesStripSequence(
        ChartModel chart,
        ChartSeriesStripLayout layout)
    {
        // A snapshot can retain the original row orientation while its series use independent formulas.
        if (chart.EmbeddedSeriesData is { Count: > 0 } &&
            chart.DataRange.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u) &&
            chart.VerbatimSeriesFormulas is { Count: > 0 } snapshotFormulas)
        {
            foreach (var index in snapshotFormulas.Where(entry => entry.ValFormula is not null)
                         .Select(entry => entry.SeriesIndex).Concat(LiteralSeriesIndexes(chart)).Distinct().OrderBy(index => index))
                yield return (layout.FirstValueStrip, index);
            yield break;
        }

        if (HasAuthoritativeSeriesColumnMappings(chart, layout))
        {
            // R106-io-chart-series-cross-sheet: a series whose <c:val> formula points at a
            // DIFFERENT sheet than the chart's own host sheet never gets a column mapping —
            // TryReadSeriesValueColumn only maps same-sheet single-column ranges — but it DOES get
            // a captured verbatim formula/cache (see XlsxChartSeriesRangeReader's cross-sheet
            // handling of HasUnparsableFormula/TryCollectVerbatimFormulas). It must still be
            // emitted here: BuildChartSeries already prefers `verbatim?.ValFormula` over the
            // recomputed strip range for any series returned from this sequence, so the strip
            // value below is never actually used for these entries — only the series index
            // matters, to look up the verbatim formula/cache by. Without that, this fast path
            // silently dropped the cross-sheet series from the saved file.
            //
            // Mapped and formula-only series are written in series order: a series whose column was
            // deleted keeps its place among the others (as #REF!), as Excel saves it.
            var mappedSeriesIndexes = chart.SeriesColumnMappings.Select(m => m.SeriesXmlIndex).ToHashSet();
            var sequence = chart.SeriesColumnMappings
                .Select(mapping => (Strip: mapping.ValueColumn, SeriesIndex: mapping.SeriesXmlIndex))
                .Concat((chart.VerbatimSeriesFormulas ?? [])
                    .Where(formulas => formulas.ValFormula is not null && !mappedSeriesIndexes.Contains(formulas.SeriesIndex))
                    .Select(formulas => formulas.SeriesIndex)
                    .Concat(LiteralSeriesIndexes(chart))
                    .Distinct()
                    .Select(index => (Strip: layout.FirstValueStrip, SeriesIndex: index)))
                .OrderBy(item => item.SeriesIndex);
            foreach (var item in sequence)
                yield return item;

            yield break;
        }

        // R108-io-chart-series-embedded-fastpath: when EVERY series' val/cat formula is a named
        // range (e.g. an OFFSET-based dynamic range) or points at a sheet other than the chart's
        // own host sheet, none of them can ever get a SeriesColumnMappings entry (that requires a
        // parseable single-column LOCAL reference), so SeriesColumnMappings stays empty and the
        // legacy positional scan below is driven by chart.DataRange — which the reader can only
        // populate from whichever formula (if any) happened to parse (often just the <c:tx> title
        // cell), producing a degenerate/backwards strip span that silently yields zero series. Every
        // series in that shape was captured verbatim on load instead (formula + cache) — use that
        // directly rather than trusting the broken strip scan. A row-major chart is excluded because
        // its (legitimate) multi-column value ranges parse fine and never engage the verbatim bypass,
        // so the ordinary legacy scan below is the correct path for it.
        if (chart.SeriesColumnMappings.Count == 0
            && !chart.SeriesInRows
            && chart.VerbatimSeriesFormulas is { Count: > 0 } allVerbatim)
        {
            foreach (var seriesIndex in allVerbatim
                .Where(formulas => formulas.ValFormula is not null)
                .Select(formulas => formulas.SeriesIndex)
                .Concat(LiteralSeriesIndexes(chart))
                .Distinct()
                .OrderBy(index => index))
            {
                yield return (layout.FirstValueStrip, seriesIndex);
            }

            yield break;
        }

        var legacySeriesIndex = 0;
        for (var strip = layout.FirstValueStrip; strip <= layout.LastStrip; strip++)
        {
            yield return (strip, legacySeriesIndex);
            legacySeriesIndex++;
        }
    }

    /// <summary>
    /// True when <see cref="ChartModel.SeriesColumnMappings"/> can be trusted as the exact set of
    /// series to emit. Column-based mappings cannot describe row-major series (mirrors the renderer's
    /// same guard), and a mapping referencing a column outside the strip span is stale/ambiguous.
    /// </summary>
    private static bool HasAuthoritativeSeriesColumnMappings(ChartModel chart, ChartSeriesStripLayout layout)
    {
        if (chart.SeriesInRows)
            return false;

        var mappings = chart.SeriesColumnMappings;
        if (mappings.Count == 0)
            return false;

        foreach (var mapping in mappings)
        {
            if (mapping.ValueColumn < layout.FirstValueStrip || mapping.ValueColumn > layout.LastStrip)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Returns true when every non-blank cell in the category strip's data points contains a
    /// numeric OR date/time value. An all-blank strip returns false (fall back to strRef).
    /// </summary>
    /// <remarks>
    /// R100-io-chart-category-date-axis: <see cref="DateTimeValue"/> is FreeX's own sealed record
    /// for dates — it is NOT a <see cref="NumberValue"/> — but Excel dates are stored as plain
    /// numeric serials too and a date category column must round-trip as a
    /// <c>&lt;c:cat&gt;&lt;c:numRef&gt;</c> date axis (with its own formatCode, see
    /// <see cref="GetStripNumberFormatCode"/>), never as text. Treating only
    /// <c>value is not NumberValue</c> as "not numeric" silently demoted every date category axis
    /// to <c>&lt;c:strRef&gt;</c>/&lt;c:strCache&gt;, printing the bare OA serial (e.g. "45658") as
    /// literal text with no date formatting at all — even when merely re-saving a chart Excel
    /// itself authored with a proper date axis.
    /// </remarks>
    private static bool IsCategoryRangeNumeric(Sheet sheet, ChartSeriesStripLayout layout)
    {
        var hasAnyValue = false;
        for (var point = layout.FirstDataPoint; point <= layout.LastPoint; point++)
        {
            var value = layout.SeriesInRows
                ? sheet.GetValue(layout.CategoryStrip, point)
                : sheet.GetValue(point, layout.CategoryStrip);
            if (value is BlankValue)
                continue;
            if (value is not NumberValue and not DateTimeValue)
                return false;
            hasAnyValue = true;
        }

        return hasAnyValue;
    }

    private sealed class ChartSeriesVerbatimFormulaLookup
    {
        private readonly Dictionary<int, ChartSeriesVerbatimFormulas> _formulasBySeriesIndex;

        private ChartSeriesVerbatimFormulaLookup(Dictionary<int, ChartSeriesVerbatimFormulas> formulasBySeriesIndex) =>
            _formulasBySeriesIndex = formulasBySeriesIndex;

        public static ChartSeriesVerbatimFormulaLookup? Create(ChartModel chart)
        {
            if (chart.VerbatimSeriesFormulas is not { Count: > 0 } formulas)
                return null;

            var formulasBySeriesIndex = new Dictionary<int, ChartSeriesVerbatimFormulas>(formulas.Count);
            foreach (var formula in formulas)
                formulasBySeriesIndex.TryAdd(formula.SeriesIndex, formula);
            if (chart.EmbeddedSeriesData is { Count: > 0 })
            {
                foreach (var seriesIndex in formulasBySeriesIndex.Keys.ToList())
                    formulasBySeriesIndex[seriesIndex] = WithEmbeddedCaches(chart, formulasBySeriesIndex[seriesIndex]);
            }

            return new ChartSeriesVerbatimFormulaLookup(formulasBySeriesIndex);
        }

        /// <summary>
        /// A series stored as its own references keeps the values it last showed in
        /// <see cref="ChartModel.EmbeddedSeriesData"/>. When a reference no longer resolves (its cells
        /// were deleted, so it reads #REF!) and the file gave no cache of its own, those values are
        /// its cache, as Excel keeps the last values of a #REF! series. Without one the series is
        /// written with no data, and the chart does not reopen.
        /// </summary>
        private static ChartSeriesVerbatimFormulas WithEmbeddedCaches(ChartModel chart, ChartSeriesVerbatimFormulas formula)
        {
            if (chart.EmbeddedSeriesData?.FirstOrDefault(series => series.SeriesIndex == formula.SeriesIndex) is not { } embedded)
                return formula;

            XNamespace chartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
            return formula with
            {
                ValCacheXml = formula.ValCacheXml ?? (formula.ValFormula is null ? null : NumbersCache(embedded.Values)),
                CatCacheXml = formula.CatCacheXml ?? (formula.CatFormula is null || embedded.Categories.Count == 0 ? null : CategoriesCache(embedded.Categories)),
                BubbleSizeCacheXml = formula.BubbleSizeCacheXml ?? (formula.BubbleSizeFormula is null || embedded.SizeValues is null ? null : NumbersCache(embedded.SizeValues)),
            };

            string NumbersCache(IReadOnlyList<double?> values) =>
                BuildNumCacheXml(values.Select(value => value is { } number ? (ScalarValue)new NumberValue(number) : BlankValue.Instance).ToList(), "General", chartNs)
                    .ToString(SaveOptions.DisableFormatting);

            string CategoriesCache(IReadOnlyList<string> categories)
            {
                // Numbers (an XY chart's X values, say) stay numbers; anything else is text.
                var numbers = categories
                    .Select(text => double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : (double?)null)
                    .ToList();
                var numeric = categories.Any(text => text.Length > 0) &&
                    categories.Zip(numbers).All(pair => pair.First.Length == 0 || pair.Second is not null);
                return numeric
                    ? NumbersCache(numbers)
                    : BuildStrCacheXml(categories.Select(text => text.Length == 0 ? (ScalarValue)BlankValue.Instance : new TextValue(text)).ToList(), chartNs)
                        .ToString(SaveOptions.DisableFormatting);
            }
        }

        public ChartSeriesVerbatimFormulas? Get(int seriesIndex) =>
            _formulasBySeriesIndex.TryGetValue(seriesIndex, out var formulas) ? formulas : null;
    }

    private static ChartSeriesVerbatimFormulas? GetVerbatimFormulas(
        ChartSeriesVerbatimFormulaLookup? verbatimLookup,
        int seriesIndex) =>
        verbatimLookup?.Get(seriesIndex);

    private sealed class ChartSeriesFormatLookup
    {
        private readonly Dictionary<int, ChartSeriesFormat> _formatsBySeriesIndex;

        private ChartSeriesFormatLookup(Dictionary<int, ChartSeriesFormat> formatsBySeriesIndex) =>
            _formatsBySeriesIndex = formatsBySeriesIndex;

        public static ChartSeriesFormatLookup? Create(ChartModel chart)
        {
            if (chart.SeriesFormats.Count == 0)
                return null;

            var formatsBySeriesIndex = new Dictionary<int, ChartSeriesFormat>(chart.SeriesFormats.Count);
            foreach (var format in chart.SeriesFormats)
                formatsBySeriesIndex[format.SeriesIndex] = format;

            return new ChartSeriesFormatLookup(formatsBySeriesIndex);
        }

        public ChartSeriesFormat? Get(int seriesIndex) =>
            _formatsBySeriesIndex.TryGetValue(seriesIndex, out var format)
                ? Normalize(format)
                : null;
    }

    /// <summary>
    /// R107-io-chart-series-verbatim-refresh: attempts to resolve a verbatim series container's
    /// formula against the CURRENT workbook and read the CURRENT cell values it points at, so the
    /// caller can rebuild a fresh cache instead of re-emitting the frozen snapshot captured when
    /// the source file was originally opened (see <see cref="ChartSeriesVerbatimFormulas"/>).
    /// <para>
    /// <paramref name="formula"/> was only ever captured verbatim because, at load time, it either
    /// could not be parsed as a rectangular range at all (named range, multi-area reference, or
    /// external-workbook link — <c>XlsxChartSeriesRangeReader.TryParseFormulaRange</c> returns
    /// false), or it resolved cleanly but to a sheet OTHER than the chart's own host sheet
    /// (R106-io-chart-series-cross-sheet). Real Excel has no notion of a chart writer "confined" to
    /// one sheet: an ordinary cross-sheet series formula always shows the CURRENT cell values on
    /// every save. So whenever the formula still resolves — its target sheet still exists and the
    /// range collapses to a single row or single column (the only shape a flat cache can express) —
    /// this reads today's values fresh. Only a genuinely unparsable formula, or one whose target
    /// sheet was since deleted, or one that resolves to a non-strip (multi-row-and-column)
    /// rectangle, returns false and leaves the caller to fall back to the frozen verbatim cache —
    /// mirroring Excel, which also cannot show live data for an unresolvable name/link without
    /// recalculating it itself.
    /// </para>
    /// </summary>
    private static bool TryReadVerbatimRangeCurrentValues(
        Workbook workbook,
        SheetId hostSheetId,
        string formula,
        out ScalarValue[] values,
        out string formatCode,
        out bool isNumeric)
    {
        values = [];
        formatCode = "General";
        isNumeric = false;

        // A multi-area union (e.g. "Data!$A$1,Data!$A$3") has no single rectangular range to
        // resolve at all. TryParseFormulaRange only inspects the text after the LAST '!' in the
        // string, so a comma-joined formula like this one would otherwise be misread as a
        // reference to whatever single cell follows that last '!' (here, cell A3) instead of being
        // rejected — silently fabricating a cache from the wrong cell. Reject up front so this
        // always falls back to the frozen verbatim cache, exactly like a genuinely unparsable
        // formula.
        if (formula.Contains(',', StringComparison.Ordinal))
            return false;

        var sheetNameResolver = workbook.Sheets.ToDictionary(s => s.Name, s => s.Id, StringComparer.OrdinalIgnoreCase);
        if (!XlsxChartSeriesRangeReader.TryParseFormulaRange(formula, hostSheetId, sheetNameResolver, out var range))
            return false;

        var targetSheet = workbook.GetSheet(range.Start.Sheet);
        if (targetSheet is null)
            return false;

        var isSingleColumn = range.Start.Col == range.End.Col;
        if (!isSingleColumn && range.Start.Row != range.End.Row)
            return false;

        var count = isSingleColumn ? (int)range.RowCount : (int)range.ColCount;
        var resolved = new ScalarValue[count];
        for (var i = 0; i < count; i++)
        {
            resolved[i] = isSingleColumn
                ? targetSheet.GetValue(range.Start.Row + (uint)i, range.Start.Col)
                : targetSheet.GetValue(range.Start.Row, range.Start.Col + (uint)i);
        }
        values = resolved;

        var hasAnyValue = false;
        var allNumericOrBlank = true;
        foreach (var value in resolved)
        {
            if (value is BlankValue)
                continue;
            hasAnyValue = true;
            if (value is not NumberValue and not DateTimeValue)
            {
                allNumericOrBlank = false;
                break;
            }
        }
        isNumeric = hasAnyValue && allNumericOrBlank;

        var firstCell = targetSheet.GetCell(range.Start.Row, range.Start.Col);
        if (firstCell is not null)
        {
            var code = workbook.GetStyleNumberFormat(firstCell.StyleId);
            if (!string.IsNullOrEmpty(code))
                formatCode = code;
        }

        return true;
    }

    /// <summary>
    /// R107-io-chart-series-verbatim-refresh: resolves a verbatim VALUE container (val/xVal/yVal/
    /// bubbleSize — always numeric, mirroring the ordinary recomputed-strip path which never checks
    /// point type before calling <see cref="BuildNumCacheXml"/>). Rebuilds fresh from the current
    /// workbook when the formula still resolves; falls back to the frozen
    /// <paramref name="cachedXml"/> only when it cannot be resolved at all.
    /// </summary>
    private static XElement? ResolveVerbatimValueCacheXml(
        Workbook workbook,
        SheetId hostSheetId,
        string formula,
        string? cachedXml,
        XNamespace chartNs) =>
        TryReadVerbatimRangeCurrentValues(workbook, hostSheetId, formula, out var values, out var formatCode, out _)
            ? BuildNumCacheXml(values, formatCode, chartNs)
            : TryParseChartXml(cachedXml);

    /// <summary>
    /// R107-io-chart-series-verbatim-refresh: resolves a verbatim CATEGORY container (cat — may be
    /// numeric/date or text), setting <paramref name="isNumeric"/> so the caller can also pick the
    /// matching numRef-vs-strRef container type. Rebuilds fresh from the current workbook when the
    /// formula still resolves; falls back to the frozen <paramref name="cachedXml"/> (and that
    /// cache's own root-element name to decide numeric-ness — see R103-io-chart-series-verbatim-
    /// cache) only when it cannot be resolved at all.
    /// </summary>
    private static XElement? ResolveVerbatimCategoryCacheXml(
        Workbook workbook,
        SheetId hostSheetId,
        string formula,
        string? cachedXml,
        XNamespace chartNs,
        out bool isNumeric)
    {
        if (TryReadVerbatimRangeCurrentValues(workbook, hostSheetId, formula, out var values, out var formatCode, out isNumeric))
        {
            return isNumeric
                ? BuildNumCacheXml(values, formatCode, chartNs)
                : BuildStrCacheXml(values, chartNs);
        }

        var frozen = TryParseChartXml(cachedXml);
        isNumeric = frozen?.Name.LocalName == "numCache";
        return frozen;
    }

    /// <summary>
    /// R103-io-chart-series-tx-1: returns the captured &lt;c:tx&gt; formula for this series (see
    /// <see cref="ChartModel.SeriesNameOverrides"/>), independent of whether it happens to also be
    /// unparsable (that case is already covered by the captured verbatim formula's TxFormula).
    /// </summary>
    private static string? GetSeriesNameOverrideFormula(ChartSeriesMetadataLookup? metadataLookup, int seriesIndex) =>
        metadataLookup?.GetNameOverride(seriesIndex)?.Formula;

    /// <summary>
    /// R103-io-chart-series-tx-1: single choke point for resolving a series' &lt;c:tx&gt; element —
    /// preferring, in order, (1) an unparsable verbatim tx formula (named range/multi-area/external
    /// link), (2) a captured tx formula that parsed fine but
    /// points somewhere other than the strip's own header cell (Excel's "Select Data &gt; Edit
    /// Series &gt; Series name" lets the user reference ANY cell — <see cref="GetSeriesNameOverrideFormula"/>),
    /// and finally (3) the recomputed strip header-cell guess (<see cref="ToSeriesTitleXml"/>). Used
    /// by every BuildXxxChartSeries family so a fix to the precedence only needs to happen once.
    /// </summary>
    private static XElement? ResolveSeriesTitleXml(
        ChartSeriesMetadataLookup? metadataLookup,
        ChartModel chart,
        Sheet sheet,
        ChartSeriesStripLayout layout,
        uint seriesStrip,
        int seriesIndex,
        XNamespace chartNs,
        string? verbatimTxFormula,
        Workbook workbook,
        string? txCacheXml)
    {
        // Live stock strips are emitted in positional order. Imported price dimensions may
        // have nonconsecutive XML indexes, which are the keys of the name overrides.
        var volumeOffset = chart.StockSubtype is StockChartSubtype.VolumeHighLowClose or StockChartSubtype.VolumeOpenHighLowClose ? 1 : 0;
        var pricePosition = seriesIndex - volumeOffset;
        var nameIndex = chart.Type == ChartType.Stock && chart.VerbatimSeriesFormulas?.Any(entry => entry.ValFormula is not null) != true &&
            pricePosition >= 0 && pricePosition < chart.StockPriceSeriesIndexes.Count
            ? chart.StockPriceSeriesIndexes[pricePosition] : seriesIndex;
        var formula = verbatimTxFormula ?? GetSeriesNameOverrideFormula(metadataLookup, nameIndex);
        if (formula is not null)
        {
            var cachedName = chart.Type == ChartType.Stock
                ? chart.EmbeddedSeriesData?.FirstOrDefault(entry => entry.SeriesIndex == nameIndex)?.SeriesName
                : null;
            var cache = string.IsNullOrEmpty(cachedName) ? null : BuildStrCacheXml([new TextValue(cachedName)], chartNs);
            // A name whose cell was deleted (#REF!) keeps the name it showed, as Excel keeps it in the
            // legend: the cache taken before the delete, else the name the chart last showed.
            if (cache is null && !TryReadVerbatimRangeCurrentValues(workbook, sheet.Id, formula, out _, out _, out _))
            {
                cache = TryParseChartXml(txCacheXml);
                if (cache is null &&
                    chart.EmbeddedSeriesData?.FirstOrDefault(entry => entry.SeriesIndex == nameIndex)?.SeriesName is { Length: > 0 } lastName)
                {
                    cache = BuildStrCacheXml([new TextValue(lastName)], chartNs);
                }
            }
            return new XElement(chartNs + "tx",
                new XElement(chartNs + "strRef",
                    new XElement(chartNs + "f", formula), cache));
        }

        // A chart drawn from cached values (EmbeddedSeriesData) whose series has a literal name and no
        // name cell (Excel's "Series name: ={"Actual"}", as the Analysis ToolPak's Moving Average
        // chart has) keeps that name as <c:tx><c:v> rather than pointing at a placeholder cell.
        if (chart.EmbeddedSeriesData?.FirstOrDefault(entry => entry.SeriesIndex == seriesIndex)?.SeriesName is { Length: > 0 } literalName)
        {
            return new XElement(chartNs + "tx", new XElement(chartNs + "v", literalName));
        }

        return ToSeriesTitleXml(chart, sheet, layout, seriesStrip, chartNs);
    }

    /// <summary>
    /// R82-io-chart-series-5-1: returns the explicit &lt;c:order&gt; captured for this series (see
    /// <see cref="ChartModel.SeriesOrderOverrides"/>), falling back to the recomputed positional
    /// <paramref name="seriesIndex"/> — Excel's ordinary case, where order == idx.
    /// </summary>
    private static int GetSeriesOrder(ChartSeriesMetadataLookup? metadataLookup, int seriesIndex) =>
        metadataLookup?.GetOrderOverride(seriesIndex)?.Order ?? seriesIndex;

    /// <summary>
    /// R82-io-chart-series-5-2: re-emits a series' captured &lt;c:cat&gt; verbatim when it was a
    /// &lt;c:multiLvlStrRef&gt; (grouped/multi-level category axis) in the source file — see
    /// <see cref="ChartModel.MultiLevelCategoryXml"/>. Returns null when no such capture exists for
    /// this series, so the caller falls back to the ordinary computed &lt;c:cat&gt;.
    /// </summary>
    private static XElement? ToVerbatimMultiLevelCategoryXml(ChartSeriesMetadataLookup? metadataLookup, int seriesIndex) =>
        metadataLookup?.GetMultiLevelCategoryXml(seriesIndex) is { } entry
            ? TryParseChartXml(entry.RawXml)
            : null;

    /// <summary>
    /// R53-io-chart-series-order-3-2: reads a strip's current worksheet values so numRef/strRef
    /// elements can carry a real &lt;c:numCache&gt;/&lt;c:strCache&gt; (real Excel always pairs a
    /// series formula with its cached values, so the chart still displays last-known data when the
    /// referenced range/sheet is unavailable — external link broken, manual calc not yet
    /// recalculated, or a non-recalculating OOXML consumer). Only meaningful for a strip whose range
    /// is known positionally; a verbatim (named-range/multi-area/external-link) formula has no
    /// single strip to read live values from — that case instead re-emits the SOURCE file's own
    /// captured cache verbatim (see R103-io-chart-series-verbatim-cache in
    /// <see cref="ChartSeriesVerbatimFormulas"/>), falling back to no cache only when the source
    /// itself had none.
    /// </summary>
    private static ScalarValue[] GetStripPointValues(Sheet sheet, ChartSeriesStripLayout layout, uint strip)
    {
        var count = layout.LastPoint >= layout.FirstDataPoint
            ? (int)(layout.LastPoint - layout.FirstDataPoint) + 1
            : 0;
        if (count <= 0)
            return [];

        var values = new ScalarValue[count];
        for (var i = 0; i < count; i++)
        {
            var point = layout.FirstDataPoint + (uint)i;
            values[i] = layout.SeriesInRows ? sheet.GetValue(strip, point) : sheet.GetValue(point, strip);
        }

        return values;
    }

    /// <summary>
    /// R57-io-chart-series-refs-5-3: resolves the number-format code Excel would cache for a
    /// strip's numCache/formatCode — the format of the strip's first data cell — instead of the
    /// hardcoded "General" literal the caller previously always wrote regardless of the source
    /// cells' real format (e.g. Percentage/Currency).
    /// </summary>
    private static string GetStripNumberFormatCode(Workbook workbook, Sheet sheet, ChartSeriesStripLayout layout, uint strip)
    {
        if (layout.LastPoint < layout.FirstDataPoint)
            return "General";

        var cell = layout.SeriesInRows
            ? sheet.GetCell(strip, layout.FirstDataPoint)
            : sheet.GetCell(layout.FirstDataPoint, strip);
        if (cell is null)
            return "General";

        var formatCode = workbook.GetStyleNumberFormat(cell.StyleId);
        return string.IsNullOrEmpty(formatCode) ? "General" : formatCode;
    }

    private static XElement BuildNumCacheXml(IReadOnlyList<ScalarValue> values, string formatCode, XNamespace chartNs)
    {
        // Which values are cached and what text each becomes is this writer's; the element shape and the
        // number spelling (culture-invariant, round-trippable -- not the old 15-digit cut) are shared.
        var points = new List<KeyValuePair<int, string>>(values.Count);
        for (var i = 0; i < values.Count; i++)
        {
            var text = values[i] switch
            {
                NumberValue number => DrawingMlChartCache.FormatNumber(number.Value),
                DateTimeValue dateTime => DrawingMlChartCache.FormatNumber(dateTime.Value),
                BoolValue boolean => boolean.Value ? "1" : "0",
                _ => null,
            };
            if (text is not null)
                points.Add(new KeyValuePair<int, string>(i, text));
        }

        return DrawingMlChartCache.CreateNumericData(chartNs, "numCache", formatCode, values.Count, points);
    }

    private static XElement BuildStrCacheXml(IReadOnlyList<ScalarValue> values, XNamespace chartNs)
    {
        var points = new List<KeyValuePair<int, string>>(values.Count);
        for (var i = 0; i < values.Count; i++)
        {
            var text = values[i] switch
            {
                NumberValue number => DrawingMlChartCache.FormatNumber(number.Value),
                DateTimeValue dateTime => DrawingMlChartCache.FormatNumber(dateTime.Value),
                TextValue textValue => textValue.Value,
                BoolValue boolean => boolean.Value ? "TRUE" : "FALSE",
                _ => null,
            };
            if (text is not null)
                points.Add(new KeyValuePair<int, string>(i, text));
        }

        return DrawingMlChartCache.CreateStringData(chartNs, "strCache", values.Count, points);
    }

    private static XElement? ToCategoryRangeXml(
        string? categoryRange,
        bool numericCategory,
        XNamespace chartNs,
        XElement? cacheElement = null)
    {
        if (string.IsNullOrWhiteSpace(categoryRange))
            return null;

        var refElement = numericCategory
            ? new XElement(chartNs + "numRef", new XElement(chartNs + "f", categoryRange), cacheElement)
            : new XElement(chartNs + "strRef", new XElement(chartNs + "f", categoryRange), cacheElement);

        return new XElement(chartNs + "cat", refElement);
    }

    // CT_BarSer <c:shape> (after <c:val>, before extLst): a 3-D column series whose Format Data
    // Series "Column shape" differs from the chart-wide <c:shape> on <c:bar3DChart>.
    private static XElement? ToSeriesBarShapeXml(ChartModel chart, int seriesIndex, XNamespace chartNs) =>
        chart.Type is ChartType.ThreeDColumn or ChartType.ThreeDBar &&
        chart.SeriesBarShapes.TryGetValue(seriesIndex, out var shape)
            ? new XElement(chartNs + "shape", new XAttribute("val", ToXlsxBarShape(shape)))
            : null;

    private static XElement? ToSeriesSmoothXml(ChartSeriesFormatLookup? formatLookup, int seriesIndex, XNamespace chartNs) =>
        GetSeriesFormat(formatLookup, seriesIndex)?.Smooth is { } smooth
            ? new XElement(chartNs + "smooth", new XAttribute("val", smooth ? "1" : "0"))
            : null;

    private static XElement? ToSeriesInvertIfNegativeXml(
        ChartModel chart,
        ChartSeriesFormatLookup? formatLookup,
        int seriesIndex,
        XNamespace chartNs)
    {
        if (!ChartTypeSupport.SupportsInvertIfNegative(chart.Type) ||
            GetSeriesFormat(formatLookup, seriesIndex)?.InvertIfNegative is not { } invertIfNegative)
        {
            return null;
        }

        return new XElement(chartNs + "invertIfNegative", new XAttribute("val", invertIfNegative ? "1" : "0"));
    }

    private static IEnumerable<(uint Strip, int Index)> GetXySeriesStripSequence(
        ChartModel chart, ChartSeriesStripLayout layout, uint stride)
    {
        if (chart.EmbeddedSeriesData is { Count: > 0 } &&
            chart.DataRange.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u) &&
            chart.VerbatimSeriesFormulas is { Count: > 0 } formulas)
        {
            foreach (var index in formulas.Where(entry => entry.ValFormula is not null)
                         .Select(entry => entry.SeriesIndex).Distinct().OrderBy(index => index))
                yield return (layout.FirstValueStrip, index);
            yield break;
        }

        var first = layout.SeriesInRows ? chart.DataRange.Start.Row : chart.DataRange.Start.Col;
        var indexInPlot = 0;
        for (ulong strip = (ulong)first + 1; strip + stride - 1 <= layout.LastStrip; strip += stride)
            yield return ((uint)strip, indexInPlot++);
    }

    private static IEnumerable<XElement> BuildScatterChartSeries(
        ChartModel chart,
        Workbook workbook,
        Sheet sheet,
        XNamespace chartNs,
        XNamespace drawingNs,
        Func<int, bool>? includeSeries = null)
    {
        var layout = GetSeriesStripLayout(chart);
        var verbatimLookup = ChartSeriesVerbatimFormulaLookup.Create(chart);
        var formatLookup = ChartSeriesFormatLookup.Create(chart);
        var dataPointFormatLookup = ChartDataPointFormatLookup.Create(chart);
        var metadataLookup = ChartSeriesMetadataLookup.Create(chart);
        var xValueStrip = chart.SeriesInRows ? chart.DataRange.Start.Row : chart.DataRange.Start.Col;
        // The XY series of a column or area chart (ComboScatterSeriesIndexes) take their strips as
        // the chart's other series do, and its categories, if any, as their X values.
        var comboSeries = chart.Type != ChartType.Scatter;
        var hasXValues = !comboSeries || chart.FirstColIsCategories;
        if (comboSeries)
            xValueStrip = layout.CategoryStrip;
        var xValueRange = hasXValues ? FormatStripRange(layout, sheet.Name, xValueStrip) : null;
        var strips = comboSeries ? GetChartSeriesStripSequence(chart, layout) : GetXySeriesStripSequence(chart, layout, 1);

        foreach (var (strip, seriesIndex) in strips)
        {
            if (includeSeries is not null && !includeSeries(seriesIndex))
            {
                continue;
            }

            var verbatim = GetVerbatimFormulas(verbatimLookup, seriesIndex);
            var effectiveXValueRange = verbatim?.CatFormula ?? xValueRange;
            var yValueRange = verbatim?.ValFormula
                ?? FormatStripRange(layout, sheet.Name, strip);
            var xValueCache = verbatim?.CatFormula is not null
                ? ResolveVerbatimValueCacheXml(workbook, sheet.Id, verbatim.CatFormula, verbatim.CatCacheXml, chartNs)
                : hasXValues
                    ? BuildNumCacheXml(GetStripPointValues(sheet, layout, xValueStrip), GetStripNumberFormatCode(workbook, sheet, layout, xValueStrip), chartNs)
                    : null;
            var yValueCache = verbatim?.ValFormula is null
                ? BuildNumCacheXml(GetStripPointValues(sheet, layout, strip), GetStripNumberFormatCode(workbook, sheet, layout, strip), chartNs)
                : ResolveVerbatimValueCacheXml(workbook, sheet.Id, verbatim.ValFormula, verbatim.ValCacheXml, chartNs);

            var txElement = ResolveSeriesTitleXml(metadataLookup, chart, sheet, layout, strip, seriesIndex, chartNs, verbatim?.TxFormula, workbook, verbatim?.TxCacheXml);

            yield return new XElement(chartNs + "ser",
                new XElement(chartNs + "idx", new XAttribute("val", seriesIndex)),
                new XElement(chartNs + "order", new XAttribute("val", GetSeriesOrder(metadataLookup, seriesIndex))),
                txElement,
                ToScatterSeriesLineShapeProperties(chart, formatLookup, seriesIndex, chartNs, drawingNs),
                ToSeriesMarkerXml(chart, formatLookup, seriesIndex, chartNs, drawingNs),
                ToDataPointsXml(chart, dataPointFormatLookup, seriesIndex, chartNs, drawingNs),
                ToPointDataLabelsXml(chart, seriesIndex, chartNs, drawingNs),
                ToTrendlineXml(chart, seriesIndex, chartNs, drawingNs),
                ToAdditionalTrendlinesXml(chart, seriesIndex),
                ToErrorBarsXml(chart, seriesIndex, chartNs, drawingNs),
                ToAdditionalErrorBarsXml(chart, seriesIndex, chartNs, drawingNs),
                effectiveXValueRange is null
                    ? null
                    : ReferenceOrLiteralXml(chart, verbatim, seriesIndex, "xVal", effectiveXValueRange, xValueCache, chartNs),
                new XElement(chartNs + "yVal",
                    new XElement(chartNs + "numRef",
                        new XElement(chartNs + "f", yValueRange),
                        yValueCache)),
                ToSeriesSmoothXml(formatLookup, seriesIndex, chartNs),
                ToRangeDataLabelsExtXml(metadataLookup, seriesIndex, chartNs));
        }
    }

    private static XElement? ToScatterSeriesLineShapeProperties(
        ChartModel chart,
        ChartSeriesFormatLookup? formatLookup,
        int seriesIndex,
        XNamespace chartNs,
        XNamespace drawingNs)
    {
        if (ScatterSeriesRequestsLine(formatLookup, seriesIndex))
            return ToSeriesLineShapeProperties(formatLookup, seriesIndex, chartNs, drawingNs);

        return new XElement(chartNs + "spPr",
            new XElement(drawingNs + "ln",
                new XElement(drawingNs + "noFill")));
    }

    private static bool ScatterSeriesRequestsLine(ChartSeriesFormatLookup? formatLookup, int seriesIndex)
    {
        var format = GetSeriesFormat(formatLookup, seriesIndex);
        return format is { NoLine: false } &&
            (format.StrokeColor is not null ||
             format.StrokeThemeColor is not null ||
             format.StrokeThickness is not null ||
             format.DashStyle is not null ||
             format.Smooth == true);
    }

    private static HashSet<int> GetSecondaryAxisSeriesIndexes(ChartModel chart, int seriesCount)
    {
        if (!chart.ShowSecondaryAxis || !ChartTypeSupport.SupportsSecondaryAxis(chart.Type) || seriesCount < 1)
            return [];

        if (chart.SecondaryAxisSeriesIndexes.Count == 0)
            return Enumerable.Range(1, seriesCount - 1).ToHashSet();

        // Keep index 0: an explicit secondary-axis assignment is valid for ANY series, including the
        // first (R25-chart-axis-series-deep-1), so a series-0 assignment round-trips back out to XLSX
        // instead of being silently dropped on save. Mirrors GetComboLineSeriesIndexes below.
        return chart.SecondaryAxisSeriesIndexes
            .Where(index => index >= 0 && index < seriesCount)
            .Distinct()
            .ToHashSet();
    }

    private static HashSet<int> GetComboLineSeriesIndexes(ChartModel chart, int seriesCount)
    {
        if (!chart.UseComboLineForSecondarySeries || !ChartTypeSupport.SupportsComboLineOverlay(chart) || seriesCount < 2)
            return [];

        // Allow the combo line at series index 0 — Excel routinely emits the <c:lineChart> series
        // first (e.g. a shaded target-band chart). Mirrors the loader/sanitizer which keep index 0.
        return chart.ComboLineSeriesIndexes
            .Where(index => index >= 0 && index < seriesCount)
            .Distinct()
            .ToHashSet();
    }

    private static IEnumerable<XElement> BuildBubbleChartSeries(
        ChartModel chart,
        Workbook workbook,
        Sheet sheet,
        XNamespace chartNs,
        XNamespace drawingNs)
    {
        var layout = GetSeriesStripLayout(chart);
        var xValueStrip = chart.SeriesInRows ? chart.DataRange.Start.Row : chart.DataRange.Start.Col;

        var verbatimLookup = ChartSeriesVerbatimFormulaLookup.Create(chart);
        var formatLookup = ChartSeriesFormatLookup.Create(chart);
        var dataPointFormatLookup = ChartDataPointFormatLookup.Create(chart);
        var metadataLookup = ChartSeriesMetadataLookup.Create(chart);
        var xValueRange = FormatStripRange(layout, sheet.Name, xValueStrip);

        foreach (var (yValueStrip, seriesIndex) in GetXySeriesStripSequence(chart, layout, 2))
        {
            var sizeStrip = yValueStrip + 1;
            var verbatim = GetVerbatimFormulas(verbatimLookup, seriesIndex);
            var effectiveXValueRange = verbatim?.CatFormula ?? xValueRange;
            var yValueRange = verbatim?.ValFormula
                ?? FormatStripRange(layout, sheet.Name, yValueStrip);
            // R57-io-chart-series-refs-5-2: preserve an unparsable (external-link/multi-area)
            // bubbleSize formula verbatim instead of always recomputing it positionally — the
            // xVal/yVal siblings above already had this fallback, bubbleSize did not.
            var sizeRange = verbatim?.BubbleSizeFormula
                ?? FormatStripRange(layout, sheet.Name, sizeStrip);
            var xValueCache = verbatim?.CatFormula is null
                ? BuildNumCacheXml(GetStripPointValues(sheet, layout, xValueStrip), GetStripNumberFormatCode(workbook, sheet, layout, xValueStrip), chartNs)
                : ResolveVerbatimValueCacheXml(workbook, sheet.Id, verbatim.CatFormula, verbatim.CatCacheXml, chartNs);
            var yValueCache = verbatim?.ValFormula is null
                ? BuildNumCacheXml(GetStripPointValues(sheet, layout, yValueStrip), GetStripNumberFormatCode(workbook, sheet, layout, yValueStrip), chartNs)
                : ResolveVerbatimValueCacheXml(workbook, sheet.Id, verbatim.ValFormula, verbatim.ValCacheXml, chartNs);
            var sizeCache = verbatim?.BubbleSizeFormula is null
                ? BuildNumCacheXml(GetStripPointValues(sheet, layout, sizeStrip), GetStripNumberFormatCode(workbook, sheet, layout, sizeStrip), chartNs)
                : ResolveVerbatimValueCacheXml(workbook, sheet.Id, verbatim.BubbleSizeFormula, verbatim.BubbleSizeCacheXml, chartNs);

            var txElement = ResolveSeriesTitleXml(metadataLookup, chart, sheet, layout, yValueStrip, seriesIndex, chartNs, verbatim?.TxFormula, workbook, verbatim?.TxCacheXml);

            yield return new XElement(chartNs + "ser",
                new XElement(chartNs + "idx", new XAttribute("val", seriesIndex)),
                new XElement(chartNs + "order", new XAttribute("val", GetSeriesOrder(metadataLookup, seriesIndex))),
                txElement,
                ToSeriesShapeProperties(formatLookup, seriesIndex, chartNs, drawingNs),
                ToDataPointsXml(chart, dataPointFormatLookup, seriesIndex, chartNs, drawingNs),
                ToPointDataLabelsXml(chart, seriesIndex, chartNs, drawingNs),
                ToTrendlineXml(chart, seriesIndex, chartNs, drawingNs),
                ToAdditionalTrendlinesXml(chart, seriesIndex),
                ToErrorBarsXml(chart, seriesIndex, chartNs, drawingNs),
                ToAdditionalErrorBarsXml(chart, seriesIndex, chartNs, drawingNs),
                ReferenceOrLiteralXml(chart, verbatim, seriesIndex, "xVal", effectiveXValueRange, xValueCache, chartNs),
                new XElement(chartNs + "yVal",
                    new XElement(chartNs + "numRef",
                        new XElement(chartNs + "f", yValueRange),
                        yValueCache)),
                ReferenceOrLiteralXml(chart, verbatim, seriesIndex, "bubbleSize", sizeRange, sizeCache, chartNs),
                ToRangeDataLabelsExtXml(metadataLookup, seriesIndex, chartNs));
        }
    }

    /// <summary>
    /// Series of typed-in values (Excel's ="Name",,{1,2,3}): a series of a chart kept by its series
    /// formulas or column mappings whose values came from no cells, so it has cached values and no
    /// formula. Without this they were left out of the saved chart.
    /// </summary>
    private static HashSet<int> LiteralSeriesIndexes(ChartModel chart)
    {
        if (chart.EmbeddedSeriesData is not { Count: > 0 } embedded ||
            (chart.VerbatimSeriesFormulas is not { Count: > 0 } && chart.SeriesColumnMappings.Count == 0))
            return [];
        var referenced = (chart.VerbatimSeriesFormulas ?? [])
            .Where(formulas => formulas.ValFormula is not null)
            .Select(formulas => formulas.SeriesIndex)
            .Concat(chart.SeriesColumnMappings.Select(mapping => mapping.SeriesXmlIndex))
            .ToHashSet();
        return embedded
            .Where(entry => entry.Values.Count > 0 && !referenced.Contains(entry.SeriesIndex))
            .Select(entry => entry.SeriesIndex)
            .ToHashSet();
    }

    private static XElement? LiteralCategoriesXml(ChartEmbeddedSeriesData series, XNamespace chartNs)
    {
        if (series.Categories.Count == 0)
            return null;
        return new XElement(chartNs + "cat", StringLiteralXml(series.Categories, chartNs));
    }

    /// <summary>
    /// The X values or bubble sizes of a scatter or bubble series. A series kept by its own
    /// formulas (its Y values have one) that had no formula for these took them from no cells:
    /// either Excel's default (1, 2, 3... for X, equal sizes) or values typed into the series.
    /// It keeps the typed values, or writes no element so Excel uses its default, rather than
    /// pointing at the cells beside the data range, which hold other data.
    /// </summary>
    private static XElement? ReferenceOrLiteralXml(
        ChartModel chart,
        ChartSeriesVerbatimFormulas? verbatim,
        int seriesIndex,
        string containerName,
        string formula,
        XElement? cache,
        XNamespace chartNs)
    {
        var ownFormula = containerName == "xVal" ? verbatim?.CatFormula : verbatim?.BubbleSizeFormula;
        if (verbatim?.ValFormula is null || ownFormula is not null)
        {
            return new XElement(chartNs + containerName,
                new XElement(chartNs + "numRef",
                    new XElement(chartNs + "f", formula),
                    cache));
        }

        var embedded = chart.EmbeddedSeriesData?.FirstOrDefault(entry => entry.SeriesIndex == seriesIndex);
        if (containerName == "bubbleSize")
        {
            return embedded?.SizeValues is { Count: > 0 } sizes
                ? new XElement(chartNs + containerName, NumericLiteralXml(sizes, chartNs))
                : null;
        }

        if (embedded?.Categories is not { Count: > 0 } categories)
            return null;
        var numbers = categories
            .Select(text => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : (double?)null)
            .ToList();
        if (numbers.All(value => value is not null))
            return new XElement(chartNs + containerName, NumericLiteralXml(numbers, chartNs));

        return new XElement(chartNs + containerName, StringLiteralXml(categories, chartNs));
    }

    private static XElement StringLiteralXml(IReadOnlyList<string> texts, XNamespace chartNs) =>
        DrawingMlChartCache.CreateStringData(chartNs, "strLit", texts.Count,
            texts.Select((text, index) => new KeyValuePair<int, string>(index, text)));

    private static XElement NumericLiteralXml(IReadOnlyList<double?> values, XNamespace chartNs)
    {
        var points = new List<KeyValuePair<int, string>>(values.Count);
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is { } value)
                points.Add(new KeyValuePair<int, string>(i, DrawingMlChartCache.FormatNumber(value)));
        }

        return DrawingMlChartCache.CreateNumericData(chartNs, "numLit", "General", values.Count, points);
    }

    private static IEnumerable<XElement> BuildPieFamilyChartSeries(
        ChartModel chart,
        Workbook workbook,
        Sheet sheet,
        XNamespace chartNs,
        XNamespace drawingNs)
    {
        var layout = GetSeriesStripLayout(chart);
        // A pie whose value column was deleted keeps its series as #REF! over the categories left
        // (Excel saves it so); only the series' formulas describe it then.
        var formulaOnlySeries = chart.SeriesColumnMappings.Count == 0 &&
            chart.FirstColIsCategories && layout.LastStrip <= layout.CategoryStrip &&
            chart.VerbatimSeriesFormulas is { Count: > 0 } formulas
                ? formulas.Where(entry => entry.ValFormula is not null).Select(entry => entry.SeriesIndex).Distinct().Order().ToList()
                : null;
        if (chart.FirstColIsCategories && layout.LastStrip <= layout.CategoryStrip && formulaOnlySeries is not { Count: > 0 })
            yield break;

        var verbatimLookup = ChartSeriesVerbatimFormulaLookup.Create(chart);
        var formatLookup = ChartSeriesFormatLookup.Create(chart);
        var dataPointFormatLookup = ChartDataPointFormatLookup.Create(chart);
        var metadataLookup = ChartSeriesMetadataLookup.Create(chart);
        var categoryRange = chart.FirstColIsCategories
            ? FormatStripRange(layout, sheet.Name, layout.CategoryStrip)
            : null;
        var categoryIsNumeric = chart.FirstColIsCategories &&
            IsCategoryRangeNumeric(sheet, layout);
        var categoryStripValues = chart.FirstColIsCategories
            ? GetStripPointValues(sheet, layout, layout.CategoryStrip)
            : null;

        // Explicit series columns (a column inserted inside the chart's data moved its series)
        // name exactly the columns to plot; otherwise every column of the data range is a series.
        var strips = formulaOnlySeries is not null
            ? formulaOnlySeries.Select(index => (Strip: layout.FirstValueStrip, SeriesIndex: index)).ToList()
            : HasAuthoritativeSeriesColumnMappings(chart, layout)
            ? chart.SeriesColumnMappings.OrderBy(m => m.SeriesXmlIndex).Select(m => (Strip: m.ValueColumn, SeriesIndex: m.SeriesXmlIndex)).ToList()
            : Enumerable.Range(0, layout.LastStrip >= layout.FirstValueStrip ? checked((int)(layout.LastStrip - layout.FirstValueStrip + 1)) : 0)
                .Select(offset => (Strip: layout.FirstValueStrip + (uint)offset, SeriesIndex: offset)).ToList();
        foreach (var (valueStrip, seriesIndex) in strips)
        {
            var verbatim = GetVerbatimFormulas(verbatimLookup, seriesIndex);
            var valueRange = verbatim?.ValFormula
                ?? FormatStripRange(layout, sheet.Name, valueStrip);
            var effectiveCategoryRange = verbatim?.CatFormula ?? categoryRange;
            // R103-io-chart-series-verbatim-cache: see the identical comment in BuildChartSeries —
            // the ref-type choice for a verbatim category must follow the captured cache's own root
            // element name, not the live-worksheet heuristic.
            XElement? verbatimCategoryCache = null;
            var effectiveCategoryIsNumeric = categoryIsNumeric;
            if (verbatim?.CatFormula is not null)
            {
                verbatimCategoryCache = ResolveVerbatimCategoryCacheXml(workbook, sheet.Id, verbatim.CatFormula, verbatim.CatCacheXml, chartNs, out var catIsNumeric);
                effectiveCategoryIsNumeric = catIsNumeric;
            }
            var valueCache = verbatim?.ValFormula is null
                ? BuildNumCacheXml(GetStripPointValues(sheet, layout, valueStrip), GetStripNumberFormatCode(workbook, sheet, layout, valueStrip), chartNs)
                : ResolveVerbatimValueCacheXml(workbook, sheet.Id, verbatim.ValFormula, verbatim.ValCacheXml, chartNs);
            var categoryCache = verbatim?.CatFormula is not null
                ? verbatimCategoryCache
                : (categoryStripValues is not null
                    ? (effectiveCategoryIsNumeric
                        ? BuildNumCacheXml(categoryStripValues, GetStripNumberFormatCode(workbook, sheet, layout, layout.CategoryStrip), chartNs)
                        : BuildStrCacheXml(categoryStripValues, chartNs))
                    : null);

            var txElement = ResolveSeriesTitleXml(metadataLookup, chart, sheet, layout, valueStrip, seriesIndex, chartNs, verbatim?.TxFormula, workbook, verbatim?.TxCacheXml);

            yield return new XElement(chartNs + "ser",
                new XElement(chartNs + "idx", new XAttribute("val", seriesIndex)),
                new XElement(chartNs + "order", new XAttribute("val", GetSeriesOrder(metadataLookup, seriesIndex))),
                txElement,
                ToSeriesShapeProperties(formatLookup, seriesIndex, chartNs, drawingNs),
                ToDataPointsXml(chart, dataPointFormatLookup, seriesIndex, chartNs, drawingNs),
                ToPointDataLabelsXml(chart, seriesIndex, chartNs, drawingNs),
                ToVerbatimMultiLevelCategoryXml(metadataLookup, seriesIndex)
                    ?? ToCategoryRangeXml(effectiveCategoryRange, effectiveCategoryIsNumeric, chartNs, categoryCache),
                new XElement(chartNs + "val",
                    new XElement(chartNs + "numRef",
                        new XElement(chartNs + "f", valueRange),
                        valueCache)),
                ToRangeDataLabelsExtXml(metadataLookup, seriesIndex, chartNs));
        }
    }

    private static XElement? ToSeriesTitleXml(
        ChartModel chart,
        Sheet sheet,
        ChartSeriesStripLayout layout,
        uint seriesStrip,
        XNamespace chartNs)
    {
        if (!chart.FirstRowIsHeader)
            return null;

        var titleRange = FormatStripHeaderCell(layout, sheet.Name, seriesStrip);
        return new XElement(chartNs + "tx",
            new XElement(chartNs + "strRef",
                new XElement(chartNs + "f", titleRange)));
    }

    private static XElement? ToFirstSliceAngleXml(ChartModel chart, XNamespace chartNs)
    {
        var normalized = chart.FirstSliceAngle % 360;
        if (normalized < 0)
            normalized += 360;

        return normalized == 0
            ? null
            : new XElement(chartNs + "firstSliceAng",
                new XAttribute("val", Math.Clamp((int)Math.Round(normalized), 0, 360)));
    }

    /// <summary>
    /// Captures the last authored series metadata entry for each index once per builder. These
    /// lists permit duplicates, and the existing <c>LastOrDefault</c> lookups deliberately made
    /// the final entry authoritative; dictionary assignment retains that exact precedence.
    /// </summary>
    private sealed class ChartSeriesMetadataLookup
    {
        private readonly Dictionary<int, ChartSeriesNameOverride>? _nameOverrides;
        private readonly Dictionary<int, ChartSeriesOrderOverride>? _orderOverrides;
        private readonly Dictionary<int, ChartSeriesRawXmlEntry>? _multiLevelCategoryXml;
        private readonly Dictionary<int, ChartSeriesRangeDataLabels>? _rangeDataLabels;

        private ChartSeriesMetadataLookup(
            Dictionary<int, ChartSeriesNameOverride>? nameOverrides,
            Dictionary<int, ChartSeriesOrderOverride>? orderOverrides,
            Dictionary<int, ChartSeriesRawXmlEntry>? multiLevelCategoryXml,
            Dictionary<int, ChartSeriesRangeDataLabels>? rangeDataLabels)
        {
            _nameOverrides = nameOverrides;
            _orderOverrides = orderOverrides;
            _multiLevelCategoryXml = multiLevelCategoryXml;
            _rangeDataLabels = rangeDataLabels;
        }

        public static ChartSeriesMetadataLookup? Create(ChartModel chart)
        {
            if (chart.SeriesNameOverrides.Count == 0 &&
                chart.SeriesOrderOverrides.Count == 0 &&
                chart.MultiLevelCategoryXml.Count == 0 &&
                chart.SeriesRangeDataLabels?.Count is not > 0)
            {
                return null;
            }

            return new ChartSeriesMetadataLookup(
                IndexLast(chart.SeriesNameOverrides, static entry => entry.SeriesIndex),
                IndexLast(chart.SeriesOrderOverrides, static entry => entry.SeriesIndex),
                IndexLast(chart.MultiLevelCategoryXml, static entry => entry.SeriesIndex),
                IndexLast(chart.SeriesRangeDataLabels, static entry => entry.SeriesIndex));
        }

        public ChartSeriesNameOverride? GetNameOverride(int seriesIndex) => Get(_nameOverrides, seriesIndex);

        public ChartSeriesOrderOverride? GetOrderOverride(int seriesIndex) => Get(_orderOverrides, seriesIndex);

        public ChartSeriesRawXmlEntry? GetMultiLevelCategoryXml(int seriesIndex) => Get(_multiLevelCategoryXml, seriesIndex);

        public ChartSeriesRangeDataLabels? GetRangeDataLabels(int seriesIndex) => Get(_rangeDataLabels, seriesIndex);

        private static Dictionary<int, T>? IndexLast<T>(IReadOnlyList<T>? entries, Func<T, int> getSeriesIndex)
        {
            if (entries is not { Count: > 0 })
                return null;

            var bySeriesIndex = new Dictionary<int, T>(entries.Count);
            foreach (var entry in entries)
                bySeriesIndex[getSeriesIndex(entry)] = entry;
            return bySeriesIndex;
        }

        private static T? Get<T>(Dictionary<int, T>? entries, int seriesIndex) where T : class =>
            entries is not null && entries.TryGetValue(seriesIndex, out var entry) ? entry : null;
    }

    /// <summary>
    /// Indexes per-data-point formatting once for a chart writer. The previous dPt writer found
    /// matching entries with <c>LastOrDefault</c> for every emitted point after scanning both
    /// lists again to discover point indexes. Assigning while traversing keeps that last-entry
    /// precedence, including duplicate series/point entries from a manually constructed model.
    /// </summary>
    private sealed class ChartDataPointFormatLookup
    {
        private readonly Dictionary<int, Dictionary<int, ChartPointFillFormat>> _fillsBySeries;
        private readonly Dictionary<int, Dictionary<int, ChartPointMarkerFormat>> _markersBySeries;

        private ChartDataPointFormatLookup(
            Dictionary<int, Dictionary<int, ChartPointFillFormat>> fillsBySeries,
            Dictionary<int, Dictionary<int, ChartPointMarkerFormat>> markersBySeries)
        {
            _fillsBySeries = fillsBySeries;
            _markersBySeries = markersBySeries;
        }

        public static ChartDataPointFormatLookup? Create(ChartModel chart)
        {
            if (chart.PointFillColors.Count == 0 && chart.PointMarkerFormats.Count == 0)
                return null;

            var fillsBySeries = new Dictionary<int, Dictionary<int, ChartPointFillFormat>>();
            foreach (var fill in chart.PointFillColors)
                Add(fillsBySeries, fill.SeriesIndex, fill.PointIndex, fill);

            var markersBySeries = new Dictionary<int, Dictionary<int, ChartPointMarkerFormat>>();
            foreach (var marker in chart.PointMarkerFormats)
                Add(markersBySeries, marker.SeriesIndex, marker.PointIndex, marker);

            return new ChartDataPointFormatLookup(fillsBySeries, markersBySeries);
        }

        public IEnumerable<int> GetPointIndexes(int seriesIndex, IEnumerable<int> explodedPointIndexes)
        {
            var pointIndexes = new SortedSet<int>();
            if (_fillsBySeries.TryGetValue(seriesIndex, out var fills))
                pointIndexes.UnionWith(fills.Keys);
            if (_markersBySeries.TryGetValue(seriesIndex, out var markers))
                pointIndexes.UnionWith(markers.Keys);
            pointIndexes.UnionWith(explodedPointIndexes);
            return pointIndexes;
        }

        public ChartPointFillFormat? GetFillFormat(int seriesIndex, int pointIndex) =>
            _fillsBySeries.TryGetValue(seriesIndex, out var fills) && fills.TryGetValue(pointIndex, out var format)
                ? format
                : null;

        public ChartPointMarkerFormat? GetMarkerFormat(int seriesIndex, int pointIndex) =>
            _markersBySeries.TryGetValue(seriesIndex, out var markers) && markers.TryGetValue(pointIndex, out var format)
                ? format
                : null;

        private static void Add<T>(Dictionary<int, Dictionary<int, T>> formatsBySeries, int seriesIndex, int pointIndex, T format)
        {
            if (!formatsBySeries.TryGetValue(seriesIndex, out var formats))
            {
                formats = [];
                formatsBySeries.Add(seriesIndex, formats);
            }

            formats[pointIndex] = format;
        }
    }

    /// <summary>
    /// Emits one <c>&lt;c:dPt&gt;</c> element per data point that needs a per-point override —
    /// an exploded-slice distance, an explicit per-point fill color
    /// (<see cref="ChartModel.PointFillColors"/>), or a per-point marker override
    /// (<see cref="ChartModel.PointMarkerFormats"/>, R82-io-chart-series-5-3). Child element order
    /// follows CT_DPt: idx, then marker, then explosion, then spPr.
    /// </summary>
    private static IEnumerable<XElement> ToDataPointsXml(
        ChartModel chart,
        ChartDataPointFormatLookup? dataPointFormatLookup,
        int seriesIndex,
        XNamespace chartNs,
        XNamespace drawingNs)
    {
        var pointCount = ChartTypeSupport.GetDataPointCount(chart);
        var explodedPoints = chart.ExplodedSlices
            .Where(point => point.SeriesIndex == seriesIndex &&
                point.PointIndex >= 0 && point.PointIndex < pointCount &&
                point.Distance > 0)
            .ToDictionary(point => point.PointIndex, point => point.Distance);

        // Fall back to the scalar single-explosion representation (used by the pie-format UI
        // commands, which only ever set one exploded slice) when no per-point data was read.
        if (explodedPoints.Count == 0 &&
            seriesIndex == 0 &&
            chart.ExplodedSliceIndex >= 0 &&
            chart.ExplodedSliceIndex < pointCount &&
            chart.ExplodedSliceDistance > 0)
        {
            explodedPoints[chart.ExplodedSliceIndex] = chart.ExplodedSliceDistance;
        }

        var pointIndexes = dataPointFormatLookup is null
            ? explodedPoints.Keys.OrderBy(index => index)
            : dataPointFormatLookup.GetPointIndexes(seriesIndex, explodedPoints.Keys);

        foreach (var pointIndex in pointIndexes)
        {
            var marker = ToPointMarkerXml(chart, dataPointFormatLookup, seriesIndex, pointIndex, chartNs, drawingNs);
            var explosion = explodedPoints.TryGetValue(pointIndex, out var distance)
                ? new XElement(chartNs + "explosion",
                    new XAttribute("val", Math.Clamp((int)Math.Round(distance * 100), 0, 50)))
                : null;
            var spPr = ToPointShapeProperties(dataPointFormatLookup, seriesIndex, pointIndex, chartNs, drawingNs);

            yield return new XElement(chartNs + "dPt",
                new XElement(chartNs + "idx", new XAttribute("val", pointIndex)),
                marker,
                explosion,
                spPr);
        }
    }

    /// <summary>
    /// R82-io-chart-series-5-3: builds a data point's &lt;c:marker&gt; override from
    /// <see cref="ChartModel.PointMarkerFormats"/> (Format Data Point &gt; Marker Options), mirroring
    /// <see cref="ToSeriesMarkerXml"/>'s series-level shape. Returns null when this point has no
    /// captured marker override.
    /// </summary>
    private static XElement? ToPointMarkerXml(
        ChartModel chart,
        ChartDataPointFormatLookup? dataPointFormatLookup,
        int seriesIndex,
        int pointIndex,
        XNamespace chartNs,
        XNamespace drawingNs)
    {
        if (!ChartTypeSupport.SupportsSeriesMarkers(chart.Type))
            return null;

        var format = dataPointFormatLookup?.GetMarkerFormat(seriesIndex, pointIndex);
        if (format is null)
            return null;

        var shapeProperties = ToShapeProperties(
            chartNs,
            drawingNs,
            format.FillThemeColor,
            format.FillColor,
            format.BorderThemeColor,
            format.BorderColor,
            format.BorderThickness);
        if (shapeProperties is not null)
        {
            var fillColor = shapeProperties.Element(drawingNs + "solidFill")?.Elements().FirstOrDefault();
            var borderColor = shapeProperties.Element(drawingNs + "ln")?.Element(drawingNs + "solidFill")?.Elements().FirstOrDefault();
            if (fillColor is not null && format.FillAlpha is { } fillAlpha)
                XlsxDrawingColorAlpha.ApplyTo(fillColor, fillAlpha, drawingNs);
            if (borderColor is not null && format.BorderAlpha is { } borderAlpha)
                XlsxDrawingColorAlpha.ApplyTo(borderColor, borderAlpha, drawingNs);
        }
        if (format.MarkerStyle is null && format.MarkerSize is null && shapeProperties is null)
            return null;

        return new XElement(chartNs + "marker",
            format.MarkerStyle is { } markerStyle
                ? new XElement(chartNs + "symbol", new XAttribute("val", ToXlsxMarkerStyle(markerStyle)))
                : null,
            format.MarkerSize is { } markerSize
                ? new XElement(chartNs + "size", new XAttribute("val", Math.Clamp((int)Math.Round(markerSize), 1, 30)))
                : null,
            shapeProperties);
    }

    private static XElement? ToPointShapeProperties(
        ChartDataPointFormatLookup? dataPointFormatLookup,
        int seriesIndex,
        int pointIndex,
        XNamespace chartNs,
        XNamespace drawingNs)
    {
        var point = dataPointFormatLookup?.GetFillFormat(seriesIndex, pointIndex);
        if (point is null)
            return null;

        var fill = ToSolidFill(point.FillThemeColor, point.FillColor, drawingNs);
        if (fill is not null && point.FillAlpha is { } fillAlpha)
            XlsxDrawingColorAlpha.ApplyTo(fill.Elements().First(), fillAlpha, drawingNs);
        var stroke = ToSolidFill(point.StrokeThemeColor, point.StrokeColor, drawingNs);
        if (stroke is not null && point.StrokeAlpha is { } strokeAlpha)
            XlsxDrawingColorAlpha.ApplyTo(stroke.Elements().First(), strokeAlpha, drawingNs);
        var line = point.NoLine
            ? new XElement(drawingNs + "ln", new XElement(drawingNs + "noFill"))
            : stroke is not null || point.StrokeThickness is not null
                ? new XElement(drawingNs + "ln",
                    point.StrokeThickness is { } width
                        ? new XAttribute("w", (int)Math.Round(Math.Clamp(width, 0, 10) * DrawingMlCoordinateUnits.EmuPerPoint))
                        : null,
                    stroke)
                : null;
        return fill is null && line is null ? null : new XElement(chartNs + "spPr", fill, line);
    }

    private static XElement? ToSeriesLineShapeProperties(
        ChartSeriesFormatLookup? formatLookup,
        int seriesIndex,
        XNamespace chartNs,
        XNamespace drawingNs)
    {
        var format = GetSeriesFormat(formatLookup, seriesIndex);
        if (format is null)
            return null;

        var fill = format.NoLine
            ? new XElement(drawingNs + "noFill")
            : ToSolidFill(format.StrokeThemeColor, format.StrokeColor, drawingNs);
        if (!format.NoLine && fill is not null && format.StrokeAlpha is { } strokeAlpha)
            XlsxDrawingColorAlpha.ApplyTo(fill.Elements().First(), strokeAlpha, drawingNs);
        var hasLineFormatting = fill is not null ||
            format.StrokeThickness is not null ||
            format.DashStyle is not null ||
            format.StrokeAlpha is not null;

        return !hasLineFormatting
            ? null
            : new XElement(chartNs + "spPr",
                new XElement(drawingNs + "ln",
                    format.StrokeThickness is { } strokeThickness
                        ? new XAttribute("w", Math.Max(0, (int)Math.Round(Math.Clamp(strokeThickness, 0.5, 10) * DrawingMlCoordinateUnits.EmuPerPoint)))
                        : null,
                    fill,
                    format.DashStyle is { } dashStyle
                        ? ToPresetDash(dashStyle, drawingNs)
                        : null));
    }

    private static XElement? ToSeriesMarkerXml(
        ChartModel chart,
        ChartSeriesFormatLookup? formatLookup,
        int seriesIndex,
        XNamespace chartNs,
        XNamespace drawingNs,
        bool inLineGroup = false)
    {
        // A combo chart's line series sits in a lineChart group whatever the chart's own type, and
        // its marker (often symbol "none") must be written there or Excel adds default markers.
        // A radar series has markers too (radarStyle "marker"); without its symbol Excel adds them.
        if (!(inLineGroup && chart.Type != ChartType.ThreeDLine) && !ChartTypeSupport.SupportsSeriesMarkers(chart.Type) &&
            chart.Type != ChartType.Radar)
            return null;

        var format = GetSeriesFormat(formatLookup, seriesIndex);
        if (format is null)
            return null;

        var shapeProperties = ToShapeProperties(
            chartNs,
            drawingNs,
            format.FillThemeColor,
            format.FillColor,
            format.MarkerBorderThemeColor,
            format.MarkerBorderColor,
            format.MarkerBorderThickness);
        if (format.MarkerStyle is null && format.MarkerSize is null && shapeProperties is null)
            return null;

        return new XElement(chartNs + "marker",
            format.MarkerStyle is { } markerStyle
                ? new XElement(chartNs + "symbol", new XAttribute("val", ToXlsxMarkerStyle(markerStyle)))
                : null,
            format.MarkerSize is { } markerSize
                ? new XElement(chartNs + "size", new XAttribute("val", Math.Clamp((int)Math.Round(markerSize), 1, 30)))
                : null,
            shapeProperties);
    }

    private static XElement? ToSeriesShapeProperties(
        ChartSeriesFormatLookup? formatLookup,
        int seriesIndex,
        XNamespace chartNs,
        XNamespace drawingNs)
    {
        var format = GetSeriesFormat(formatLookup, seriesIndex);
        if (format is null)
            return null;

        // R91-render-chart-series-format-5-1: an authored gradient/pattern fill was captured
        // verbatim (no dedicated model representation) — re-emit it as-is instead of synthesizing
        // a fill from FillColor/FillThemeColor/NoFill, which would drop it entirely.
        XElement? fill;
        if (format.NoFill)
        {
            fill = new XElement(drawingNs + "noFill");
        }
        else if (format.RawFillXml is { Length: > 0 } rawFillXml)
        {
            fill = XElement.Parse(rawFillXml);
            if (format.FillAlpha is { } rawOpacity)
            {
                foreach (var color in fill.Descendants().Where(element =>
                             element.Name.Namespace == drawingNs && element.Name.LocalName is
                                 "srgbClr" or "schemeClr" or "sysClr" or "scrgbClr" or "hslClr" or "prstClr"))
                {
                    color.Elements().Where(child => child.Name.Namespace == drawingNs &&
                        child.Name.LocalName is "alpha" or "alphaMod" or "alphaOff").Remove();
                    XlsxDrawingColorAlpha.ApplyTo(color, rawOpacity, drawingNs);
                }
            }
        }
        else
        {
            var solidFill = ToSolidFill(format.FillThemeColor, format.FillColor, drawingNs);
            // R91-render-chart-series-format-5-4: re-apply the authored <a:alpha> transparency to
            // the solid fill's color element so it survives the round trip.
            if (solidFill is not null && format.FillAlpha is { } fillAlpha)
                XlsxDrawingColorAlpha.ApplyTo(solidFill.Elements().First(), fillAlpha, drawingNs);
            fill = solidFill;
        }

        var lineFill = format.NoLine
            ? new XElement(drawingNs + "noFill")
            : ToSolidFill(format.StrokeThemeColor, format.StrokeColor, drawingNs);
        if (!format.NoLine && lineFill is not null && format.StrokeAlpha is { } strokeAlpha)
            XlsxDrawingColorAlpha.ApplyTo(lineFill.Elements().First(), strokeAlpha, drawingNs);
        var hasLineFormatting = lineFill is not null ||
            format.StrokeThickness is not null ||
            format.DashStyle is not null ||
            format.StrokeAlpha is not null ||
            format.NoLine;

        return fill is null && !hasLineFormatting
            ? null
            : new XElement(chartNs + "spPr",
                fill,
                hasLineFormatting
                    ? new XElement(drawingNs + "ln",
                        format.StrokeThickness is { } strokeThickness
                            ? new XAttribute("w", Math.Max(0, (int)Math.Round(Math.Clamp(strokeThickness, 0.5, 10) * DrawingMlCoordinateUnits.EmuPerPoint)))
                            : null,
                        lineFill,
                        format.DashStyle is { } dashStyle
                            ? ToPresetDash(dashStyle, drawingNs)
                            : null)
                    : null);
    }

    private static ChartSeriesFormat? GetSeriesFormat(ChartSeriesFormatLookup? formatLookup, int seriesIndex) =>
        formatLookup?.Get(seriesIndex);

    private static ChartSeriesFormat Normalize(ChartSeriesFormat format) =>
        format with
        {
            DashStyle = ValidNullableEnumOrNull(format.DashStyle),
            MarkerStyle = ValidNullableEnumOrNull(format.MarkerStyle)
        };

    private static TEnum? ValidNullableEnumOrNull<TEnum>(TEnum? value)
        where TEnum : struct, Enum =>
        value is { } enumValue && Enum.IsDefined(enumValue) ? enumValue : null;

}
