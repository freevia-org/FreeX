using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts.Editing;

/// <summary>
/// A selectable chart type for the "Change Chart Type" picker: the <see cref="ChartType"/> and the
/// English label a shell shows for it.
/// </summary>
/// <para>
/// Excel's Line-family subtypes share <see cref="ChartType.Line"/> and differ in
/// <paramref name="LineGrouping"/> (Line / Stacked Line / 100% Stacked Line) and
/// <paramref name="LineMarkers"/> ("with Markers" or not); <paramref name="LineMarkers"/> is null for
/// every non-line choice, meaning "leave the series markers alone".
/// </para>
public sealed record ChartTypeChoice(
    ChartType Type,
    string DisplayName,
    ChartLineGrouping LineGrouping = ChartLineGrouping.Standard,
    bool? LineMarkers = null,
    StockChartSubtype? StockSubtype = null)
{
    /// <summary>True when this choice is the subtype a chart already has (type, grouping and markers).</summary>
    public bool Matches(ChartModel chart) => ChartTypeChangePlanner.MatchesSubtype(chart, Type, LineGrouping, LineMarkers, StockSubtype);
}

/// <summary>
/// A "Change Chart Type" category for the left-hand category list (Column, Line, Pie, …): the
/// localization key for the category name (so each shell resolves it through its own UiText) and the
/// authorable subtype choices that belong to it, in catalog order. Mirrors the host
/// <c>ChartTypePickerCategory</c> grouping so each shell's category-list + subtype-gallery dialog
/// matches the "Change Chart Type" layout.
/// </summary>
public sealed record ChartTypeCategory(string NameKey, IReadOnlyList<ChartTypeChoice> Choices);

/// <summary>
/// The outcome of validating a requested "Change Chart Type": either an applicable
/// <see cref="ChartType"/> (when the type differs from the chart's current type and the renderer
/// supports authoring it) or an English reason the change was rejected / is a no-op.
/// </summary>
public readonly record struct ChartTypeChangePlan(
    ChartType? AppliedType,
    string? Message,
    ChartLineGrouping? AppliedLineGrouping = null,
    bool? AppliedLineMarkers = null)
{
    /// <summary>True when a real type change should be dispatched to <see cref="ChangeChartTypeCommand"/>.</summary>
    public bool HasChange => AppliedType is not null;
}

/// <summary>
/// Portable (no UI) planner for the "Change Chart Type" editing dialog. Single-sources the list of
/// authorable chart types (the families the renderer can paint — <see cref="ChartTypeSupport.IsAuthorable"/>)
/// and their English labels, and validates a requested type change before the shell dispatches the Core
/// <see cref="ChangeChartTypeCommand"/>. Reused across every shell so the supported set and the
/// validation rules live in one place. Core still re-validates inside the command (data-range fit, pivot
/// guard); this planner just keeps the picker honest and avoids a pointless command for an unchanged type.
/// </summary>
public static class ChartTypeChangePlanner
{
    /// <summary>Shared Change Chart Type dialog width used by desktop shells and visual evidence checks.</summary>
    public const double DialogWidth = 640;

    /// <summary>Shared Change Chart Type dialog height used by desktop shells and visual evidence checks.</summary>
    public const double DialogHeight = 390;

    /// <summary>Shared picker geometry used by the WPF and Avalonia "All Charts" shells.</summary>
    public const double PickerPanelHeight = 290;

    public const double PickerCategoryWidth = 150;
    public const double PickerCategoryColumnWidth = 162;
    public const double PickerSubtypeWidth = 180;
    public const double PickerSubtypeColumnWidth = 192;
    public const double PickerPreviewWidth = 180;
    public const double PickerColumnGap = 12;
    public const double PickerListHeight = 230;
    public const double PickerButtonWidth = 76;

