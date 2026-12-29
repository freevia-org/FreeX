using System.Globalization;
using System.Text.RegularExpressions;

using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // Date and time functions plus shared Excel date-system helpers.
    private static readonly Regex DateTimeTextHasTimeSeparatorRegex = new(@"\d\s*:\s*\d");
    private static readonly Regex DateTimeTextHasAmPmRegex = new(@"\b(?:AM|PM)\b", RegexOptions.IgnoreCase);
    private static readonly Regex DateTimeTextHasDateSeparatorRegex = new(@"\d+\s*[-/]\s*\d+");
    private static readonly Regex DateTimeTextHasMonthNameRegex = new(
        @"\b(?:Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:t(?:ember)?)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)\b",
        RegexOptions.IgnoreCase);
    private static readonly Regex DateTimeFakeLeapDayTextRegex = new(
        @"^(?:2/29/1900|02/29/1900|1900-02-29)(?:\s+(.+))?$",
        RegexOptions.IgnoreCase);

    // Excel's DATEVALUE resolves ambiguous slash/dash dates using the current locale's
    // short-date month/day order (e.g. en-GB "03/04/2024" -> 3-Apr, not 4-Mar), matching
    // CellEntryParser.TryParseCurrentCultureDate. The culture is cloned fresh on every call
    // (not cached) because CultureInfo.CurrentCulture can change at runtime. Excel's
    // two-digit-year pivot is also 29 (00-29 -> 2000-2029, 30-99 -> 1930-1999), unlike
    // .NET's default calendar cutoff of 2049, so that pivot is applied to the clone too.
    private static CultureInfo CreateExcelTwoDigitYearCulture()
    {
        var culture = (CultureInfo)CultureInfo.CurrentCulture.Clone();
        ExcelTwoDigitYearWindow.ApplyTo(culture);
        return culture;
    }

    // Same two-digit-year pivot as CreateExcelTwoDigitYearCulture, but on an Invariant-culture
    // clone: TryParseMonthYearDateValueText's "MMM"/"MMMM" formats deliberately only recognize
    // English month abbreviations/names (matching Excel's DATEVALUE, which accepts these month
    // names regardless of locale), so it must not otherwise pick up the current locale's date
    // conventions the way the general free-form parse above does.
    private static readonly CultureInfo MonthYearDateValueCulture = CreateInvariantExcelTwoDigitYearCulture();

    private static CultureInfo CreateInvariantExcelTwoDigitYearCulture()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        ExcelTwoDigitYearWindow.ApplyTo(culture);
        return culture;
    }

    // A single recalculation pass typically evaluates many dependent NOW()/TODAY() cells in a
    // tight, uninterrupted burst; Excel guarantees every one of them observes the exact same
    // instant for that pass (e.g. =A1=B1, both =NOW(), is always TRUE within one pass). Reading
    // DateTime.Now/DateTime.Today fresh on every single call — as this file used to do — lets a
    // dependency chain large enough that walking it takes measurable wall-clock time return
    // visibly different timestamps for cells evaluated early vs. late in the same pass.
    //
    // A fully general fix would thread a genuine per-recalculation-pass snapshot down from
    // RecalcEngine through IEvalContext; RecalcEngine lives in a different project (FreeX.Core.Calc)
    // and is out of this fix's scope. As a bounded, self-contained mitigation, cache the captured
    // instant and keep reusing it as long as NOW()/TODAY() keep being invoked within a short idle
    // window — exactly the "busy burst of volatile evaluations within one pass" shape described
    // above — and only recapture once that burst goes quiet (a strong signal a new, unrelated
    // pass has started, e.g. the next F9 keypress). TODAY() derives from the same cached instant
    // as NOW() (rather than its own independent DateTime.Today) so the two stay mutually
    // consistent within a pass too.
    private static DateTime? _cachedPassNow;
    private static long _cachedPassNowTicks;
    private const long PassNowIdleWindowMs = 200;

    private static DateTime CapturePassScopedNow()
    {
        long ticks = Environment.TickCount64;
        var cached = _cachedPassNow;
        if (cached is not null && ticks - _cachedPassNowTicks <= PassNowIdleWindowMs)
        {
            _cachedPassNowTicks = ticks; // slide the window so a long-but-busy pass stays consistent
            return cached.Value;
        }

        var fresh = DateTime.Now;
        _cachedPassNow = fresh;
        _cachedPassNowTicks = ticks;
        return fresh;
    }

    private static ScalarValue Now(IReadOnlyList<ScalarValue> args, IEvalContext ctx) =>
        new DateTimeValue(DateToSerial(CapturePassScopedNow(), ctx.Uses1904DateSystem));

    private static ScalarValue Today(IReadOnlyList<ScalarValue> args, IEvalContext ctx) =>
        new DateTimeValue(DateToSerial(CapturePassScopedNow().Date, ctx.Uses1904DateSystem));

    private static ScalarValue Date(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        return MapDateTimeTernaryArgs(args, (year, month, day) => DateScalar(year, month, day, uses1904DateSystem));
    }

    private static ScalarValue MapDateTimeTernaryArgs(
        IReadOnlyList<ScalarValue> args,
        Func<double, double, double, ScalarValue> map)
    {
        return MapScalarArgs(args, values =>
        {
            try
            {
                // Coerce in argument order so each spilled cell retains its own first error.
                Span<double> numbers = stackalloc double[3];
                for (int i = 0; i < 3; i++)
                {
                    if (values[i] is ErrorValue error) return error;
                    numbers[i] = ToNumber(values[i]);
                }
                return map(numbers[0], numbers[1], numbers[2]);
            }
            catch (FormulaEvalException ex) { return new ErrorValue(ex.ErrorCode); }
        });
    }

    private static ScalarValue DateScalar(double rawYear, double rawMonth, double rawDay, bool uses1904DateSystem)
    {
        if (!double.IsFinite(rawYear) || !double.IsFinite(rawMonth) || !double.IsFinite(rawDay))
            return ErrorValue.Num;
        if (rawYear < 0) return ErrorValue.Num; // measured: DATE(-0.5,1,1) is #NUM! (the year is not truncated towards 0 first)
        if (rawYear > int.MaxValue || rawMonth > int.MaxValue || rawDay > int.MaxValue ||
            rawYear < int.MinValue || rawMonth < int.MinValue || rawDay < int.MinValue)
            return ErrorValue.Num;
        int year  = (int)rawYear;
        // Excel floors month and day before applying rollover, including negative fractions.
        int month = (int)Math.Floor(rawMonth);
        int day   = (int)Math.Floor(rawDay);
        if (year >= 0 && year < 1900)
            year += 1900;
        if (year < 0 || year > 9999) return ErrorValue.Num;
        try
        {
            // Resolve month rollover against the *effective* year/month first (e.g. year=1901,
            // month=-10 rolls back to Feb 1900) before adding the day offset. The 1900
            // phantom-leap-day corrections below must key off this effective year/month, not
            // the raw `year`/`month` arguments, or a rollover that lands in Jan/Feb 1900 from a
            // different literal year (e.g. DATE(1901,-10,29)) misses the correction entirely.
            var monthAnchor = new DateTime(year, 1, 1).AddMonths(month - 1);
            int effectiveYear = monthAnchor.Year;
            int effectiveMonth = monthAnchor.Month;
            var dt = monthAnchor.AddDays(day - 1);
            double serial = DateToSerial(dt, uses1904DateSystem);
            // Measured against Excel: DATE(1900,1,0) and DATE(0,1,0) are serial 0 (a day count below the first of a
            // month in 1900), but the same date reached by a month underflow, DATE(1900,0,31), is #NUM!.
            if (serial < 0 || (!uses1904DateSystem && serial == 0 && !(year == 1900 && month >= 1 && month <= 12))) return ErrorValue.Num;
            if (!uses1904DateSystem && effectiveYear == 1900 && effectiveMonth >= 3 && dt < new DateTime(1900, 3, 1))
                return new NumberValue(serial + 1);
            if (!uses1904DateSystem && effectiveYear == 1900 && effectiveMonth == 3 && day == 0)
                return new NumberValue(60);
            // Requested effective month < 3 (Jan/Feb of 1900) but the constructed date rolled
            // forward on/after the phantom leap-day boundary (e.g. DATE(1900,2,30) real-rolls to
            // Mar 2, or DATE(1901,-10,29) rolls back to an effective Feb 1900 that then rolls
            // forward past it): the raw serial already counts one real day too many for the
            // boundary it crossed, so subtract 1. This must fire for ANY dt >= Mar 1, 1900 (not
            // just an exact match), so DATE(1900,2,30)=61 and DATE(1900,2,31)=62 as well as the
            // exact DATE(1900,2,29)=60 case.
            if (!uses1904DateSystem && effectiveYear == 1900 && effectiveMonth < 3 && dt >= new DateTime(1900, 3, 1))
                return new NumberValue(serial - 1);
            return new NumberValue(serial);
        }
        catch { return ErrorValue.Num; }
    }

    private static bool TrySerialToDateTime(ScalarValue v, bool uses1904DateSystem, out DateTime dt)
    {
        dt = default;
        var num = ToNumber(v);
        return ExcelDateSystem.TrySerialToDate(num, uses1904DateSystem, out dt);
    }

    private static bool TryNonNegativeSerialToTimeParts(double num, bool uses1904DateSystem, out int hour, out int minute, out int second)
    {
        hour = minute = second = 0;
        if (!double.IsFinite(num) || num < 0 || num >= (uses1904DateSystem ? 2957004.0 : 2958466.0))
            return false;

        // Excel rounds the time of day to the nearest whole second before splitting it
        // (SECOND(0.999999) is 0 of the next day, MINUTE(0.0006944444) is 1).
        var fraction = num - Math.Floor(num);
        var roundedSeconds = (int)Math.Floor(fraction * 86400.0 + 0.5);
        if (roundedSeconds == 86400 && Math.Floor(num) + 1 >= (uses1904DateSystem ? 2957004.0 : 2958466.0))
            return false;
        var totalSeconds = roundedSeconds % 86400;
        hour = totalSeconds / 3600;
        minute = totalSeconds % 3600 / 60;
        second = totalSeconds % 60;
        return true;
    }

    private enum DateTimePart { Year, Month, Day, Hour, Minute, Second }

    private static ScalarValue Year(IReadOnlyList<ScalarValue> args, IEvalContext ctx) => ExtractDateTimePart(args[0], ctx.Uses1904DateSystem, DateTimePart.Year);
    private static ScalarValue Month(IReadOnlyList<ScalarValue> args, IEvalContext ctx) => ExtractDateTimePart(args[0], ctx.Uses1904DateSystem, DateTimePart.Month);
    private static ScalarValue Day(IReadOnlyList<ScalarValue> args, IEvalContext ctx) => ExtractDateTimePart(args[0], ctx.Uses1904DateSystem, DateTimePart.Day);
    private static ScalarValue Hour(IReadOnlyList<ScalarValue> args, IEvalContext ctx) => ExtractDateTimePart(args[0], ctx.Uses1904DateSystem, DateTimePart.Hour);
    private static ScalarValue Minute(IReadOnlyList<ScalarValue> args, IEvalContext ctx) => ExtractDateTimePart(args[0], ctx.Uses1904DateSystem, DateTimePart.Minute);
    private static ScalarValue Second(IReadOnlyList<ScalarValue> args, IEvalContext ctx) => ExtractDateTimePart(args[0], ctx.Uses1904DateSystem, DateTimePart.Second);

    private static ScalarValue ExtractDateTimePart(ScalarValue value, bool uses1904DateSystem, DateTimePart part)
    {
        if (value is RangeValue range)
            return MapUnaryTextRange(range, cell => ExtractDateTimePart(cell, uses1904DateSystem, part));
        if (value is ErrorValue error) return error;

        string? text = value switch
        {
            DirectTextLiteralValue literal => literal.Value,
            TextValue cellText => cellText.Value,
            _ => null
        };
        double serial;
        if (text is not null)
        {
            if (!ExcelTextNumberParser.TryParse(text, out serial, uses1904DateSystem))
                return ErrorValue.Value;

            // Text representing a date before the workbook epoch is #VALUE!, while
            // an out-of-range numeric serial is #NUM!.
            bool hasDate = ExcelTextNumberParser.IsUsStyle(ExcelCulture.Current)
                ? ExcelTextDateTimeParser.TryParse(text, DateTime.Today, out var parsed) && parsed.HasDate
                : TextHasDateComponent(text);
            if (hasDate && serial < (uses1904DateSystem ? 0 : 1))
                return ErrorValue.Value;
        }
        else
        {
            serial = ToNumber(value);
        }

        if (part is DateTimePart.Hour or DateTimePart.Minute or DateTimePart.Second)
        {
            if (!TryNonNegativeSerialToTimeParts(serial, uses1904DateSystem, out var hour, out var minute, out var second))
                return ErrorValue.Num;
            return new NumberValue(part == DateTimePart.Hour ? hour : part == DateTimePart.Minute ? minute : second);
        }

        if (!double.IsFinite(serial) || serial < 0 || serial >= (uses1904DateSystem ? 2957004.0 : 2958466.0))
            return ErrorValue.Num;
        // Excel rounds the clock to seconds before extracting the date, including
        // a carry into the next serial day at midnight.
        double day = Math.Floor(serial);
        if ((serial - day) * 86400.0 + 0.5 >= 86400.0)
            day++;
        if (!uses1904DateSystem && day == 0)
            return new NumberValue(part == DateTimePart.Year ? 1900 : part == DateTimePart.Month ? 1 : 0);
        if (!uses1904DateSystem && day == 60)
            return new NumberValue(part == DateTimePart.Year ? 1900 : part == DateTimePart.Month ? 2 : 29);
        if (!ExcelDateSystem.TrySerialToDate(day, uses1904DateSystem, out var date))
            return ErrorValue.Num;
        return new NumberValue(part == DateTimePart.Year ? date.Year : part == DateTimePart.Month ? date.Month : date.Day);
    }

    private static ScalarValue Weekday(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args.Count > 1 && args[1] is ErrorValue returnTypeError) return returnTypeError;
        var returnTypeArg = args.Count > 1 ? args[1] : new NumberValue(1);
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        return MapBinaryMathArgs(args[0], returnTypeArg, (value, returnType) => WeekdayScalarWithReturnType(value, returnType, uses1904DateSystem));
    }

    private static ScalarValue WeekdayScalarWithReturnType(ScalarValue value, ScalarValue returnTypeValue, bool uses1904DateSystem)
    {
        if (value is ErrorValue valueError) return valueError;
        if (returnTypeValue is ErrorValue returnTypeError) return returnTypeError;
        double rawReturnType = ToNumber(returnTypeValue);
        if (!double.IsFinite(rawReturnType)) return ErrorValue.Num;
        return WeekdayScalar(value, (int)rawReturnType, uses1904DateSystem);
    }

    private static ScalarValue WeekdayScalar(ScalarValue value, int returnType, bool uses1904DateSystem)
    {
        var serialValue = DateFunctionSerial(value, uses1904DateSystem);
        if (serialValue is ErrorValue error) return error;
        double rawSerial = ((NumberValue)serialValue).Value;
        if (!double.IsFinite(rawSerial) || rawSerial < 0) return ErrorValue.Num;
        // WEEKDAY rounds the time to seconds before resolving the calendar day.
        double day = Math.Floor(rawSerial);
        if ((rawSerial - day) * 86400.0 + 0.5 + 1e-7 >= 86400.0) day++;
        if (!ExcelDateSystem.TrySerialToDate(day, uses1904DateSystem, out var date)) return ErrorValue.Num;
        int dow = uses1904DateSystem
            ? (int)date.DayOfWeek
            : (((int)day - 1) % 7 + 7) % 7; // 0=Sunday...6=Saturday in Excel's 1900 date system
        return returnType switch
        {
            1 => new NumberValue(dow + 1),                     // Sun=1..Sat=7
            2 or 11 => new NumberValue(dow == 0 ? 7 : dow),    // Mon=1..Sun=7
            3 => new NumberValue(dow == 0 ? 6 : dow - 1),      // Mon=0..Sun=6
            >= 12 and <= 17 => new NumberValue(((dow - (returnType - 10) + 7) % 7) + 1),
            _ => ErrorValue.Num
        };
    }

    private static ScalarValue Edate(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        return MapBinaryMathArgs(args[0], args[1], (value, monthsValue) => DateOffsetScalar(value, monthsValue, uses1904DateSystem, endOfMonth: false));
    }

    private static ScalarValue DateOffsetScalar(ScalarValue value, ScalarValue monthsValue, bool uses1904DateSystem, bool endOfMonth)
    {
        if (value is ErrorValue startError) return startError;
        if (value is BoolValue) return ErrorValue.Value;
        // Excel coerces a literal text start_date through the workbook's date
        // parser, then interprets that serial in the 1900 calendar.
        bool literal1904 = uses1904DateSystem && value is DirectTextLiteralValue;
        value = DateFunctionSerial(value, uses1904DateSystem);
        if (value is ErrorValue) return value;
        if (monthsValue is ErrorValue monthsError) return monthsError;
        if (monthsValue is BoolValue) return ErrorValue.Value;
        double rawMonths;
        if (monthsValue is TextValue or DirectTextLiteralValue)
        {
            if (!ExcelTextNumberParser.TryParse(ToText(monthsValue), out rawMonths, uses1904DateSystem))
                return ErrorValue.Value;
        }
        else rawMonths = ToNumber(monthsValue);
        if (!double.IsFinite(rawMonths) || rawMonths > int.MaxValue || rawMonths < int.MinValue) return ErrorValue.Num;
        double serial = ((NumberValue)value).Value;
        if (serial < 0 || !double.IsFinite(serial)) return ErrorValue.Num;
        value = new NumberValue(Math.Floor(serial));
        bool calendar1904 = uses1904DateSystem && !literal1904;
        ScalarValue result = endOfMonth
            ? EomonthScalar(value, (int)rawMonths, calendar1904)
            : EdateScalar(value, (int)rawMonths, calendar1904);
        return literal1904 && result is NumberValue number ? new NumberValue(number.Value - 1462) : result;
    }

    private static ScalarValue EdateScalar(ScalarValue value, int months, bool uses1904DateSystem)
    {
        if (value is BoolValue) return ErrorValue.Value;
        // Serial 0 ("January 0, 1900") with no month offset is itself; serial 60 (the phantom 1900-02-29)
        // with no offset lands on 59 like Excel (an offset month keeps the 29th, see below).
        if (!uses1904DateSystem && months == 0 && IsExcelZeroDate(value)) return new NumberValue(0);
        if (!uses1904DateSystem && months == 0 && IsExcelFakeLeapDay(value)) return new NumberValue(59);
        if (!uses1904DateSystem && IsExcelFakeLeapDay(value)) return EdateFromExcelFakeLeapDay(months);
        if (!TrySerialToDateTime(value, uses1904DateSystem, out var dt)) return ErrorValue.Num;
        try
        {
            // EDATE returns a whole date: the time of day of start_date is dropped.
            var result = dt.Date.AddMonths(months);
            return DateOffsetResultSerial(result, uses1904DateSystem);
        }
        catch { return ErrorValue.Num; }
    }

    private static ScalarValue EdateFromExcelFakeLeapDay(int months)
    {
        if (!TryAddMonthsToExcelYearMonth(1900, 2, months, out var year, out var month))
            return ErrorValue.Num;

        int day = Math.Min(29, DaysInExcelMonth(year, month));
        return ExcelDateSerialFromParts(year, month, day);
    }

    private static ScalarValue Datedif(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        if (args[2] is ErrorValue e2) return e2;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        return MapTernaryTextArgs(args[0], args[1], args[2], (start, end, unit) => DatedifScalar(start, end, unit, uses1904DateSystem));
    }

    private static ScalarValue DatedifScalar(ScalarValue startValue, ScalarValue endValue, ScalarValue unitValue, bool uses1904DateSystem)
    {
        if (startValue is ErrorValue startError) return startError;
        if (endValue is ErrorValue endError) return endError;
        if (unitValue is ErrorValue unitError) return unitError;
        // DATEDIF accepts date text as well as numeric serials, including text from cells.
        // Normalize it before both serial comparisons and calendar conversion.
        startValue = DateSerialArgument(startValue, uses1904DateSystem);
        if (startValue is ErrorValue invalidStart) return invalidStart;
        endValue = DateSerialArgument(endValue, uses1904DateSystem);
        if (endValue is ErrorValue invalidEnd) return invalidEnd;
        if (!TrySerialToDateTime(startValue, uses1904DateSystem, out var startRaw)) return ErrorValue.Num;
        if (!TrySerialToDateTime(endValue, uses1904DateSystem, out var endRaw)) return ErrorValue.Num;
        // DATEDIF operates on whole dates — discard any time portion so that
        // e.g. DATEDIF(2024-01-01 23:00, 2024-01-02 01:00, "D") returns 1 (Excel)
        // rather than 0 (TimeSpan.Days would otherwise round toward zero).
        var start = startRaw.Date;
        var end = endRaw.Date;
        // Guard against a reversed start>end range using the raw floored serials, not the
        // collapsed DateTime values above: ExcelDateSystem.SerialToDate maps both the 1900
        // phantom leap day (serial 60, "1900-02-29") and serial 59 ("1900-02-28") onto the
        // same DateTime, so e.g. DATEDIF(60, 59, "D") (a reversed range) would otherwise read
        // end.Date == start.Date and slip past this check instead of correctly erroring.
        if (Math.Floor(ToNumber(endValue)) < Math.Floor(ToNumber(startValue))) return ErrorValue.Num;
        var unit  = ToText(unitValue).ToUpperInvariant();

        // start/end (above) collapse the 1900 phantom leap day (serial 60, "1900-02-29") onto
        // the same DateTime as serial 59 ("1900-02-28"), so start.Day/end.Day would read 28
        // instead of Excel's 29 for that exact date. Substitute the correct day-of-month
        // wherever the M/Y/YM/MD/YD arms below read it. (The "D" arm just below already
        // avoids this by diffing raw serials directly instead of DateTime day-of-month.)
        int startDay = !uses1904DateSystem && IsExcelFakeLeapDay(startValue) ? 29 : start.Day;
        int endDay   = !uses1904DateSystem && IsExcelFakeLeapDay(endValue) ? 29 : end.Day;

        return unit switch
        {
            // Compute directly in serial space rather than round-tripping through DateTime:
            // ExcelDateSystem.SerialToDate maps both the 1900 phantom-leap-day serial 60
            // ("1900-02-29") and serial 59 ("1900-02-28") onto the same DateTime, so a
            // DateTime-based difference silently collapses that boundary (e.g. DATEDIF(59,60,"D")
            // would come out 0 instead of 1). Floor to match DATEDIF's whole-date semantics
            // (time-of-day is discarded), then diff the raw serials directly.
            "D"  => new NumberValue(ExcelDateSystem.SerialDayDifference(
                        Math.Floor(ToNumber(startValue)), Math.Floor(ToNumber(endValue)))),
            "M"  => new NumberValue(MonthDiff(start, end, startDay, endDay)),
            "Y"  => new NumberValue(YearDiff(start, end, startDay, endDay)),
            "YM" => new NumberValue((int)MonthDiff(start, end, startDay, endDay) % 12),
            "YD" => DateDifYD(start, end, startDay, Math.Floor(ToNumber(endValue)), uses1904DateSystem),
            "MD" => DateDifMD(end, startDay, endDay),
            _    => ErrorValue.Num
        };
    }

    private static ScalarValue DateSerialArgument(ScalarValue value, bool uses1904DateSystem)
    {
        if (value is not (TextValue or DirectTextLiteralValue)) return value;
        var text = ToText(value);
        return ExcelTextNumberParser.TryParse(text, out var serial, uses1904DateSystem)
            ? new NumberValue(serial)
            : DatevalueScalar(value, uses1904DateSystem);
    }

    private static double MonthDiff(DateTime start, DateTime end, int startDay, int endDay)
    {
        int months = (end.Year - start.Year) * 12 + (end.Month - start.Month);
        if (endDay < startDay) months--;
        return months;
    }

    private static double YearDiff(DateTime start, DateTime end, int startDay, int endDay)
    {
        int years = end.Year - start.Year;
        if (end.Month < start.Month || (end.Month == start.Month && endDay < startDay))
            years--;
        return years;
    }

    private static ScalarValue DateDifYD(DateTime start, DateTime end, int startDay, double endSerial, bool uses1904DateSystem)
    {
        try
        {
            // Excel's 1900 calendar includes February 29, which DateTime represents as February 28.
            bool IsExcelLeapYear(int year) => DateTime.IsLeapYear(year) || (!uses1904DateSystem && year == 1900);
            double AnniversarySerial(int year, int month, int day) =>
                !uses1904DateSystem && year == 1900 && month == 2 && day == 29
                    ? 60 : DateToSerial(new DateTime(year, month, day), uses1904DateSystem);

            // Excel's YD calculation has a discontinuity for a Feb 29 start
            // when the ending year is not a leap year. On Feb 28 it counts
            // from the previous year's February anniversary. On March 1–28
            // it counts from March 1. March 29 and later use the usual clamp.
            if (start.Month == 2 && startDay == 29 && !IsExcelLeapYear(end.Year))
            {
                if (end.Month == 2 && end.Day == 28)
                {
                    int previousYear = end.Year - 1;
                    int previousDay = IsExcelLeapYear(previousYear) ? 29 : 28;
                    return new NumberValue(endSerial - AnniversarySerial(previousYear, 2, previousDay));
                }

                if (end.Month == 3 && end.Day < 29)
                {
                    var marchFirst = new DateTime(end.Year, 3, 1);
                    return new NumberValue(endSerial -
                        DateToSerial(marchFirst, uses1904DateSystem));
                }
            }

            // Clamp startDay in case start is Feb 29 (leap, or the 1900 phantom leap day) and
            // the anchor year is non-leap.
            int anchorYear = end.Year;
            int clampedDay = Math.Min(startDay, DateTime.DaysInMonth(anchorYear, start.Month));
            var anchor = new DateTime(anchorYear, start.Month, clampedDay);
            if (anchor > end)
            {
                int prevYear = anchorYear - 1;
                clampedDay = Math.Min(startDay, DateTime.DaysInMonth(prevYear, start.Month));
                anchor = new DateTime(prevYear, start.Month, clampedDay);
            }
            double anchorSerial = start.Month == 2 && startDay == 29 && anchor.Year == 1900 && !uses1904DateSystem
                ? 60 : DateToSerial(anchor, uses1904DateSystem);
            return new NumberValue(endSerial - anchorSerial);
        }
        catch (ArgumentOutOfRangeException) { return ErrorValue.Num; }
    }

    private static ScalarValue DateDifMD(DateTime end, int startDay, int endDay)
    {
        // Pure integer arithmetic — never constructs a DateTime, so it can never throw
        // ArgumentOutOfRangeException and startDay never needs clamping against any month's
        // length (that clamp was copy-pasted from DateDifYD, which genuinely needs it because
        // it builds a real DateTime anchor). Clamping here just silently corrupted ordinary
        // MD pairs whenever startDay is 29/30/31 and end's month is shorter.
        if (endDay >= startDay)
            return new NumberValue(endDay - startDay);
        int prevYear  = end.Month == 1 ? end.Year - 1 : end.Year;
        int prevMonth = end.Month == 1 ? 12 : end.Month - 1;
        return new NumberValue(endDay + DaysInExcelMonth(prevYear, prevMonth) - startDay);
    }

    private static int DaysInExcelMonth(int year, int month) =>
        year == 1900 && month == 2 ? 29 : DateTime.DaysInMonth(year, month);

    private static ScalarValue TimeFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        return MapDateTimeTernaryArgs(args, TimeScalar);
    }

    private static ScalarValue TimeScalar(double rawH, double rawM, double rawS)
    {
        if (!double.IsFinite(rawH) || !double.IsFinite(rawM) || !double.IsFinite(rawS)) return ErrorValue.Num;
        // Excel floors each component (TIME(0,0,-0.5) is #NUM!) and lets them offset one another:
        // TIME(12,-30,0) is 11:30 and TIME(-1,90,0) is 00:30; only a negative total is #NUM!.
        double fh = Math.Floor(rawH), fm = Math.Floor(rawM), fs = Math.Floor(rawS);
        if (fh > 32767 || fm > 32767 || fs > 32767 || fh < -32768 || fm < -32768 || fs < -32768) return ErrorValue.Num;
        long total = (long)fh * 3600 + (long)fm * 60 + (long)fs;
        if (total < 0) return ErrorValue.Num;
        double frac = total / 86400.0;
        return new NumberValue(frac - Math.Floor(frac));
    }

    private static ScalarValue Timevalue(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        if (args[0] is RangeValue range)
            return MapUnaryTextRange(range, value => TimevalueScalar(value, uses1904DateSystem));
        return TimevalueScalar(args[0], uses1904DateSystem);
    }

    private static ScalarValue TimevalueScalar(ScalarValue value, bool uses1904DateSystem)
    {
        var text = ToText(value);
        if (ExcelTextNumberParser.IsUsStyle(ExcelCulture.Current))
        {
            if (!ExcelTextDateTimeParser.TryParse(text, DateTime.Today, out var usParsed))
                return ErrorValue.Value;

            // Excel extracts the time from the parsed serial. Adding the date first can
            // lose low bits of the fraction, which is observable in subsequent arithmetic.
            if (usParsed.HasDate)
            {
                double serial = ExcelTextDateTimeParser.ToSerial(usParsed, uses1904DateSystem);
                return new NumberValue(serial - Math.Floor(serial));
            }
            return new NumberValue(ExcelTextDateTimeParser.TimeFraction(usParsed));
        }

        var hasTimeComponent = TextHasTimeComponent(text);
        // TIMEVALUE ignores any date portion and returns just the time-of-day fraction, so a
        // date-only string (no time component) is still valid input - it yields 0 (midnight) -
        // as long as it at least looks like a date/time text; a bare non-date/time string is #VALUE!.
        if (!hasTimeComponent && !TextHasDateComponent(text)) return ErrorValue.Value;
        if (TryParseExcelFakeLeapDayValueText(text, CultureInfo.InvariantCulture, out var fakeLeapSerial))
            return new NumberValue(fakeLeapSerial - Math.Floor(fakeLeapSerial));
        // Parse a plain "H:MM[:SS[.f]]" elapsed-time literal directly rather than via
        // TimeSpan.TryParse: .NET's general TimeSpan parser reinterprets a 3-field "H:MM:SS"
        // string as "D:HH:MM" (days:hours:minutes) once H exceeds 23 (e.g. "36:00:00" parses
        // to 36 *days*, and "25:30:00" fails outright because the reinterpreted "30" hours
        // field is itself out of range) - neither matches Excel, which always reads the first
        // field as an unbounded elapsed-hours count and returns the fraction mod 1 day
        // (so "36:00:00" -> 0.5, "25:30:00" -> 0.0625).
        if (hasTimeComponent && TryParseElapsedHmsText(text, out var elapsedFraction))
            return new NumberValue(elapsedFraction);
        // Use the same current-culture-aware parse DATEVALUE uses (CreateExcelTwoDigitYearCulture),
        // not a hardcoded InvariantCulture: a date+time string with a day-of-month > 12 (e.g.
        // "14/3/2024 15:30" under a D/M/Y locale) or a '.'-separated date (e.g. de-DE) must resolve
        // per the system's regional short-date order, matching real Excel and DATEVALUE/CellEntryParser.
        if (DateTime.TryParse(text, CreateExcelTwoDigitYearCulture(),
                System.Globalization.DateTimeStyles.None, out var dt))
            return new NumberValue(dt.TimeOfDay.TotalDays);
        return ErrorValue.Value;
    }

    private static readonly Regex ElapsedHmsTextRegex = new(
        @"^\s*(\d+)\s*:\s*([0-5]?\d)(?:\s*:\s*([0-5]?\d(?:\.\d+)?))?\s*$");

    private static bool TryParseElapsedHmsText(string text, out double fraction)
    {
        fraction = 0;
        var match = ElapsedHmsTextRegex.Match(text);
        if (!match.Success) return false;
        if (!double.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours))
            return false;
        if (!double.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes))
            return false;
        double seconds = 0;
        if (match.Groups[3].Success &&
            !double.TryParse(match.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds))
            return false;

        var totalDays = (hours * 3600 + minutes * 60 + seconds) / 86400.0;
        fraction = totalDays - Math.Floor(totalDays);
        // r580: the arithmetic above MANUFACTURES a NaN that was never parsed. The regex constrains
        // which CHARACTERS may appear (digits only, so no "NaN" or "1e400" literal can get here) but
        // not HOW MANY: a long enough run of digits overflows double, making hours -- and so
        // totalDays -- Infinity, and the line above is then Infinity - Math.Floor(Infinity), which is
        // NaN. r549 found the same manufacture in Infinity % 360. The caller returns this straight
        // out as new NumberValue(fraction), and a cell value may not be non-finite.
        // Excel cannot represent such a time and answers #VALUE!, which is what the caller already
        // produces for text no parser here can read -- so report exactly that.
        if (!double.IsFinite(fraction))
        {
            fraction = 0;
            return false;
        }

        return true;
    }

    private static ScalarValue Datevalue(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, value => DatevalueScalar(value, uses1904DateSystem));
        return DatevalueScalar(args[0], uses1904DateSystem);
    }

    private static ScalarValue DatevalueScalar(ScalarValue value, bool uses1904DateSystem)
    {
        var text = ToText(value);
        if (ExcelTextNumberParser.IsUsStyle(ExcelCulture.Current))
        {
            if (!ExcelTextDateTimeParser.TryParse(text, DateTime.Today, out var usParsed)) return ErrorValue.Value;
            var usSerial = Math.Floor(ExcelTextDateTimeParser.ToSerial(usParsed, uses1904DateSystem));
            // A time-only text is day 0; a text with a date outside the date base is #VALUE!.
            return usParsed.HasDate && usSerial < (uses1904DateSystem ? 0 : 1) ? ErrorValue.Value : new NumberValue(usSerial);
        }

        if (!uses1904DateSystem && TryParseExcelFakeLeapDayValueText(text, CultureInfo.InvariantCulture, out _)) return new NumberValue(60);
        if (!TextHasDateComponent(text)) return ErrorValue.Value;
        if (TryParseMonthYearDateValueText(text, out var monthYearDate))
            return DateValueSerialOrNum(monthYearDate, uses1904DateSystem);
        if (DateTime.TryParse(text, CreateExcelTwoDigitYearCulture(),
                System.Globalization.DateTimeStyles.None, out var dt))
            return DateValueSerialOrNum(dt, uses1904DateSystem);
        return ErrorValue.Value;
    }

    private static ScalarValue DateValueSerialOrNum(DateTime date, bool uses1904DateSystem)
    {
        // Excel's documented behavior: a syntactically valid date_text outside the current
        // date base's representable range yields #VALUE!, not #NUM! (#NUM! is reserved for
        // out-of-range *numeric* arguments elsewhere in the date functions).
        var serial = Math.Floor(DateToSerial(date, uses1904DateSystem));
        return serial < (uses1904DateSystem ? 0 : 1) ? ErrorValue.Value : new NumberValue(serial);
    }

    private static bool TextHasTimeComponent(string text) =>
        DateTimeTextHasTimeSeparatorRegex.IsMatch(text) ||
        DateTimeTextHasAmPmRegex.IsMatch(text);

    private static bool TextHasDateComponent(string text) =>
        DateTimeTextHasDateSeparatorRegex.IsMatch(text) ||
        DateTimeTextHasMonthNameRegex.IsMatch(text);

    private static bool TryParseMonthYearDateValueText(string text, out DateTime dt) =>
        DateTime.TryParseExact(
            text.Trim(),
            [
                "MMMM yyyy", "MMM yyyy", "MMMM, yyyy", "MMM, yyyy", "MMMM-yyyy", "MMM-yyyy",
                // Two-digit-year variants: resolved via MonthYearDateValueCulture's Excel pivot
                // (00-29 -> 2000-2029, 30-99 -> 1930-1999), e.g. "Jan-99" -> Jan 1999.
                "MMMM yy", "MMM yy", "MMMM, yy", "MMM, yy", "MMMM-yy", "MMM-yy",
            ],
            MonthYearDateValueCulture,
            DateTimeStyles.None,
            out dt);

    /// <summary>
    /// Recognizes Excel's fictitious 1900 leap-day literal ("2/29/1900", "02/29/1900", or
    /// "1900-02-29", optionally followed by a time-of-day) in typed/pasted text and maps it to
    /// serial 60, the same way DATEVALUE/TIMEVALUE already do. .NET's <see cref="DateTime"/>
    /// cannot represent that date directly (1900 is not a real leap year), so this is the entry
    /// point non-formula callers (e.g. live cell entry in CellEntryParser) should use instead of
    /// falling through to a plain DateTime.TryParse, which always fails for this literal.
    /// </summary>
    public static bool TryParseExcelFakeLeapDayText(string text, out double serial) =>
        TryParseExcelFakeLeapDayValueText(text, CultureInfo.InvariantCulture, out serial);

    private static bool TryParseExcelFakeLeapDayValueText(string text, CultureInfo culture, out double serial)
    {
        serial = 0;
        var trimmed = text.Trim();
        var match = DateTimeFakeLeapDayTextRegex.Match(trimmed);
        if (!match.Success) return false;

        serial = 60;
        if (match.Groups[1].Success)
        {
            if (!DateTime.TryParse(match.Groups[1].Value, culture, DateTimeStyles.None, out var time))
                return false;
            serial += time.TimeOfDay.TotalDays;
        }

        return true;
    }

    private static ScalarValue Eomonth(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        return MapBinaryMathArgs(args[0], args[1], (value, monthsValue) => DateOffsetScalar(value, monthsValue, uses1904DateSystem, endOfMonth: true));
    }

    private static ScalarValue EomonthScalar(ScalarValue value, int months, bool uses1904DateSystem)
    {
        if (value is BoolValue) return ErrorValue.Value;
        if (!uses1904DateSystem && months == 0 && IsExcelFakeLeapDay(value)) return new NumberValue(59);
        if (!uses1904DateSystem && IsExcelFakeLeapDay(value)) return EomonthFromExcelFakeLeapDay(months);
        int baseYear, baseMonth;
        if (!uses1904DateSystem && IsExcelZeroDate(value)) { baseYear = 1900; baseMonth = 1; }
        else if (TrySerialToDateTime(value, uses1904DateSystem, out var dt)) { baseYear = dt.Year; baseMonth = dt.Month; }
        else return ErrorValue.Num;
        if (!TryAddMonthsToExcelYearMonth(baseYear, baseMonth, months, out var year, out var month)) return ErrorValue.Num;
        try
        {
            // The calendar's real month length is used (1900 counts 28 days in February here, so
            // EOMONTH(0,1) is 59 as in Excel); month arithmetic avoids overflowing DateTime at Dec 9999.
            var eomonth = new DateTime(year, month, DateTime.DaysInMonth(year, month));
            return DateOffsetResultSerial(eomonth, uses1904DateSystem);
        }
        catch { return ErrorValue.Num; }
    }

    private static ScalarValue DateOffsetResultSerial(DateTime date, bool uses1904DateSystem)
    {
        if (date.Year < 1900) return ErrorValue.Num;
        double serial = DateToSerial(date, uses1904DateSystem: false);
        return new NumberValue(uses1904DateSystem ? serial - 1462 : serial);
    }

    private static ScalarValue EomonthFromExcelFakeLeapDay(int months)
    {
        if (!TryAddMonthsToExcelYearMonth(1900, 2, months, out var year, out var month))
            return ErrorValue.Num;

        return ExcelDateSerialFromParts(year, month, DaysInExcelMonth(year, month));
    }

    private static bool TryAddMonthsToExcelYearMonth(int year, int month, int offset, out int targetYear, out int targetMonth)
    {
        long zeroBasedMonth = (long)year * 12 + month - 1 + offset;
        targetYear = (int)Math.DivRem(zeroBasedMonth, 12, out var monthIndex);
        if (monthIndex < 0)
        {
            targetYear--;
            monthIndex += 12;
        }

        targetMonth = (int)monthIndex + 1;
        return targetYear is >= 1 and <= 9999;
    }

    private static ScalarValue ExcelDateSerialFromParts(int year, int month, int day, bool uses1904DateSystem = false)
    {
        if (!uses1904DateSystem && year == 1900 && month == 2 && day == 29) return new NumberValue(60);
        try
        {
            var serial = DateToSerial(new DateTime(year, month, day), uses1904DateSystem);
            return serial < (uses1904DateSystem ? 0 : 1) ? ErrorValue.Num : new NumberValue(serial);
        }
        catch { return ErrorValue.Num; }
    }

    private static ScalarValue Weeknum(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args.Count > 1 && args[1] is ErrorValue e1) return e1;
        var returnTypeArg = args.Count > 1 ? args[1] : new NumberValue(1);
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        return MapBinaryMathArgs(args[0], returnTypeArg, (value, returnType) => WeeknumScalar(value, returnType, uses1904DateSystem));
    }

    private static ScalarValue WeeknumScalar(ScalarValue value, ScalarValue returnTypeValue, bool uses1904DateSystem)
    {
        if (returnTypeValue is BoolValue) return ErrorValue.Value;
        double rawReturnType = ToNumber(returnTypeValue);
        if (!double.IsFinite(rawReturnType)) return ErrorValue.Num;
        int returnType = (int)rawReturnType;
        return WeeknumScalar(value, returnType, uses1904DateSystem);
    }

    private static ScalarValue WeeknumScalar(ScalarValue value, int returnType, bool uses1904DateSystem)
    {
        if (value is BoolValue) return ErrorValue.Value;
        var serialValue = DateFunctionSerial(value, uses1904DateSystem);
        if (serialValue is ErrorValue error) return error;
        double rawSerial = Math.Floor(((NumberValue)serialValue).Value);
        // Excel evaluates a direct text argument to WEEKNUM in the 1900
        // calendar after coercing it to a workbook serial. A text cell uses
        // the workbook calendar, as does a numeric argument.
        bool calendar1904 = uses1904DateSystem && value is not DirectTextLiteralValue;
        if (!ExcelDateSystem.TrySerialToDate(rawSerial, calendar1904, out var dt)) return ErrorValue.Num;
        if (returnType == 21)
            return new NumberValue(ExcelIsoWeeknum(dt, calendar1904));

        int firstDay = returnType switch
        {
            1 or 17 => 6,
            2 or 11 => 0,
            12 => 1,
            13 => 2,
            14 => 3,
            15 => 4,
            16 => 5,
            _ => -1
        };
        if (firstDay < 0) return ErrorValue.Num;
        if (!calendar1904 && rawSerial == 0)
            return new NumberValue(firstDay == 6 ? 0 : 1);
        var jan1 = new DateTime(dt.Year, 1, 1);
        int jan1Serial = (int)Math.Floor(DateToSerial(jan1, calendar1904));
        int jan1Dow = (ExcelDowToMonIndex(jan1, calendar1904) - firstDay + 7) % 7;
        // Day-of-year computed from raw serial arithmetic rather than DateTime subtraction:
        // ExcelDateSystem.SerialToDate collapses the 1900 phantom leap day (serial 60,
        // "1900-02-29") onto the same real DateTime as serial 59 ("1900-02-28"), so a
        // DateTime-based difference would put both serials in the same week.
        int dayOfYear = (int)rawSerial - jan1Serial;
        return new NumberValue((dayOfYear + jan1Dow) / 7 + 1);
    }

    private static ScalarValue Isoweeknum(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, value => IsoweeknumScalar(value, uses1904DateSystem));
        return IsoweeknumScalar(args[0], uses1904DateSystem);
    }

    private static ScalarValue IsoweeknumScalar(ScalarValue value, bool uses1904DateSystem)
    {
        var serialValue = DateFunctionSerial(value, uses1904DateSystem);
        if (serialValue is ErrorValue error) return error;
        double day = Math.Floor(((NumberValue)serialValue).Value);
        if (!ExcelDateSystem.TrySerialToDate(day, uses1904DateSystem, out var dt)) return ErrorValue.Num;
        return new NumberValue(ExcelIsoWeeknum(dt, uses1904DateSystem));
    }

    private static ScalarValue DateFunctionSerial(ScalarValue value, bool uses1904DateSystem)
    {
        if (value is ErrorValue error) return error;
        if (value is not (TextValue or DirectTextLiteralValue))
            return new NumberValue(ToNumber(value));

        string text = ToText(value);
        if (!ExcelTextNumberParser.TryParse(text, out double serial, uses1904DateSystem))
            return ErrorValue.Value;
        bool hasDate = ExcelTextNumberParser.IsUsStyle(ExcelCulture.Current)
            ? ExcelTextDateTimeParser.TryParse(text, DateTime.Today, out var parsed) && parsed.HasDate
            : TextHasDateComponent(text);
        if (hasDate && serial < (uses1904DateSystem ? 0 : 1))
            return ErrorValue.Value;
        return new NumberValue(serial);
    }

    private static ScalarValue Workday(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (!WorkdayRangesCompatible(args[0], args[1])) return ErrorValue.Value;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        TryCollectWorkdayHolidays(args.Count > 2 ? args[2] : null, uses1904DateSystem, false, out var holidays, out var holidayError);
        return MapBinaryMathArgs(args[0], args[1], (startDate, daysValue) =>
            WorkdayScalar(startDate, daysValue, holidays, holidayError, uses1904DateSystem));
    }

    private static ScalarValue WorkdayScalar(ScalarValue startDate, ScalarValue daysValue, HashSet<double> holidays, ErrorValue? holidayError, bool uses1904DateSystem)
    {
        startDate = WorkdayDateArgument(startDate, uses1904DateSystem);
        if (startDate is ErrorValue) return startDate;
        if (!TryWorkdayOffset(daysValue, uses1904DateSystem, out int days, out var offsetError)) return offsetError!;
        double serial = ((NumberValue)startDate).Value;
        if (days == 0) return new NumberValue(serial - (uses1904DateSystem ? 1462 : 0));
        if (holidayError is not null) return holidayError;
        return WorkdayScalar(serial, days, holidays, uses1904DateSystem);
    }

    private static ScalarValue WorkdayScalar(double serial, int days, HashSet<double> holidays, bool uses1904DateSystem)
    {
        // WORKDAY always returns a whole-day serial — Excel discards any time-of-day
        // fraction carried by the start date before walking forward/back.
        //
        // Walk in Excel-serial space rather than via DateTime.AddDays: ExcelDateSystem
        // collapses the 1900 phantom leap day (serial 60, "1900-02-29") onto the same real
        // DateTime as serial 59 ("1900-02-28"), so re-deriving the serial from a DateTime
        // after stepping through that boundary would silently skip serial 60 (a single
        // AddDays(1) from serial 59 lands straight on serial 61).
        int sign = days < 0 ? -1 : 1;
        double maxSerial = ExcelDateSystem.DateToSerial(DateTime.MaxValue.Date, false);
        // Even an all-working calendar cannot satisfy more offsets than the number of
        // available serial days. Reject impossible offsets before walking the calendar.
        if (Math.Abs((long)days) > (sign < 0 ? serial : maxSerial - serial))
            return ErrorValue.Num;
        int remaining = Math.Abs(days);
        // Skip full weeks when there are no holidays — 5 workdays = 7 calendar days
        if (remaining > 5 && holidays.Count == 0)
        {
            int fullWeeks = (remaining - 1) / 5; // keep ≥5 left so day-of-week boundary is handled correctly
            serial += (double)sign * fullWeeks * 7;
            remaining -= fullWeeks * 5;
        }
        while (remaining > 0)
        {
            serial += sign;
            if (serial < 0 || serial > maxSerial) return ErrorValue.Num;
            if (ExcelDowToMonIndex(serial, false) < 5 && !holidays.Contains(serial))
                remaining--;
        }
        // Excel returns #NUM! when the resulting workday falls outside the valid serial-date range.
        // The pre-refactor loop got this implicitly by calling SerialToDate() on every candidate day
        // (which threw past the max serial); the serial-keyed holiday lookup no longer does, so the
        // out-of-range result must be validated explicitly here.
        if (serial < (uses1904DateSystem ? 1462 : 0) || serial > maxSerial)
            return ErrorValue.Num;
        return new NumberValue(serial - (uses1904DateSystem ? 1462 : 0));
    }

    private static ScalarValue Networkdays(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (!WorkdayRangesCompatible(args[0], args[1])) return ErrorValue.Value;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        TryCollectWorkdayHolidays(args.Count > 2 ? args[2] : null, uses1904DateSystem, true, out var holidays, out var holidayError);
        return MapBinaryMathArgs(args[0], args[1], (startDate, endDate) =>
            NetworkdaysScalar(startDate, endDate, holidays, holidayError, uses1904DateSystem));
    }

    private static ScalarValue NetworkdaysScalar(ScalarValue startDate, ScalarValue endDate, HashSet<double> holidays, ErrorValue? holidayError, bool uses1904DateSystem)
    {
        startDate = WorkdayDateArgument(startDate, uses1904DateSystem);
        if (startDate is ErrorValue) return startDate;
        endDate = WorkdayDateArgument(endDate, uses1904DateSystem);
        if (endDate is ErrorValue) return endDate;
        if (holidayError is not null) return holidayError;
        // Count in Excel-serial space rather than via DateTime subtraction: DateTime collapses
        // the 1900 phantom leap day (serial 60, "1900-02-29") onto the same real date as serial
        // 59 ("1900-02-28"), so a span whose endpoints straddle that boundary would otherwise
        // be undercounted by one distinct day.
        double startSerial = Math.Floor(ToNumber(startDate));
        double endSerial   = Math.Floor(ToNumber(endDate));
        int sign = startSerial <= endSerial ? 1 : -1;
        double lo = Math.Min(startSerial, endSerial);
        double hi = Math.Max(startSerial, endSerial);
        int count = CountExcelWeekdaysInclusive(lo, hi, false);
        foreach (var hSerial in holidays)
        {
            if (hSerial >= lo && hSerial <= hi && ExcelDowToMonIndex(hSerial, false) < 5)
                count--;
        }
        return new NumberValue(sign * count);
    }

    // Workday functions use the 1900 serial calendar internally. A literal
    // date string in a 1904 workbook is parsed in that workbook's epoch
    // before being interpreted as a 1900 serial.
    private static ScalarValue WorkdayDateArgument(ScalarValue value, bool uses1904DateSystem)
    {
        if (value is ErrorValue) return value;
        if (value is BoolValue) return ErrorValue.Value;
        bool literal1904 = uses1904DateSystem && value is DirectTextLiteralValue;
        value = DateFunctionSerial(value, uses1904DateSystem);
        if (value is ErrorValue) return value;
        double serial = Math.Floor(((NumberValue)value).Value);
        if (!TrySerialToDateTime(new NumberValue(serial), uses1904DateSystem, out _)) return ErrorValue.Num;
        return new NumberValue(serial + (uses1904DateSystem && !literal1904 ? 1462 : 0));
    }

    private static bool WorkdayRangesCompatible(ScalarValue first, ScalarValue second) =>
        first is not RangeValue a || second is not RangeValue b ||
        ((a.RowCount == b.RowCount || a.RowCount == 1 || b.RowCount == 1) &&
         (a.ColCount == b.ColCount || a.ColCount == 1 || b.ColCount == 1));

    private static bool TryWorkdayOffset(ScalarValue value, bool uses1904DateSystem, out int days, out ErrorValue? error)
    {
        days = 0;
        error = null;
        if (value is ErrorValue valueError) { error = valueError; return false; }
        if (value is BoolValue) { error = ErrorValue.Value; return false; }
        double raw;
        if (value is TextValue or DirectTextLiteralValue)
        {
            if (!ExcelTextNumberParser.TryParse(ToText(value), out raw, uses1904DateSystem))
            {
                error = ErrorValue.Value;
                return false;
            }
        }
        else raw = ToNumber(value);
        if (!double.IsFinite(raw) || raw < int.MinValue + 1 || raw > int.MaxValue)
        {
            error = ErrorValue.Num;
            return false;
        }
        days = (int)Math.Truncate(raw);
        return true;
    }

    private static bool TryCollectWorkdayHolidays(ScalarValue? arg, bool uses1904DateSystem, bool networkdays,
        out HashSet<double> holidays, out ErrorValue? error)
    {
        holidays = new HashSet<double>();
        error = null;
        if (arg is null or BlankValue) return true;
        if (arg is RangeValue)
        {
            if (!TryCollectHolidays(arg, uses1904DateSystem, out var rangeHolidays, out error)) return false;
            foreach (double serial in rangeHolidays) holidays.Add(serial + (uses1904DateSystem ? 1462 : 0));
            return true;
        }
        if (arg is ErrorValue argError) { error = argError; return false; }
        if (arg is BoolValue) { error = ErrorValue.Value; return false; }
        var date = WorkdayDateArgument(arg, uses1904DateSystem);
        if (date is ErrorValue dateError) { error = dateError; return false; }
        double result = ((NumberValue)date).Value;
        // WORKDAY's scalar holidays use the workbook calendar even for literals.
        if (!networkdays && uses1904DateSystem && arg is DirectTextLiteralValue) result += 1462;
        holidays.Add(result);
        return true;
    }

    private static int CountWeekdaysInclusive(DateTime lo, DateTime hi)
    {
        int totalDays = (int)(hi - lo).TotalDays + 1;
        int fullWeeks = totalDays / 7;
        int count = fullWeeks * 5;
        int startDow = (int)lo.DayOfWeek; // 0=Sun, 1=Mon, …, 6=Sat
        for (int i = 0; i < totalDays % 7; i++)
        {
            int dow = (startDow + i) % 7;
            if (dow != 0 && dow != 6) count++;
        }
        return count;
    }

    private static int CountExcelWeekdaysInclusive(double loSerial, double hiSerial, bool uses1904DateSystem)
    {
        int totalDays = (int)(hiSerial - loSerial) + 1;
        int fullWeeks = totalDays / 7;
        int count = fullWeeks * 5;
        int startDow = ExcelDowToMonIndex(loSerial, uses1904DateSystem);
        for (int i = 0; i < totalDays % 7; i++)
        {
            int dow = (startDow + i) % 7;
            if (dow < 5) count++;
        }
        return count;
    }

    private static ScalarValue Days(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        return MapBinaryMathArgs(args[0], args[1], (endDate, startDate) => DaysScalar(endDate, startDate, uses1904DateSystem));
    }

    private static ScalarValue DaysScalar(ScalarValue endDate, ScalarValue startDate, bool uses1904DateSystem)
    {
        endDate = DateSerialArgument(endDate, uses1904DateSystem);
        startDate = DateSerialArgument(startDate, uses1904DateSystem);
        // Validate both operands are representable dates, but compute the difference directly
        // in serial space rather than round-tripping through DateTime: ExcelDateSystem.SerialToDate
        // maps both the 1900 phantom-leap-day serial 60 ("1900-02-29") and serial 59
        // ("1900-02-28") onto the same DateTime, so a DateTime-based difference silently
        // collapses that boundary (e.g. DAYS(60,59) would come out 0 instead of 1).
        if (!TrySerialToDateTime(endDate, uses1904DateSystem, out _))   return ErrorValue.Num;
        if (!TrySerialToDateTime(startDate, uses1904DateSystem, out _)) return ErrorValue.Num;
        // DAYS truncates both serials to whole days first (DAYS(44000.9,44000.1) is 0).
        return new NumberValue(ExcelDateSystem.SerialDayDifference(Math.Floor(ToNumber(startDate)), Math.Floor(ToNumber(endDate))));
    }

    private static ScalarValue Days360(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        if (args.Count > 2 && args[2] is ErrorValue e2) return e2;
        var methodArg = args.Count > 2 ? args[2] : BlankValue.Instance;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        return MapTernaryTextArgs(args[0], args[1], methodArg, (start, end, method) => Days360Scalar(start, end, method, uses1904DateSystem));
    }

    private static ScalarValue Days360Scalar(ScalarValue startDate, ScalarValue endDate, ScalarValue methodValue, bool uses1904DateSystem)
    {
        startDate = DateSerialArgument(startDate, uses1904DateSystem);
        endDate = DateSerialArgument(endDate, uses1904DateSystem);
        bool european = methodValue is not BlankValue && ToNumber(methodValue) != 0;
        if (!TrySerialToDateTime(startDate, uses1904DateSystem, out var startRaw)) return ErrorValue.Num;
        if (!TrySerialToDateTime(endDate, uses1904DateSystem, out var endRaw)) return ErrorValue.Num;
        var startDt = startRaw.Date;
        var endDt   = endRaw.Date;
        // The 1900 phantom leap day (serial 60) collapses onto the same DateTime as serial 59
        // ("1900-02-28"), which would otherwise give it the wrong day-of-month component (28)
        // for 30/360 day counting; DAY(60) is already special-cased to 29 elsewhere in this
        // file (see DayScalar) -- match that here.
        bool startIsFakeLeapDay = !uses1904DateSystem && IsExcelFakeLeapDay(startDate);
        bool endIsFakeLeapDay   = !uses1904DateSystem && IsExcelFakeLeapDay(endDate);
        double days = european
            ? Days30E360(startDt, endDt, startIsFakeLeapDay, endIsFakeLeapDay)
            : Days30US360Days360(startDt, endDt, startIsFakeLeapDay, endIsFakeLeapDay);
        return new NumberValue(Math.Truncate(days));
    }

    private static ScalarValue Yearfrac(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        if (args.Count > 2 && args[2] is ErrorValue e2) return e2;
        var basisArg = args.Count > 2 ? args[2] : BlankValue.Instance;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        return MapTernaryTextArgs(args[0], args[1], basisArg, (start, end, basis) => YearfracScalar(start, end, basis, uses1904DateSystem));
    }

    private static ScalarValue YearfracScalar(ScalarValue startDate, ScalarValue endDate, ScalarValue basisValue, bool uses1904DateSystem)
    {
        double rawBasis = basisValue is not BlankValue ? ToNumber(basisValue) : 0;
        if (!double.IsFinite(rawBasis)) return ErrorValue.Num;
        int basis = (int)rawBasis;
        if (basis < 0 || basis > 4) return ErrorValue.Num;
        return YearfracScalar(startDate, endDate, basis, uses1904DateSystem);
    }

    private static ScalarValue YearfracScalar(ScalarValue startDate, ScalarValue endDate, int basis, bool uses1904DateSystem)
    {
        startDate = DateSerialArgument(startDate, uses1904DateSystem);
        endDate = DateSerialArgument(endDate, uses1904DateSystem);
        if (!TrySerialToDateTime(startDate, uses1904DateSystem, out var startRaw)) return ErrorValue.Num;
        if (!TrySerialToDateTime(endDate, uses1904DateSystem, out var endRaw)) return ErrorValue.Num;
        var startDt = startRaw.Date;
        var endDt   = endRaw.Date;
        // The 1900 phantom leap day (serial 60) collapses onto the same DateTime as serial 59
        // ("1900-02-28"): track which endpoint (if either) is really serial 60 so the day-of-
        // month component used by basis 0/4 below can be corrected for it (DAY(60) is already
        // special-cased to 29 elsewhere in this file -- see DayScalar), and keep the raw
        // serials alongside the DateTimes so ordering/day-count can be done in serial space,
        // which -- unlike the collapsed DateTimes -- still tells 59 and 60 apart.
        bool startIsFakeLeapDay = !uses1904DateSystem && IsExcelFakeLeapDay(startDate);
        bool endIsFakeLeapDay   = !uses1904DateSystem && IsExcelFakeLeapDay(endDate);
        double startSerial = Math.Floor(ToNumber(startDate));
        double endSerial   = Math.Floor(ToNumber(endDate));
        // Excel's YEARFRAC always returns a non-negative fraction regardless of
        // which date is earlier — normalize order up front so every basis's
        // day-count math (which is not symmetric under swap) yields the same
        // magnitude as the argument order (start, end) would.
        if (startSerial > endSerial)
        {
            (startDt, endDt) = (endDt, startDt);
            (startIsFakeLeapDay, endIsFakeLeapDay) = (endIsFakeLeapDay, startIsFakeLeapDay);
            (startSerial, endSerial) = (endSerial, startSerial);
        }
        // Diff the raw serials directly rather than round-tripping through DateTime:
        // ExcelDateSystem.SerialToDate maps both serial 59 and 60 onto the identical
        // DateTime, so a DateTime-based diff silently collapses that boundary (e.g.
        // YEARFRAC(59,60,3) would come out 0 instead of the correct 1/365). Same technique
        // already used by DATEDIF's "D" unit and by DAYS.
        double totalDays = ExcelDateSystem.SerialDayDifference(startSerial, endSerial);
        double result = basis switch
        {
            1 => totalDays / ActualActualDenominator(startDt, endDt),
            2 => totalDays / 360.0,
            3 => totalDays / 365.0,
            4 => Days30E360(startDt, endDt, startIsFakeLeapDay, endIsFakeLeapDay) / 360.0,
            _ => Days30US360(startDt, endDt, startIsFakeLeapDay, endIsFakeLeapDay) / 360.0
        };
        return new NumberValue(result);
    }

    private static double ActualActualDenominator(DateTime start, DateTime end)
    {
        // Defensive normalization: YearfracScalar already swaps reversed ranges
        // before calling this helper, but keep this guard so the denominator
        // stays well-defined for any other caller — without it, a reversed
        // range would leave the averaging loop empty and divide by zero,
        // yielding ±infinity instead of a finite result.
        if (start > end) (start, end) = (end, start);

        // Excel basis 1 special case: for a span of at most one year, the
        // denominator is 366 only if Feb 29 falls within [start, end), OR both
        // endpoints are in the same leap year; otherwise 365.  The average-of-
        // spanned-years formula applies only when end > start.AddYears(1).
        // Check the same-year case before AddYears: the supported date range ends
        // at 9999-12-31, where adding one year throws even for a zero-day span.
        if (start.Year == end.Year)
            return DateTime.IsLeapYear(start.Year) ? 366.0 : 365.0;

        if (end <= start.AddYears(1))
        {
            // Cross-year span ≤1 year: check whether Feb 29 lies in [start, end).
            // Feb 29 in start.Year: only possible when start.Year is a leap year.
            if (DateTime.IsLeapYear(start.Year))
            {
                var feb29Start = new DateTime(start.Year, 2, 29);
                if (start <= feb29Start && feb29Start < end)
                    return 366.0;
            }
            // Feb 29 in end.Year: only possible when end.Year is a leap year.
            if (DateTime.IsLeapYear(end.Year))
            {
                var feb29End = new DateTime(end.Year, 2, 29);
                if (feb29End >= start && feb29End < end)
                    return 366.0;
            }
            return 365.0;
        }

        // True multi-year span: average the length of each spanned calendar year.
        double total = 0;
        for (int y = start.Year; y <= end.Year; y++)
            total += DateTime.IsLeapYear(y) ? 366.0 : 365.0;
        return total / (end.Year - start.Year + 1);
    }

    // DAYS360 US (NASD) method as Excel actually computes it (measured through COM): a start date on the last
    // day of February counts as the 30th (DAYS360(2/28/2019,3/31/2019) is 30, DAYS360(2/28/2019,2/28/2019) is -2
    // because an end date in February is left alone), then the usual day-31 reductions apply.
    private static double Days30US360Days360(DateTime d1, DateTime d2, bool d1IsFakeLeapDay = false, bool d2IsFakeLeapDay = false)
    {
        int y1 = d1.Year, m1 = d1.Month, dd1 = d1IsFakeLeapDay ? 29 : d1.Day;
        int y2 = d2.Year, m2 = d2.Month, dd2 = d2IsFakeLeapDay ? 29 : d2.Day;
        // (In 1900 the 28th is not promoted here - DAYS360(59,61) is 3 - although YEARFRAC basis 0 does promote it.)
        if ((d1IsFakeLeapDay || IsExcelNasdLastDayOfFebruary(d1)) && d1.Year != 1900) dd1 = 30;
        if (dd1 == 31) dd1 = 30;
        if (dd2 == 31 && dd1 == 30) dd2 = 30;
        return 360.0 * (y2 - y1) + 30.0 * (m2 - m1) + (dd2 - dd1);
    }

    // YEARFRAC basis 0. Unlike DAYS360 the "end date is 31 and the start is the 30th/31st" test looks at the
    // ORIGINAL start day, before a last-of-February start is promoted to the 30th (so 2/28/2001 -> 3/31/2001 is 31
    // days here but 30 for DAYS360).
    private static double Days30US360(DateTime d1, DateTime d2, bool d1IsFakeLeapDay = false, bool d2IsFakeLeapDay = false)
    {
        int y1 = d1.Year, m1 = d1.Month, dd1 = d1IsFakeLeapDay ? 29 : d1.Day;
        int y2 = d2.Year, m2 = d2.Month, dd2 = d2IsFakeLeapDay ? 29 : d2.Day;
        // The phantom 1900-02-29 (serial 60) is not promoted (YEARFRAC(60,61,0) is 2/360) while the real
        // 1900-02-28 is (YEARFRAC(59,61,0) is 1/360).
        bool d1LastFeb = !d1IsFakeLeapDay && IsExcelNasdLastDayOfFebruary(d1);
        bool d2LastFeb = !d2IsFakeLeapDay && IsExcelNasdLastDayOfFebruary(d2);
        if (d1LastFeb && d2LastFeb) dd2 = 30;
        if (dd2 == 31 && dd1 >= 30) dd2 = 30;
        if (d1LastFeb || dd1 == 31) dd1 = 30;
        return 360.0 * (y2 - y1) + 30.0 * (m2 - m1) + (dd2 - dd1);
    }

    private static bool IsExcelNasdLastDayOfFebruary(DateTime date) =>
        date.Month == 2 &&
        date.Day == DateTime.DaysInMonth(date.Year, 2);

    private static double Days30E360(DateTime d1, DateTime d2, bool d1IsFakeLeapDay = false, bool d2IsFakeLeapDay = false)
    {
        int y1 = d1.Year, m1 = d1.Month, dd1 = d1IsFakeLeapDay ? 29 : d1.Day;
        int y2 = d2.Year, m2 = d2.Month, dd2 = d2IsFakeLeapDay ? 29 : d2.Day;
        if (dd1 == 31) dd1 = 30;
        if (dd2 == 31) dd2 = 30;
        return 360.0 * (y2 - y1) + 30.0 * (m2 - m1) + (dd2 - dd1);
    }

    private static int DowToMonIndex(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Monday    => 0,
        DayOfWeek.Tuesday   => 1,
        DayOfWeek.Wednesday => 2,
        DayOfWeek.Thursday  => 3,
        DayOfWeek.Friday    => 4,
        DayOfWeek.Saturday  => 5,
        _                   => 6 // Sunday
    };

    private static int ExcelDowToMonIndex(DateTime date, bool uses1904DateSystem = false)
    {
        if (uses1904DateSystem)
            return DowToMonIndex(date.DayOfWeek);

        int serial = (int)Math.Floor(DateToSerial(date));
        return ExcelDowToMonIndex(serial);
    }

    private static int ExcelDowToMonIndex(int serial) => ((serial + 5) % 7 + 7) % 7;

    // Weekday from a raw Excel serial rather than a (possibly already-collapsed) DateTime.
    // For the 1900 date system this is pure modular arithmetic on the serial itself, so it
    // correctly distinguishes the phantom leap-day serial 60 ("1900-02-29") from serial 59
    // ("1900-02-28") even though both map to the same real DateTime — unlike going through
    // ExcelDowToMonIndex(DateTime, bool), which re-derives the serial from that DateTime and
    // so cannot tell 59 and 60 apart.
    private static int ExcelDowToMonIndex(double serial, bool uses1904DateSystem) =>
        uses1904DateSystem
            ? DowToMonIndex(SerialToDate(serial, true).DayOfWeek)
            : ExcelDowToMonIndex((int)Math.Floor(serial));

    private static int ExcelIsoWeeknum(DateTime date, bool uses1904DateSystem = false)
    {
        int serial = (int)Math.Floor(DateToSerial(date, uses1904DateSystem));
        int dowMon0 = uses1904DateSystem ? DowToMonIndex(date.DayOfWeek) : ExcelDowToMonIndex(serial);
        int thursdaySerial = serial + (3 - dowMon0);
        int weekYear = SerialToDate(thursdaySerial, uses1904DateSystem).Year;
        int jan4Serial = (int)Math.Floor(DateToSerial(new DateTime(weekYear, 1, 4), uses1904DateSystem));
        int week1MondaySerial = jan4Serial - (uses1904DateSystem
            ? DowToMonIndex(new DateTime(weekYear, 1, 4).DayOfWeek)
            : ExcelDowToMonIndex(jan4Serial));
        return (serial - week1MondaySerial) / 7 + 1;
    }

    // Holidays are keyed by the raw floored Excel serial, NOT by the resolved DateTime:
    // ExcelDateSystem.SerialToDate collapses the 1900 phantom leap day (serial 60,
    // "1900-02-29") onto the same real DateTime as serial 59 ("1900-02-28"), so storing
    // (and later looking up) by DateTime would make a holiday specified at either serial
    // indistinguishable from — and silently suppress — the other. Keying by serial instead
    // matches how the candidate-day loops in WorkdayScalar/NetworkdaysScalar/*Intl already
    // walk in serial space rather than DateTime space.
    private static bool TryCollectHolidays(ScalarValue? arg, bool uses1904DateSystem, out HashSet<double> holidays, out ErrorValue? error)
    {
        holidays = new HashSet<double>();
        error = null;
        if (arg is RangeValue rv)
        {
            foreach (var v in rv.Flatten())
            {
                if (v is ErrorValue rangeError)
                {
                    error = rangeError;
                    return false;
                }
                if (TryCellNumber(v, out double serial))
                {
                    if (!TrySerialToDateTime(new NumberValue(serial), uses1904DateSystem, out _))
                    {
                        error = ErrorValue.Num;
                        return false;
                    }
                    holidays.Add(Math.Floor(serial));
                }
                else if (v is TextValue)
                {
                    // Excel: a text cell in the holidays list is #VALUE! (verified through COM).
                    error = ErrorValue.Value;
                    return false;
                }
            }
        }
        else if (arg is not null && TryHolidayScalarNumber(arg, out double s))
        {
            if (!TrySerialToDateTime(new NumberValue(s), uses1904DateSystem, out _))
            {
                error = ErrorValue.Num;
                return false;
            }
            holidays.Add(Math.Floor(s));
        }
        else if (arg is TextValue or DirectTextLiteralValue)
        {
            error = ErrorValue.Value;
            return false;
        }
        return true;
    }

    // A single (non-range) holiday argument is coerced the same way the start/end/days
    // scalar arguments already are (see ToNumber): a text-literal or text-cell date such as
    // "1/2/2024" must parse to its serial number rather than being silently dropped. This
    // intentionally does NOT extend to text cells inside a holidays *range* above — matching
    // how ranges elsewhere (e.g. SUM) ignore text cells while a direct scalar argument coerces.
    private static bool TryHolidayScalarNumber(ScalarValue value, out double number)
    {
        if (TryCellNumber(value, out number)) return true;
        if (value is DirectTextLiteralValue or TextValue)
            return ExcelTextNumberParser.TryParse(ToText(value), out number);
        return false;
    }
}
