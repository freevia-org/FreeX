using FreeX.Core.Model;
using FreeX.Ribbon.Definitions;

namespace FreeX.App.Presentation.PivotUI;

/// <summary>
/// The PivotTable Design tab's Layout menus, as in Excel (Grand Totals, Subtotals, Report Layout,
/// Blank Rows): each item sets the option outright instead of opening the options dialog. Shared by
/// the WPF and Avalonia shells.
/// </summary>
public static class PivotDesignMenuPlanner
{
    public static IReadOnlyList<string> CommandIds { get; } =
    [
        FreeXRibbonCommandIds.PivotGrandTotalsOff,
        FreeXRibbonCommandIds.PivotGrandTotalsOn,
        FreeXRibbonCommandIds.PivotGrandTotalsRowsOnly,
        FreeXRibbonCommandIds.PivotGrandTotalsColumnsOnly,
        FreeXRibbonCommandIds.PivotSubtotalsNone,
        FreeXRibbonCommandIds.PivotSubtotalsBottom,
        FreeXRibbonCommandIds.PivotSubtotalsTop,
        FreeXRibbonCommandIds.PivotLayoutCompact,
        FreeXRibbonCommandIds.PivotLayoutOutline,
        FreeXRibbonCommandIds.PivotLayoutTabular,
        FreeXRibbonCommandIds.PivotLayoutRepeatLabels,
        FreeXRibbonCommandIds.PivotLayoutNoRepeatLabels,
        FreeXRibbonCommandIds.PivotBlankRowsInsert,
        FreeXRibbonCommandIds.PivotBlankRowsRemove,
    ];

    /// <summary>
    /// Returns the options after choosing <paramref name="commandId"/>, or null for an id that is not
    /// one of these menu items. Excel's "On for Rows Only" keeps the Grand Total column at the right
    /// of each row (ShowRowGrandTotals) and drops the Grand Total row at the bottom.
    /// </summary>
    public static PivotDesignOptionsValues? Apply(string commandId, PivotDesignOptionsValues values) => commandId switch
    {
        FreeXRibbonCommandIds.PivotGrandTotalsOff => values with { ShowRowGrandTotals = false, ShowColumnGrandTotals = false },
        FreeXRibbonCommandIds.PivotGrandTotalsOn => values with { ShowRowGrandTotals = true, ShowColumnGrandTotals = true },
        FreeXRibbonCommandIds.PivotGrandTotalsRowsOnly => values with { ShowRowGrandTotals = true, ShowColumnGrandTotals = false },
        FreeXRibbonCommandIds.PivotGrandTotalsColumnsOnly => values with { ShowRowGrandTotals = false, ShowColumnGrandTotals = true },
        FreeXRibbonCommandIds.PivotSubtotalsNone => values with { ShowSubtotals = false },
        FreeXRibbonCommandIds.PivotSubtotalsBottom => values with { ShowSubtotals = true, SubtotalPlacement = PivotSubtotalPlacement.Bottom },
        FreeXRibbonCommandIds.PivotSubtotalsTop => values with { ShowSubtotals = true, SubtotalPlacement = PivotSubtotalPlacement.Top },
        FreeXRibbonCommandIds.PivotLayoutCompact => values with { ReportLayout = PivotReportLayout.Compact },
        FreeXRibbonCommandIds.PivotLayoutOutline => values with { ReportLayout = PivotReportLayout.Outline },
        FreeXRibbonCommandIds.PivotLayoutTabular => values with { ReportLayout = PivotReportLayout.Tabular },
        FreeXRibbonCommandIds.PivotLayoutRepeatLabels => values with { RepeatItemLabels = true },
        FreeXRibbonCommandIds.PivotLayoutNoRepeatLabels => values with { RepeatItemLabels = false },
        FreeXRibbonCommandIds.PivotBlankRowsInsert => values with { BlankLineAfterItems = true },
        FreeXRibbonCommandIds.PivotBlankRowsRemove => values with { BlankLineAfterItems = false },
        _ => null,
    };
}
