using FreeX.Core.Model;
using FreeX.Core.Formula;

namespace FreeX.Core.Calc;

/// <summary>
/// Finds the input value for a changing cell such that a formula cell reaches a target value.
/// Uses the secant method (two-point Newton approximation).
/// </summary>
/// <remarks>
/// Precondition: formula dependencies must be up-to-date (i.e., the workbook must have been
/// recalculated since the last formula edit) so that <paramref name="engine"/>'s dependency
/// graph correctly propagates changes from <c>changingCell</c> to <c>setCell</c>.
/// </remarks>
public static class GoalSeekService
{
    public static GoalSeekResult Seek(
        Workbook workbook,
        RecalcEngine engine,
        CellAddress setCell,
        double targetValue,
        CellAddress changingCell,
        int maxIterations = 1000,
        double tolerance = 1e-6,
        FormulaEvaluationOptions? evaluationOptions = null)
    {
        var secant = SeekSecant(workbook, engine, setCell, targetValue, changingCell, maxIterations, tolerance, evaluationOptions);
        if (secant.Converged || secant.ActualResultError is not null)
            return secant;

        // A bare secant iteration overshoots on steep curves (e.g. EXP(x) = 100 from x = 1 jumps to
        // x = 36 and never returns) and cannot cross a step discontinuity, both of which Excel's
        // Goal Seek solves. Fall back to a bracket-and-bisect search from the same start value.
        var bracketed = SeekBracketed(workbook, engine, setCell, targetValue, changingCell, tolerance, maxIterations, evaluationOptions);
        return bracketed is { Converged: true } ? bracketed : secant;
    }

    private static GoalSeekResult? SeekBracketed(
        Workbook workbook,
        RecalcEngine engine,
        CellAddress setCell,
        double targetValue,
        CellAddress changingCell,
        double tolerance,
        int maxIterations,
        FormulaEvaluationOptions? evaluationOptions)
    {
        var originalCell = workbook.GetSheet(changingCell.Sheet)?.GetCell(changingCell)?.Clone();
        // The caller's iteration cap (Workbook.MaxCalculationIterations) also bounds this fallback:
        // every trial value costs one evaluation.
        var evaluations = 0;
        double Evaluate(double x)
        {
            if (++evaluations > maxIterations)
                return double.NaN;
            return EvaluateF(workbook, engine, changingCell, setCell, x, targetValue, evaluationOptions);
        }

        try
        {
            var x0 = ReadInitialChangingValue(workbook, changingCell);
            var f0 = Evaluate(x0);
            if (IsInvalidNumber(f0))
                return null;

            // Grow a symmetric window around the start value until f changes sign.
            double lo = double.NaN, hi = double.NaN, fLo = 0, fHi = 0;
            var step = Math.Max(Math.Abs(x0) * 0.5, 1.0);
            for (var k = 0; k < 80 && double.IsNaN(lo); k++, step *= 2)
            {
                foreach (var candidate in new[] { x0 + step, x0 - step })
                {
                    var fc = Evaluate(candidate);
                    if (IsInvalidNumber(fc) || Math.Sign(fc) == Math.Sign(f0) && fc != 0)
                        continue;

                    lo = x0;
                    fLo = f0;
                    hi = candidate;
                    fHi = fc;
                    break;
                }
            }

            if (double.IsNaN(lo))
                return null;

            var bestX = Math.Abs(fLo) <= Math.Abs(fHi) ? lo : hi;
            var bestSigned = Math.Abs(fLo) <= Math.Abs(fHi) ? fLo : fHi;
            var bestF = Math.Min(Math.Abs(fLo), Math.Abs(fHi));
            for (var i = 0; i < 300 && bestF >= tolerance; i++)
            {
                var mid = lo + (hi - lo) / 2;
                var fMid = Evaluate(mid);
                if (IsInvalidNumber(fMid))
                    return null;

                if (Math.Abs(fMid) < bestF)
                {
                    bestX = mid;
                    bestSigned = fMid;
                    bestF = Math.Abs(fMid);
                }

                if (Math.Sign(fMid) == Math.Sign(fLo) && fMid != 0)
                {
                    lo = mid;
                    fLo = fMid;
                }
                else
                {
                    hi = mid;
                    fHi = fMid;
                }

                if (Math.Abs(hi - lo) <= Math.Abs(mid) * 1e-15)
                    break;
            }

            return bestF < tolerance
                ? new GoalSeekResult(true, bestX, bestSigned + targetValue, 0)
                : null;
        }
        finally
        {
            RestoreChangingCell(workbook, engine, changingCell, originalCell, evaluationOptions);
        }
    }

