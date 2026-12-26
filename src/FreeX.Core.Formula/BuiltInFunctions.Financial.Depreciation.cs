using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // -- C2: Depreciation functions ---------------------------------------

    private static ScalarValue Sln(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        if (args[2] is ErrorValue e2) return e2;
        return MapScalarArgs([args[0], args[1], args[2]], values => SlnScalar(values[0], values[1], values[2]));
    }

    private static ScalarValue SlnScalar(ScalarValue costValue, ScalarValue salvageValue, ScalarValue lifeValue)
    {
        double cost = ToNumber(costValue);
        double salvage = ToNumber(salvageValue);
        return SlnScalar(cost, salvage, lifeValue);
    }

    private static ScalarValue SlnScalar(double cost, double salvage, ScalarValue lifeValue)
    {
        double life = ToNumber(lifeValue);
        if (!double.IsFinite(cost) || !double.IsFinite(salvage) || !double.IsFinite(life))
            return ErrorValue.Num;
        if (life == 0) return ErrorValue.DivByZero;
        return NumberResult((cost - salvage) / life);
    }

    private static ScalarValue Db(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        // An omitted month defaults to 12, but an explicitly empty one is 0 (and therefore #NUM!).
        var monthArg = args.Count > 4 ? args[4] : new NumberValue(12);
        return MapScalarArgs([args[0], args[1], args[2], args[3], monthArg], values => DbScalar(values[0], values[1], values[2], values[3], values[4]));
    }

    private static ScalarValue DbScalar(ScalarValue costValue, ScalarValue salvageValue, ScalarValue lifeValue, ScalarValue periodValue, ScalarValue monthValue)
    {
        double cost = ToNumber(costValue);
        double salvage = ToNumber(salvageValue);
        double life = ToNumber(lifeValue);
        double month = ToNumber(monthValue);
        return DbScalar(cost, salvage, life, periodValue, month);
    }

    private static ScalarValue DbScalar(double cost, double salvage, double life, ScalarValue periodValue, double month)
    {
        double period = ToNumber(periodValue);
        if (!double.IsFinite(cost) || !double.IsFinite(salvage) || !double.IsFinite(life) ||
            !double.IsFinite(period) || !double.IsFinite(month))
            return ErrorValue.Num;
        int ilife = (int)Math.Truncate(life), iper = (int)Math.Truncate(period);
        int imonth = (int)Math.Truncate(month);
        // Measured against Excel: a period between 0 and 1 counts as period 1; a period beyond the life is
        // #NUM! unless the first year is partial (month < 12), which adds one extra period.
        if (period > 0 && iper < 1) iper = 1;
        if (cost < 0 || salvage < 0 || life <= 0 || iper <= 0) return ErrorValue.Num;
        if (imonth < 1 || imonth > 12) return ErrorValue.Num;
        // Excel accepts a positive fractional first period even when life is below one.
        if (!(period < 1 && life < 1) && (imonth == 12 ? iper > life : iper > ilife + 1)) return ErrorValue.Num;
        if (cost == 0) return new NumberValue(0);
        // Excel's DB has no special case for salvage >= cost: it always evaluates the
        // declining-balance rate formula below, which naturally yields 0 when salvage == cost
        // and a small negative rate (i.e. a book-value increase) when salvage > cost.
        // Rate rounded to 3 decimal places. The exponent uses the RAW (untruncated) life --
        // only the period-count/loop bounds below use the truncated `ilife`.
        double rate = RoundWithExcelDigits(1 - Math.Pow(salvage / cost, 1.0 / life), 3);
        // For a subyear life, Excel treats period 1 of a partial-year DB
        // schedule as the final partial year, after the initial month slice.
        if (ilife == 0 && period >= 1 && imonth < 12)
        {
            double first = cost * rate * imonth / 12.0;
            return NumberResult((cost - first) * rate * (12 - imonth) / 12.0);
        }
        double accumulated = 0;
        double dep = 0;
        for (int p = 1; p <= iper; p++)
        {
            if (p == 1)
                dep = cost * rate * imonth / 12.0;
            else if (p <= ilife)
                dep = (cost - accumulated) * rate;
            else
                dep = (cost - accumulated) * rate * (12 - imonth) / 12.0;
            if (p < iper) accumulated += dep;
        }
        return NumberResult(dep);
    }

    private static ScalarValue Ddb(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        // An omitted factor defaults to 2, but an explicitly empty one is 0 (and therefore #NUM!).
        var factorArg = args.Count > 4 ? args[4] : new NumberValue(2);
        return MapScalarArgs([args[0], args[1], args[2], args[3], factorArg], values => DdbScalar(values[0], values[1], values[2], values[3], values[4]));
    }

    private static ScalarValue DdbScalar(ScalarValue costValue, ScalarValue salvageValue, ScalarValue lifeValue, ScalarValue periodValue, ScalarValue factorValue)
    {
        double cost = ToNumber(costValue);
        double salvage = ToNumber(salvageValue);
        double life = ToNumber(lifeValue);
        double factor = ToNumber(factorValue);
        return DdbScalar(cost, salvage, life, periodValue, factor);
    }

    private static ScalarValue DdbScalar(double cost, double salvage, double life, ScalarValue periodValue, double factor)
    {
        double period = ToNumber(periodValue);
        if (!double.IsFinite(cost) || !double.IsFinite(salvage) || !double.IsFinite(life) ||
            !double.IsFinite(period) || !double.IsFinite(factor))
            return ErrorValue.Num;
        if (cost < 0 || salvage < 0 || life <= 0 || period <= 0 || factor <= 0) return ErrorValue.Num;
        if (period > life) return ErrorValue.Num;
        // Measured against Excel: fractional periods use the continuous double-declining curve,
        // DDB(p) = D(p) - D(p - 1) with D(x) = min(cost * (1 - (1 - factor/life)^x), cost - salvage)
        // (DDB(10000,1000,5,1.5) is 3098.39), and a period below 1 is the first-period amount.
        double ratio = factor / life;
        double p = Math.Max(period, 1.0);
        double Accumulated(double x)
        {
            if (x <= 0) return 0;
            double d = ratio >= 1 ? cost : cost * (1 - Math.Pow(1 - ratio, x));
            return Math.Min(d, cost - salvage);
        }

        double dep = Accumulated(p) - Accumulated(p - 1);
        return NumberResult(Math.Max(dep, 0));
    }

    private static ScalarValue Vdb(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        // An omitted factor defaults to 2; an explicitly empty one is 0 (straight-line unless no_switch).
        var factorArg = args.Count > 5 ? args[5] : new NumberValue(2);
        var noSwitchArg = args.Count > 6 ? args[6] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], args[3], args[4], factorArg, noSwitchArg], values => VdbScalar(values[0], values[1], values[2], values[3], values[4], values[5], values[6]));
    }

    private static ScalarValue VdbScalar(ScalarValue costValue, ScalarValue salvageValue, ScalarValue lifeValue, ScalarValue startPeriodValue, ScalarValue endPeriodValue, ScalarValue factorValue, ScalarValue noSwitchValue)
    {
        double cost = ToNumber(costValue);
        double salvage = ToNumber(salvageValue);
        double life = ToNumber(lifeValue);
        double startPeriod = ToNumber(startPeriodValue);
        double factor = ToNumber(factorValue);
        bool noSwitch = noSwitchValue is not BlankValue && ToBool(noSwitchValue);
        return VdbScalar(cost, salvage, life, startPeriod, endPeriodValue, factor, noSwitch);
    }

    private static ScalarValue VdbScalar(double cost, double salvage, double life, double startPeriod, ScalarValue endPeriodValue, double factor, bool noSwitch)
    {
        double endPeriod = ToNumber(endPeriodValue);
        if (!double.IsFinite(cost) || !double.IsFinite(salvage) || !double.IsFinite(life) ||
            !double.IsFinite(startPeriod) || !double.IsFinite(endPeriod) || !double.IsFinite(factor))
            return ErrorValue.Num;
        if (cost < 0 || salvage < 0 || life <= 0 || startPeriod < 0 || endPeriod < startPeriod || factor < 0)
            return ErrorValue.Num;
        if (endPeriod > life) return ErrorValue.Num;

        // For a fractional start and an end in the first period, Excel's
        // switching VDB first reduces the book value by the elapsed fraction.
        // It then calculates the remaining fraction using that book value.
        if (!noSwitch && cost >= salvage && life >= 1 &&
            startPeriod > 0 && startPeriod < endPeriod && endPeriod <= 1)
        {
            double firstDep = Math.Min(Math.Max(cost * factor / life, (cost - salvage) / life), cost - salvage);
            double bookAtStart = cost - firstDep * startPeriod;
            double remainingDep = Math.Min(
                Math.Max(bookAtStart * factor / life, (bookAtStart - salvage) / (life - startPeriod)),
                bookAtStart - salvage);
            return NumberResult(remainingDep * (endPeriod - startPeriod));
        }

        double totalDep = 0;
        double bookValue = cost;
        // Simulate depreciation sequentially from period 0 (not from startPeriod), so that
        // bookValue at the start of startPeriod correctly reflects every period depreciated
        // before it. Only the portion of each period's depreciation that overlaps
        // [startPeriod, endPeriod) is added to the running total; book value is still reduced
        // by the period's FULL depreciation regardless of whether it falls inside that window.
        double currentPeriod = 0;
        while (currentPeriod < endPeriod)
        {
            double periodEnd = Math.Min(Math.Ceiling(currentPeriod + 1e-10), endPeriod);
            double fraction = periodEnd - currentPeriod;
            int p = (int)Math.Floor(currentPeriod + 1e-10);
            double ddbDep = bookValue * factor / life;
            double slnDep = (bookValue - salvage) / (life - p);
            double dep = !noSwitch && slnDep > ddbDep ? slnDep : ddbDep;
            dep = Math.Min(dep, bookValue - salvage); // negative when salvage exceeds cost (Excel: -2000)
            double partialDep = dep * fraction;
            double overlapStart = Math.Max(currentPeriod, startPeriod);
            double overlapLength = Math.Max(0, periodEnd - overlapStart);
            totalDep += dep * overlapLength;
            bookValue -= partialDep;
            currentPeriod = periodEnd;
        }
        return NumberResult(totalDep);
    }

    private static ScalarValue Syd(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        return MapScalarArgs([args[0], args[1], args[2], args[3]], values => SydScalar(values[0], values[1], values[2], values[3]));
    }

    private static ScalarValue SydScalar(ScalarValue costValue, ScalarValue salvageValue, ScalarValue lifeValue, ScalarValue periodValue)
    {
        double cost = ToNumber(costValue);
        double salvage = ToNumber(salvageValue);
        double life = ToNumber(lifeValue);
        return SydScalar(cost, salvage, life, periodValue);
    }

    private static ScalarValue SydScalar(double cost, double salvage, double life, ScalarValue periodValue)
    {
        double per = ToNumber(periodValue);
        if (!double.IsFinite(cost) || !double.IsFinite(salvage) || !double.IsFinite(life) || !double.IsFinite(per))
            return ErrorValue.Num;
        if (life <= 0 || per <= 0 || per > life) return ErrorValue.Num;
        double result = (cost - salvage) * (life - per + 1) / (life * (life + 1) / 2.0);
        return NumberResult(result);
    }

    private static ScalarValue Amordegrc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 6 ? args[6] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], args[3], args[4], args[5], basisArg], values => AmordegrcScalar(values[0], values[1], values[2], values[3], values[4], values[5], values[6], ctx.Uses1904DateSystem));
    }

    private static ScalarValue AmordegrcScalar(ScalarValue costValue, ScalarValue datePurchasedValue, ScalarValue firstPeriodValue, ScalarValue salvageValue, ScalarValue periodValue, ScalarValue rateValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        // Unlike YEARFRAC/ACCRINT/PRICE, Excel's AMORDEGRC rejects basis 2 (Actual/360) with
        // #NUM! -- it only accepts 0 (30/360 US), 1 (Actual/actual), 3 (Actual/365) and
        // 4 (30/360 European).
        if (basis == 2) return ErrorValue.Num;
        double cost = ToNumber(costValue);
        double datePurchased = ToNumber(datePurchasedValue);
        double firstPeriod = ToNumber(firstPeriodValue);
        double salvage = ToNumber(salvageValue);
        double rate = ToNumber(rateValue);
        return AmordegrcScalar(cost, datePurchased, firstPeriod, salvage, periodValue, rate, basis, uses1904DateSystem);
    }

    private static ScalarValue AmordegrcScalar(double cost, double datePurchased, double firstPeriod, double salvage, ScalarValue periodValue, double rate, int basis, bool uses1904DateSystem)
    {
        double period = ToNumber(periodValue);
        if (!double.IsFinite(cost) || !double.IsFinite(salvage) || !double.IsFinite(rate) || !double.IsFinite(period))
            return ErrorValue.Num;
        if (cost <= 0 || salvage < 0 || rate <= 0 || period < 0) return ErrorValue.Num;

        double life = 1.0 / rate;
        double coeff;
        if (life < 3) coeff = 1.0;
        else if (life < 5) coeff = 1.5;
        else if (life <= 6) coeff = 2.0;
        else coeff = 2.5;

        double depRate = rate * coeff;
        if (!TryGetFinancialDate(datePurchased, out DateTime dp, uses1904DateSystem) ||
            !TryGetFinancialDate(firstPeriod, out DateTime fp, uses1904DateSystem)) return ErrorValue.Num;
        double firstFrac = DayCountFraction(dp, fp, basis);

        // Excel's AMORDEGRC rounds each period's depreciation to a whole currency unit
        // (ROUND(...,0)) before subtracting it from the running book value, and applies a
        // "tail" rule: once the running remaining basis (book value less salvage) would go
        // negative, the depreciation for the final requested period is 50% of the current
        // book value rather than the full declining-balance amount.
        double bookValue = cost;
        double nRate = Math.Round(bookValue * depRate * firstFrac, 0, MidpointRounding.AwayFromZero);
        bookValue -= nRate;
        double rest = bookValue - salvage;

        int iper = (int)Math.Truncate(period);
        double result = nRate;
        for (int i = 0; i < iper; i++)
        {
            nRate = Math.Round(depRate * bookValue, 0, MidpointRounding.AwayFromZero);
            rest -= nRate;
            if (rest < 0)
            {
                int remaining = iper - i;
                result = remaining is 0 or 1
                    ? Math.Round(bookValue * 0.5, 0, MidpointRounding.AwayFromZero)
                    : 0;
                return NumberResult(result);
            }
            bookValue -= nRate;
            result = nRate;
            // Once a period's rounded depreciation underflows to exactly zero, book value no
            // longer changes, so every remaining period recomputes the identical zero forever
            // (and `rest` can never cross below zero to trigger the early-return above). Without
            // this check a huge-but-legal `period` (e.g. 500,000,000) forces the loop to spin for
            // the full remaining iteration count doing nothing; breaking here is exactly
            // equivalent to letting the loop run to completion, since `result` would still be 0.
            if (nRate == 0)
                return NumberResult(0);
        }
        return NumberResult(result);
    }

    private static ScalarValue Amorlinc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 6 ? args[6] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], args[3], args[4], args[5], basisArg], values => AmorlincScalar(values[0], values[1], values[2], values[3], values[4], values[5], values[6], ctx.Uses1904DateSystem));
    }

    private static ScalarValue AmorlincScalar(ScalarValue costValue, ScalarValue datePurchasedValue, ScalarValue firstPeriodValue, ScalarValue salvageValue, ScalarValue periodValue, ScalarValue rateValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        // Unlike YEARFRAC/ACCRINT/PRICE, Excel's AMORLINC rejects basis 2 (Actual/360) with
        // #NUM! -- it only accepts 0 (30/360 US), 1 (Actual/actual), 3 (Actual/365) and
        // 4 (30/360 European).
        if (basis == 2) return ErrorValue.Num;
        double cost = ToNumber(costValue);
        double datePurchased = ToNumber(datePurchasedValue);
        double firstPeriod = ToNumber(firstPeriodValue);
        double salvage = ToNumber(salvageValue);
        double rate = ToNumber(rateValue);
        return AmorlincScalar(cost, datePurchased, firstPeriod, salvage, periodValue, rate, basis, uses1904DateSystem);
    }

    private static ScalarValue AmorlincScalar(double cost, double datePurchased, double firstPeriod, double salvage, ScalarValue periodValue, double rate, int basis, bool uses1904DateSystem)
    {
        double period = ToNumber(periodValue);
        if (!double.IsFinite(cost) || !double.IsFinite(salvage) || !double.IsFinite(rate) || !double.IsFinite(period))
            return ErrorValue.Num;
        if (cost <= 0 || salvage < 0 || rate <= 0 || period < 0) return ErrorValue.Num;
        if (!TryGetFinancialDate(datePurchased, out DateTime dp, uses1904DateSystem) ||
            !TryGetFinancialDate(firstPeriod, out DateTime fp, uses1904DateSystem)) return ErrorValue.Num;
        double firstFrac = DayCountFraction(dp, fp, basis);
        double annualDep = cost * rate;
        double bookValue = cost;
        int iper = (int)Math.Truncate(period);
        for (int p = 0; p <= iper; p++)
        {
            double dep = p == 0 ? annualDep * firstFrac : annualDep;
            dep = Math.Max(0, Math.Min(dep, bookValue - salvage));
            if (p < iper)
            {
                bookValue -= dep;
                // Once book value has been driven down to the salvage floor, `dep` is pinned at
                // exactly 0 and book value stops changing, so every later period -- including
                // whichever one turns out to be the final `iper`th period, however far off that
                // is -- is provably also 0. Returning here avoids an unbounded loop for a
                // huge-but-legal `period` (e.g. 500,000,000) without altering the result.
                if (dep <= 0)
                    return NumberResult(0);
            }
            else
                return NumberResult(dep);
        }
        return NumberResult(0);
    }
}
