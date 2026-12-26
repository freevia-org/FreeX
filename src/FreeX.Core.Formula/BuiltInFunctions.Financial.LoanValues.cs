using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // -- Core loan value helpers ------------------------------------------

    // Excel (verified through COM) treats ANY non-zero type as "payments due at the beginning of the period"
    // (PMT(0.05,5,10000,0,2) equals the type-1 payment); only a non-numeric type is an error.
    private static bool IsValidPaymentType(double type) =>
        double.IsFinite(type);

    private static ScalarValue Pmt(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var fvArg = args.Count > 3 && args[3] is not BlankValue ? args[3] : new NumberValue(0);
        var typeArg = args.Count > 4 && args[4] is not BlankValue ? args[4] : new NumberValue(0);
        return MapScalarArgs([args[0], args[1], args[2], fvArg, typeArg], values => PmtScalar(values[0], values[1], values[2], values[3], values[4]));
    }

    private static ScalarValue PmtScalar(ScalarValue rateValue, ScalarValue nperValueArg, ScalarValue pvValue, ScalarValue fvValue, ScalarValue typeValue)
    {
        if (rateValue is ErrorValue rateError) return rateError;
        if (nperValueArg is ErrorValue nperError) return nperError;
        if (pvValue is ErrorValue pvError) return pvError;
        if (fvValue is ErrorValue fvError) return fvError;
        if (typeValue is ErrorValue typeError) return typeError;
        return PmtScalar(rateValue, ToNumber(nperValueArg), ToNumber(pvValue), ToNumber(fvValue), ToNumber(typeValue));
    }

    private static ScalarValue PmtScalar(ScalarValue rateValue, double nperValue, double pv, double fv, double type)
    {
        double rate = ToNumber(rateValue);
        if (!double.IsFinite(rate) || !double.IsFinite(nperValue) || !double.IsFinite(pv) || !double.IsFinite(fv) || !double.IsFinite(type))
            return ErrorValue.Num;
        if (!IsValidPaymentType(type)) return ErrorValue.Num;
        type = type != 0 ? 1 : 0;
        double nper = nperValue;
        if (nper == 0 || rate <= -1) return ErrorValue.Num;
        // Excel only special-cases a rate that is exactly (bit-for-bit) 0.0 -- it has no
        // epsilon-collapse for tiny-but-nonzero rates, however small, because rate*nper can
        // still be far from negligible when nper is huge (e.g. rate=5e-11, nper=1e9 compounds
        // to ~5%). Keying this on Math.Abs(rate) < epsilon regardless of nper wrongly routes
        // such inputs through the zero-rate shortcut instead of the true closed-form annuity
        // formula below.
        if (rate == 0)
            return NumberResult(-(pv + fv) / nper);
        double rn  = Math.Pow(1 + rate, nper);
        // A rate so small that (1+rate)^nper rounds to exactly 1 behaves as a zero rate (Excel answers
        // PMT(1E-20,5,10000) = -2000); a huge nper (rn overflows) tends to the interest-only payment
        // (Excel answers PMT(0.05,1E10,1000) = -50).
        if (rn == 1)
            return NumberResult(-(pv + fv) / nper);
        if (double.IsInfinity(rn))
            return NumberResult(-pv * rate / (1 + rate * type));
        double pmt = -(pv * rn + fv) * rate / ((1 + rate * type) * (rn - 1));
        return NumberResult(pmt);
    }

    private static ScalarValue Pv(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var fvArg = args.Count > 3 && args[3] is not BlankValue ? args[3] : new NumberValue(0);
        var typeArg = args.Count > 4 && args[4] is not BlankValue ? args[4] : new NumberValue(0);
        return MapScalarArgs([args[0], args[1], args[2], fvArg, typeArg], values => PvScalar(values[0], values[1], values[2], values[3], values[4]));
    }

    private static ScalarValue PvScalar(ScalarValue rateValue, ScalarValue nperValueArg, ScalarValue pmtValue, ScalarValue fvValue, ScalarValue typeValue)
    {
        if (rateValue is ErrorValue rateError) return rateError;
        if (nperValueArg is ErrorValue nperError) return nperError;
        if (pmtValue is ErrorValue pmtError) return pmtError;
        if (fvValue is ErrorValue fvError) return fvError;
        if (typeValue is ErrorValue typeError) return typeError;
        return PvScalar(rateValue, ToNumber(nperValueArg), ToNumber(pmtValue), ToNumber(fvValue), ToNumber(typeValue));
    }

    private static ScalarValue PvScalar(ScalarValue rateValue, double nperValue, double pmt, double fv, double type)
    {
        double rate = ToNumber(rateValue);
        if (!double.IsFinite(rate) || !double.IsFinite(nperValue) || !double.IsFinite(pmt) || !double.IsFinite(fv) || !double.IsFinite(type))
            return ErrorValue.Num;
        if (!IsValidPaymentType(type)) return ErrorValue.Num;
        type = type != 0 ? 1 : 0;
        double nper = nperValue;
        // Excel reports #NUM! for 0^0 and #DIV/0! for PV at a -100% rate
        // with any nonzero period, including negative periods.
        if (rate == -1) return nper == 0 ? ErrorValue.Num : ErrorValue.DivByZero;
        // Unlike PMT (where nper == 0 is a genuine division by zero), PV has no such
        // singularity: when nper == 0, rn == (1+rate)^0 == 1 and the pmt term vanishes
        // ((rn - 1) == 0), so the closed form below correctly falls through to -fv
        // (matching Excel's PV(rate, 0, pmt, fv) == -fv) instead of #DIV/0!.
        // See PmtScalar above: only an exact 0.0 rate takes the zero-rate shortcut.
        if (rate == 0)
            return NumberResult(-pmt * nper - fv);
        double rn = Math.Pow(1 + rate, nper);
        if (rn == 0) return ErrorValue.DivByZero; // rate of -100%: PV(-1,5,-100) is #DIV/0! in Excel
        double pv = (-pmt * (1 + rate * type) * (rn - 1) / rate - fv) / rn;
        return NumberResult(pv);
    }

    private static ScalarValue Fv(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var pvArg = args.Count > 3 && args[3] is not BlankValue ? args[3] : new NumberValue(0);
        var typeArg = args.Count > 4 && args[4] is not BlankValue ? args[4] : new NumberValue(0);
        return MapScalarArgs([args[0], args[1], args[2], pvArg, typeArg], values => FvScalar(values[0], values[1], values[2], values[3], values[4]));
    }

    private static ScalarValue FvScalar(ScalarValue rateValue, ScalarValue nperValueArg, ScalarValue pmtValue, ScalarValue pvValue, ScalarValue typeValue)
    {
        if (rateValue is ErrorValue rateError) return rateError;
        if (nperValueArg is ErrorValue nperError) return nperError;
        if (pmtValue is ErrorValue pmtError) return pmtError;
        if (pvValue is ErrorValue pvError) return pvError;
        if (typeValue is ErrorValue typeError) return typeError;
        return FvScalar(rateValue, ToNumber(nperValueArg), ToNumber(pmtValue), ToNumber(pvValue), ToNumber(typeValue));
    }

    private static ScalarValue FvScalar(ScalarValue rateValue, double nperValue, double pmt, double pv, double type)
    {
        double rate = ToNumber(rateValue);
        if (!double.IsFinite(rate) || !double.IsFinite(nperValue) || !double.IsFinite(pmt) || !double.IsFinite(pv) || !double.IsFinite(type))
            return ErrorValue.Num;
        if (!IsValidPaymentType(type)) return ErrorValue.Num;
        type = type != 0 ? 1 : 0;
        double nper = nperValue;
        if (rate == -1 && nper <= 0)
            return nper == 0 ? ErrorValue.Num : ErrorValue.DivByZero;
        // See PmtScalar above: only an exact 0.0 rate takes the zero-rate shortcut.
        if (rate == 0)
            return NumberResult(-pv - pmt * nper);
        double rn = Math.Pow(1 + rate, nper);
        return NumberResult(-pv * rn - pmt * (1 + rate * type) * (rn - 1) / rate);
    }

    private static ScalarValue Nper(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var fvArg = args.Count > 3 && args[3] is not BlankValue ? args[3] : new NumberValue(0);
        var typeArg = args.Count > 4 && args[4] is not BlankValue ? args[4] : new NumberValue(0);
        return MapScalarArgs([args[0], args[1], args[2], fvArg, typeArg], values => NperScalar(values[0], values[1], values[2], values[3], values[4]));
    }

    private static ScalarValue NperScalar(ScalarValue rateValue, ScalarValue pmtValue, ScalarValue pvValue, ScalarValue fvValue, ScalarValue typeValue)
    {
        if (rateValue is ErrorValue rateError) return rateError;
        if (pmtValue is ErrorValue pmtError) return pmtError;
        if (pvValue is ErrorValue pvError) return pvError;
        if (fvValue is ErrorValue fvError) return fvError;
        if (typeValue is ErrorValue typeError) return typeError;
        return NperScalar(rateValue, ToNumber(pmtValue), ToNumber(pvValue), ToNumber(fvValue), ToNumber(typeValue));
    }

    private static ScalarValue NperScalar(ScalarValue rateValue, double pmt, double pv, double fv, double type)
    {
        double rate = ToNumber(rateValue);
        if (!double.IsFinite(rate) || !double.IsFinite(pmt) || !double.IsFinite(pv) || !double.IsFinite(fv) || !double.IsFinite(type))
            return ErrorValue.Num;
        if (!IsValidPaymentType(type)) return ErrorValue.Num;
        type = type != 0 ? 1 : 0;
        // See PmtScalar above: only an exact 0.0 rate takes the zero-rate shortcut.
        if (rate == 0)
        {
            // A nonzero payment remains valid even when it is very small.
            if (pmt == 0) return ErrorValue.DivByZero;
            return NumberResult(-(pv + fv) / pmt);
        }
        if (rate <= -1) return ErrorValue.Num;
        // Excel divides by log(1 + rate); a nonzero rate can still round its base to one.
        if (1 + rate == 1) return ErrorValue.DivByZero;
        double pmtAdj = pmt * (1 + rate * type);
        double ratio  = (pmtAdj - fv * rate) / (pmtAdj + pv * rate);
        if (ratio <= 0) return ErrorValue.Num;
        return NumberResult(Math.Log(ratio) / Math.Log(1 + rate));
    }

    private static ScalarValue Rate(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var fvArg = args.Count > 3 && args[3] is not BlankValue ? args[3] : new NumberValue(0);
        var typeArg = args.Count > 4 && args[4] is not BlankValue ? args[4] : new NumberValue(0);
        // A genuinely-omitted 6th argument defaults to 0.1 (Excel's RATE default guess), but an
        // explicitly-supplied argument that merely evaluates to blank (e.g. a reference to an
        // empty cell) must flow through normal numeric coercion instead -- BlankValue coerces to
        // 0.0 (BuiltInFunctions.Coercion.cs ToNumber), matching Excel's blank-cell-as-0 rule.
        // args.Count reflects the actual number of arguments written in the formula (see
        // FormulaEvaluator.Functions.cs, which sizes expandedArgs from node.Arguments.Count with
        // no arity padding), so it reliably distinguishes "omitted" from "explicit but blank".
        var guessArg = args.Count > 5 ? args[5] : new NumberValue(0.1);
        return MapScalarArgs([args[0], args[1], args[2], fvArg, typeArg, guessArg], values => RateScalar(values[0], values[1], values[2], values[3], values[4], values[5]));
    }

    private static ScalarValue RateScalar(ScalarValue nperValueArg, ScalarValue pmtValue, ScalarValue pvValue, ScalarValue fvValue, ScalarValue typeValue, ScalarValue guessValue)
    {
        if (nperValueArg is ErrorValue nperError) return nperError;
        if (pmtValue is ErrorValue pmtError) return pmtError;
        if (pvValue is ErrorValue pvError) return pvError;
        if (fvValue is ErrorValue fvError) return fvError;
        if (typeValue is ErrorValue typeError) return typeError;
        if (guessValue is ErrorValue guessError) return guessError;
        return RateScalar(nperValueArg, ToNumber(pmtValue), ToNumber(pvValue), ToNumber(fvValue), ToNumber(typeValue), ToNumber(guessValue));
    }

    private static ScalarValue RateScalar(ScalarValue nperValueArg, double pmt, double pv, double fv, double type, double guess)
    {
        double nperValue = ToNumber(nperValueArg);
        if (!double.IsFinite(nperValue) || !double.IsFinite(pmt) || !double.IsFinite(pv) || !double.IsFinite(fv) || !double.IsFinite(type) || !double.IsFinite(guess))
            return ErrorValue.Num;
        if (!IsValidPaymentType(type)) return ErrorValue.Num;
        type = type != 0 ? 1 : 0;
        if (nperValue <= 0) return ErrorValue.Num; // RATE(0,..) and RATE(-60,..) are #NUM! in Excel
        double nper = nperValue;
        double r = guess;
        for (int i = 0; i < 200; i++)
        {
            double rn   = Math.Pow(1 + r, nper);
            double rn1  = nper * Math.Pow(1 + r, nper - 1);
            double f, df;
            if (Math.Abs(r) < 1e-10)
            {
                f  = pv + pmt * nper + fv;
                df = pv * nper + pmt * nper * (nper - 1) / 2.0;
            }
            else
            {
                f  = pv * rn + pmt * (1 + r * type) * (rn - 1) / r + fv;
                df = pv * rn1
                   + pmt * type * (rn - 1) / r
                   + pmt * (1 + r * type) * (rn1 * r - (rn - 1)) / (r * r);
            }
            if (Math.Abs(df) < 1e-15) break;
            double delta = f / df;
            r -= delta;
            // A step that leaves the domain (rate <= -100%) has no valid result: Excel answers #NUM!
            // (RATE(60,-200,10000,0,0,-0.5) and RATE(1,0,-100,0) are #NUM!).
            if (r <= -1) return ErrorValue.Num;
            // Excel stops once successive iterates differ by less than 1E-7 and returns that iterate
            // (RATE(5,-100,500) is 1.8589E-09, not an exact 0).
            if (Math.Abs(delta) < 1e-7) break;
        }
        if (double.IsNaN(r) || double.IsInfinity(r)) return ErrorValue.Num;
        // Verify the solution actually satisfies the TVM equation; non-converged iterates
        // can land far from any root and must return #NUM! (matches Excel behaviour).
        double rFinal = r, fResidual;
        if (Math.Abs(rFinal) < 1e-10)
            fResidual = pv + pmt * nper + fv;
        else
        {
            double rnF = Math.Pow(1 + rFinal, nper);
            fResidual = pv * rnF + pmt * (1 + rFinal * type) * (rnF - 1) / rFinal + fv;
        }
        // Scale the convergence tolerance by the dominant cash-flow magnitude so that
        // large-loan inputs (pv ~ 1e7) are not wrongly rejected due to absolute residual
        // exceeding 1e-7, while genuinely non-converged iterates are still caught.
        double scale = Math.Max(1.0, Math.Max(Math.Abs(pv), Math.Max(Math.Abs(fv), Math.Abs(pmt * nper))));
        return Math.Abs(fResidual) > 1e-7 * scale ? ErrorValue.Num : new NumberValue(r);
    }
}
