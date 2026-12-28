using System.Globalization;
using Free.Shared.AppServices;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Dialogs;

public enum ChartTitleDialogField
{
    Title
}

public static class ChartTitleDialogPlanner
{
    public const ChartTitleDialogField InitialFocusField = ChartTitleDialogField.Title;

    private static readonly ResourceTextDescriptor[] Texts =
    [
        new("ChartTitle_Dialog_Title", "Chart Title"),
        new("ChartTitle_Title_Label", "Title:"),
    ];

    public static IReadOnlyList<string> RequiredResourceKeys =>
        Texts.Select(text => text.ResourceKey).ToArray();

    public static DialogSurfaceSpec<ChartTitleDialogField> Surface { get; } = BuildSurface();

    public static DialogSurfaceSpec<ChartTitleDialogField> BuildSurface(
        Func<string, string?>? getText = null) => new(
        Title: Texts[0].Resolve(getText),
        AutomationId: "ChartTitleDialog",
        AutomationName: "Chart Title",
        Fields:
        [
            new(ChartTitleDialogField.Title, Texts[1].Resolve(getText), "ChartTitleTextBox", "Chart title"),
        ]);

    public static string? NormalizeTitle(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public static ChartTitleDialogResult BuildResult(string? text) =>
        new(true, NormalizeTitle(text));
}

public sealed record ChartTitleDialogResult(bool Accepted, string? NewTitle);

public sealed record ChartAxisTitlesDialogResult(
    string? CategoryTitle,
    string? ValueTitle);

public enum ChartAxisTitlesDialogField
{
    Category,
    Value
}

public static class ChartAxisTitlesDialogPlanner
{
    public const ChartAxisTitlesDialogField InitialFocusField = ChartAxisTitlesDialogField.Category;

    private static readonly ResourceTextDescriptor[] Texts =
    [
        new("ChartAxisTitles_Dialog_Title", "Axis Titles"),
        new("ChartAxisTitles_Category_Label", "Category axis:"),
        new("ChartAxisTitles_Value_Label", "Value axis:"),
    ];

    public static IReadOnlyList<string> RequiredResourceKeys =>
        Texts.Select(text => text.ResourceKey).ToArray();

    public static DialogSurfaceSpec<ChartAxisTitlesDialogField> Surface { get; } = BuildSurface();

    public static DialogSurfaceSpec<ChartAxisTitlesDialogField> BuildSurface(
        Func<string, string?>? getText = null) => new(
        Title: Texts[0].Resolve(getText),
        AutomationId: "ChartAxisTitlesDialog",
        AutomationName: "Axis Titles",
        Fields:
        [
            new(ChartAxisTitlesDialogField.Category, Texts[1].Resolve(getText), "ChartCategoryAxisTitleTextBox", "Category axis title"),
            new(ChartAxisTitlesDialogField.Value, Texts[2].Resolve(getText), "ChartValueAxisTitleTextBox", "Value axis title"),
        ]);

    public static ChartAxisTitlesDialogResult BuildResult(string? categoryText, string? valueText) =>
        new(
            ChartTitleDialogPlanner.NormalizeTitle(categoryText),
            ChartTitleDialogPlanner.NormalizeTitle(valueText));
}

public sealed record InsertChartDialogRow(
    string Category,
    IReadOnlyList<string> SeriesValues)
{
    public IReadOnlyList<string>? BubbleSizes { get; init; }
    public int? OriginalCategoryIndex { get; init; }
}

public sealed record InsertChartDialogInitialState(
    ChartKind Kind,
    string Title,
    IReadOnlyList<string> SeriesNames,
    IReadOnlyList<InsertChartDialogRow> Rows,
    ChartGrouping Grouping = ChartGrouping.Standard);

public sealed record ChartSeriesDialogOptions(bool PlotAsLine, bool UseSecondaryAxis);

/// <summary>
/// One entry of the Insert Chart / Edit Data chart-type picker: a chart kind plus, for column, bar, line
/// and area, its grouping (clustered, stacked, 100% stacked).
/// </summary>
public sealed record InsertChartTypeChoice(
    string Id,
    ChartKind Kind,
    ChartGrouping Grouping,
    string Label);

public enum InsertChartDialogField
{
    ChartType,
    Title,
    Data
}

public sealed record InsertChartDialogText(
    string Title,
    string ChartTypeLabel,
    string TitleLabel,
    string DataLabel,
    string CategoryColumnHeader,
    string AddRowLabel,
    string RemoveRowLabel,
    string EmptyRowsValidationMessage,
    string OkButton,
    string CancelButton);

public static class InsertChartDialogPlanner
{
    public const string DefaultSeriesName = ChartDataPresetCatalog.DefaultSeriesName;
    public const string DefaultTitle = ChartDataPresetCatalog.DefaultTitle;
    public const string EmptyRowsValidationMessage = "Enter at least one data row.";
    public const string CategoryColumnHeader = "Category";
    public const string InvalidBubbleSizeMessage = "Enter a finite, non-negative bubble size no greater than 1e15.";
    public const string InvalidValueMessage = "Enter a finite number for each chart value.";
    public const string InvalidComboMessage = "A combo chart needs at least one column series and one line series.";
    public const string InvalidStockMessage = "A stock chart requires exactly three series: high, low, and close.";

