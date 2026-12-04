using FreeX.Core.Formula;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

/// <summary>FORECAST.ETS, FORECAST.ETS.CONFINT, FORECAST.ETS.SEASONALITY and FORECAST.ETS.STAT.</summary>
public class ForecastEtsTests
{
    private static readonly double[] Pattern = [5, -3, 8, -10];

    private readonly FormulaEvaluator _eval = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Sheet1");

    private void Set(int row, int col, ScalarValue value) =>
        _sheet.SetCell(new CellAddress(_sheet.Id, (uint)row, (uint)col), value);

    private ScalarValue Eval(string formula) => _eval.Evaluate(formula, _sheet);

    private double Num(string formula) => Assert.IsType<NumberValue>(Eval(formula)).Value;

    private static double Seasonal(int t) => 100 + 2 * t + Pattern[t % 4];

    // A1:A24 = 1..24 (timeline), B1:B24 = trend + period-4 season.
    private void FillSeasonal(int count = 24)
    {
        for (int t = 0; t < count; t++)
        {
            Set(t + 1, 1, new NumberValue(t + 1));
            Set(t + 1, 2, new NumberValue(Seasonal(t)));
        }
    }

    // A1:A12 = 1..12, B1:B12 = 10 + 3t.
    private void FillLinear()
    {
        for (int t = 0; t < 12; t++)
        {
            Set(t + 1, 1, new NumberValue(t + 1));
            Set(t + 1, 2, new NumberValue(10 + 3 * t));
        }
    }

    [Fact]
    public void Seasonality_DetectsPeriodFour()
    {
        FillSeasonal();
        Assert.Equal(4.0, Num("=FORECAST.ETS.SEASONALITY(B1:B24,A1:A24)"));
    }

    [Fact]
    public void Seasonality_IsZeroForAStraightLine()
    {
        FillLinear();
        Assert.Equal(0.0, Num("=FORECAST.ETS.SEASONALITY(B1:B12,A1:A12)"));
    }

    [Fact]
    public void Forecast_FollowsTrendAndSeason()
    {
        FillSeasonal();
        for (int t = 24; t < 28; t++)
            Assert.Equal(Seasonal(t), Num($"=FORECAST.ETS({t + 1},B1:B24,A1:A24)"), 1);
    }

    [Fact]
    public void Forecast_ExplicitSeasonality()
    {
        FillSeasonal();
        Assert.Equal(Seasonal(25), Num("=FORECAST.ETS(26,B1:B24,A1:A24,4)"), 1);
    }

    [Fact]
    public void Forecast_StraightLineIsExtrapolated()
    {
        FillLinear();
        Assert.Equal(10 + 3 * 14, Num("=FORECAST.ETS(15,B1:B12,A1:A12)"), 6);
        Assert.Equal(10 + 3 * 14, Num("=FORECAST.ETS(15,B1:B12,A1:A12,0)"), 6);
    }

    [Fact]
    public void Forecast_UnsortedTimelineGivesSameResult()
    {
        FillSeasonal();
        // C/D hold the same data in reverse order.
        for (int t = 0; t < 24; t++)
        {
            Set(24 - t, 3, new NumberValue(t + 1));
            Set(24 - t, 4, new NumberValue(Seasonal(t)));
        }
        Assert.Equal(Num("=FORECAST.ETS(27,B1:B24,A1:A24)"), Num("=FORECAST.ETS(27,D1:D24,C1:C24)"), 9);
    }

    [Fact]
    public void Forecast_MissingPointIsCompleted()
    {
        FillLinear();
        Set(5, 1, BlankValue.Instance);
        Set(5, 2, BlankValue.Instance);
        // A blank timeline cell is not a number.
        Assert.Equal(ErrorValue.Value, Eval("=FORECAST.ETS(15,B1:B12,A1:A12)"));

        // Drop the point instead: timeline 1..12 without 5, values aligned.
        for (int t = 0, r = 1; t < 12; t++)
        {
            if (t == 4) continue;
            Set(r, 5, new NumberValue(t + 1));
            Set(r, 6, new NumberValue(10 + 3 * t));
            r++;
        }
        Assert.Equal(10 + 3 * 14, Num("=FORECAST.ETS(15,F1:F11,E1:E11)"), 6);
    }

    [Fact]
    public void Forecast_BlankValueIsCompleted()
    {
        FillLinear();
        Set(5, 2, BlankValue.Instance);
        Assert.Equal(10 + 3 * 14, Num("=FORECAST.ETS(15,B1:B12,A1:A12)"), 6);
    }

