using System.Globalization;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class ExcelParityDateSerialTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=DATE(1900,1,1)", 1)]
    [InlineData("=DATE(1900,2,28)", 59)]
    [InlineData("=DATE(1900,2,29)", 60)]
    [InlineData("=DATE(1900,3,0)", 60)]
    [InlineData("=DATE(1900,2,0)", 31)]
    [InlineData("=DATE(1900,3,-1)", 59)]
    [InlineData("=DATE(1900,3,1)", 61)]
    [InlineData("=DATE(2024,1,15)", 45306)]
    public void Date_ReturnsExcelSerialNumbers(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void DateAndTime_RangeFirstArgument_SpillElementwise()
    {
        var years = Sheet((1, 1, 2024), (2, 1, 2025));
        var hours = Sheet((1, 1, 1), (2, 1, 13));

        AssertColumn(_eval.Evaluate("=DATE(A1:A2,1,15)", years), new NumberValue(45306), new NumberValue(45672));
        AssertColumn(
            _eval.Evaluate("=TIME(A1:A2,30,0)", hours),
            new NumberValue(0.0625),
            new NumberValue(0.5625));
    }

    [Fact]
    public void DateAndTime_RangeTrailingArguments_SpillElementwise()
    {
        var dateParts = Sheet((1, 1, 1), (2, 1, 2));
        var timeParts = Sheet((1, 1, 15), (2, 1, 45));

        AssertColumn(_eval.Evaluate("=DATE(2024,A1:A2,15)", dateParts), new NumberValue(45306), new NumberValue(45337));
        AssertColumn(_eval.Evaluate("=DATE(2024,1,A1:A2)", dateParts), new NumberValue(45292), new NumberValue(45293));
        AssertColumn(_eval.Evaluate("=TIME(1,A1:A2,0)", timeParts), new NumberValue(75.0 / 1440.0), new NumberValue(105.0 / 1440.0));
        AssertColumn(_eval.Evaluate("=TIME(1,0,A1:A2)", timeParts), new NumberValue(3615.0 / 86400.0), new NumberValue(3645.0 / 86400.0));
    }

    [Theory]
    [InlineData("=DATE(1900,-1,62)", 1)]
    public void Date_AllowsMonthUnderflowWhenRolloverReachesValidExcelSerial(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void Date_ReturnsNumWhenMonthUnderflowRollsToSerialZero()
    {
        _eval.Evaluate("=DATE(1900,0,31)", Sheet()).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=YEAR(1)", 1900)]
    [InlineData("=MONTH(1)", 1)]
    [InlineData("=DAY(1)", 1)]
    [InlineData("=WEEKDAY(1)", 1)]
    [InlineData("=YEAR(0)", 1900)]
    [InlineData("=MONTH(0)", 1)]
    [InlineData("=DAY(0)", 0)]
    [InlineData("=WEEKDAY(0)", 7)]
    [InlineData("=YEAR(0.5)", 1900)]
    [InlineData("=MONTH(0.5)", 1)]
    [InlineData("=DAY(0.5)", 0)]
    [InlineData("=WEEKNUM(0)", 0)]
    [InlineData("=ISOWEEKNUM(0)", 52)]
    [InlineData("=YEAR(59)", 1900)]
    [InlineData("=MONTH(59)", 2)]
    [InlineData("=DAY(59)", 28)]
    [InlineData("=WEEKDAY(59)", 3)]
    [InlineData("=YEAR(60)", 1900)]
    [InlineData("=MONTH(60)", 2)]
    [InlineData("=DAY(60)", 29)]
    [InlineData("=WEEKDAY(60)", 4)]
    [InlineData("=YEAR(61)", 1900)]
    [InlineData("=MONTH(61)", 3)]
    [InlineData("=DAY(61)", 1)]
    [InlineData("=WEEKDAY(61)", 5)]
    public void DatePartFunctions_InterpretExcelSerialNumbers(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void DateFunctions_UseWorkbook1904DateSystem()
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");

        _eval.Evaluate("=DATE(1904,1,1)", sheet, workbook).Should().Be(new NumberValue(0));
        _eval.Evaluate("=DATE(2024,1,15)", sheet, workbook)
            .Should().Be(new NumberValue(Serial1904(new DateTime(2024, 1, 15))));
        _eval.Evaluate("=YEAR(0)", sheet, workbook).Should().Be(new NumberValue(1904));
        _eval.Evaluate("=MONTH(0)", sheet, workbook).Should().Be(new NumberValue(1));
        _eval.Evaluate("=DAY(0)", sheet, workbook).Should().Be(new NumberValue(1));
        _eval.Evaluate("=WEEKDAY(0)", sheet, workbook).Should().Be(new NumberValue(6));
    }

    [Fact]
    public void DateOffsetAndDayCountFunctions_UseWorkbook1904DateSystem()
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");

        _eval.Evaluate("=DATEVALUE(\"1904-01-01\")", sheet, workbook).Should().Be(new NumberValue(0));
        // R43-formula-datetime-parse-2-4: a syntactically valid date_text before the current
        // date base's epoch floor is Excel's documented #VALUE! case, not #NUM! - the epoch
        // floor itself shifts with the workbook's 1904 date system, but the error code does not.
        _eval.Evaluate("=DATEVALUE(\"1903-12-31\")", sheet, workbook).Should().Be(ErrorValue.Value);
        _eval.Evaluate("=EDATE(DATE(1904,1,31),1)", sheet, workbook)
            .Should().Be(new NumberValue(Serial1904(new DateTime(1904, 2, 29))));
        _eval.Evaluate("=EOMONTH(DATE(1904,1,1),0)", sheet, workbook)
            .Should().Be(new NumberValue(Serial1904(new DateTime(1904, 1, 31))));
        _eval.Evaluate("=WORKDAY(DATE(1904,1,1),1)", sheet, workbook)
            .Should().Be(new NumberValue(Serial1904(new DateTime(1904, 1, 4))));
        _eval.Evaluate("=NETWORKDAYS(DATE(1904,1,1),DATE(1904,1,4))", sheet, workbook)
            .Should().Be(new NumberValue(2));
        _eval.Evaluate("=DAYS(DATE(1904,1,4),DATE(1904,1,1))", sheet, workbook)
            .Should().Be(new NumberValue(3));
    }

    [Theory]
    [InlineData(1900, 1, 1, 1)]
    [InlineData(1900, 2, 28, 59)]
    [InlineData(1900, 2, 29, 60)]
    [InlineData(1900, 3, 1, 61)]
    [InlineData(1999, 12, 31, 36525)]
    [InlineData(2024, 2, 29, 45351)]
    public void DateAndDateParts_RoundTripAcrossExcelSerialBoundaries(int year, int month, int day, double serial)
    {
        var sheet = Sheet();
        var dateExpression = $"DATE({year},{month},{day})";

        _eval.Evaluate($"={dateExpression}", sheet).Should().Be(new NumberValue(serial));
        _eval.Evaluate($"=YEAR({dateExpression})", sheet).Should().Be(new NumberValue(year));
        _eval.Evaluate($"=MONTH({dateExpression})", sheet).Should().Be(new NumberValue(month));
        _eval.Evaluate($"=DAY({dateExpression})", sheet).Should().Be(new NumberValue(day));
    }

    [Theory]
    [InlineData("=YEAR(-1)")]
    [InlineData("=MONTH(-1)")]
    [InlineData("=DAY(-1)")]
    [InlineData("=WEEKDAY(-1)")]
    [InlineData("=WEEKNUM(-1)")]
    [InlineData("=ISOWEEKNUM(-1)")]
    [InlineData("=EDATE(-1,1)")]
    [InlineData("=EOMONTH(-1,0)")]
    [InlineData("=DATEDIF(-1,1,\"D\")")]
    public void DateFunctions_ReturnNumForNegativeSerials(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=DATEVALUE(\"1/1/1900\")", 1)]
    [InlineData("=DATEVALUE(\"2/28/1900\")", 59)]
    [InlineData("=DATEVALUE(\"2/29/1900\")", 60)]
    [InlineData("=DATEVALUE(\"1900-02-29\")", 60)]
    [InlineData("=DATEVALUE(\"3/1/1900\")", 61)]
    [InlineData("=DATEVALUE(\"January 2024\")", 45292)]
    [InlineData("=DATEVALUE(\"Jan-2024\")", 45292)]
    [InlineData("=DATEVALUE(\"2024-01-15\")", 45306)]
    [InlineData("=DATEVALUE(\"1/2/2024 6:00 AM\")", 45293)]
    public void DateValue_ReturnsExcelSerialNumbers(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=DATEVALUE(\"12:00 PM\")")]
    [InlineData("=DATEVALUE(\"23:59:59\")")]
    public void DateValue_TimeOnlyText_ReturnsDayZero(string formula)
    {
        // Measured against Excel 16.0 (en-US): a time-only text has no date part, so DATEVALUE is 0.
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(0));
    }

    [Theory]
    [InlineData("=TIMEVALUE(\"00:00:00\")", 0)]
    [InlineData("=TIMEVALUE(\"12:00:00\")", 0.5)]
    [InlineData("=TIMEVALUE(\"23:59:59\")", 0.999988425925926)]
    [InlineData("=TIMEVALUE(\"12:00 AM\")", 0)]
    [InlineData("=TIMEVALUE(\"12:00 PM\")", 0.5)]
    [InlineData("=TIMEVALUE(\"1/2/2024 6:00 AM\")", 0.25)]
    [InlineData("=TIMEVALUE(\"2/29/1900 6:00 AM\")", 0.25)]
    [InlineData("=TIMEVALUE(\"1900-02-29 23:59:59\")", 0.999988425925926)]
    public void TimeValue_ReturnsExcelDayFraction(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, Sheet()).Should().BeOfType<NumberValue>().Subject;

        result.Value.Should().BeApproximately(expected, 1e-12);
    }

    [Fact]
    public void TimeValue_DateQualifiedText_ExtractsFractionFromTheFullSerial()
    {
        // Excel 16.0.20527.20088 returns 0x3fd18e38e38e0000 for this timestamp.
        // A time-only parse retains low bits lost when the date serial is added first.
        var dated = _eval.Evaluate("=TIMEVALUE(\"22-Aug-2008 6:35 AM\")", Sheet())
            .Should().BeOfType<NumberValue>().Subject;
        dated.Value.Should().Be(BitConverter.Int64BitsToDouble(0x3fd18e38e38e0000));

        var timeOnly = _eval.Evaluate("=TIMEVALUE(\"6:35 AM\")", Sheet())
            .Should().BeOfType<NumberValue>().Subject;
        timeOnly.Value.Should().Be(395 / 1440.0);
    }

    [Theory]
    [InlineData("=TIMEVALUE(\"1/2/2024\")")]
    [InlineData("=TIMEVALUE(\"2024-01-02\")")]
    [InlineData("=TIMEVALUE(\"2/29/1900\")")]
    public void TimeValue_DateOnlyText_ReturnsZero(string formula)
    {
        // R43-formula-datetime-parse-2-2: TIMEVALUE strips any date portion and returns only the
        // time-of-day fraction, which real Excel gives as 0 (midnight) for a date-only string -
        // it does not reject the input as #VALUE!.
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(0));
    }

    [Fact]
    public void TimeValue_PlainNonDateNonTimeText_StillReturnsValueError()
    {
        // No-regression sibling: text with neither a recognizable date nor time component must
        // still be rejected as #VALUE!, not silently coerced to 0.
        _eval.Evaluate("=TIMEVALUE(\"not a date or time\")", Sheet()).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=TIME(1.9,2.9,3.9)", 0.0430902777777778)]
    [InlineData("=TIME(32767.9,0,0)", 0.291666666666667)]
    [InlineData("=TIME(0,32767.9,0)", 0.754861111111111)]
    [InlineData("=TIME(25,61,61)", 0.0847337962962964)]
    [InlineData("=TIME(0,0,32767)", 0.379247685185185)]
    [InlineData("=TIME(0,0,32767.9)", 0.379247685185185)]
    public void Time_TruncatesComponentsAndWrapsWithinDay(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, Sheet()).Should().BeOfType<NumberValue>().Subject;

        result.Value.Should().BeApproximately(expected, 1e-12);
    }

    [Theory]
    [InlineData(0, 0, 0, 0, 0, 0)]
    [InlineData(12, 0, 0, 12, 0, 0)]
    [InlineData(23, 59, 59, 23, 59, 59)]
    [InlineData(25, 61, 61, 2, 2, 1)]
    [InlineData(1.9, 2.9, 3.9, 1, 2, 3)]
    public void TimeAndTimeParts_RoundTripTruncatedWrappedComponents(
        double hour,
        double minute,
        double second,
        double expectedHour,
        double expectedMinute,
        double expectedSecond)
    {
        var sheet = Sheet();
        var timeExpression = string.Create(
            CultureInfo.InvariantCulture,
            $"TIME({hour},{minute},{second})");

        _eval.Evaluate($"=HOUR({timeExpression})", sheet).Should().Be(new NumberValue(expectedHour));
        _eval.Evaluate($"=MINUTE({timeExpression})", sheet).Should().Be(new NumberValue(expectedMinute));
        _eval.Evaluate($"=SECOND({timeExpression})", sheet).Should().Be(new NumberValue(expectedSecond));
    }

    [Theory]
    [InlineData("=HOUR(-0.25)")]
    [InlineData("=MINUTE(-0.25)")]
    [InlineData("=SECOND(-0.25)")]
    public void TimePartFunctions_ReturnNumForNegativeSerials(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=EDATE(DATE(1900,1,1),1)", 32)]
    [InlineData("=EDATE(DATE(1900,1,31),1)", 59)]
    [InlineData("=EDATE(DATE(1900,2,28),1)", 88)]
    [InlineData("=EDATE(DATE(1900,2,29),0)", 59)]
    [InlineData("=EDATE(0,0)", 0)]
    [InlineData("=EDATE(44000.9,1)", 44030)]
    [InlineData("=EDATE(DATE(1900,2,29),1)", 89)]
    [InlineData("=EDATE(DATE(1900,2,29),-1)", 29)]
    [InlineData("=EOMONTH(DATE(1900,1,1),0)", 31)]
    [InlineData("=EOMONTH(DATE(1900,1,1),1)", 59)]
    [InlineData("=EOMONTH(DATE(1900,2,1),0)", 59)]
    [InlineData("=EOMONTH(DATE(1900,2,28),0)", 59)]
    [InlineData("=EOMONTH(DATE(1900,2,29),0)", 59)]
    [InlineData("=EOMONTH(0,0)", 31)]
    [InlineData("=EOMONTH(0,1)", 59)]
    [InlineData("=EOMONTH(2958465,0)", 2958465)]
    [InlineData("=EOMONTH(DATE(1900,3,1),0)", 91)]
    public void DateOffsetFunctions_ReturnExcelSerialNumbers(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=DATEDIF(DATE(1900,1,1),DATE(1900,3,1),\"D\")", 60)]
    [InlineData("=DATEDIF(DATE(1900,2,28),DATE(1900,3,1),\"D\")", 2)]
    public void DatedifDays_UsesExcelSerialBoundaries(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=DATEDIF(DATE(1900,2,28),DATE(1900,3,1),\"YD\")", 2)]
    [InlineData("=DATEDIF(DATE(1900,1,31),DATE(1900,3,1),\"MD\")", -1)]
    [InlineData("=DATEDIF(DATE(1900,2,28),DATE(1901,3,1),\"YD\")", 1)]
    [InlineData("=DATEDIF(DATE(1900,2,28),DATE(1901,3,1),\"MD\")", 1)]
    public void DatedifRelativeUnits_UseExcelSerialBoundaries(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=WORKDAY(DATE(1900,1,1),1)", 2)]
    [InlineData("=WORKDAY(DATE(1900,1,5),1)", 6)]
    [InlineData("=WORKDAY(DATE(1900,1,5),-1)", 4)]
    [InlineData("=WORKDAY.INTL(DATE(1900,1,1),1,\"0000011\")", 2)]
    [InlineData("=WORKDAY.INTL(DATE(1900,1,5),1,\"0000011\")", 6)]
    [InlineData("=WORKDAY.INTL(DATE(1900,1,5),-1,\"0000011\")", 4)]
    public void WorkdayFunctions_ReturnExcelSerialNumbers(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=NETWORKDAYS(DATE(1900,1,1),DATE(1900,1,5))", 4)]
    [InlineData("=NETWORKDAYS(DATE(1900,1,5),DATE(1900,1,1))", -4)]
    [InlineData("=NETWORKDAYS(DATE(1900,1,6),DATE(1900,1,7))", 1)]
    [InlineData("=NETWORKDAYS.INTL(DATE(1900,1,1),DATE(1900,1,5),\"0000011\")", 4)]
    [InlineData("=NETWORKDAYS.INTL(DATE(1900,1,5),DATE(1900,1,1),\"0000011\")", -4)]
    [InlineData("=NETWORKDAYS.INTL(DATE(1900,1,6),DATE(1900,1,7),\"0000011\")", 1)]
    public void NetworkdaysFunctions_CountExcelSerialWeekdays(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=WEEKNUM(DATE(1900,1,1),1)", 1)]
    [InlineData("=WEEKNUM(DATE(1900,1,7),1)", 1)]
    [InlineData("=WEEKNUM(DATE(1900,1,8),1)", 2)]
    [InlineData("=WEEKNUM(DATE(1900,1,1),2)", 1)]
    [InlineData("=WEEKNUM(DATE(1900,1,7),2)", 2)]
    [InlineData("=WEEKNUM(DATE(1900,1,8),2)", 2)]
    [InlineData("=WEEKNUM(DATE(1900,1,1),21)", 52)]
    [InlineData("=WEEKNUM(DATE(1900,1,7),21)", 1)]
    [InlineData("=WEEKNUM(DATE(1900,1,8),21)", 1)]
    [InlineData("=WEEKNUM(0,21)", 52)]
    public void Weeknum_UsesExcelSerialWeekdays(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void Weeknum_ReturnTypeRangeArgument_SpillsElementwise()
    {
        var sheet = Sheet(
            (1, 1, 6),
            (2, 1, 6),
            (1, 2, 1),
            (2, 2, 2));

        var value = _eval.Evaluate("=WEEKNUM(A1:A2,B1:B2)", sheet).Should().BeOfType<RangeValue>().Subject;
        value.RowCount.Should().Be(2);
        value.ColCount.Should().Be(1);
        value.At(1, 1).Should().Be(new NumberValue(1));
        value.At(2, 1).Should().Be(new NumberValue(2));
    }

    [Theory]
    [InlineData("=ISOWEEKNUM(DATE(1900,1,1))", 52)]
    [InlineData("=ISOWEEKNUM(DATE(1900,1,7))", 1)]
    [InlineData("=ISOWEEKNUM(DATE(1900,1,8))", 1)]
    public void IsoWeeknum_UsesExcelSerialWeekdays(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=DAYS(DATE(1900,3,1),DATE(1900,1,1))", 60)]
    [InlineData("=DAYS(DATE(1900,3,1),DATE(1900,2,28))", 2)]
    [InlineData("=DAYS360(DATE(1900,1,1),DATE(1900,3,1))", 60)]
    [InlineData("=DAYS360(DATE(1900,2,28),DATE(1900,3,1))", 3)]
    [InlineData("=DAYS360(DATE(2023,2,28),DATE(2023,3,31))", 30)]
    [InlineData("=DAYS360(DATE(2024,2,29),DATE(2024,3,31))", 30)]
    [InlineData("=DAYS360(DATE(2024,2,28),DATE(2024,3,31))", 33)]
    [InlineData("=DAYS(44000.9,44000.1)", 0)]
    [InlineData("=DAYS360(DATE(2024,2,29),DATE(2024,3,31),TRUE)", 31)]
    public void DayCountFunctions_UseExcelSerialBoundaries(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=YEARFRAC(DATE(1900,1,1),DATE(1900,3,1),3)", 0.164383561643836)]
    [InlineData("=YEARFRAC(DATE(1900,2,28),DATE(1900,3,1),3)", 0.00547945205479452)]
    public void YearfracActual365_UsesExcelSerialBoundaries(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, Sheet()).Should().BeOfType<NumberValue>().Subject;

        result.Value.Should().BeApproximately(expected, 1e-12);
    }

    [Theory]
    [InlineData("=YEARFRAC(DATE(2023,2,28),DATE(2023,3,31),0)", 31.0 / 360.0)]
    [InlineData("=YEARFRAC(DATE(2024,2,29),DATE(2024,3,31),0)", 31.0 / 360.0)]
    [InlineData("=YEARFRAC(60,61,0)", 2.0 / 360.0)]
    [InlineData("=YEARFRAC(59,61,0)", 1.0 / 360.0)]
    public void YearfracBasis0_UsesExcelUsDays360FebruaryRules(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, Sheet()).Should().BeOfType<NumberValue>().Subject;

        result.Value.Should().BeApproximately(expected, 1e-12);
    }

    private static void AssertColumn(ScalarValue value, params ScalarValue[] expected)
    {
        var range = value.Should().BeOfType<RangeValue>().Subject;
        range.Cells.GetLength(0).Should().Be(expected.Length);
        range.Cells.GetLength(1).Should().Be(1);
        for (int row = 0; row < expected.Length; row++)
            range.Cells[row, 0].Should().Be(expected[row]);
    }

    private static Sheet Sheet(params (int Row, int Column, double Value)[] values)
    {
        var sheet = new Sheet(SheetId.New(), "S");
        foreach (var (row, column, value) in values)
            sheet.SetCell(new CellAddress(sheet.Id, (uint)row, (uint)column), new NumberValue(value));
        return sheet;
    }

    private static double Serial1904(DateTime date) =>
        (date - new DateTime(1904, 1, 1)).TotalDays;
}