    public static string BubbleSizeHeader(string seriesName, Func<string, string?>? getText = null) =>
        $"{seriesName} ({new ResourceTextDescriptor("InsertChart_BubbleSize_Header", "Bubble size").Resolve(getText)})";

    private static readonly ResourceTextDescriptor[] Texts =
    [
        new("InsertChart_Dialog_Title", "Insert Chart"),
        new("InsertChart_ChartType_Label", "Chart type:"),
        new("InsertChart_Title_Label", "Title (optional):"),
        new("InsertChart_Data_Label", "Chart data  (first column = category labels, remaining columns = series values):"),
        new("InsertChart_Category_Header", CategoryColumnHeader),
        new("InsertChart_AddRow_Label", "Add Row"),
        new("InsertChart_RemoveRow_Label", "Remove Row"),
        new("InsertChart_EmptyRows_Validation", EmptyRowsValidationMessage),
        new("Common_Ok", "OK"),
        new("Common_Cancel", "Cancel"),
    ];

    /// <summary>
    /// The chart-type picker entries: every chart kind first (in <see cref="ChartKind"/> order, keeping the
    /// labels the picker always showed), then the stacked and 100% stacked variants.
    /// </summary>
    private static readonly (ChartKind Kind, ChartGrouping Grouping, ResourceTextDescriptor Text)[] ChartTypes =
    [
        .. Enum.GetValues<ChartKind>().Select(kind =>
            (kind, ChartGrouping.Standard, new ResourceTextDescriptor("InsertChart_Type_" + kind, kind.ToString()))),
        (ChartKind.Column, ChartGrouping.Stacked, new("InsertChart_Type_ColumnStacked", "Stacked Column")),
        (ChartKind.Column, ChartGrouping.PercentStacked, new("InsertChart_Type_ColumnPercentStacked", "100% Stacked Column")),
        (ChartKind.Bar, ChartGrouping.Stacked, new("InsertChart_Type_BarStacked", "Stacked Bar")),
        (ChartKind.Bar, ChartGrouping.PercentStacked, new("InsertChart_Type_BarPercentStacked", "100% Stacked Bar")),
        (ChartKind.Line, ChartGrouping.Stacked, new("InsertChart_Type_LineStacked", "Stacked Line")),
        (ChartKind.Line, ChartGrouping.PercentStacked, new("InsertChart_Type_LinePercentStacked", "100% Stacked Line")),
        (ChartKind.Area, ChartGrouping.Stacked, new("InsertChart_Type_AreaStacked", "Stacked Area")),
        (ChartKind.Area, ChartGrouping.PercentStacked, new("InsertChart_Type_AreaPercentStacked", "100% Stacked Area")),
    ];

    public static IReadOnlyList<string> RequiredResourceKeys =>
        Texts.Select(text => text.ResourceKey)
            .Concat(ChartTypes.Select(type => type.Text.ResourceKey))
            .ToArray();

    /// <summary>The chart-type picker entries with localized labels.</summary>
    public static IReadOnlyList<InsertChartTypeChoice> BuildChartTypeChoices(Func<string, string?>? getText = null) =>
        ChartTypes
            .Select(type => new InsertChartTypeChoice(
                type.Text.ResourceKey["InsertChart_Type_".Length..],
                type.Kind,
                type.Grouping,
                type.Text.Resolve(getText)))
            .ToArray();

