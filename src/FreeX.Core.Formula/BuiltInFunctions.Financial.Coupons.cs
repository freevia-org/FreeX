using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // -- Coupon date functions --------------------------------------------

    private static ScalarValue Coupdaybs(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 3 ? args[3] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], basisArg], values => CoupdaybsScalar(values[0], values[1], values[2], values[3], ctx.Uses1904DateSystem));
    }

    private static ScalarValue CoupdaybsScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue frequencyValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double maturity = ToNumber(maturityValue);
        int frequency = (int)Math.Truncate(ToNumber(frequencyValue));
        if (frequency != 1 && frequency != 2 && frequency != 4) return ErrorValue.Num;
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        double settlement = ToNumber(settlementValue);
        if (!ExcelDateSystem.TrySerialToDate(settlement, uses1904DateSystem, out DateTime sd) ||
            !ExcelDateSystem.TrySerialToDate(maturity, uses1904DateSystem, out DateTime md)) return ErrorValue.Num;
        if (sd >= md) return ErrorValue.Num;
        DateTime pcd = CouponDateBefore(sd, md, frequency);
        return NumberResult(ExcelCouponDaysSincePrevious(pcd, sd, basis));
    }

    private static ScalarValue Coupdays(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 3 ? args[3] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], basisArg], values => CoupdaysScalar(values[0], values[1], values[2], values[3], ctx.Uses1904DateSystem));
    }

    private static ScalarValue CoupdaysScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue frequencyValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double maturity = ToNumber(maturityValue);
        int frequency = (int)Math.Truncate(ToNumber(frequencyValue));
        if (frequency != 1 && frequency != 2 && frequency != 4) return ErrorValue.Num;
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        double settlement = ToNumber(settlementValue);
        if (!ExcelDateSystem.TrySerialToDate(settlement, uses1904DateSystem, out DateTime sd) ||
            !ExcelDateSystem.TrySerialToDate(maturity, uses1904DateSystem, out DateTime md)) return ErrorValue.Num;
        if (sd >= md) return ErrorValue.Num;
        DateTime pcd = CouponDateBefore(sd, md, frequency);
        return NumberResult(ExcelCoupdaysPeriodDays(pcd, frequency, basis));
    }

    private static ScalarValue Coupdaysnc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 3 ? args[3] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], basisArg], values => CoupdaysncScalar(values[0], values[1], values[2], values[3], ctx.Uses1904DateSystem));
    }

    private static ScalarValue CoupdaysncScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue frequencyValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double maturity = ToNumber(maturityValue);
        int frequency = (int)Math.Truncate(ToNumber(frequencyValue));
        if (frequency != 1 && frequency != 2 && frequency != 4) return ErrorValue.Num;
        if (!TryGetFinancialBasis(basisValue, out int basis)) return ErrorValue.Num;
        double settlement = ToNumber(settlementValue);
        if (!ExcelDateSystem.TrySerialToDate(settlement, uses1904DateSystem, out DateTime sd) ||
            !ExcelDateSystem.TrySerialToDate(maturity, uses1904DateSystem, out DateTime md)) return ErrorValue.Num;
        if (sd >= md) return ErrorValue.Num;
        DateTime ncd = CouponDateAfter(sd, md, frequency);
        if (basis == 0)
        {
            // Excel derives the 30/360 US days-to-next-coupon as E minus the days since the previous one.
            DateTime pcd = CouponDateBefore(sd, md, frequency);
            return NumberResult(ExcelCouponPeriodDays(pcd, ncd, frequency, basis) - ExcelCouponDaysSincePrevious(pcd, sd, basis));
        }

        return NumberResult(CouponDayCount(sd, ncd, basis));
    }

    private static ScalarValue Coupncd(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 3 ? args[3] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], basisArg], values => CoupncdScalar(values[0], values[1], values[2], values[3], ctx.Uses1904DateSystem));
    }

    private static ScalarValue CoupncdScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue frequencyValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double maturity = ToNumber(maturityValue);
        int frequency = (int)Math.Truncate(ToNumber(frequencyValue));
        if (frequency != 1 && frequency != 2 && frequency != 4) return ErrorValue.Num;
        if (!TryGetFinancialBasis(basisValue, out _)) return ErrorValue.Num;
        double settlement = ToNumber(settlementValue);
        if (!ExcelDateSystem.TrySerialToDate(settlement, uses1904DateSystem, out DateTime sd) ||
            !ExcelDateSystem.TrySerialToDate(maturity, uses1904DateSystem, out DateTime md)) return ErrorValue.Num;
        if (sd >= md) return ErrorValue.Num;
        DateTime ncd = CouponDateAfter(sd, md, frequency);
        return NumberResult(DateToSerial(ncd, uses1904DateSystem));
    }

    private static ScalarValue Coupnum(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 3 ? args[3] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], basisArg], values => CoupnumScalar(values[0], values[1], values[2], values[3], ctx.Uses1904DateSystem));
    }

    private static ScalarValue CoupnumScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue frequencyValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double maturity = ToNumber(maturityValue);
        int frequency = (int)Math.Truncate(ToNumber(frequencyValue));
        if (frequency != 1 && frequency != 2 && frequency != 4) return ErrorValue.Num;
        if (!TryGetFinancialBasis(basisValue, out _)) return ErrorValue.Num;
        double settlement = ToNumber(settlementValue);
        if (!ExcelDateSystem.TrySerialToDate(settlement, uses1904DateSystem, out DateTime sd) ||
            !ExcelDateSystem.TrySerialToDate(maturity, uses1904DateSystem, out DateTime md)) return ErrorValue.Num;
        if (sd >= md) return ErrorValue.Num;
        int months = 12 / frequency;
        // Offset each schedule candidate from the ORIGINAL maturity (md.AddMonths(-count*months)),
        // not from the shrinking `d`, to avoid compounding .NET's day-of-month clamp for
        // month-end maturities whose backward schedule crosses February (see CouponDateBefore).
        int count = 0;
        DateTime d = md;
        while (d > sd) { count++; d = CouponScheduleDate(md, count * months); }
        return NumberResult((double)count);
    }

    private static ScalarValue Couppcd(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        var basisArg = args.Count > 3 ? args[3] : BlankValue.Instance;
        return MapScalarArgs([args[0], args[1], args[2], basisArg], values => CouppcdScalar(values[0], values[1], values[2], values[3], ctx.Uses1904DateSystem));
    }

    private static ScalarValue CouppcdScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue frequencyValue, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double maturity = ToNumber(maturityValue);
        int frequency = (int)Math.Truncate(ToNumber(frequencyValue));
        if (frequency != 1 && frequency != 2 && frequency != 4) return ErrorValue.Num;
        if (!TryGetFinancialBasis(basisValue, out _)) return ErrorValue.Num;
        double settlement = ToNumber(settlementValue);
        if (!ExcelDateSystem.TrySerialToDate(settlement, uses1904DateSystem, out DateTime sd) ||
            !ExcelDateSystem.TrySerialToDate(maturity, uses1904DateSystem, out DateTime md)) return ErrorValue.Num;
        if (sd >= md) return ErrorValue.Num;
        DateTime pcd = CouponDateBefore(sd, md, frequency);
        return NumberResult(DateToSerial(pcd, uses1904DateSystem));
    }
}
