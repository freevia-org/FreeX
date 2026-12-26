using FreeX.Core.Model;

namespace FreeX.App.Presentation.Filtering;

public enum AutoFilterSortDirection
{
    None,
    Ascending,
    Descending
}

public enum AutoFilterDialogAction
{
    Apply,
    ClearFilter
}

public sealed record AutoFilterDialogItem(
    string DisplayText,
    string Value,
    bool IsSelected,
    int? DateYear = null,
    int? DateMonth = null,
    int? DateDay = null)
{
    public bool IsSelected { get; set; } = IsSelected;
}

public enum AutoFilterChecklistRowKind
{
    Value,
    Year,
    Month,
    Day
}

/// <summary>One rendered row in the AutoFilter value checklist. Group rows never enter filter results.</summary>
public sealed record AutoFilterChecklistRow(
    string Key,
    string DisplayText,
    AutoFilterChecklistRowKind Kind,
    int IndentLevel,
    bool IsExpanded,
    bool? IsSelected,
    string? Value = null)
{
    public bool IsGroup => Kind != AutoFilterChecklistRowKind.Value;
    public bool CanExpand => Kind is AutoFilterChecklistRowKind.Year or AutoFilterChecklistRowKind.Month;
    public string ExpandGlyph => !CanExpand ? string.Empty : IsExpanded ? "▾" : "▸";
    public string ExpandAutomationName => !CanExpand ? string.Empty : $"{(IsExpanded ? "Collapse" : "Expand")} {DisplayText}";
}

public sealed record AutoFilterDialogResult(
    AutoFilterSortDirection SortDirection,
    IReadOnlyList<string> SelectedValues,
    string SearchText,
    string CriteriaText,
    AutoFilterColorFilter? ColorFilter = null,
    AutoFilterDialogAction Action = AutoFilterDialogAction.Apply,
    // R76-render-autofilter-dropdown-4-2: distinct from ColorFilter (which FILTERS the column to
    // that color) -- this SORTS the column, moving rows matching this color to the top, mirroring
    // Excel's "Sort by Color" swatch picker sitting alongside Filter by Color.
    AutoFilterColorFilter? SortByColorFilter = null,
    AutoFilterIconFilter? IconFilter = null,
    AutoFilterIconFilter? SortByIconFilter = null)
{
    public IReadOnlyList<WorksheetAutoFilterDateGroupItemModel>? DateGroups { get; init; }
}

public sealed record AutoFilterColorFilter(AutoFilterColorFilterKind Kind, CellColor? Color);

public sealed record AutoFilterIconFilter(string IconSet, int IconId);

public sealed record AutoFilterCriteriaOption(string Label, string CriteriaPrefix, bool RequiresValue = true);