    /// <summary>
    /// The picker index for a chart's kind and grouping. A grouping the kind does not support selects the
    /// plain kind entry; the result is always a valid index.
    /// </summary>
    public static int FindChartTypeChoiceIndex(ChartKind kind, ChartGrouping grouping)
    {
        var exact = Array.FindIndex(ChartTypes, type => type.Kind == kind && type.Grouping == grouping);
        if (exact >= 0)
            return exact;
        return Math.Max(0, Array.FindIndex(ChartTypes, type => type.Kind == kind));
    }

    /// <summary>The picker entry at <paramref name="index"/>, falling back to the first for a stray index.</summary>
    public static InsertChartTypeChoice ChartTypeChoiceAt(int index, Func<string, string?>? getText = null)
    {
        var choices = BuildChartTypeChoices(getText);
        return choices[index >= 0 && index < choices.Count ? index : 0];
    }

    public static InsertChartDialogText ResolveText(Func<string, string?>? getText = null) =>
        new(
            Texts[0].Resolve(getText),
            Texts[1].Resolve(getText),
            Texts[2].Resolve(getText),
            Texts[3].Resolve(getText),
            Texts[4].Resolve(getText),
            Texts[5].Resolve(getText),
            Texts[6].Resolve(getText),
            Texts[7].Resolve(getText),
            Texts[8].Resolve(getText),
            Texts[9].Resolve(getText));

    public static DialogSurfaceSpec<InsertChartDialogField> Surface { get; } = BuildSurface();

    public static DialogSurfaceSpec<InsertChartDialogField> BuildSurface(
        Func<string, string?>? getText = null)
    {
        var text = ResolveText(getText);
        return new(
        Title: text.Title,
        AutomationId: "InsertChartDialog",
        AutomationName: "Insert Chart",
        Fields:
        [
            new(InsertChartDialogField.ChartType, text.ChartTypeLabel, "InsertChartTypeComboBox", "Chart type"),
            new(InsertChartDialogField.Title, text.TitleLabel, "InsertChartTitleTextBox", "Chart title"),
            new(
                InsertChartDialogField.Data,
                text.DataLabel,
                "InsertChartDataEditor",
                "Chart data"),
        ],
        ValidationAutomationId: "InsertChartValidationText");
    }

    public static IReadOnlyList<DialogActionButtonPlan> ActionButtons { get; } =
        BuildActionButtons();

    public static IReadOnlyList<DialogActionButtonPlan> BuildActionButtons(
        Func<string, string?>? getText = null)
    {
        var text = ResolveText(getText);
        return
        [
            new(text.OkButton, IsDefault: true),
            new(text.CancelButton, IsCancel: true),
        ];
    }

    public static InsertChartDialogInitialState BuildInitialState(
        Chart? seed,
        CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);

        var source = seed ?? ChartDataPresetCatalog.CreateDefaultInsertion();
        var kind = source.Kind;
        var title = source.Title ?? string.Empty;
        var seriesCount = source.Series.Count > 0 ? source.Series.Count : 1;
        var seriesNames = Enumerable.Range(0, seriesCount)
            .Select(index => source.Series.Count > index
                ? source.Series[index].Name ?? string.Empty
                : index == 0 ? DefaultSeriesName : $"Series {index + 1}")
            .ToArray();

        var rows = new List<InsertChartDialogRow>();
        var rowCount = Math.Max(
            source.Categories.Count,
            source.Series.Count > 0 ? source.Series.Max(series => series.Values.Count) : 0);
        for (var row = 0; row < rowCount; row++)
        {
            var values = seriesNames.Select((_, series) =>
                source.Series.Count > series && source.Series[series].Values.Count > row
                    ? source.Series[series].Values[row].ToString("G", culture)
                    : "0").ToArray();
            rows.Add(new InsertChartDialogRow(
                row < source.Categories.Count ? source.Categories[row] : string.Empty,
                values)
            {
                OriginalCategoryIndex = row < source.Categories.Count ? row : null,
                BubbleSizes = kind == ChartKind.Bubble
                    ? source.Series.Select(series => ChartKindNormalizer.BubbleSizeAt(series, row).ToString("G", culture)).ToArray()
                    : null
            });
        }

        if (rows.Count == 0)
        {
            var fallback = ChartDataPresetCatalog.DefaultInsertion;
            rows.Add(new InsertChartDialogRow(
                fallback.Categories[0],
                [fallback.Series[0].Values[0].ToString("G", culture)]));
        }

        return new InsertChartDialogInitialState(kind, title, seriesNames, rows, source.EffectiveGrouping);
    }