    // English display labels and shell-localization keys for every renderer-authorable family, in a stable gallery-style order.
    // The first entry for a type is its plain subtype (what DisplayName(type) / DisplayNameKey(type) return).
    private static readonly (ChartType Type, string DisplayName, string DisplayNameKey)[] Catalog =
    [
        (ChartType.Column, "Clustered Column", "ChartType_ClusteredColumn"),
        (ChartType.StackedColumn, "Stacked Column", "ChartType_StackedColumn"),
        (ChartType.PercentStackedColumn, "100% Stacked Column", "ChartType_PercentStackedColumn"),
        (ChartType.ThreeDColumn, "3-D Column", "ChartType_ThreeDColumn"),
        (ChartType.Line, "Line", "ChartType_Line"),
        (ChartType.ThreeDLine, "3-D Line", "ChartType_ThreeDLine"),
        (ChartType.Pie, "Pie", "ChartType_Pie"),
        (ChartType.ThreeDPie, "3-D Pie", "ChartType_ThreeDPie"),
        (ChartType.Doughnut, "Doughnut", "ChartType_Doughnut"),
        (ChartType.PieOfPie, "Pie of Pie", "ChartType_PieOfPie"),
        (ChartType.BarOfPie, "Bar of Pie", "ChartType_BarOfPie"),
        (ChartType.Bar, "Clustered Bar", "ChartType_ClusteredBar"),
        (ChartType.StackedBar, "Stacked Bar", "ChartType_StackedBar"),
        (ChartType.PercentStackedBar, "100% Stacked Bar", "ChartType_PercentStackedBar"),
        (ChartType.ThreeDBar, "3-D Bar", "ChartType_ThreeDBar"),
        (ChartType.Scatter, "Scatter", "ChartType_Scatter"),
        (ChartType.Bubble, "Bubble", "ChartType_Bubble"),
        (ChartType.Area, "Area", "ChartType_Area"),
        (ChartType.ThreeDArea, "3-D Area", "ChartType_ThreeDArea"),
        (ChartType.Radar, "Radar", "ChartType_Radar"),
        (ChartType.Stock, "Stock", "ChartType_Stock"),
        (ChartType.Surface, "Surface", "ChartType_Surface"),
        (ChartType.ThreeDSurface, "3-D Surface", "ChartType_ThreeDSurface"),
        (ChartType.Treemap, "Treemap", "MainWindow_Content_Treemap"),
        (ChartType.Sunburst, "Sunburst", "MainWindow_Content_Sunburst"),
        (ChartType.Histogram, "Histogram", "MainWindow_Content_Histogram"),
        (ChartType.Pareto, "Pareto", "MainWindow_Content_Pareto"),
        (ChartType.BoxAndWhisker, "Box & Whisker", "MainWindow_TooltipTitle_BoxAndWhiskerChart"),
        (ChartType.Waterfall, "Waterfall", "MainWindow_Content_Waterfall"),
        (ChartType.Funnel, "Funnel", "MainWindow_Content_Funnel"),
    ];

    // Excel's Line gallery, in its order: Line, Stacked Line, 100% Stacked Line, then the same three
    // "with Markers", then 3-D Line. All but 3-D Line are ChartType.Line with a grouping / markers.
    private static readonly (ChartLineGrouping Grouping, bool Markers, string DisplayName, string DisplayNameKey)[] LineSubtypeCatalog =
    [
        (ChartLineGrouping.Standard, false, "Line", "ChartType_Line"),
        (ChartLineGrouping.Stacked, false, "Stacked Line", "ChartType_StackedLine"),
        (ChartLineGrouping.PercentStacked, false, "100% Stacked Line", "ChartType_PercentStackedLine"),
        (ChartLineGrouping.Standard, true, "Line with Markers", "ChartType_LineWithMarkers"),
        (ChartLineGrouping.Stacked, true, "Stacked Line with Markers", "ChartType_StackedLineWithMarkers"),
        (ChartLineGrouping.PercentStacked, true, "100% Stacked Line with Markers", "ChartType_PercentStackedLineWithMarkers"),
    ];

    private static readonly ChartType[] RecommendedTypes =
    [
        ChartType.Column,
        ChartType.Line,
        ChartType.Bar,
        ChartType.Pie,
        ChartType.Scatter,
    ];

    /// <summary>
    /// The authorable chart types the picker should offer, in catalog order. Filters out families the
    /// renderer recognizes for XLSX preservation but cannot author/convert to
    /// (<see cref="ChartTypeSupport.IsAuthorable"/>).
    /// </summary>
    public static IReadOnlyList<ChartTypeChoice> GetSupportedChoices()
    {
        var choices = new List<ChartTypeChoice>(Catalog.Length);
        foreach (var (type, displayName, _) in Catalog)
        {
            if (ChartTypeSupport.IsAuthorable(type))
                choices.Add(new ChartTypeChoice(type, displayName));
        }

        return choices;
    }

    /// <summary>The recommended chart types the insert picker should surface first, in Excel-like order.</summary>
    public static IReadOnlyList<ChartType> GetRecommendedTypes() =>
        RecommendedTypes
            .Where(ChartTypeSupport.IsAuthorable)
            .ToList();

