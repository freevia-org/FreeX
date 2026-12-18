using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

internal static class ChartFormulaFieldTransformer
{
    internal static void Transform(ChartModel chart, Func<string?, string?> transform)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(transform);

        // The formula-rewrite callbacks use null to mean "unchanged". Keeping that contract here
        // is essential: a workbook-wide move visits charts whose formulas may not reference the
        // moved sheet at all, and must not clear those unrelated formulas.
        string? Rewrite(string? formula) => transform(formula) ?? formula;
        string RewriteRequired(string formula) => transform(formula) ?? formula;

        chart.StockVolumeNameFormula = Rewrite(chart.StockVolumeNameFormula);
        chart.StockDataReferences = chart.StockDataReferences.Select(entry => entry with
        {
            ValuesFormula = RewriteRequired(entry.ValuesFormula),
            NameFormula = Rewrite(entry.NameFormula),
            CategoryFormula = Rewrite(entry.CategoryFormula)
        }).ToList();

        if (chart.VerbatimSeriesFormulas is { Count: > 0 } seriesFormulas)
        {
            for (var i = 0; i < seriesFormulas.Count; i++)
            {
                var entry = seriesFormulas[i];
                var value = Rewrite(entry.ValFormula);
                var category = Rewrite(entry.CatFormula);
                var title = Rewrite(entry.TxFormula);
                var bubbleSize = Rewrite(entry.BubbleSizeFormula);
                if (!Same(value, entry.ValFormula) ||
                    !Same(category, entry.CatFormula) ||
                    !Same(title, entry.TxFormula) ||
                    !Same(bubbleSize, entry.BubbleSizeFormula))
                {
                    seriesFormulas[i] = entry with
                    {
                        ValFormula = value,
                        CatFormula = category,
                        TxFormula = title,
                        BubbleSizeFormula = bubbleSize,
                    };
                }
            }
        }

        if (chart.SeriesNameOverrides is { Count: > 0 } nameOverrides)
        {
            for (var i = 0; i < nameOverrides.Count; i++)
            {
                var entry = nameOverrides[i];
                var formula = RewriteRequired(entry.Formula);
                if (!Same(formula, entry.Formula))
                    nameOverrides[i] = entry with { Formula = formula };
            }
        }

        if (chart.SeriesRangeDataLabels is { Count: > 0 } dataLabels)
        {
            for (var i = 0; i < dataLabels.Count; i++)
            {
                var entry = dataLabels[i];
                var formula = Rewrite(entry.Formula);
                if (!Same(formula, entry.Formula))
                    dataLabels[i] = entry with { Formula = formula };
            }
        }

        if (chart.SeriesErrorBars is { Count: > 0 } seriesErrorBars)
        {
            for (var i = 0; i < seriesErrorBars.Count; i++)
            {
                var entry = seriesErrorBars[i];
                var perSeriesPlus = Rewrite(entry.PlusRangeFormula);
                var perSeriesMinus = Rewrite(entry.MinusRangeFormula);
                if (!Same(perSeriesPlus, entry.PlusRangeFormula) || !Same(perSeriesMinus, entry.MinusRangeFormula))
                    seriesErrorBars[i] = entry with
                    {
                        PlusRangeFormula = perSeriesPlus,
                        MinusRangeFormula = perSeriesMinus
                    };
            }
        }

        TransformRawFormulaXml(chart.MultiLevelCategoryXml, Rewrite);
        TransformRawFormulaXml(chart.AdditionalSeriesErrorBarsXml, Rewrite);

        var plus = Rewrite(chart.ErrorBarPlusRangeFormula);
        var minus = Rewrite(chart.ErrorBarMinusRangeFormula);
        if (!Same(plus, chart.ErrorBarPlusRangeFormula))
            chart.ErrorBarPlusRangeFormula = plus;
        if (!Same(minus, chart.ErrorBarMinusRangeFormula))
            chart.ErrorBarMinusRangeFormula = minus;
    }

    internal static void TransformRawFormulaXml(
        List<ChartSeriesRawXmlEntry> entries,
        Func<string?, string?> transform)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(transform);

        XNamespace chartNamespace = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        for (var entryIndex = 0; entryIndex < entries.Count; entryIndex++)
        {
            var entry = entries[entryIndex];
            XElement element;
            try
            {
                element = XElement.Parse(entry.RawXml);
            }
            catch
            {
                // This is verbatim passthrough data. Do not lose malformed or unsupported XML.
                continue;
            }

            var changed = false;
            foreach (var formulaElement in element.Descendants(chartNamespace + "f"))
            {
                var original = formulaElement.Value;
                var rewritten = transform(original);
                if (rewritten is null || string.Equals(rewritten, original, StringComparison.Ordinal))
                    continue;

                formulaElement.Value = rewritten;
                changed = true;
            }

            if (changed)
                entries[entryIndex] = entry with { RawXml = element.ToString(SaveOptions.DisableFormatting) };
        }
    }

    private static bool Same(string? left, string? right) =>
        string.Equals(left, right, StringComparison.Ordinal);
}
