using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // Weekend-mask date functions: NETWORKDAYS.INTL, WORKDAY.INTL.

    /// <summary>
    /// Parses a weekend argument: number code 1-17 OR 7-char "0"/"1" string.
    /// Returns Mon-Sun mask (mask[0]=Mon,…,mask[6]=Sun). True = weekend day.
    /// </summary>
    // An error as the weekend is not passed on in Excel: NETWORKDAYS.INTL gives #VALUE! and
    // WORKDAY.INTL gives #NUM!, for NA() or {#N/A} alike.
    private static (bool[]? Mask, ErrorValue? Error) ParseWeekendMask(ScalarValue value, ErrorValue errorForErrorWeekend)
    {
        var mask = new bool[7];
        if (value is RangeValue { RowCount: 1, ColCount: 1 } single) value = single.Cells[0, 0];
        if (value is ErrorValue) return (null, errorForErrorWeekend);
        if (value is BlankValue)
        {
            mask[5] = true; // Sat
            mask[6] = true; // Sun
            return (mask, null);
        }

        if (value is TextValue or DirectTextLiteralValue)
        {
            var pattern = ToText(value);
            if (pattern.Length != 7) return (null, ErrorValue.Value);
            if (pattern.Any(c => c is not '0' and not '1')) return (null, ErrorValue.Value);
            for (int i = 0; i < 7; i++) mask[i] = pattern[i] == '1';
            return (mask, null);
        }

        double rawCode = ToNumber(value);
        if (!double.IsFinite(rawCode)) return (null, ErrorValue.Value);
        int code = (int)rawCode;
        // Mon=0..Sun=6
        switch (code)
        {
            case 1: mask[5] = true; mask[6] = true; break;        // Sat, Sun
            case 2: mask[6] = true; mask[0] = true; break;        // Sun, Mon
            case 3: mask[0] = true; mask[1] = true; break;        // Mon, Tue
            case 4: mask[1] = true; mask[2] = true; break;        // Tue, Wed
            case 5: mask[2] = true; mask[3] = true; break;        // Wed, Thu
            case 6: mask[3] = true; mask[4] = true; break;        // Thu, Fri
            case 7: mask[4] = true; mask[5] = true; break;        // Fri, Sat
            case 11: mask[6] = true; break;                       // Sun
            case 12: mask[0] = true; break;                       // Mon
            case 13: mask[1] = true; break;                       // Tue
            case 14: mask[2] = true; break;                       // Wed
            case 15: mask[3] = true; break;                       // Thu
            case 16: mask[4] = true; break;                       // Fri
            case 17: mask[5] = true; break;                       // Sat
            default: return (null, ErrorValue.Num);
        }
        return (mask, null);
    }

    private static ScalarValue NetworkdaysIntl(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count > 2 && IsMultiCellWeekend(args[2]))
        {
            var liftedHolidays = args.Count > 3 ? args[3] : null;
            return MapTernaryTextArgs(args[0], args[1], args[2], (startDate, endDate, weekend) =>
                NetworkdaysIntl(liftedHolidays is null ? [startDate, endDate, weekend] : [startDate, endDate, weekend, liftedHolidays], ctx));
        }
        if (!WorkdayRangesCompatible(args[0], args[1])) return ErrorValue.Value;
        var (mask, maskErr) = ParseWeekendMask(args.Count > 2 ? args[2] : BlankValue.Instance, ErrorValue.Value);
        if (maskErr is not null) return maskErr;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        TryCollectWorkdayHolidays(args.Count > 3 ? args[3] : null, uses1904DateSystem, true, out var holidays, out var holidayError);

        return MapBinaryMathArgs(args[0], args[1], (startDate, endDate) => NetworkdaysIntlScalar(startDate, endDate, mask!, holidays, holidayError, uses1904DateSystem));
    }

    private static ScalarValue NetworkdaysIntlScalar(ScalarValue startDate, ScalarValue endDate, bool[] mask, HashSet<double> holidays, ErrorValue? holidayError, bool uses1904DateSystem)
    {
        startDate = WorkdayDateArgument(startDate, uses1904DateSystem);
        if (startDate is ErrorValue) return startDate;
        endDate = WorkdayDateArgument(endDate, uses1904DateSystem);
        if (endDate is ErrorValue) return endDate;
        if (holidayError is not null) return holidayError;
        // Walk in Excel-serial space rather than via DateTime.AddDays: DateTime collapses the
        // 1900 phantom leap day (serial 60, "1900-02-29") onto the same real date as serial 59
        // ("1900-02-28"), so a day-by-day DateTime walk across that boundary would silently
        // skip serial 60 entirely (a single AddDays(1) from serial 59 lands on serial 61).
        double startSerial = Math.Floor(ToNumber(startDate));
        double endSerial = Math.Floor(ToNumber(endDate));
        int sign = startSerial <= endSerial ? 1 : -1;
        double lo = Math.Min(startSerial, endSerial);
        double hi = Math.Max(startSerial, endSerial);

        int count = 0;
        for (double serial = lo; serial <= hi; serial++)
        {
            if (mask[ExcelDowToMonIndex(serial, false)]) continue;
            if (holidays.Contains(serial)) continue;
            count++;
        }
        return new NumberValue(sign * count);
    }

    private static ScalarValue WorkdayIntl(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count > 2 && IsMultiCellWeekend(args[2]))
        {
            var liftedHolidays = args.Count > 3 ? args[3] : null;
            return MapTernaryTextArgs(args[0], args[1], args[2], (startDate, days, weekend) =>
                WorkdayIntl(liftedHolidays is null ? [startDate, days, weekend] : [startDate, days, weekend, liftedHolidays], ctx));
        }
        if (!WorkdayRangesCompatible(args[0], args[1])) return ErrorValue.Value;
        var (mask, maskErr) = ParseWeekendMask(args.Count > 2 ? args[2] : BlankValue.Instance, ErrorValue.Num);
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        // Unlike NETWORKDAYS.INTL, WORKDAY.INTL reports a bad or erroneous start date or day count
        // before a bad weekend: =WORKDAY.INTL(NA(),1,NA()) is #N/A and =WORKDAY.INTL(-1,1,"x") is
        // #NUM! in Excel.
        if (maskErr is not null)
        {
            return MapBinaryMathArgs(args[0], args[1], (startDate, daysValue) =>
            {
                if (WorkdayDateArgument(startDate, uses1904DateSystem) is ErrorValue startError) return startError;
                if (!TryWorkdayOffset(daysValue, uses1904DateSystem, out _, out var daysError)) return daysError!;
                return maskErr;
            });
        }
        TryCollectWorkdayHolidays(args.Count > 3 ? args[3] : null, uses1904DateSystem, false, out var holidays, out var holidayError);

        return MapBinaryMathArgs(args[0], args[1], (startDate, daysValue) => WorkdayIntlScalar(startDate, daysValue, mask!, holidays, holidayError, uses1904DateSystem));
    }

    // Excel takes a weekend argument with several values (an array such as {1;2} or a range) item
    // by item, together with the start and day arguments: =WORKDAY.INTL(45000,5,{1;11}) spills two
    // dates. The holidays argument stays a single list for every item.
    private static bool IsMultiCellWeekend(ScalarValue weekend) =>
        weekend is RangeValue { RowCount: var rows, ColCount: var cols } && (rows > 1 || cols > 1);

    private static ScalarValue WorkdayIntlScalar(ScalarValue startDate, ScalarValue daysValue, bool[] mask, HashSet<double> holidays, ErrorValue? holidayError, bool uses1904DateSystem)
    {
        startDate = WorkdayDateArgument(startDate, uses1904DateSystem);
        if (startDate is ErrorValue) return startDate;
        // WORKDAY.INTL always returns a whole-day serial — Excel discards any time-of-day
        // fraction carried by the start date before walking forward/back.
        //
        // Walk in Excel-serial space rather than via DateTime.AddDays: DateTime collapses the
        // 1900 phantom leap day (serial 60, "1900-02-29") onto the same real date as serial 59
        // ("1900-02-28"), so stepping across that boundary via DateTime would silently skip
        // serial 60 entirely (a single AddDays(1) from serial 59 lands on serial 61).
        double serial = Math.Floor(ToNumber(startDate));
        if (!TryWorkdayOffset(daysValue, uses1904DateSystem, out int days, out var offsetError)) return offsetError!;
        if (days == 0) return new NumberValue(serial - (uses1904DateSystem ? 1462 : 0));
        if (holidayError is not null) return holidayError;
        // Every day a weekend ("1111111"): NETWORKDAYS.INTL is 0 and WORKDAY.INTL with 0 days is the start date, but
        // a non-zero day count can never be satisfied (#VALUE!).
        if (days != 0 && mask.All(m => m)) return ErrorValue.Value;

        int sign = days < 0 ? -1 : 1;
        double maxSerial = ExcelDateSystem.DateToSerial(DateTime.MaxValue.Date, false);
        // A workday cannot consume fewer than one calendar day. Check this lower
        // bound first so extreme offsets do not walk billions of invalid dates.
        if (Math.Abs((long)days) > (sign < 0 ? serial : maxSerial - serial))
            return ErrorValue.Num;
        int remaining = Math.Abs(days);
        if (remaining > 0 && holidays.Count == 0)
        {
            int workdaysPerWeek = mask.Count(isWeekend => !isWeekend);
            int fullWeeks = (remaining - 1) / workdaysPerWeek;
            serial += (double)sign * fullWeeks * 7;
            remaining -= fullWeeks * workdaysPerWeek;
            if (serial < 0 || serial > maxSerial) return ErrorValue.Num;
        }
        while (remaining > 0)
        {
            serial += sign;
            if (serial < 0 || serial > maxSerial) return ErrorValue.Num;
            if (mask[ExcelDowToMonIndex(serial, false)]) continue;
            if (holidays.Contains(serial)) continue;
            remaining--;
        }
        // Excel returns #NUM! when the resulting workday falls outside the valid serial-date range.
        // The pre-refactor loop got this implicitly by calling SerialToDate() on every candidate day;
        // the serial-keyed holiday lookup no longer does, so validate the out-of-range result here.
        if (serial < (uses1904DateSystem ? 1462 : 0) || serial > maxSerial)
            return ErrorValue.Num;
        return new NumberValue(serial - (uses1904DateSystem ? 1462 : 0));
    }
}
