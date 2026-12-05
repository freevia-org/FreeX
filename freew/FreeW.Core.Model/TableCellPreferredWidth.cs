namespace FreeW.Core.Model;

/// <summary>Units of an authored w:tcW preference. Percent is relative to the table, never the page.</summary>
public enum TableCellWidthKind
{
    Auto,
    Points,
    Percent,
    Nil,
}

/// <summary>
/// An immutable cell-width preference. Value is points or percentage points for those units;
/// Auto/Nil carry no numeric constraint. A missing preference remains distinct from explicit Auto.
/// Resolving Percent requires an actual table-width base owned by layout.
/// </summary>
public readonly record struct TableCellPreferredWidth(TableCellWidthKind Kind, double Value = 0);