    [Fact]
    public void Forecast_BlankValuesCountTowardTheThirtyPercentMissingLimit()
    {
        for (int row = 1; row <= 10; row++)
        {
            Set(row, 1, new NumberValue(row));
            Set(row, 3, new NumberValue(row));
            if (row <= 7) Set(row, 2, new NumberValue(10 + 3 * row));
            if (row <= 6) Set(row, 4, new NumberValue(10 + 3 * row));
        }

        Assert.IsType<NumberValue>(Eval("=FORECAST.ETS(11,B1:B10,A1:A10,0)"));
        Assert.Equal(ErrorValue.Num, Eval("=FORECAST.ETS(11,D1:D10,C1:C10,0)"));
    }

    [Fact]
    public void Forecast_DuplicateTimesUseAggregation()
    {
        // Times 1,1,2,2,...,6,6 with values that average to 10+3t and sum to twice that.
        for (int t = 0; t < 6; t++)
        {
            Set(2 * t + 1, 1, new NumberValue(t + 1));
            Set(2 * t + 2, 1, new NumberValue(t + 1));
            Set(2 * t + 1, 2, new NumberValue(10 + 3 * t - 1));
            Set(2 * t + 2, 2, new NumberValue(10 + 3 * t + 1));
        }
        Assert.Equal(10 + 3 * 7, Num("=FORECAST.ETS(8,B1:B12,A1:A12,0)"), 6);
        Assert.Equal(2 * (10 + 3 * 7), Num("=FORECAST.ETS(8,B1:B12,A1:A12,0,1,7)"), 6);
    }

    [Fact]
    public void Forecast_MonthlyDates()
    {
        // First of each month from Jan 2024 (serial 45292) for 24 months, a straight line.
        var start = new DateTime(2024, 1, 1);
        for (int t = 0; t < 24; t++)
        {
            double serial = (start.AddMonths(t) - new DateTime(1899, 12, 30)).TotalDays;
            Set(t + 1, 1, new NumberValue(serial));
            Set(t + 1, 2, new NumberValue(50 + 4 * t));
        }
        double target = (start.AddMonths(26) - new DateTime(1899, 12, 30)).TotalDays;
        Assert.Equal(50 + 4 * 26, Num($"=FORECAST.ETS({target},B1:B24,A1:A24,0)"), 6);
    }

    [Fact]
    public void Forecast_TargetBeforeEndIsNumError()
    {
        FillLinear();
        Assert.Equal(ErrorValue.Num, Eval("=FORECAST.ETS(5,B1:B12,A1:A12)"));
    }

    [Fact]
    public void Forecast_SizeMismatchIsNaError()
    {
        FillLinear();
        Assert.Equal(ErrorValue.NA, Eval("=FORECAST.ETS(15,B1:B12,A1:A11)"));
    }

    [Fact]
    public void Forecast_NoConstantStepIsNumError()
    {
        FillLinear();
        Set(12, 1, new NumberValue(12.5));
        Assert.Equal(ErrorValue.Num, Eval("=FORECAST.ETS(15,B1:B12,A1:A12)"));
    }

    [Theory]
    [InlineData("8761")]
    [InlineData("-1")]
    public void Forecast_InvalidSeasonalityIsNumError(string seasonality)
    {
        FillSeasonal();
        Assert.Equal(ErrorValue.Num, Eval($"=FORECAST.ETS(26,B1:B24,A1:A24,{seasonality})"));
    }

    [Theory]
    [InlineData("0.5")]
    [InlineData("1.5")]
    [InlineData("2.5")]
    public void Forecast_FractionalSeasonalityIsNumError(string seasonality)
    {
        FillSeasonal();
        Assert.Equal(ErrorValue.Num, Eval($"=FORECAST.ETS(26,B1:B24,A1:A24,{seasonality})"));
        Assert.Equal(ErrorValue.Num, Eval($"=FORECAST.ETS.CONFINT(26,B1:B24,A1:A24,0.95,{seasonality})"));
        Assert.Equal(ErrorValue.Num, Eval($"=FORECAST.ETS.STAT(B1:B24,A1:A24,1,{seasonality})"));
    }

