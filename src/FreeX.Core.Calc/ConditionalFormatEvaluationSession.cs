using FreeX.Core.Model;

namespace FreeX.Core.Calc;

/// <summary>
/// Evaluates conditional formatting for a single sheet scan using one immutable rule and aggregate
/// snapshot. Unlike <see cref="ViewportService"/>, the session is not retained across render passes.
/// </summary>
public sealed class ConditionalFormatEvaluationSession
{
    /// <summary>Version of workbook content reached by conditional-format formulas on this sheet.</summary>
    public static int GetDependencyVersion(Sheet sheet, Workbook workbook) =>
        ViewportService.GetConditionalFormatDependencyVersion(sheet, workbook);

    private readonly Sheet _sheet;
    private readonly Workbook _workbook;
    private readonly CfEvaluationContext _context;

    public ConditionalFormatEvaluationSession(
        Sheet sheet,
        Workbook workbook,
        IReadOnlyDictionary<(uint Row, uint Col), Cell> occupiedCells)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(occupiedCells);

        _sheet = sheet;
        _workbook = workbook;
        _context = ViewportConditionalFormatEvaluator.BuildContext(sheet, workbook, occupiedCells);
    }

    /// <summary>Returns the base style with every matching conditional differential style applied.</summary>
    public CellStyle EvaluateEffectiveStyle(
        CellAddress address,
        ScalarValue value,
        CellStyle? baseStyle = null)
    {
        if (address.Sheet != _sheet.Id)
            throw new ArgumentException("The cell address must belong to the session sheet.", nameof(address));

        var result = ViewportConditionalFormatEvaluator.Evaluate(
            _sheet,
            address,
            value,
            _workbook,
            _context,
            ViewportService.MatchesFormula);

        return result is null
            ? baseStyle ?? CellStyle.Default
            : ViewportConditionalFormatEvaluator.MergeStyles(baseStyle, result.Value.Style);
    }

    /// <summary>Returns the data bar used by the worksheet viewport.</summary>
    public ConditionalFormatDataBar? EvaluateEffectiveDataBar(CellAddress address, ScalarValue value)
    {
        if (address.Sheet != _sheet.Id)
            throw new ArgumentException("The cell address must belong to the session sheet.", nameof(address));
        return ViewportService.EvaluateConditionalDataBar(_sheet, address, value, _workbook, _context);
    }

    /// <summary>Returns the same conditional icon used by the worksheet viewport.</summary>
    public ConditionalFormatIcon? EvaluateEffectiveIcon(CellAddress address, ScalarValue value)
    {
        if (address.Sheet != _sheet.Id)
            throw new ArgumentException("The cell address must belong to the session sheet.", nameof(address));
        return ViewportService.EvaluateConditionalIcon(_sheet, address, value, _workbook, _context);
    }
}