    // The WPF "All Charts" category grouping (ChartTypePickerPlanner.GetCategories), keyed by the same
    // ChartTypeCategory_* / MainWindow_Content_* localization keys the Windows dialog uses so the
    // category-list headers read identically across shells. Each category lists the chart types that
    // belong to it; only the authorable ones survive into the returned choices.
    private static readonly (string NameKey, ChartType[] Types)[] CategoryCatalog =
    [
        ("ChartTypeCategory_Column", [ChartType.Column, ChartType.StackedColumn, ChartType.PercentStackedColumn, ChartType.ThreeDColumn]),
        ("ChartTypeCategory_Line", [ChartType.Line, ChartType.ThreeDLine]),
        ("ChartTypeCategory_Pie", [ChartType.Pie, ChartType.ThreeDPie, ChartType.PieOfPie, ChartType.BarOfPie, ChartType.Doughnut]),
        ("ChartTypeCategory_Bar", [ChartType.Bar, ChartType.StackedBar, ChartType.PercentStackedBar, ChartType.ThreeDBar]),
        ("ChartTypeCategory_Area", [ChartType.Area, ChartType.ThreeDArea]),
        ("ChartTypeCategory_Scatter", [ChartType.Scatter, ChartType.Bubble]),
        ("ChartTypeCategory_Stock", [ChartType.Stock]),
        ("ChartTypeCategory_Radar", [ChartType.Radar]),
        ("ChartTypeCategory_Surface", [ChartType.Surface, ChartType.ThreeDSurface]),
        ("MainWindow_Content_Treemap", [ChartType.Treemap]),
        ("MainWindow_Content_Sunburst", [ChartType.Sunburst]),
        ("MainWindow_Content_Histogram", [ChartType.Histogram, ChartType.Pareto]),
        ("MainWindow_TooltipTitle_BoxAndWhiskerChart", [ChartType.BoxAndWhisker]),
        ("MainWindow_Content_Waterfall", [ChartType.Waterfall]),
        ("MainWindow_Content_Funnel", [ChartType.Funnel]),
    ];

    /// <summary>
    /// The authorable chart types grouped into the WPF "All Charts" categories, in catalog order, for a
    /// category-list + subtype-gallery picker. Categories whose subtypes are all non-authorable are
    /// dropped, matching <see cref="GetSupportedChoices"/>. Each category carries a localization
    /// <see cref="ChartTypeCategory.NameKey"/> the shell resolves through its own UiText.
    /// </summary>
    /// <param name="includeLineSubtypes">
    /// False lists only the plain Line and 3-D Line in the Line category, for pickers (the PivotChart
    /// type picker) whose command applies a bare <see cref="ChartType"/> without a line subtype.
    /// </param>
    public static IReadOnlyList<ChartTypeCategory> GetCategories(bool includeLineSubtypes = true, bool includeStockSubtypes = false)
    {
        var categories = new List<ChartTypeCategory>(CategoryCatalog.Length);
        foreach (var (nameKey, types) in CategoryCatalog)
        {
            var choices = new List<ChartTypeChoice>(types.Length);
            foreach (var type in types)
            {
                if (!ChartTypeSupport.IsAuthorable(type))
                    continue;
                if (type == ChartType.Line && includeLineSubtypes)
                {
                    foreach (var (grouping, markers, displayName, _) in LineSubtypeCatalog)
                        choices.Add(new ChartTypeChoice(type, displayName, grouping, markers));
                }
                else if (type == ChartType.Stock && includeStockSubtypes)
                {
                    foreach (var subtype in Enum.GetValues<StockChartSubtype>())
                        choices.Add(new ChartTypeChoice(type, StockSubtypeName(subtype), StockSubtype: subtype));
                }
                else
                {
                    choices.Add(new ChartTypeChoice(type, DisplayName(type)));
                }
            }

            if (choices.Count > 0)
                categories.Add(new ChartTypeCategory(nameKey, choices));
        }

        return categories;
    }

    /// <summary>The English display label for <paramref name="type"/> (falls back to the enum name).</summary>
    public static string DisplayName(ChartType type)
    {
        foreach (var (catalogType, displayName, _) in Catalog)
        {
            if (catalogType == type)
                return displayName;
        }

        return type.ToString();
    }

    /// <summary>The shell localization key for <paramref name="type"/> (falls back to the enum name).</summary>
    public static string DisplayNameKey(ChartType type)
    {
        foreach (var (catalogType, _, displayNameKey) in Catalog)
        {
            if (catalogType == type)
                return displayNameKey;
        }

        return type.ToString();
    }