    [Theory]
    [InlineData("=FORECAST.ETS(26,B1:B24,A1:A24,1,2)")]
    [InlineData("=FORECAST.ETS(26,B1:B24,A1:A24,1,1,8)")]
    [InlineData("=FORECAST.ETS(26,B1:B24,A1:A24,1,0.5)")]
    [InlineData("=FORECAST.ETS(26,B1:B24,A1:A24,1,1.5)")]
    [InlineData("=FORECAST.ETS(26,B1:B24,A1:A24,1,1,0.5)")]
    [InlineData("=FORECAST.ETS(26,B1:B24,A1:A24,1,1,1.5)")]
    [InlineData("=FORECAST.ETS(26,B1:B24,A1:A24,1,1,2.5)")]
    [InlineData("=FORECAST.ETS(26,B1:B24,A1:A24,1,1,7.5)")]
    [InlineData("=FORECAST.ETS.CONFINT(26,B1:B24,A1:A24,0.95,1,0.5)")]
    [InlineData("=FORECAST.ETS.CONFINT(26,B1:B24,A1:A24,0.95,1,1,2.5)")]
    [InlineData("=FORECAST.ETS.SEASONALITY(B1:B24,A1:A24,0.5)")]
    [InlineData("=FORECAST.ETS.SEASONALITY(B1:B24,A1:A24,1,2.5)")]
    [InlineData("=FORECAST.ETS.STAT(B1:B24,A1:A24,1,1,0.5)")]
    [InlineData("=FORECAST.ETS.STAT(B1:B24,A1:A24,1,1,1,2.5)")]
    public void EtsFunctions_InvalidCompletionOrAggregationIsNumError(string formula)
    {
        FillSeasonal();
        Assert.Equal(ErrorValue.Num, Eval(formula));
    }

    [Fact]
    public void Confint_IsPositiveAndWidensWithHorizon()
    {
        // A drifting random walk, so the level keeps moving and uncertainty accumulates.
        double level = 50;
        for (int t = 0; t < 30; t++)
        {
            level += 2 + Math.Round(5 * Math.Sin(0.7 * t * t));
            Set(t + 1, 1, new NumberValue(t + 1));
            Set(t + 1, 2, new NumberValue(level));
        }
        double near = Num("=FORECAST.ETS.CONFINT(31,B1:B30,A1:A30)");
        double far = Num("=FORECAST.ETS.CONFINT(40,B1:B30,A1:A30)");
        double narrow = Num("=FORECAST.ETS.CONFINT(31,B1:B30,A1:A30,0.5)");
        Assert.True(near > 0);
        Assert.True(far > near);
        Assert.True(narrow < near);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("1.5")]
    public void Confint_ConfidenceOutsideZeroOneIsNumError(string level)
    {
        FillSeasonal();
        Assert.Equal(ErrorValue.Num, Eval($"=FORECAST.ETS.CONFINT(26,B1:B24,A1:A24,{level})"));
    }

    [Fact]
    public void Stat_ReturnsParametersErrorsAndStep()
    {
        FillSeasonal();
        for (int type = 1; type <= 3; type++)
        {
            double parameter = Num($"=FORECAST.ETS.STAT(B1:B24,A1:A24,{type})");
            Assert.InRange(parameter, 0, 1);
        }
        Assert.Equal(1.0, Num("=FORECAST.ETS.STAT(B1:B24,A1:A24,8)"));
        Assert.True(Num("=FORECAST.ETS.STAT(B1:B24,A1:A24,7)") >= Num("=FORECAST.ETS.STAT(B1:B24,A1:A24,6)") - 1e-12);
        Assert.True(Num("=FORECAST.ETS.STAT(B1:B24,A1:A24,6)") < 1);
    }

    [Fact]
    public void Stat_GammaIsZeroWithoutSeasonality()
    {
        FillSeasonal();
        Assert.InRange(Num("=FORECAST.ETS.STAT(B1:B24,A1:A24,3,0)"), Math.BitIncrement(1d) - 1d - 1e-18, Math.BitIncrement(1d) - 1d + 1e-18);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void Stat_InvalidStatisticIsNumError(int type)
    {
        FillSeasonal();
        Assert.Equal(ErrorValue.Num, Eval($"=FORECAST.ETS.STAT(B1:B24,A1:A24,{type})"));
    }

    [Theory]
    [InlineData("0.5")]
    [InlineData("1.1")]
    [InlineData("7.9")]
    [InlineData("8.5")]
    public void Stat_FractionalStatisticIsNumError(string type)
    {
        FillSeasonal();
        Assert.Equal(ErrorValue.Num, Eval($"=FORECAST.ETS.STAT(B1:B24,A1:A24,{type})"));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("0.5")]
    [InlineData("1.5")]
    [InlineData("8761")]
    public void Stat_StepStillValidatesSeasonalityArgument(string seasonality)
    {
        FillSeasonal();
        Assert.Equal(ErrorValue.Num, Eval($"=FORECAST.ETS.STAT(B1:B24,A1:A24,8,{seasonality})"));
    }

    [Fact]
    public void Stat_StepDoesNotRequireSeasonalityToFitHistory()
    {
        FillSeasonal();
        Assert.Equal(1.0, Num("=FORECAST.ETS.STAT(B1:B24,A1:A24,8,25)"));
    }

    [Fact]
    public void XlfnPrefixedNamesAreRecognised()
    {
        FillLinear();
        Assert.Equal(10 + 3 * 14, Num("=_xlfn.FORECAST.ETS(15,B1:B12,A1:A12)"), 6);
    }
}
