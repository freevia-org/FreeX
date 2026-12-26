using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // -- Financial growth helpers -----------------------------------------

    private static ScalarValue Rri(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        return MapTernaryTextArgs(args[0], args[1], args[2], RriScalar);
    }

    private static ScalarValue RriScalar(ScalarValue nperValue, ScalarValue pvValue, ScalarValue fvValue)
    {
        double pv = ToNumber(pvValue);
        double fv = ToNumber(fvValue);
        return RriScalar(nperValue, pv, fv);
    }

    private static ScalarValue RriScalar(ScalarValue nperValue, double pv, double fv)
    {
        double nper = ToNumber(nperValue);
        if (!double.IsFinite(nper) || !double.IsFinite(pv) || !double.IsFinite(fv)) return ErrorValue.Num;
        if (nper <= 0 || pv == 0) return ErrorValue.Num;
        // Excel only rejects a pv/fv sign mismatch when nper != 1 — at nper=1 the formula
        // reduces to a plain division (fv/pv - 1), which is well-defined for any signs
        // (R50-formula-financial-loan-3-2).
        if (nper != 1 && ((pv > 0 && fv < 0) || (pv < 0 && fv > 0))) return ErrorValue.Num;
        double result = Math.Pow(fv / pv, 1.0 / nper) - 1;
        return NumberResult(result);
    }

    private static ScalarValue Pduration(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        return MapTernaryTextArgs(args[0], args[1], args[2], PdurationScalar);
    }

    private static ScalarValue PdurationScalar(ScalarValue rateValue, ScalarValue pvValue, ScalarValue fvValue)
    {
        double pv = ToNumber(pvValue);
        double fv = ToNumber(fvValue);
        return PdurationScalar(rateValue, pv, fv);
    }

    private static ScalarValue PdurationScalar(ScalarValue rateValue, double pv, double fv)
    {
        double rate = ToNumber(rateValue);
        if (!double.IsFinite(rate) || !double.IsFinite(pv) || !double.IsFinite(fv)) return ErrorValue.Num;
        if (rate <= 0 || pv <= 0 || fv <= 0) return ErrorValue.Num;
        double logRate = Math.Log(1 + rate);
        if (logRate == 0) return ErrorValue.DivByZero;
        return NumberResult((Math.Log(fv) - Math.Log(pv)) / logRate);
    }

    private static ScalarValue Fvschedule(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        // A scalar numeric text argument (including a single cell reference)
        // is coerced, while text inside an array/range is rejected.
        var scheduleArg = args[1] is TextValue text && ExcelTextNumberParser.TryParse(text.Value, out var rate)
            ? new NumberValue(rate)
            : args[1];
        var schedRange = scheduleArg is RangeValue scheduleRange
            ? scheduleRange
            : SingleCellArray(scheduleArg);
        if (args[0] is RangeValue principalRange)
            return MapUnaryTextRange(principalRange, principalValue => FvscheduleScalar(principalValue, schedRange));
        return FvscheduleScalar(args[0], schedRange);
    }

    private static ScalarValue FvscheduleScalar(ScalarValue principalValue, RangeValue schedRange)
    {
        if (principalValue is ErrorValue principalError) return principalError;
        if (principalValue is BoolValue) return ErrorValue.Value; // measured
        double principal = ToNumber(principalValue);
        if (!double.IsFinite(principal)) return ErrorValue.Num;
        if (schedRange is { IsSheetReference: true, RowCount: 1, ColCount: 1 } &&
            schedRange.Cells[0, 0] is TextValue text &&
            ExcelTextNumberParser.TryParse(text.Value, out var scalarRate))
            return NumberResult(principal * (1 + scalarRate));
        double result = principal;
        // Excel processes schedule cells in order. A text/boolean cell before
        // an error yields #VALUE!, while an earlier error is propagated.
        foreach (var cell in schedRange.Flatten())
        {
            if (cell is ErrorValue error) return error;
            if (cell is TextValue or BoolValue) return ErrorValue.Value;
            if (cell is BlankValue) continue;
            double r = ToNumber(cell);
            if (!double.IsFinite(r)) return ErrorValue.Num;
            result *= (1 + r);
        }
        return NumberResult(result);
    }
}
