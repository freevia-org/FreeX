using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    private static bool IsSupportedSettlementDayCount(double settlement, double maturity, int basis, bool uses1904DateSystem)
    {
        // Excel's DISC, INTRATE and RECEIVED reject dates beyond this serial in
        // the 1904 system for calendar-based bases 0, 1 and 4. Bases 2 and 3
        // use actual serial-day differences and continue to work above it.
        // The date arguments are truncated before the boundary is checked.
        const double lastCalendarDayCountSerial1904 = 2955541;
        return !uses1904DateSystem || basis is 2 or 3 ||
            (Math.Floor(settlement) <= lastCalendarDayCountSerial1904 &&
             Math.Floor(maturity) <= lastCalendarDayCountSerial1904);
    }

    // -- Settlement and discount helpers ----------------------------------

    private static ScalarValue Disc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 4 ? args[4] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], args[3], basisArg], values => DiscScalar(values[0], values[1], values[2], values[3], values[4], ctx.Uses1904DateSystem));
    }

    private static ScalarValue DiscScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue priceValue, ScalarValue redemptionValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double settlement = ToNumber(settlementValue);
        double maturity = ToNumber(maturityValue);
        double pr = ToNumber(priceValue);
        double redemption = ToNumber(redemptionValue);
        if (!double.IsFinite(settlement) || !double.IsFinite(maturity) || !double.IsFinite(pr) || !double.IsFinite(redemption))
            return ErrorValue.Num;
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        if (pr <= 0 || redemption <= 0) return ErrorValue.Num;
        if (!IsSupportedSettlementDayCount(settlement, maturity, basis, uses1904DateSystem)) return ErrorValue.Num;
        if (!TryGetFinancialDate(settlement, out DateTime sd, uses1904DateSystem) ||
            !TryGetFinancialDate(maturity, out DateTime md, uses1904DateSystem)) return ErrorValue.Num;
        if (sd >= md) return ErrorValue.Num;
        double dcf = DayCountFraction(sd, md, basis);
        if (dcf <= 0) return ErrorValue.Num;
        return NumberResult((redemption - pr) / redemption / dcf);
    }

    private static ScalarValue Intrate(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 4 ? args[4] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], args[3], basisArg], values => IntrateScalar(values[0], values[1], values[2], values[3], values[4], ctx.Uses1904DateSystem));
    }

    private static ScalarValue IntrateScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue investmentValue, ScalarValue redemptionValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double settlement = ToNumber(settlementValue);
        double maturity = ToNumber(maturityValue);
        double investment = ToNumber(investmentValue);
        double redemption = ToNumber(redemptionValue);
        if (!double.IsFinite(settlement) || !double.IsFinite(maturity) || !double.IsFinite(investment) || !double.IsFinite(redemption))
            return ErrorValue.Num;
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        if (investment <= 0 || redemption <= 0) return ErrorValue.Num;
        if (!IsSupportedSettlementDayCount(settlement, maturity, basis, uses1904DateSystem)) return ErrorValue.Num;
        if (!TryGetFinancialDate(settlement, out DateTime sd, uses1904DateSystem) ||
            !TryGetFinancialDate(maturity, out DateTime md, uses1904DateSystem)) return ErrorValue.Num;
        if (sd >= md) return ErrorValue.Num;
        double dcf = DayCountFraction(sd, md, basis);
        if (dcf <= 0) return ErrorValue.Num;
        return NumberResult((redemption - investment) / investment / dcf);
    }

    private static ScalarValue Received(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 4 ? args[4] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], args[3], basisArg], values => ReceivedScalar(values[0], values[1], values[2], values[3], values[4], ctx.Uses1904DateSystem));
    }

    private static ScalarValue ReceivedScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue investmentValue, ScalarValue discountValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double settlement = ToNumber(settlementValue);
        double maturity = ToNumber(maturityValue);
        double investment = ToNumber(investmentValue);
        double discount = ToNumber(discountValue);
        if (!double.IsFinite(settlement) || !double.IsFinite(maturity) || !double.IsFinite(investment) || !double.IsFinite(discount))
            return ErrorValue.Num;
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        if (investment <= 0 || discount <= 0) return ErrorValue.Num;
        if (!IsSupportedSettlementDayCount(settlement, maturity, basis, uses1904DateSystem)) return ErrorValue.Num;
        if (!TryGetFinancialDate(settlement, out DateTime sd, uses1904DateSystem) ||
            !TryGetFinancialDate(maturity, out DateTime md, uses1904DateSystem)) return ErrorValue.Num;
        if (sd >= md) return ErrorValue.Num;
        double dcf = DayCountFraction(sd, md, basis);
        double denom = 1 - discount * dcf;
        // Excel rejects a nonpositive discount denominator, but accepts arbitrarily small positive values.
        if (denom <= 0) return ErrorValue.Num;
        return NumberResult(investment / denom);
    }

    private static ScalarValue Accrint(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 6 ? args[6] : BlankValue.Instance;
        var calcMethodArg = args.Count > 7 ? args[7] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], args[3], args[4], args[5], basisArg, calcMethodArg], values => AccrintScalar(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7], ctx.Uses1904DateSystem));
    }

    private static ScalarValue AccrintScalar(ScalarValue issueValue, ScalarValue firstInterestValue, ScalarValue settlementValue, ScalarValue rateValue, ScalarValue parValue, ScalarValue frequencyValue, ScalarValue basisValue, ScalarValue calcMethodValue, bool uses1904DateSystem)
    {
        double issue = ToNumber(issueValue);
        double firstInterest = ToNumber(firstInterestValue);
        double settlement = ToNumber(settlementValue);
        double par = parValue is BlankValue ? 1000.0 : ToNumber(parValue); // an omitted par defaults to 1000
        double frequency = ToNumber(frequencyValue);
        double rate = ToNumber(rateValue);
        if (!double.IsFinite(issue) || !double.IsFinite(firstInterest) || !double.IsFinite(settlement) ||
            !double.IsFinite(rate) || !double.IsFinite(par) || !double.IsFinite(frequency))
            return ErrorValue.Num;
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        if (rate <= 0 || par <= 0 || frequency <= 0) return ErrorValue.Num;
        int freq = (int)Math.Truncate(frequency);
        // Excel: ACCRINT returns #NUM! for any frequency other than 1, 2 or 4 (same rule enforced by
        // every sibling bond/coupon function in this file set -- see R28-financial-functions-deep-2-2).
        if (freq != 1 && freq != 2 && freq != 4) return ErrorValue.Num;
        if (!TryGetFinancialDate(issue, out DateTime sd, uses1904DateSystem) ||
            !TryGetFinancialDate(firstInterest, out DateTime fi, uses1904DateSystem) ||
            !TryGetFinancialDate(settlement, out DateTime sett, uses1904DateSystem)) return ErrorValue.Num;
        if (sd >= sett || fi < sd) return ErrorValue.Num;
        // On an issue-aligned first-coupon schedule, Excel's FALSE method starts at the coupon period
        // immediately before first_interest, even when settlement precedes that quasi-coupon date (which
        // can produce a negative accrual). For an odd first-interest date, Excel continues to accrue from
        // issue. TRUE always uses issue as the accrual start.
        // Unlike most logical arguments, ACCRINT's calc_method refuses the text TRUE or FALSE in Excel.
        if (calcMethodValue is TextValue or DirectTextLiteralValue) return ErrorValue.Value;
        bool calcMethod = calcMethodValue is BlankValue || ToBool(calcMethodValue);
        int monthsPerPeriod = 12 / freq;
        int monthsFromIssueToFirstInterest = (fi.Year - sd.Year) * 12 + fi.Month - sd.Month;
        bool firstInterestOnIssueCouponSchedule = monthsFromIssueToFirstInterest >= monthsPerPeriod &&
            monthsFromIssueToFirstInterest % monthsPerPeriod == 0 && sd.AddMonths(monthsFromIssueToFirstInterest) == fi;
        DateTime accrualStart = calcMethod || !firstInterestOnIssueCouponSchedule
            ? sd
            : Max(sd, fi.AddMonths(-monthsPerPeriod));
        // Basis 1 (Actual/Actual) accrues on the coupon's quasi-period schedule. For a regular first
        // coupon that schedule is anchored at issue; for an odd first coupon, Excel uses the quasi-period
        // subdivision only while settlement is still inside that first period. Once settlement passes
        // first_interest, Excel uses the ordinary whole-span Actual/Actual fraction (covered separately).
        // The other bases retain their existing day-count behavior.
        bool regularFirstCoupon = sd.AddMonths(12 / freq) == fi;
        double dcf = basis == 1 && (regularFirstCoupon || sett <= fi)
            ? AccrintActualActualCouponFraction(regularFirstCoupon ? sd : fi, accrualStart, sett, freq)
            : DayCountFraction(accrualStart, sett, basis);
        return NumberResult(par * rate * dcf);
    }

    // Sum of Ai/NLi over the quasi-coupon periods (each 12/frequency months long) that overlap
    // [accrualStart, settlement], divided by frequency. The anchor is issue for a regular first coupon
    // and first_interest for an odd first coupon. Boundaries are computed directly from that anchor via
    // AddMonths(k * monthsPerPeriod), avoiding end-of-month drift from iterative date addition.
    private static double AccrintActualActualCouponFraction(DateTime couponAnchor, DateTime accrualStart, DateTime settlement, int frequency)
    {
        if (settlement == accrualStart) return 0.0;
        if (settlement < accrualStart)
            return -AccrintActualActualCouponFraction(couponAnchor, settlement, accrualStart, frequency);
        int months = 12 / frequency;
        int k = 0;

        // Odd first coupons need schedule boundaries before first_interest. Walk back from that fixed
        // anchor until the first quasi-period containing accrualStart is found.
        while (couponAnchor.AddMonths(k * months) > accrualStart) k--;
        while (couponAnchor.AddMonths((k + 1) * months) <= accrualStart) k++;

        double periods = 0.0;
        DateTime periodStart = couponAnchor.AddMonths(k * months);
        while (periodStart < settlement)
        {
            DateTime periodEnd = couponAnchor.AddMonths((k + 1) * months);
            DateTime segStart = periodStart > accrualStart ? periodStart : accrualStart;
            DateTime segEnd = periodEnd < settlement ? periodEnd : settlement;
            double normalLength = (periodEnd - periodStart).TotalDays;
            if (segEnd > segStart && normalLength > 0)
                periods += (segEnd - segStart).TotalDays / normalLength;
            k++;
            periodStart = periodEnd;
        }

        return periods / frequency;
    }

    private static ScalarValue Accrintm(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var parArg = args.Count > 3 ? args[3] : BlankValue.Instance;
        var basisArg = args.Count > 4 ? args[4] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], parArg, basisArg], values => AccrintmScalar(values[0], values[1], values[2], values[3], values[4], ctx.Uses1904DateSystem));
    }

    private static ScalarValue AccrintmScalar(ScalarValue issueValue, ScalarValue settlementValue, ScalarValue rateValue, ScalarValue parValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double issue = ToNumber(issueValue);
        double settlement = ToNumber(settlementValue);
        double rate = ToNumber(rateValue);
        double par = parValue is BlankValue ? 1000.0 : ToNumber(parValue);
        if (!double.IsFinite(issue) || !double.IsFinite(settlement) ||
            !double.IsFinite(rate) || !double.IsFinite(par))
            return ErrorValue.Num;
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        if (rate <= 0 || par <= 0) return ErrorValue.Num;
        if (!TryGetFinancialDate(issue, out DateTime issueDate, uses1904DateSystem) ||
            !TryGetFinancialDate(settlement, out DateTime settlementDate, uses1904DateSystem)) return ErrorValue.Num;
        if (issueDate >= settlementDate) return ErrorValue.Num;
        double dcf = DayCountFraction(issueDate, settlementDate, basis);
        return NumberResult(par * rate * dcf);
    }
    private static DateTime Max(DateTime a, DateTime b) => a >= b ? a : b;
}
