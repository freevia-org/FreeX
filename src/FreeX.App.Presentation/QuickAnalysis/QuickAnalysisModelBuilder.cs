using FreeX.Core.Model;

namespace FreeX.App.Presentation.QuickAnalysis;

/// <summary>
/// Pure decision model for Quick Analysis: given a portable description of the selected range, decides
/// which suggestion groups apply and what concrete action each suggestion maps to. It mirrors the
/// desktop hosts' rule for which suggestions appear, then refines it with the content of the selection
/// (numeric vs text vs date columns, header detection, a total-able numeric area). It produces no
/// geometry and performs no rendering — preview layout lives separately.
/// </summary>
public static class QuickAnalysisModelBuilder
{
    /// <summary>
    /// Builds the suggestion model for a selection. Returns <see cref="QuickAnalysisModel.Empty"/> for
    /// degenerate selections (a single cell or an empty range), matching the desktop hosts, which offer
    /// nothing for a single cell.
    /// </summary>
    public static QuickAnalysisModel Build(QuickAnalysisSelectionDescription selection)
    {
        ArgumentNullException.ThrowIfNull(selection);

        if (selection.IsEmpty)
            return QuickAnalysisModel.Empty;

        var groups = new List<QuickAnalysisSuggestionGroup>(5);

        AddGroup(groups, QuickAnalysisGroup.Formatting, BuildFormatting(selection));
        AddGroup(groups, QuickAnalysisGroup.Charts, BuildCharts(selection));
        AddGroup(groups, QuickAnalysisGroup.Totals, BuildTotals(selection));
        AddGroup(groups, QuickAnalysisGroup.Tables, BuildTables(selection));
        AddGroup(groups, QuickAnalysisGroup.Sparklines, BuildSparklines(selection));

        return groups.Count == 0 ? QuickAnalysisModel.Empty : new QuickAnalysisModel(groups);
    }

    /// <summary>
    /// Builds the renderer-facing menu model, including command-only entries that do not represent a
    /// data recommendation. Additional formatting rules and the full chart picker belong beside
    /// the data-driven suggestions when the selection supports them.
    /// </summary>
    public static QuickAnalysisDisplayModel BuildDisplayModel(QuickAnalysisSelectionDescription selection)
    {
        ArgumentNullException.ThrowIfNull(selection);

        var suggestedModel = Build(selection).ToDisplayModel();
        var items = new List<QuickAnalysisDisplayItem>();
        foreach (var group in suggestedModel.Groups)
        {
            items.AddRange(group.Items);
            if (group.Group == QuickAnalysisGroup.Formatting && selection.HasNumericColumn)
            {
                var existing = group.Items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
                foreach (var id in new[]
                         {
                             "format.lessthan", "format.between", "format.equalto", "format.top10percent",
                             "format.bottom10", "format.bottom10percent", "format.aboveaverage", "format.belowaverage",
                             "format.duplicatevalues"
                         })
                {
                    if ((id != "format.duplicatevalues" || selection.HasDataRows) && existing.Add(id))
                        items.Add(QuickAnalysisCatalog.BuildDisplayItem(id));
                }
            }
            if (group.Group == QuickAnalysisGroup.Formatting)
                items.Add(QuickAnalysisCatalog.BuildDisplayItem("format.clear"));
            if (group.Group == QuickAnalysisGroup.Charts)
                items.Add(QuickAnalysisCatalog.BuildDisplayItem("chart.more"));
        }

        // Clearing rules also applies to selections with no data-driven formatting suggestions.
        if (!selection.IsEmpty && !suggestedModel.Groups.Any(group => group.Group == QuickAnalysisGroup.Formatting))
            items.Insert(0, QuickAnalysisCatalog.BuildDisplayItem("format.clear"));

        return QuickAnalysisDisplayModel.FromItems(items);
    }

    private static void AddGroup(
        List<QuickAnalysisSuggestionGroup> groups,
        QuickAnalysisGroup group,
        IReadOnlyList<QuickAnalysisSuggestion> suggestions)
    {
        if (suggestions.Count > 0)
            groups.Add(new QuickAnalysisSuggestionGroup(group, suggestions));
    }

