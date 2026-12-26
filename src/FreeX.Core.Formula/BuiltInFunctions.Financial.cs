using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // ═══════════════════════════════════════════════════════════════════
    // Phase C  –  Financial functions
    // ═══════════════════════════════════════════════════════════════════

    // ── Private helpers ─────────────────────────────────────────────────

    private static DateTime SerialToDate(double serial, bool uses1904DateSystem = false) =>
        ExcelDateSystem.SerialToDate(serial, uses1904DateSystem);

    private static bool TryGetFinancialDate(double serial, out DateTime date, bool uses1904DateSystem = false)
    {
        date = default;
        if (!double.IsFinite(serial) || serial < 0)
            return false;
        // Financial date arguments are truncated to whole Excel serial days before validation.
        return ExcelDateSystem.TrySerialToDate(Math.Floor(serial), uses1904DateSystem, out date);
    }

    private static double DateToSerial(DateTime d, bool uses1904DateSystem = false) =>
        ExcelDateSystem.DateToSerial(d, uses1904DateSystem);

    private static bool IsExcelFakeLeapDay(ScalarValue value)
    {
        if (value is ErrorValue) return false;
        double serial = ToNumber(value);
        return double.IsFinite(serial) && Math.Abs(serial - 60) < 1e-10;
    }

    private static bool IsExcelZeroDate(ScalarValue value)
    {
        if (value is ErrorValue) return false;
        double serial = ToNumber(value);
        return double.IsFinite(serial) && serial >= 0 && serial < 1;
    }

    // True Actual/Actual (Excel basis 1) day-count fraction: the span between d1 and d2
    // is split at each calendar-year boundary, and each segment's actual day count is
    // weighted by that calendar year's actual length (365 or 366). This must NOT be
    // implemented as "totalDays / averageYearLength" — for a cross-year span, dividing
    // by an average year length derived from the same total days algebraically collapses
    // to the bare integer year difference (days / (days/years) == years), losing all
    // sub-year precision. See R20-financial-functions-1.
    private static double ActualActualDayCountFraction(DateTime d1, DateTime d2)
    {
        if (d1 == d2) return 0.0;
        bool negative = d1 > d2;
        DateTime start = negative ? d2 : d1;
        DateTime end = negative ? d1 : d2;

        double total = 0.0;
        DateTime cursor = start;
        while (cursor < end)
        {
            // The final representable year has no following January 1.
            DateTime yearEnd = cursor.Year == 9999 ? end : new DateTime(cursor.Year + 1, 1, 1);
            DateTime segmentEnd = yearEnd < end ? yearEnd : end;
            double yearLength = DateTime.IsLeapYear(cursor.Year) ? 366.0 : 365.0;
            total += (segmentEnd - cursor).TotalDays / yearLength;
            cursor = segmentEnd;
        }

        return negative ? -total : total;
    }

    private static double DayCountFraction(DateTime d1, DateTime d2, int basis)
    {
        switch (basis)
        {
            case 0: // US 30/360 (NASD)
                return Days30360UsCoupon(d1, d2) / 360.0;
            case 1: return ActualActualDayCountFraction(d1, d2);
            case 2: return (d2 - d1).TotalDays / 360.0;
            case 3: return (d2 - d1).TotalDays / 365.0;
            case 4: // European 30/360
                return Days30360European(d1, d2) / 360.0;
            default: return (d2 - d1).TotalDays / 365.0;
        }
    }

    private static double Days30360Us(DateTime d1, DateTime d2)
    {
        int y1 = d1.Year, m1 = d1.Month, dd1 = d1.Day;
        int y2 = d2.Year, m2 = d2.Month, dd2 = d2.Day;
        if (dd2 == 31 && dd1 >= 30) dd2 = 30;
        if (dd1 == 31) dd1 = 30;
        return (y2 - y1) * 360 + (m2 - m1) * 30 + (dd2 - dd1);
    }

    private static double Days30360European(DateTime d1, DateTime d2)
    {
        int y1 = d1.Year, m1 = d1.Month, dd1 = d1.Day;
        int y2 = d2.Year, m2 = d2.Month, dd2 = d2.Day;
        if (dd1 == 31) dd1 = 30;
        if (dd2 == 31) dd2 = 30;
        return (y2 - y1) * 360 + (m2 - m1) * 30 + (dd2 - dd1);
    }

    /// <summary>
    /// The 30/360 US count Excel's coupon functions use (measured against Excel over a month-end grid, 513 of
    /// 513 cases): a last-day-of-February start counts as day 30, the end day 31 only drops to 30 when the
    /// ORIGINAL start day was 30 or 31 (so Feb-29 to Mar-31 is 31 days, not 30), and two last-day-of-February
    /// dates are zero days apart.
    /// </summary>
    private static double Days30360UsCoupon(DateTime d1, DateTime d2)
    {
        int y1 = d1.Year, m1 = d1.Month, a = d1.Day;
        int y2 = d2.Year, m2 = d2.Month, b = d2.Day;
        bool d1LastFeb = m1 == 2 && a == DateTime.DaysInMonth(y1, 2);
        bool d2LastFeb = m2 == 2 && b == DateTime.DaysInMonth(y2, 2);
        if (d1LastFeb && d2LastFeb) b = 30;
        if (b == 31 && a >= 30) b = 30;
        if (a == 31) a = 30;
        else if (d1LastFeb) a = 30;
        return (y2 - y1) * 360 + (m2 - m1) * 30 + (b - a);
    }

    /// <summary>
    /// Days in the scheduled coupon period E that Excel's bond functions use for basis 1, a fixed
    /// 365/frequency for basis 3 and 360/frequency otherwise.
    /// </summary>
    private static double ExcelCouponPeriodDays(DateTime pcd, DateTime ncd, int frequency, int basis)
    {
        if (basis == 1) return (ncd - pcd).TotalDays;
        if (basis == 3) return 365.0 / frequency;
        return 360.0 / frequency;
    }

    /// <summary>
    /// COUPDAYS basis 1 follows Excel's period count from the prior coupon date plus the coupon
    /// interval, even when the maturity-anchored schedule's next date has a different day of month.
    /// </summary>
    private static double ExcelCoupdaysPeriodDays(DateTime pcd, int frequency, int basis)
    {
        if (basis == 1) return (pcd.AddMonths(12 / frequency) - pcd).TotalDays;
        return ExcelCouponPeriodDays(pcd, pcd.AddMonths(12 / frequency), frequency, basis);
    }

    /// <summary>Days from the previous coupon date to settlement (A in Excel's PRICE/DURATION formulas).</summary>
    private static double ExcelCouponDaysSincePrevious(DateTime pcd, DateTime settlement, int basis) => basis switch
    {
        0 => Days30360UsCoupon(pcd, settlement),
        4 => Days30360European(pcd, settlement),
        _ => (settlement - pcd).TotalDays,
    };

    /// <summary>
    /// Day count between two dates per the coupon-day-count-basis rules used by
    /// COUPDAYBS/COUPDAYSNC (30/360 for bases 0 and 4, actual calendar days otherwise).
    /// </summary>
    private static double CouponDayCount(DateTime d1, DateTime d2, int basis)
    {
        return basis switch
        {
            0 => Days30360Us(d1, d2),
            4 => Days30360European(d1, d2),
            _ => (d2 - d1).TotalDays,
        };
    }

    private static bool TryGetFinancialBasis(IReadOnlyList<ScalarValue> args, int index, out int basis)
    {
        basis = 0;
        if (args.Count <= index || args[index] is BlankValue) return true;

        return TryGetFinancialBasis(args[index], out basis);
    }

    private static bool TryGetFinancialBasis(ScalarValue value, out int basis)
    {
        basis = 0;
        if (value is BlankValue) return true;

        double rawBasis = ToNumber(value);
        if (!double.IsFinite(rawBasis)) return false;
        basis = (int)Math.Truncate(rawBasis);
        return basis is >= 0 and <= 4;
    }

    // Walk backward from the ORIGINAL maturity by increasing multiples of `months`,
    // rather than repeatedly calling AddMonths on the shrinking result -- the latter
    // compounds .NET's day-of-month clamp (e.g. Aug-31 -> Feb-29 -> Aug-29) for
    // month-end maturities whose schedule crosses February. Each schedule candidate
    // (both the one before settlement and the one after) is derived from `maturity`
    // directly so no candidate ever inherits another candidate's clamped day.
    private static (DateTime Pcd, DateTime Ncd) CouponDatesAround(DateTime settlement, DateTime maturity, int frequency)
    {
        int months = 12 / frequency;
        int k = 0;
        DateTime prev = maturity;
        while (prev > settlement)
        {
            k++;
            prev = CouponScheduleDate(maturity, k * months);
        }
        DateTime next = CouponScheduleDate(maturity, (k - 1) * months);
        return (prev, next);
    }

    // Excel (verified through COM) keeps a month-end maturity on month ends for the whole coupon schedule:
    // COUPPCD(1/15/2020, 6/30/2025, 2) is 12/31/2019 and COUPNCD(1/31/2020, 2/28/2025, 2) is 2/29/2020.
    private static DateTime CouponScheduleDate(DateTime maturity, int monthsBack)
    {
        var shifted = maturity.AddMonths(-monthsBack);
        return maturity.Day == DateTime.DaysInMonth(maturity.Year, maturity.Month)
            ? new DateTime(shifted.Year, shifted.Month, DateTime.DaysInMonth(shifted.Year, shifted.Month))
            : shifted;
    }

    private static DateTime CouponDateBefore(DateTime settlement, DateTime maturity, int frequency)
        => CouponDatesAround(settlement, maturity, frequency).Pcd;

    private static DateTime CouponDateAfter(DateTime settlement, DateTime maturity, int frequency)
        => CouponDatesAround(settlement, maturity, frequency).Ncd;

    // ── Odd coupon period functions ──────────────────────────────────────

    private static ScalarValue Oddfprice(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        // Odd first period: settlement, maturity, issue, first_coupon, rate, yld, redemption, frequency, [basis]
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 8 ? args[8] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], args[3], args[4], args[5], args[6], args[7], basisArg],
            values => OddfpriceScalar(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7], values[8], ctx.Uses1904DateSystem));
    }

    private static ScalarValue OddfpriceScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue issueValue, ScalarValue firstCouponValue, ScalarValue rateValue, ScalarValue yieldValue, ScalarValue redemptionValue, ScalarValue frequencyValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double settlement = ToNumber(settlementValue);
        double maturity = ToNumber(maturityValue);
        double issue = ToNumber(issueValue);
        double firstCoupon = ToNumber(firstCouponValue);
        double rate = ToNumber(rateValue);
        double redemption = ToNumber(redemptionValue);
        int frequency = (int)Math.Truncate(ToNumber(frequencyValue));
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        return OddfpriceScalar(settlement, maturity, issue, firstCoupon, rate, yieldValue, redemption, frequency, basis, uses1904DateSystem);
    }

    private static ScalarValue OddfpriceScalar(double settlement, double maturity, double issue, double firstCoupon, double rate, ScalarValue yieldValue, double redemption, int frequency, int basis, bool uses1904DateSystem)
    {
        double yld = ToNumber(yieldValue);
        if (!double.IsFinite(settlement) || !double.IsFinite(maturity) || !double.IsFinite(issue) ||
            !double.IsFinite(firstCoupon) || !double.IsFinite(rate) || !double.IsFinite(yld) ||
            !double.IsFinite(redemption))
            return ErrorValue.Num;
        if (rate < 0 || yld < 0 || redemption <= 0) return ErrorValue.Num;
        if (frequency != 1 && frequency != 2 && frequency != 4) return ErrorValue.Num;
        if (basis < 0 || basis > 4) return ErrorValue.Num;
        if (!TryGetFinancialDate(settlement, out DateTime sd, uses1904DateSystem) ||
            !TryGetFinancialDate(maturity, out DateTime md, uses1904DateSystem) ||
            !TryGetFinancialDate(issue, out DateTime id, uses1904DateSystem) ||
            !TryGetFinancialDate(firstCoupon, out DateTime fcd, uses1904DateSystem)) return ErrorValue.Num;
        if (!(md > fcd && fcd > sd && sd > id)) return ErrorValue.Num;
        double price = OddFirstPrice(id, sd, md, fcd, rate, yld, redemption, frequency, basis);
        return NumberResult(price);
    }

    private static ScalarValue Oddfyield(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        // settlement, maturity, issue, first_coupon, rate, pr, redemption, frequency, [basis]
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 8 ? args[8] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], args[3], args[4], args[5], args[6], args[7], basisArg],
            values => OddfyieldScalar(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7], values[8], ctx.Uses1904DateSystem));
    }

    private static ScalarValue OddfyieldScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue issueValue, ScalarValue firstCouponValue, ScalarValue rateValue, ScalarValue priceValue, ScalarValue redemptionValue, ScalarValue frequencyValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double settlement = ToNumber(settlementValue);
        double maturity = ToNumber(maturityValue);
        double issue = ToNumber(issueValue);
        double firstCoupon = ToNumber(firstCouponValue);
        double rate = ToNumber(rateValue);
        double redemption = ToNumber(redemptionValue);
        int frequency = (int)Math.Truncate(ToNumber(frequencyValue));
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        return OddfyieldScalar(settlement, maturity, issue, firstCoupon, rate, priceValue, redemption, frequency, basis, uses1904DateSystem);
    }

    private static ScalarValue OddfyieldScalar(double settlement, double maturity, double issue, double firstCoupon, double rate, ScalarValue priceValue, double redemption, int frequency, int basis, bool uses1904DateSystem)
    {
        double pr = ToNumber(priceValue);
        if (!double.IsFinite(settlement) || !double.IsFinite(maturity) || !double.IsFinite(issue) ||
            !double.IsFinite(firstCoupon) || !double.IsFinite(rate) || !double.IsFinite(pr) ||
            !double.IsFinite(redemption))
            return ErrorValue.Num;
        if (rate < 0 || pr <= 0 || redemption <= 0) return ErrorValue.Num;
        if (frequency != 1 && frequency != 2 && frequency != 4) return ErrorValue.Num;
        if (basis < 0 || basis > 4) return ErrorValue.Num;
        if (!TryGetFinancialDate(settlement, out DateTime sd, uses1904DateSystem) ||
            !TryGetFinancialDate(maturity, out DateTime md, uses1904DateSystem) ||
            !TryGetFinancialDate(issue, out DateTime id, uses1904DateSystem) ||
            !TryGetFinancialDate(firstCoupon, out DateTime fcd, uses1904DateSystem)) return ErrorValue.Num;
        if (!(md > fcd && fcd > sd && sd > id)) return ErrorValue.Num;

        double y = 0.1;
        for (int iter = 0; iter < 200; iter++)
        {
            double p = OddFirstPrice(id, sd, md, fcd, rate, y, redemption, frequency, basis);
            double dy = 1e-6;
            double dp = (OddFirstPrice(id, sd, md, fcd, rate, y + dy, redemption, frequency, basis) - p) / dy;
            if (Math.Abs(dp) < 1e-14) break;
            double delta = (p - pr) / dp;
            y -= delta;
            if (y < -0.999) y = -0.999;
            if (Math.Abs(delta) < 1e-10) break;
        }
        return NumberResult(y);
    }

    private static ScalarValue Oddlprice(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        // settlement, maturity, last_interest, rate, yld, redemption, frequency, [basis]
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 7 ? args[7] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], args[3], args[4], args[5], args[6], basisArg],
            values => OddlpriceScalar(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7], ctx.Uses1904DateSystem));
    }

    private static ScalarValue OddlpriceScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue lastInterestValue, ScalarValue rateValue, ScalarValue yieldValue, ScalarValue redemptionValue, ScalarValue frequencyValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double settlement = ToNumber(settlementValue);
        double maturity = ToNumber(maturityValue);
        double lastInterest = ToNumber(lastInterestValue);
        double rate = ToNumber(rateValue);
        double redemption = ToNumber(redemptionValue);
        int frequency = (int)Math.Truncate(ToNumber(frequencyValue));
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        return OddlpriceScalar(settlement, maturity, lastInterest, rate, yieldValue, redemption, frequency, basis, uses1904DateSystem);
    }

    private static ScalarValue OddlpriceScalar(double settlement, double maturity, double lastInterest, double rate, ScalarValue yieldValue, double redemption, int frequency, int basis, bool uses1904DateSystem)
    {
        double yld = ToNumber(yieldValue);
        if (!double.IsFinite(settlement) || !double.IsFinite(maturity) || !double.IsFinite(lastInterest) ||
            !double.IsFinite(rate) || !double.IsFinite(yld) || !double.IsFinite(redemption))
            return ErrorValue.Num;
        if (rate < 0 || yld < 0 || redemption <= 0) return ErrorValue.Num;
        if (frequency != 1 && frequency != 2 && frequency != 4) return ErrorValue.Num;
        if (basis < 0 || basis > 4) return ErrorValue.Num;
        if (!TryGetFinancialDate(settlement, out DateTime sd, uses1904DateSystem) ||
            !TryGetFinancialDate(maturity, out DateTime md, uses1904DateSystem) ||
            !TryGetFinancialDate(lastInterest, out DateTime li, uses1904DateSystem)) return ErrorValue.Num;
        if (!(md > sd && sd > li)) return ErrorValue.Num;
        return NumberResult(OddLastPrice(li, sd, md, rate, yld, redemption, frequency, basis));
    }

    private static ScalarValue Oddlyield(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        // settlement, maturity, last_interest, rate, pr, redemption, frequency, [basis]
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 7 ? args[7] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], args[3], args[4], args[5], args[6], basisArg],
            values => OddlyieldScalar(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7], ctx.Uses1904DateSystem));
    }

    private static ScalarValue OddlyieldScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue lastInterestValue, ScalarValue rateValue, ScalarValue priceValue, ScalarValue redemptionValue, ScalarValue frequencyValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double settlement = ToNumber(settlementValue);
        double maturity = ToNumber(maturityValue);
        double lastInterest = ToNumber(lastInterestValue);
        double rate = ToNumber(rateValue);
        double redemption = ToNumber(redemptionValue);
        int frequency = (int)Math.Truncate(ToNumber(frequencyValue));
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        return OddlyieldScalar(settlement, maturity, lastInterest, rate, priceValue, redemption, frequency, basis, uses1904DateSystem);
    }

    private static ScalarValue OddlyieldScalar(double settlement, double maturity, double lastInterest, double rate, ScalarValue priceValue, double redemption, int frequency, int basis, bool uses1904DateSystem)
    {
        double pr = ToNumber(priceValue);
        if (!double.IsFinite(settlement) || !double.IsFinite(maturity) || !double.IsFinite(lastInterest) ||
            !double.IsFinite(rate) || !double.IsFinite(pr) || !double.IsFinite(redemption))
            return ErrorValue.Num;
        if (rate < 0 || pr <= 0 || redemption <= 0) return ErrorValue.Num;
        if (frequency != 1 && frequency != 2 && frequency != 4) return ErrorValue.Num;
        if (basis < 0 || basis > 4) return ErrorValue.Num;
        if (!TryGetFinancialDate(settlement, out DateTime sd, uses1904DateSystem) ||
            !TryGetFinancialDate(maturity, out DateTime md, uses1904DateSystem) ||
            !TryGetFinancialDate(lastInterest, out DateTime li, uses1904DateSystem)) return ErrorValue.Num;
        if (!(md > sd && sd > li)) return ErrorValue.Num;

        double daysInCoupon = CouponPeriodDays(li, frequency, basis);
        double accruedPeriods = FinancialDays(li, sd, basis) / daysInCoupon;
        double remainingPeriods = FinancialDays(sd, md, basis) / daysInCoupon;
        double oddCouponPeriods = FinancialDays(li, md, basis) / daysInCoupon;
        double couponAmt = rate / frequency * redemption;
        double numerator = redemption + couponAmt * oddCouponPeriods;
        double denominator = pr + couponAmt * accruedPeriods;
        if (Math.Abs(remainingPeriods) < 1e-14 || Math.Abs(denominator) < 1e-14) return ErrorValue.DivByZero;
        double y = (numerator / denominator - 1) / remainingPeriods * frequency;
        return NumberResult(y);
    }

    private static double OddFirstPrice(DateTime issue, DateTime settlement, DateTime maturity, DateTime firstCoupon,
        double rate, double yld, double redemption, int frequency, int basis)
    {
        int months = 12 / frequency;
        DateTime previousCoupon = firstCoupon.AddMonths(-months);
        double daysInCoupon = CouponPeriodDays(previousCoupon, frequency, basis);
        double accrued = FinancialDays(issue, settlement, basis) / daysInCoupon;
        double firstCouponPeriods = FinancialDays(issue, firstCoupon, basis) / daysInCoupon;
        double periodsToFirstCoupon = FinancialDays(settlement, firstCoupon, basis) / daysInCoupon;
        double couponAmt = rate / frequency * redemption;
        double yieldPerPeriod = yld / frequency;

        double price = couponAmt * firstCouponPeriods / Math.Pow(1 + yieldPerPeriod, periodsToFirstCoupon);
        // Anchor each remaining coupon-period candidate off the ORIGINAL maturity, not off the
        // shrinking loop date, to avoid compounding .NET's day-of-month clamp for month-end
        // maturities whose schedule crosses a shorter month (same fix as Coupnum/Duration in
        // BuiltInFunctions.Financial.Coupons.cs / BuiltInFunctions.Financial.Bonds.cs). Without
        // this, the last generated date can drift away from `maturity` and never compare equal
        // to it, silently dropping the redemption below.
        int periodCount = 0;
        DateTime probe = maturity;
        while (probe > firstCoupon) { periodCount++; probe = maturity.AddMonths(-periodCount * months); }
        for (int k = 1; k <= periodCount; k++)
        {
            DateTime d = maturity.AddMonths(-(periodCount - k) * months);
            double cash = couponAmt;
            if (d == maturity)
                cash += redemption;
            price += cash / Math.Pow(1 + yieldPerPeriod, k + periodsToFirstCoupon);
        }
        return price - couponAmt * accrued;
    }

    private static double OddLastPrice(DateTime lastInterest, DateTime settlement, DateTime maturity,
        double rate, double yld, double redemption, int frequency, int basis)
    {
        double daysInCoupon = CouponPeriodDays(lastInterest, frequency, basis);
        double accruedPeriods = FinancialDays(lastInterest, settlement, basis) / daysInCoupon;
        double remainingPeriods = FinancialDays(settlement, maturity, basis) / daysInCoupon;
        double oddCouponPeriods = FinancialDays(lastInterest, maturity, basis) / daysInCoupon;
        double couponAmt = rate / frequency * redemption;
        if (Math.Abs(remainingPeriods) < 1e-14) return double.NaN;
        double y = yld / frequency;
        return (redemption + couponAmt * oddCouponPeriods) / (1 + remainingPeriods * y)
             - couponAmt * accruedPeriods;
    }

    private static double CouponPeriodDays(DateTime periodStart, int frequency, int basis)
    {
        // Bases 0, 2 and 4 all fix the coupon-period length E at 360/frequency (a 360-day
        // year), and basis 3 fixes it at 365/frequency -- the same conventions already used
        // by COUPDAYS (BuiltInFunctions.Financial.Coupons.cs) and PRICE/YIELD/DURATION's
        // CouponPeriodDayCount (BuiltInFunctions.Financial.Bonds.cs) -- unlike FinancialDays'
        // basis 1/2/3 branches below, which measure *elapsed* actual days between two given
        // dates (used for the accrued/remaining-period numerators). Only basis 1 (Actual/Actual)
        // leaves E as the actual elapsed days of the nominal period.
        if (basis == 3) return 365.0 / frequency;
        if (basis is 0 or 2 or 4) return 360.0 / frequency;
        return FinancialDays(periodStart, periodStart.AddMonths(12 / frequency), basis);
    }

    private static double FinancialDays(DateTime d1, DateTime d2, int basis)
    {
        return basis switch
        {
            0 => Days360Us(d1, d2),
            1 => (d2 - d1).TotalDays,
            2 => (d2 - d1).TotalDays,
            3 => (d2 - d1).TotalDays,
            4 => Days360European(d1, d2),
            _ => (d2 - d1).TotalDays
        };
    }

    private static double Days360Us(DateTime d1, DateTime d2)
    {
        int y1 = d1.Year, m1 = d1.Month, dd1 = d1.Day;
        int y2 = d2.Year, m2 = d2.Month, dd2 = d2.Day;
        if (dd2 == 31 && dd1 >= 30) dd2 = 30;
        if (dd1 == 31) dd1 = 30;
        return (y2 - y1) * 360 + (m2 - m1) * 30 + (dd2 - dd1);
    }

    private static double Days360European(DateTime d1, DateTime d2)
    {
        int y1 = d1.Year, m1 = d1.Month, dd1 = d1.Day;
        int y2 = d2.Year, m2 = d2.Month, dd2 = d2.Day;
        if (dd1 == 31) dd1 = 30;
        if (dd2 == 31) dd2 = 30;
        return (y2 - y1) * 360 + (m2 - m1) * 30 + (dd2 - dd1);
    }

}