    public static bool TryBuildResult(
        ChartKind kind,
        string? titleText,
        IReadOnlyList<string> seriesNames,
        IEnumerable<InsertChartDialogRow> inputRows,
        CultureInfo culture,
        out Chart? result,
        out string? errorMessage)
        => TryBuildResult(
            kind,
            titleText,
            seriesNames,
            inputRows,
            culture,
            getText: null,
            out result,
            out errorMessage);

    public static bool TryBuildResult(
        ChartKind kind,
        string? titleText,
        IReadOnlyList<string> seriesNames,
        IEnumerable<InsertChartDialogRow> inputRows,
        CultureInfo culture,
        Func<string, string?>? getText,
        out Chart? result,
        out string? errorMessage)
        => TryBuildResult(
            kind,
            ChartGrouping.Standard,
            titleText,
            seriesNames,
            inputRows,
            culture,
            getText,
            seed: null,
            out result,
            out errorMessage);

    /// <summary>
    /// Builds the chart for a picked kind + grouping. Settings the data grid cannot express (which combo
    /// series are lines / on the secondary axis, bubble sizes, a filled radar) are carried over from
    /// <paramref name="seed"/> — the chart being edited — and the result is brought into the shape its
    /// kind needs (see <see cref="ChartKindNormalizer"/>).
    /// </summary>
    public static bool TryBuildResult(
        ChartKind kind,
        ChartGrouping grouping,
        string? titleText,
        IReadOnlyList<string> seriesNames,
        IEnumerable<InsertChartDialogRow> inputRows,
        CultureInfo culture,
        Func<string, string?>? getText,
        Chart? seed,
        out Chart? result,
        out string? errorMessage,
        IReadOnlyList<int?>? originalSeriesIndices = null,
        IReadOnlyList<ChartSeriesDialogOptions>? seriesOptions = null)
    {
        ArgumentNullException.ThrowIfNull(seriesNames);
        ArgumentNullException.ThrowIfNull(inputRows);
        ArgumentNullException.ThrowIfNull(culture);

        result = null;
        errorMessage = null;
        if (kind == ChartKind.Stock && seriesOptions is not null && seriesNames.Count != 3)
        {
            errorMessage = new ResourceTextDescriptor("InsertChart_StockSeries_Validation", InvalidStockMessage).Resolve(getText);
            return false;
        }
        var rows = inputRows
            .Where(row => !string.IsNullOrWhiteSpace(row.Category)
                || row.SeriesValues.Any(value => !string.IsNullOrWhiteSpace(value))
                || (kind == ChartKind.Bubble && row.BubbleSizes?.Any(value => !string.IsNullOrWhiteSpace(value)) == true))
            .ToList();
        if (rows.Count == 0)
        {
            errorMessage = ResolveText(getText).EmptyRowsValidationMessage;
            return false;
        }

        var chart = new Chart
        {
            Kind = kind,
            Title = ChartTitleDialogPlanner.NormalizeTitle(titleText),
        };
        foreach (var row in rows)
            chart.Categories.Add(row.Category.Trim());

        var seriesCount = Math.Max(1, seriesNames.Count);
        for (var seriesIndex = 0; seriesIndex < seriesCount; seriesIndex++)
        {
            var series = new ChartSeries
            {
                Name = seriesIndex < seriesNames.Count
                    ? ChartTitleDialogPlanner.NormalizeTitle(seriesNames[seriesIndex])
                    : null,
            };
            foreach (var row in rows)
            {
                var valueText = seriesIndex < row.SeriesValues.Count
                    ? row.SeriesValues[seriesIndex]
                    : null;
                if (string.IsNullOrWhiteSpace(valueText))
                {
                    series.Values.Add(0);
                    continue;
                }
                if (!double.TryParse(valueText, NumberStyles.Float, culture, out var value) || !double.IsFinite(value))
                {
                    errorMessage = new ResourceTextDescriptor("InsertChart_Value_Validation", InvalidValueMessage).Resolve(getText);
                    return false;
                }
                series.Values.Add(value);
            }
            chart.Series.Add(series);
        }

        chart.Grouping = grouping;
        if (seed is not null && seed.Kind == kind)
        {
            chart.RadarFilled = seed.RadarFilled;
            CopyCategoryParents(seed, chart, rows);
            for (var seriesIndex = 0; seriesIndex < chart.Series.Count; seriesIndex++)
            {
                var originalIndex = originalSeriesIndices is null ? seriesIndex
                    : seriesIndex < originalSeriesIndices.Count ? originalSeriesIndices[seriesIndex] : null;
                if (originalIndex is not { } index || index < 0 || index >= seed.Series.Count)
                    continue;
                var source = seed.Series[index];
                var target = chart.Series[seriesIndex];
                target.PlotAsLine = source.PlotAsLine;
                target.UseSecondaryAxis = source.UseSecondaryAxis;
                target.BubbleSizes.AddRange(source.BubbleSizes.Take(target.Values.Count));
            }
        }

        if (kind == ChartKind.Bubble && rows.Any(row => row.BubbleSizes is not null))
        {
            for (var seriesIndex = 0; seriesIndex < chart.Series.Count; seriesIndex++)
            {
                var series = chart.Series[seriesIndex];
                series.BubbleSizes.Clear();
                for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
                {
                    var sizes = rows[rowIndex].BubbleSizes;
                    var input = sizes is not null && seriesIndex < sizes.Count ? sizes[seriesIndex] : null;
                    if (string.IsNullOrWhiteSpace(input))
                    {
                        series.BubbleSizes.Add(ChartKindNormalizer.BubbleSizeAt(series, rowIndex));
                        continue;
                    }
                    if (!double.TryParse(input, NumberStyles.Float, culture, out var size)
                        || !double.IsFinite(size) || size < 0 || size > 1e15)
                    {
                        errorMessage = new ResourceTextDescriptor("InsertChart_BubbleSize_Validation", InvalidBubbleSizeMessage).Resolve(getText);
                        return false;
                    }
                    series.BubbleSizes.Add(size);
                }
            }
        }

        if (kind == ChartKind.Combo && seriesOptions is not null)
        {
            if (!seriesOptions.Any(option => option.PlotAsLine) || !seriesOptions.Any(option => !option.PlotAsLine))
            {
                errorMessage = new ResourceTextDescriptor("InsertChart_ComboSeries_Validation", InvalidComboMessage).Resolve(getText);
                return false;
            }
            for (var index = 0; index < Math.Min(chart.Series.Count, seriesOptions.Count); index++)
            {
                chart.Series[index].PlotAsLine = seriesOptions[index].PlotAsLine;
                chart.Series[index].UseSecondaryAxis = seriesOptions[index].PlotAsLine && seriesOptions[index].UseSecondaryAxis;
            }
        }

        ChartKindNormalizer.Normalize(chart);
        result = chart;
        return true;
    }