    /// <summary>
    /// Offer numeric rules for numeric data and contextual rules for text and dates.
    /// </summary>
    private static IReadOnlyList<QuickAnalysisSuggestion> BuildFormatting(QuickAnalysisSelectionDescription selection)
    {
        var commands = new List<QuickAnalysisCommand>();
        if (selection.HasNumericColumn)
            commands.AddRange([QuickAnalysisCommand.DataBar, QuickAnalysisCommand.ColorScale,
                QuickAnalysisCommand.IconSet, QuickAnalysisCommand.GreaterThan, QuickAnalysisCommand.Top10]);
        if (selection.HasTextColumn)
            commands.Add(QuickAnalysisCommand.TextContains);
        if (selection.HasDateColumn)
            commands.Add(QuickAnalysisCommand.DateOccurring);
        if (selection.HasDataRows && (selection.HasTextColumn || selection.HasDateColumn))
            commands.Add(QuickAnalysisCommand.DuplicateValues);
        return QuickAnalysisCatalog.BuildSuggestions(commands.ToArray());
    }

    /// <summary>
    /// Charts are recommended for the data shape: numeric data yields clustered column, line and bar; a
    /// single numeric series also offers pie. Charts need at least one numeric column and a data row.
    /// </summary>
    private static IReadOnlyList<QuickAnalysisSuggestion> BuildCharts(QuickAnalysisSelectionDescription selection)
    {
        if (!selection.HasNumericColumn || !selection.HasDataRows)
            return [];

        var suggestions = QuickAnalysisCatalog.BuildSuggestions(
            QuickAnalysisCommand.ColumnChart,
            QuickAnalysisCommand.LineChart,
            QuickAnalysisCommand.BarChart).ToList();

        // A pie chart can only depict a single series, so offer it only for one numeric column.
        if (selection.NumericColumnCount == 1)
        {
            suggestions.Add(QuickAnalysisCatalog.BuildSuggestion("chart.pie"));
        }

        return suggestions;
    }

    /// <summary>
    /// Totals apply when there are numeric columns and at least one data row to aggregate. Column totals
    /// (a total row beneath the data) cover sum/average/count/running/percent; row totals (a total column
    /// beside the data) are offered for sum and average when more than one numeric column exists.
    /// </summary>
    private static IReadOnlyList<QuickAnalysisSuggestion> BuildTotals(QuickAnalysisSelectionDescription selection)
    {
        if (!selection.HasNumericColumn || !selection.HasDataRows)
            return [];

        var suggestions = selection.CanWriteAdjacentColumn
            ? QuickAnalysisCatalog.BuildSuggestions(
                QuickAnalysisCommand.Sum,
                QuickAnalysisCommand.Average,
                QuickAnalysisCommand.Count,
                QuickAnalysisCommand.PercentTotal,
                QuickAnalysisCommand.RunningTotal).ToList()
            : new List<QuickAnalysisSuggestion>();

        if (selection.NumericColumnCount > 1 && selection.Range.End.Row < CellAddress.MaxRow)
        {
            suggestions.Add(QuickAnalysisCatalog.BuildSuggestion("total.sum.row"));
            suggestions.Add(QuickAnalysisCatalog.BuildSuggestion("total.average.row"));
        }

        return suggestions;
    }

    /// <summary>
    /// Tables apply when the selection looks tabular: a header row, or a grid of at least two columns.
    /// Convert-to-table is always offered for tabular data; PivotTable needs a header row to name fields.
    /// </summary>
    private static IReadOnlyList<QuickAnalysisSuggestion> BuildTables(QuickAnalysisSelectionDescription selection)
    {
        var looksTabular = selection.HasHeaderRow || selection.ColCount >= 2;
        if (!looksTabular)
            return [];

        var suggestions = selection.OverlapsStructuredTable
            ? new List<QuickAnalysisSuggestion>()
            : QuickAnalysisCatalog.BuildSuggestions(QuickAnalysisCommand.FormatAsTable).ToList();

        if (selection.HasHeaderRow)
        {
            suggestions.Add(QuickAnalysisCatalog.BuildSuggestion("table.pivottable"));
        }

        return suggestions;
    }

    /// <summary>
    /// Sparklines depict a numeric series per row, so they apply when there are numeric columns and at
    /// least two data points per row (more than one column) to draw a trend across.
    /// </summary>
    private static IReadOnlyList<QuickAnalysisSuggestion> BuildSparklines(QuickAnalysisSelectionDescription selection)
    {
        if (!selection.HasNumericColumn ||
            !selection.HasDataRows ||
            selection.NumericColumnCount < 2 ||
            !selection.CanWriteAdjacentColumn)
            return [];

        return QuickAnalysisCatalog.BuildSuggestions(
            QuickAnalysisCommand.LineSparkline,
            QuickAnalysisCommand.ColumnSparkline,
            QuickAnalysisCommand.WinLossSparkline);
    }
}