    /// <summary>
    /// The English label of a (possibly line-subtype) choice: "Stacked Line with Markers" etc. for
    /// <see cref="ChartType.Line"/>, otherwise <see cref="DisplayName(ChartType)"/>.
    /// </summary>
    public static string DisplayName(ChartType type, ChartLineGrouping lineGrouping, bool? lineMarkers) =>
        TryFindLineSubtype(type, lineGrouping, lineMarkers, out var entry) ? entry.DisplayName : DisplayName(type);

    /// <summary>The shell localization key of a (possibly line-subtype) choice.</summary>
    public static string DisplayNameKey(ChartType type, ChartLineGrouping lineGrouping, bool? lineMarkers) =>
        TryFindLineSubtype(type, lineGrouping, lineMarkers, out var entry) ? entry.DisplayNameKey : DisplayNameKey(type);

    /// <summary>The English label of the subtype <paramref name="chart"/> currently is.</summary>
    public static string DisplayName(ChartModel chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return DisplayName(chart.Type, chart.LineGrouping, ChartTypeSupport.HasVisibleSeriesMarkers(chart));
    }

    /// <summary>
    /// True when <paramref name="chart"/> already is the given subtype. A null
    /// <paramref name="lineMarkers"/> (every non-line choice) ignores markers; the line grouping only
    /// matters for a 2-D line chart.
    /// </summary>
    public static string StockSubtypeName(StockChartSubtype subtype) => subtype switch
    {
        StockChartSubtype.OpenHighLowClose => "Open-High-Low-Close",
        StockChartSubtype.VolumeHighLowClose => "Volume-High-Low-Close",
        StockChartSubtype.VolumeOpenHighLowClose => "Volume-Open-High-Low-Close",
        _ => "High-Low-Close"
    };

    public static string StockSubtypeNameKey(StockChartSubtype subtype) => "ChartType_Stock" + subtype;

    public static bool MatchesSubtype(ChartModel chart, ChartType type, ChartLineGrouping lineGrouping,
        bool? lineMarkers, StockChartSubtype? stockSubtype = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        if (chart.Type != type)
            return false;
        if (type == ChartType.Stock && stockSubtype is { } stock && ChartStockReferencePlanner.EffectiveSubtype(chart) != stock)
            return false;
        if (type == ChartType.Line && chart.LineGrouping != lineGrouping)
            return false;
        return lineMarkers is not { } markers || ChartTypeSupport.HasVisibleSeriesMarkers(chart) == markers;
    }

    /// <summary>
    /// Validates a requested subtype change against the chart's current subtype: like
    /// <see cref="Plan(ChartType, ChartType)"/>, but switching between Line, Stacked Line and
    /// 100% Stacked Line (with or without markers) is a real change even though the type stays
    /// <see cref="ChartType.Line"/>.
    /// </summary>
    public static ChartTypeChangePlan Plan(
        ChartModel chart,
        ChartType requestedType,
        ChartLineGrouping requestedLineGrouping,
        bool? requestedLineMarkers,
        StockChartSubtype? requestedStockSubtype = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        if (!ChartTypeSupport.IsAuthorable(requestedType))
            return new ChartTypeChangePlan(null, ChartAuthoringPlanner.DeferredAuthoringMessage);

        if (MatchesSubtype(chart, requestedType, requestedLineGrouping, requestedLineMarkers, requestedStockSubtype))
            return new ChartTypeChangePlan(null, "The chart is already this type.");

        return new ChartTypeChangePlan(
            requestedType,
            null,
            requestedType == ChartType.Line ? requestedLineGrouping : null,
            requestedLineMarkers);
    }

    private static bool TryFindLineSubtype(
        ChartType type,
        ChartLineGrouping lineGrouping,
        bool? lineMarkers,
        out (ChartLineGrouping Grouping, bool Markers, string DisplayName, string DisplayNameKey) entry)
    {
        entry = default;
        if (type != ChartType.Line)
            return false;
        foreach (var candidate in LineSubtypeCatalog)
        {
            if (candidate.Grouping == lineGrouping && candidate.Markers == (lineMarkers ?? false))
            {
                entry = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Validates a requested type change against the chart's current type. Returns a plan whose
    /// <see cref="ChartTypeChangePlan.HasChange"/> is true only when the type actually differs and is
    /// authorable; otherwise the plan carries an English message and no applied type.
    /// </summary>
    public static ChartTypeChangePlan Plan(ChartType currentType, ChartType requestedType)
    {
        if (!ChartTypeSupport.IsAuthorable(requestedType))
            return new ChartTypeChangePlan(null, ChartAuthoringPlanner.DeferredAuthoringMessage);

        if (requestedType == currentType)
            return new ChartTypeChangePlan(null, "The chart is already this type.");

        return new ChartTypeChangePlan(requestedType, null);
    }
}
