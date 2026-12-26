namespace FreeX.Core.Formula;

/// <summary>
/// Per-call application context needed by formulas whose result depends on the active worksheet
/// view or reference style. These values are deliberately supplied by the caller rather than
/// stored on the workbook, since viewport and reference-style state are application/view settings.
/// </summary>
/// <param name="OriginTopRow">The active view's topmost visible worksheet row, or null to use the sheet's stored view.</param>
/// <param name="OriginLeftColumn">The active view's leftmost visible worksheet column, or null to use the sheet's stored view.</param>
/// <param name="UseR1C1ReferenceStyle">Whether INFO("origin") should format its absolute reference in R1C1 style.</param>
public sealed record FormulaEvaluationOptions(
    uint? OriginTopRow,
    uint? OriginLeftColumn,
    bool UseR1C1ReferenceStyle)
{
    public int? OpenWorkbookSheetCount { get; init; }
    public FreeX.Core.Model.CellAddress? SelectedCell { get; init; }
}