    private static GoalSeekResult SeekSecant(
        Workbook workbook,
        RecalcEngine engine,
        CellAddress setCell,
        double targetValue,
        CellAddress changingCell,
        int maxIterations,
        double tolerance,
        FormulaEvaluationOptions? evaluationOptions)
    {
        // Save original value
        var originalCell = workbook.GetSheet(changingCell.Sheet)?.GetCell(changingCell)?.Clone();

        try
        {
            // Get starting point x0
            double x0 = ReadInitialChangingValue(workbook, changingCell);

            // Evaluate f(x) = formula(x) - target
            double fx0 = EvaluateF(workbook, engine, changingCell, setCell, x0, targetValue, evaluationOptions);
            if (IsInvalidNumber(fx0))
            {
                // No valid prior point exists yet to fall back to (unlike the branches below,
                // which reuse fx0/fx1 once those are known finite). Report what the set cell
                // actually holds right now — including its error code when it holds one —
                // instead of synthesizing x0 + targetValue, which has no relationship to the
                // real (invalid) result and would misrepresent how close the search got.
                var (actualValue, actualError) = ReadActualSetCellValue(workbook, setCell);
                return new GoalSeekResult(false, x0, actualValue, 0, actualError);
            }

            // Already at solution?
            if (Math.Abs(fx0) < tolerance)
                return new GoalSeekResult(true, x0, fx0 + targetValue, 0);

            // Second point x1
            double step = x0 != 0.0 ? 0.001 * x0 : 0.001;
            double x1 = x0 + step;

            double fx1 = EvaluateF(workbook, engine, changingCell, setCell, x1, targetValue, evaluationOptions);
            if (IsInvalidNumber(fx1))
                return new GoalSeekResult(false, x0, fx0 + targetValue, 0);

            for (int i = 0; i < maxIterations; i++)
            {
                double dfx = fx1 - fx0;

                // Guard: flat function — division by zero
                if (Math.Abs(dfx) < 1e-30)
                    return new GoalSeekResult(false, x1, fx1 + targetValue, i + 1);

                // Secant step
                double x2 = x1 - fx1 * (x1 - x0) / dfx;

                if (IsInvalidNumber(x2))
                    return new GoalSeekResult(false, x1, fx1 + targetValue, i + 1);

                double fx2 = EvaluateF(workbook, engine, changingCell, setCell, x2, targetValue, evaluationOptions);
                if (IsInvalidNumber(fx2))
                    return new GoalSeekResult(false, x1, fx1 + targetValue, i + 1);

                x0 = x1; fx0 = fx1;
                x1 = x2; fx1 = fx2;

                if (Math.Abs(fx1) < tolerance)
                    return new GoalSeekResult(true, x1, fx1 + targetValue, i + 1);
            }

            return new GoalSeekResult(false, x1, fx1 + targetValue, maxIterations);
        }
        finally
        {
            // Always restore original value
            RestoreChangingCell(workbook, engine, changingCell, originalCell, evaluationOptions);
        }
    }

    private static double ReadInitialChangingValue(Workbook workbook, CellAddress changingCell)
    {
        var sheet = workbook.GetSheet(changingCell.Sheet);
        return sheet?.GetCell(changingCell)?.Value is NumberValue value ? value.Value : 0.0;
    }

    private static void RestoreChangingCell(
        Workbook workbook,
        RecalcEngine engine,
        CellAddress changingCell,
        Cell? originalCell,
        FormulaEvaluationOptions? evaluationOptions)
    {
        var sheet = workbook.GetSheet(changingCell.Sheet);
        if (sheet is null)
            return;

        if (originalCell is not null)
            sheet.SetCell(changingCell, originalCell);
        else
            sheet.ClearCell(changingCell);

        engine.Recalculate(workbook, [changingCell], evaluationOptions: evaluationOptions);
    }

    private static bool IsInvalidNumber(double value) =>
        double.IsNaN(value) || double.IsInfinity(value);

    /// <summary>
    /// Reads the set cell's real current value (as of the caller's most recent
    /// <c>EvaluateF</c> call) for reporting in a failed <see cref="GoalSeekResult"/>. Returns the
    /// numeric value when the cell holds a number, or the cell's error code (e.g. "#DIV/0!") when
    /// it holds an <see cref="ErrorValue"/>, so the failure report reflects reality instead of a
    /// fabricated number.
    /// </summary>
    private static (double Value, string? ErrorCode) ReadActualSetCellValue(Workbook workbook, CellAddress setCell)
    {
        var value = workbook.GetSheet(setCell.Sheet)?.GetValue(setCell);
        return value switch
        {
            NumberValue nv => (nv.Value, null),
            ErrorValue ev => (double.NaN, ev.Code),
            _ => (double.NaN, null)
        };
    }

    private static double EvaluateF(
        Workbook workbook,
        RecalcEngine engine,
        CellAddress changingCell,
        CellAddress setCell,
        double x,
        double targetValue,
        FormulaEvaluationOptions? evaluationOptions)
    {
        var sheet = workbook.GetSheet(changingCell.Sheet);
        if (sheet is null) return double.NaN;

        sheet.SetCell(changingCell, new NumberValue(x));
        engine.Recalculate(workbook, [changingCell], evaluationOptions: evaluationOptions);

        var resultSheet = workbook.GetSheet(setCell.Sheet);
        if (resultSheet is null) return double.NaN;

        var value = resultSheet.GetValue(setCell);
        if (value is not NumberValue nv) return double.NaN;

        return nv.Value - targetValue;
    }
}

/// <summary>Result of a Goal Seek operation.</summary>
/// <param name="ActualResultError">
/// When the set cell holds an error at the point <see cref="ActualResult"/> was captured (e.g. the
/// starting point was already invalid, such as "#DIV/0!"), this carries that error code and
/// <see cref="ActualResult"/> is <see cref="double.NaN"/>. Null whenever <see cref="ActualResult"/>
/// is a genuine number. Presenters must check this before formatting <see cref="ActualResult"/> as
/// a number.
/// </param>
public record GoalSeekResult(
    bool Converged,
    double FoundValue,
    double ActualResult,
    int Iterations,
    string? ActualResultError = null);
