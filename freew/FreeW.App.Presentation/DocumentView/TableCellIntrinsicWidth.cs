namespace FreeW.App.Presentation.DocumentView;

/// <summary>
/// Renderer-supplied intrinsic content widths for one physical cell. Minimum uses legal line breaks;
/// maximum uses explicit breaks only. Neither includes the resolved cell insets, which are added once
/// for the physical owner, including a cell spanning several grid columns. These are measurements,
/// not font sizes or permissions to change the source. Indices address the supplied table's rows/cells.
/// </summary>
public readonly record struct TableCellIntrinsicWidth(
    int RowIndex,
    int CellIndex,
    double MinContentWidthDip,
    double MaxContentWidthDip,
    double LeftInsetDip = 0,
    double RightInsetDip = 0);

/// <summary>Nominal grid widths; a renderer must not subtract its cell reservations a second time.</summary>
/// <param name="RequiresForcedWrapping">
/// True means the available width cannot satisfy all measured content minima. The renderer must
/// apply its explicit wrapping/clipping policy, never silently shrink fonts or mutate the model.
/// </param>
public sealed record TableIntrinsicAutoFitPlan(
    IReadOnlyList<double> ColumnWidthsDip,
    bool RequiresForcedWrapping)
{
    /// <summary>Whether the returned nominal grid satisfies all supplied content minima.</summary>
    public bool ContentMinimaSatisfied => !RequiresForcedWrapping;

    /// <summary>Minimum total grid width from the same span solver, before the available-width cap.</summary>
    public double MinimumRequiredWidthDip { get; init; }

    /// <summary>Natural measured/grid/cell-preference requirement before table preference or page compression.</summary>
    public double NaturalWidthDip { get; init; }

    /// <summary>Explicit table/grid preferred total before the available-width cap, or zero when absent.</summary>
    public double PreferredWidthDip { get; init; }
}

/// <summary>Intrinsic widths independent of a containing region or a later available-width cap.</summary>
public readonly record struct TableIntrinsicWidthRequirements(
    double MinimumRequiredWidthDip, double NaturalWidthDip, double PreferredWidthDip);