    private static void CopyCategoryParents(Chart seed, Chart chart, IReadOnlyList<InsertChartDialogRow> rows)
    {
        if (seed.CategoryParentLevels.Count == 0)
            return;
        if (!rows.Any(row => row.OriginalCategoryIndex.HasValue))
        {
            if (chart.Categories.SequenceEqual(seed.Categories))
                foreach (var level in seed.CategoryParentLevels)
                    chart.CategoryParentLevels.Add([.. level]);
            return;
        }

        // Resolve sparse boundaries before mapping rows, so deleting a boundary does not lose its group.
        var starts = seed.CategoryParentLevels.Select(level =>
        {
            var active = -1;
            var indices = new int[seed.Categories.Count];
            for (var index = 0; index < indices.Length; index++)
            {
                if (index < level.Count && level[index] is not null)
                    active = index;
                indices[index] = active;
            }
            return indices;
        }).ToArray();
        var previous = Enumerable.Repeat(-1, starts.Length).ToArray();
        var current = Enumerable.Repeat(-1, starts.Length).ToArray();
        foreach (var _ in starts)
            chart.CategoryParentLevels.Add([]);
        foreach (var row in rows)
        {
            if (row.OriginalCategoryIndex is { } index && index >= 0 && index < seed.Categories.Count)
                for (var level = 0; level < starts.Length; level++)
                    current[level] = starts[level][index];
            var ancestorChanged = false;
            for (var level = starts.Length - 1; level >= 0; level--)
            {
                var changed = current[level] != previous[level] || ancestorChanged;
                var start = current[level];
                chart.CategoryParentLevels[level].Add(changed && start >= 0 ? seed.CategoryParentLevels[level][start] : null);
                ancestorChanged |= changed;
            }
            current.CopyTo(previous, 0);
        }
    }
}

public sealed record SmartArtDialogInitialState(
    SmartArtKind Kind,
    IReadOnlyList<string> NodeTexts);

