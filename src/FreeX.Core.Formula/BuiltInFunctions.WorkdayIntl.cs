using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // Weekend-mask date functions: NETWORKDAYS.INTL, WORKDAY.INTL.
    private static readonly bool[] SaturdaySundayWeekendMask = [false, false, false, false, false, true, true];

    /// <summary>
    /// Parses a weekend argument: number code 1-17 OR 7-char "0"/"1" string.
    /// Returns Mon-Sun mask (mask[0]=Mon,…,mask[6]=Sun). True = weekend day.
    /// </summary>
    private static (bool[]? Mask, ErrorValue? Error) ParseWeekendMask(ScalarValue value)
    {
        var mask = new bool[7];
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
        // Excel weekend numbers are discrete codes (1–7 or 11–17), unlike WORKDAY.INTL's
        // separate `days` argument, which Excel explicitly truncates. Do not let a fractional
        // code such as 1.5 silently become weekend code 1 through the integer cast below.
        if (rawCode != Math.Truncate(rawCode)) return (null, ErrorValue.Num);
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
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        if (args.Count > 2 && args[2] is ErrorValue e2) return e2;
        if (args.Count > 3 && args[3] is ErrorValue e3) return e3;
        var (mask, maskErr) = ParseWeekendMask(args.Count > 2 ? args[2] : BlankValue.Instance);
        if (maskErr is not null) return maskErr;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        if (!TryCollectHolidays(args.Count > 3 ? args[3] : null, uses1904DateSystem, out var holidays, out var holidayError))
            return holidayError!;
        var workdayHolidays = PrepareWorkdayHolidays(holidays, mask!, uses1904DateSystem);

        return MapBinaryMathArgs(args[0], args[1], (startDate, endDate) =>
            NetworkdaysIntlScalar(startDate, endDate, mask!, workdayHolidays, uses1904DateSystem));
    }

    private static ScalarValue NetworkdaysIntlScalar(
        ScalarValue startDate,
        ScalarValue endDate,
        bool[] mask,
        double[] workdayHolidays,
        bool uses1904DateSystem)
    {
        if (!TrySerialToDateTime(startDate, uses1904DateSystem, out _)) return ErrorValue.Num;
        if (!TrySerialToDateTime(endDate, uses1904DateSystem, out _)) return ErrorValue.Num;
        // Walk in Excel-serial space rather than via DateTime.AddDays: DateTime collapses the
        // 1900 phantom leap day (serial 60, "1900-02-29") onto the same real date as serial 59
        // ("1900-02-28"), so a day-by-day DateTime walk across that boundary would silently
        // skip serial 60 entirely (a single AddDays(1) from serial 59 lands on serial 61).
        double startSerial = Math.Floor(ToNumber(startDate));
        double endSerial = Math.Floor(ToNumber(endDate));
        long firstSerial = (long)Math.Min(startSerial, endSerial);
        long lastSerial = (long)Math.Max(startSerial, endSerial);
        long sign = startSerial <= endSerial ? 1 : -1;
        return new NumberValue(sign * CountWorkdaysIntl(
            firstSerial, lastSerial, mask, workdayHolidays, uses1904DateSystem));
    }

    private static ScalarValue WorkdayIntl(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        if (args.Count > 2 && args[2] is ErrorValue e2) return e2;
        if (args.Count > 3 && args[3] is ErrorValue e3) return e3;
        var (mask, maskErr) = ParseWeekendMask(args.Count > 2 ? args[2] : BlankValue.Instance);
        if (maskErr is not null) return maskErr;
        // Excel rejects the all-days-weekend string for WORKDAY.INTL even when days is zero.
        // NETWORKDAYS.INTL intentionally keeps the distinct documented behavior of returning 0.
        if (mask!.All(m => m)) return ErrorValue.Value;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        if (!TryCollectHolidays(args.Count > 3 ? args[3] : null, uses1904DateSystem, out var holidays, out var holidayError))
            return holidayError!;
        var workdayHolidays = PrepareWorkdayHolidays(holidays, mask!, uses1904DateSystem);

        return MapBinaryMathArgs(args[0], args[1], (startDate, daysValue) =>
            WorkdayIntlScalar(startDate, daysValue, mask!, workdayHolidays, uses1904DateSystem));
    }

    private static ScalarValue WorkdayIntlScalar(
        ScalarValue startDate,
        ScalarValue daysValue,
        bool[] mask,
        double[] workdayHolidays,
        bool uses1904DateSystem)
    {
        if (!TrySerialToDateTime(startDate, uses1904DateSystem, out _)) return ErrorValue.Num;
        // WORKDAY.INTL always returns a whole-day serial — Excel discards any time-of-day
        // fraction carried by the start date before resolving the target.
        //
        // Keep the calculation in Excel-serial space rather than converting through DateTime:
        // serials 59 and 60 represent distinct Excel days even though DateTime collapses both to
        // 1900-02-28. The shared range counter preserves that distinction.
        double serial = Math.Floor(ToNumber(startDate));
        double rawDays = ToNumber(daysValue);
        if (!double.IsFinite(rawDays)) return ErrorValue.Num;
        double truncatedDays = Math.Truncate(rawDays);
        if (truncatedDays < int.MinValue || truncatedDays > int.MaxValue) return ErrorValue.Num;
        return WorkdayByWeekendMask(serial, (int)truncatedDays, mask, workdayHolidays, uses1904DateSystem);
    }

    private static double[] PrepareWorkdayHolidays(
        HashSet<double> holidays,
        bool[] weekendMask,
        bool uses1904DateSystem) =>
        holidays
            .Where(holiday => !weekendMask[ExcelDowToMonIndex(holiday, uses1904DateSystem)])
            .OrderBy(holiday => holiday)
            .ToArray();

    private static ScalarValue WorkdayByWeekendMask(
        double serial,
        int days,
        bool[] mask,
        double[] workdayHolidays,
        bool uses1904DateSystem)
    {
        if (days == 0)
            return new NumberValue(serial);

        // Resolve the target from counts of valid workdays instead of stepping every calendar
        // day. This keeps dates with very large offsets bounded and avoids Math.Abs(int.MinValue)
        // wrapping to a negative number.
        long remaining = Math.Abs((long)days);
        long startSerial = (long)serial;
        long minimumSerial = 0;
        long maximumSerial = (long)ExcelDateSystem.DateToSerial(DateTime.MaxValue.Date, uses1904DateSystem);

        long targetSerial;
        if (days > 0)
        {
            var firstCandidate = startSerial + 1;
            if (firstCandidate > maximumSerial ||
                CountWorkdaysIntl(firstCandidate, maximumSerial, mask, workdayHolidays, uses1904DateSystem) < remaining)
            {
                return ErrorValue.Num;
            }

            var low = firstCandidate;
            var high = maximumSerial;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                if (CountWorkdaysIntl(firstCandidate, middle, mask, workdayHolidays, uses1904DateSystem) >= remaining)
                    high = middle;
                else
                    low = middle + 1;
            }

            targetSerial = low;
        }
        else
        {
            var lastCandidate = startSerial - 1;
            var availableWorkdays = lastCandidate < minimumSerial
                ? 0
                : CountWorkdaysIntl(minimumSerial, lastCandidate, mask, workdayHolidays, uses1904DateSystem);
            if (availableWorkdays < remaining)
            {
                return ErrorValue.Num;
            }

            // Find the (available - remaining + 1)th workday from the start of the valid range.
            // Searching for the latest lower bound whose suffix contains `remaining` workdays
            // can land on a weekend: e.g. the Saturday before a Friday target still has one
            // workday in its suffix. Prefix counting makes the selected serial itself a workday.
            var targetOrdinal = availableWorkdays - remaining + 1;
            var low = minimumSerial;
            var high = lastCandidate;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                if (CountWorkdaysIntl(minimumSerial, middle, mask, workdayHolidays, uses1904DateSystem) >= targetOrdinal)
                    high = middle;
                else
                    low = middle + 1;
            }

            targetSerial = low;
        }

        // Excel returns #NUM! when the resulting workday falls outside the valid serial-date range.
        if (!TrySerialToDateTime(new NumberValue(targetSerial), uses1904DateSystem, out _))
            return ErrorValue.Num;
        return new NumberValue(targetSerial);
    }

    private static long CountWorkdaysIntl(
        long firstSerial,
        long lastSerial,
        bool[] weekendMask,
        double[] workdayHolidays,
        bool uses1904DateSystem)
    {
        if (lastSerial < firstSerial)
            return 0;

        var dayCount = lastSerial - firstSerial + 1;
        var workdaysPerWeek = weekendMask.Count(isWeekend => !isWeekend);
        var count = dayCount / 7 * workdaysPerWeek;
        var firstDayOfWeek = ExcelDowToMonIndex(firstSerial, uses1904DateSystem);
        for (long offset = 0; offset < dayCount % 7; offset++)
        {
            if (!weekendMask[(int)((firstDayOfWeek + offset) % 7)])
                count++;
        }

        var firstHoliday = LowerBound(workdayHolidays, firstSerial);
        var afterLastHoliday = UpperBound(workdayHolidays, lastSerial);
        return count - (afterLastHoliday - firstHoliday);
    }

    private static int LowerBound(double[] values, long target)
    {
        var low = 0;
        var high = values.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (values[middle] < target)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }

    private static int UpperBound(double[] values, long target)
    {
        var low = 0;
        var high = values.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (values[middle] <= target)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }
}
