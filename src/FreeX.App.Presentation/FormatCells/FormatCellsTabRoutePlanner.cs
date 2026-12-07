namespace FreeX.App.Presentation.FormatCells;

/// <summary>
/// The places a Format Cells dialog can be opened from. Each one either asks for a fixed tab or
/// reopens on the tab the user last selected, as Excel does.
/// </summary>
public enum FormatCellsEntryPoint
{
    /// <summary>Ctrl+1, the cell context menu, and Home &gt; Cells &gt; Format &gt; Format Cells.</summary>
    FormatCellsCommand,
    NumberGroupLauncher,
    MoreNumberFormats,
    MoreAccountingFormats,
    FontGroupLauncher,
    /// <summary>Ctrl+Shift+F / Ctrl+Shift+P.</summary>
    FontShortcut,
    AlignmentGroupLauncher,
    MoreBorders,
    FindReplaceFormat,
    PivotValueNumberFormat
}

/// <summary>
/// Excel's Format Cells routing, shared by the WPF and Avalonia hosts. Only the generic Format Cells
/// command reopens on the last-used tab; every group launcher and "More ..." menu item opens the tab it
/// names, even when that tab is Number. Tab indexes follow the dialog order Number, Alignment, Font,
/// Border, Fill, Protection.
/// </summary>
public static class FormatCellsTabRoutePlanner
{
    public const int NumberTabIndex = 0;
    public const int AlignmentTabIndex = 1;
    public const int FontTabIndex = 2;
    public const int BorderTabIndex = 3;
    public const int FillTabIndex = 4;
    public const int ProtectionTabIndex = 5;
    public const int TabCount = 6;

    /// <summary>The fixed tab an entry point asks for, or null when it reopens on the last-used tab.</summary>
    public static int? GetRequestedTabIndex(FormatCellsEntryPoint entryPoint) =>
        entryPoint switch
        {
            FormatCellsEntryPoint.FormatCellsCommand => null,
            FormatCellsEntryPoint.NumberGroupLauncher => NumberTabIndex,
            FormatCellsEntryPoint.MoreNumberFormats => NumberTabIndex,
            FormatCellsEntryPoint.MoreAccountingFormats => NumberTabIndex,
            FormatCellsEntryPoint.FontGroupLauncher => FontTabIndex,
            FormatCellsEntryPoint.FontShortcut => FontTabIndex,
            FormatCellsEntryPoint.AlignmentGroupLauncher => AlignmentTabIndex,
            FormatCellsEntryPoint.MoreBorders => BorderTabIndex,
            FormatCellsEntryPoint.FindReplaceFormat => FontTabIndex,
            FormatCellsEntryPoint.PivotValueNumberFormat => NumberTabIndex,
            _ => throw new ArgumentOutOfRangeException(nameof(entryPoint), entryPoint, null),
        };

    /// <summary>
    /// The tab a dialog opens on: the requested tab when there is one, otherwise the last-used tab.
    /// Out-of-range values fall back to Number.
    /// </summary>
    public static int ResolveInitialTabIndex(int? requestedTabIndex, int lastUsedTabIndex)
    {
        var index = requestedTabIndex ?? lastUsedTabIndex;
        return index is >= 0 and < TabCount ? index : NumberTabIndex;
    }
}