public sealed record SmartArtDialogText(
    string InsertTitle,
    string EditTitle,
    string LayoutLabel,
    string NodeTextLabel,
    string EditNodeTextLabel,
    string AddShapeLabel,
    string RemoveShapeLabel,
    string NewItemLabel,
    string EmptyNodesValidationMessage);

public readonly record struct SmartArtDialogVisualMetrics(
    double DialogWidth,
    double MinimumDialogHeight,
    double OuterMargin,
    double LabelBottomMargin,
    double LayoutControlBottomMargin,
    double NodeListHeight,
    double NodeListBottomMargin,
    double EditorBottomMargin,
    double InlineActionSpacing,
    double InlineActionBottomMargin,
    double FooterTopMargin,
    double FooterButtonWidth,
    double InlineButtonHorizontalPadding,
    double ButtonVerticalPadding);

public static class SmartArtDialogPlanner
{
    public const string EmptyNodesValidationMessage = "Enter at least one node text.";
    public const string NodeTextLabel = "Diagram text (one item per node - use Add/Remove to manage):";
    public static readonly IReadOnlyList<string> DefaultNodeTexts = ["First", "Second", "Third"];
    public static SmartArtDialogVisualMetrics VisualMetrics { get; } = new(
        DialogWidth: 440,
        MinimumDialogHeight: 360,
        OuterMargin: 14,
        LabelBottomMargin: 4,
        LayoutControlBottomMargin: 10,
        NodeListHeight: 130,
        NodeListBottomMargin: 6,
        EditorBottomMargin: 6,
        InlineActionSpacing: 6,
        InlineActionBottomMargin: 10,
        FooterTopMargin: 4,
        FooterButtonWidth: 72,
        InlineButtonHorizontalPadding: 8,
        ButtonVerticalPadding: 3);

    private static readonly ResourceTextDescriptor[] Texts =
    [
        new("SmartArt_Dialog_Insert_Title", "Insert SmartArt"),
        new("SmartArt_Dialog_Edit_Title", "Edit SmartArt Text"),
        new("SmartArt_Dialog_Layout_Label", "Layout:"),
        new("SmartArt_Dialog_NodeText_Label", NodeTextLabel),
        new("SmartArt_Dialog_EditNodeText_Label", "One shape per line:"),
        new("SmartArt_Dialog_AddShape_Label", "Add Shape"),
        new("SmartArt_Dialog_RemoveShape_Label", "Remove Shape"),
        new("SmartArt_Dialog_NewItem_Label", "New Item"),
        new("SmartArt_Dialog_EmptyNodes_Validation", EmptyNodesValidationMessage),
    ];

    public static IReadOnlyList<string> RequiredResourceKeys =>
        Texts.Select(text => text.ResourceKey).ToArray();

    public static SmartArtDialogText ResolveText(Func<string, string?>? getText = null) =>
        new(
            Texts[0].Resolve(getText),
            Texts[1].Resolve(getText),
            Texts[2].Resolve(getText),
            Texts[3].Resolve(getText),
            Texts[4].Resolve(getText),
            Texts[5].Resolve(getText),
            Texts[6].Resolve(getText),
            Texts[7].Resolve(getText),
            Texts[8].Resolve(getText));

    public static SmartArtDialogInitialState BuildInitialState(SmartArt? seed) =>
        new(seed?.Kind ?? SmartArtKind.Process, FlattenNodeTexts(seed).ToArray());

    public static bool TryBuildResult(
        SmartArtKind kind,
        IEnumerable<string> nodeTexts,
        out SmartArt? result,
        out string? errorMessage,
        Func<string, string?>? getText = null)
    {
        ArgumentNullException.ThrowIfNull(nodeTexts);

        var texts = nodeTexts
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .Select(text => text.Trim())
            .ToArray();
        if (texts.Length == 0)
        {
            result = null;
            errorMessage = ResolveText(getText).EmptyNodesValidationMessage;
            return false;
        }

        result = SmartArt.Create(kind, texts);
        errorMessage = null;
        return true;
    }

    private static IEnumerable<string> FlattenNodeTexts(SmartArt? seed)
    {
        if (seed is null)
            return DefaultNodeTexts;

        var texts = new List<string>();
        foreach (var node in seed.Nodes)
        {
            texts.Add(node.Text);
            texts.AddRange(node.Children.Select(child => child.Text));
        }
        return texts.Count == 0 ? DefaultNodeTexts : texts;
    }
}
