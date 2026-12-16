using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class ForecastEtsFormulaTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Forecast");

    [Fact]
    public void ForecastEts_NoSeasonalityExtrapolatesLinearTrend()
    {
        _evaluator.Evaluate("=FORECAST.ETS(4,{10,20,30},{1,2,3},0)", _sheet)
            .Should().Be(new NumberValue(40));
    }

    [Fact]
    public void ForecastEts_ManualSeasonalityUsesTheSelectedCycleLength()
    {
        var manualSeasonal = _evaluator.Evaluate("=FORECAST.ETS(7,{10,20,10,20,10,20},{1,2,3,4,5,6},2)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;
        var noSeasonality = _evaluator.Evaluate("=FORECAST.ETS(7,{10,20,10,20,10,20},{1,2,3,4,5,6},0)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;

        manualSeasonal.Should().BeApproximately(10, 1e-8);
        Math.Abs(noSeasonality - manualSeasonal).Should().BeGreaterThan(5);
    }

    [Fact]
    public void ForecastEts_ConfidenceIntervalReturnsPositiveMargin()
    {
        var result = _evaluator.Evaluate("=FORECAST.ETS.CONFINT(5,{10,21,30,42},{1,2,3,4})", _sheet);

        result.Should().BeOfType<NumberValue>().Which.Value.Should().BeGreaterThan(0);
    }

    [Theory]
    [InlineData("{5,4,6,7,4,3}", 7, 3.1699570280167646)]
    [InlineData("{5,4,6,7,4,3}", 8, 2.865388124499119)]
    [InlineData("{5,4,6,7,4,3}", 9, 2.5608192209814735)]
    [InlineData("{10,8,7,9,10,12}", 7, 12.589680457192243)]
    [InlineData("{10,20,30,40}", 5, 50)]
    [InlineData("{100,98,101,103,102,105}", 7, 106.09627769137973)]
    public void ForecastEts_NonSeasonalForecastMatchesExcelControls(string values, int target, double expected)
    {
        // Black-boxed against Excel 16.0 build 20625. Keep these controls as parity assertions while
        // the remaining solver details are refined. The six-point control defaults to no seasonality.
        var pointCount = values.Count(character => character == ',') + 1;
        var timeline = string.Join(',', Enumerable.Range(1, pointCount));
        var formula = $"=FORECAST.ETS({target},{values},{{{timeline}}},0)";
        var alpha = _evaluator.Evaluate($"=FORECAST.ETS.STAT({values},{{{timeline}}},1,0)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;
        var beta = _evaluator.Evaluate($"=FORECAST.ETS.STAT({values},{{{timeline}}},2,0)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;

        var actual = _evaluator.Evaluate(formula, _sheet).Should().BeOfType<NumberValue>().Which.Value;
        actual.Should().BeApproximately(expected, 1e-8, "the fitted coefficients were alpha={0}, beta={1}", alpha, beta);
    }

    [Fact]
    public void ForecastEtsConfidence_ExpandsWithHorizonAndConfidenceLevel()
    {
        var firstStep = _evaluator.Evaluate("=FORECAST.ETS.CONFINT(5,{10,21,30,42},{1,2,3,4},0.95,0)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;
        var secondStep = _evaluator.Evaluate("=FORECAST.ETS.CONFINT(6,{10,21,30,42},{1,2,3,4},0.95,0)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;
        var highConfidence = _evaluator.Evaluate("=FORECAST.ETS.CONFINT(6,{10,21,30,42},{1,2,3,4},0.99,0)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;

        secondStep.Should().BeGreaterThan(firstStep);
        highConfidence.Should().BeGreaterThan(secondStep);
    }

    [Fact]
    public void ForecastEtsConfidence_PropagatesEachFutureInnovationThroughItsDirectTrendWeight()
    {
        const double normal95 = 1.959963984540054;
        const int observationCount = 8;
        const int maxHorizon = 6;
        var values = "{10,13,9,16,12,20,17,24}";
        var timeline = "{1,2,3,4,5,6,7,8}";
        var alpha = _evaluator.Evaluate($"=FORECAST.ETS.STAT({values},{timeline},1,0)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;
        var beta = _evaluator.Evaluate($"=FORECAST.ETS.STAT({values},{timeline},2,0)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;
        var gamma = _evaluator.Evaluate($"=FORECAST.ETS.STAT({values},{timeline},3,0)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;
        var residualStandardError = _evaluator.Evaluate($"=FORECAST.ETS.STAT({values},{timeline},7,0)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;

        for (var horizon = 1; horizon <= maxHorizon; horizon++)
        {
            var actual = _evaluator.Evaluate(
                    $"=FORECAST.ETS.CONFINT({observationCount + horizon},{values},{timeline},0.95,0)", _sheet)
                .Should().BeOfType<NumberValue>().Which.Value;
            var varianceMultiplier = 1d;
            for (var lead = 1; lead < horizon; lead++)
            {
                var innovationEffect = alpha + lead * beta;
                if (lead % observationCount == 0) innovationEffect += gamma;
                varianceMultiplier += innovationEffect * innovationEffect;
            }
            var expected = normal95 * residualStandardError * Math.Sqrt(varianceMultiplier);

            actual.Should().BeApproximately(expected, 1e-8, "the forecast error uses the fitted alpha={0}, beta={1}, gamma={2}", alpha, beta, gamma);
        }
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void ForecastEtsStat_ReturnsZeroErrorForAnExactLinearSeries(int statisticType)
    {
        _evaluator.Evaluate($"=FORECAST.ETS.STAT({{10,20,30,40}},{{1,2,3,4}},{statisticType},0)", _sheet)
            .Should().Be(new NumberValue(0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ForecastEtsStat_ReturnsSmoothingCoefficientsInTheirDocumentedRange(int statisticType)
    {
        var result = _evaluator.Evaluate($"=FORECAST.ETS.STAT({{10,20,30,40}},{{1,2,3,4}},{statisticType},0)", _sheet);

        result.Should().BeOfType<NumberValue>().Which.Value.Should().BeInRange(0, 1);
    }

    [Fact]
    public void ForecastEtsStat_NoSeasonalityReportsMachineEpsilonGamma()
    {
        var result = _evaluator.Evaluate("=FORECAST.ETS.STAT({10,8,7},{1,2,3},3,0)", _sheet);

        result.Should().BeOfType<NumberValue>().Which.Value
            .Should().BeApproximately(Math.BitIncrement(1d) - 1d, 1e-30);
    }

    [Fact]
    public void ForecastEtsStat_ReturnsDetectedTimelineStep()
    {
        _evaluator.Evaluate("=FORECAST.ETS.STAT({10,20,30,40},{1,3,5,7},8,0)", _sheet)
            .Should().Be(new NumberValue(2));
    }

    [Theory]
    [InlineData("=FORECAST.ETS.STAT({10,20,30},{1,2,3},0)", "#NUM!")]
    [InlineData("=FORECAST.ETS.STAT({10,20,30},{1,2,3},9)", "#NUM!")]
    [InlineData("=FORECAST.ETS.STAT({10,20,30},{1,2,3},1.5)", "#NUM!")]
    public void ForecastEtsStat_RejectsInvalidStatisticType(string formula, string expected)
    {
        var result = _evaluator.Evaluate(formula, _sheet);

        result.Should().BeOfType<ErrorValue>().Which.Code.Should().Be(expected);
    }

    [Fact]
    public void ForecastEtsSeasonality_DetectsTheMicrosoftMonthlySampleAndLinearFallback()
    {
        SeedMicrosoftPassengerSeries();

        _evaluator.Evaluate("=FORECAST.ETS.SEASONALITY(B4:B60,A4:A60)", _sheet)
            .Should().Be(new NumberValue(12));
        _evaluator.Evaluate("=FORECAST.ETS.STAT(B4:B60,A4:A60,8)", _sheet)
            .Should().Be(new NumberValue(31));
        _evaluator.Evaluate("=FORECAST.ETS.SEASONALITY({10,20,30},{1,2,3})", _sheet)
            .Should().Be(new NumberValue(0));
    }

    [Fact]
    public void ForecastEtsSeasonality_SearchesBeyondTwoYearsOfMonthlyData()
    {
        var values = string.Join(',', Enumerable.Range(0, 128)
            .Select(index => (100 + 2 * Math.Sin(2 * Math.PI * index / 32)).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var timeline = string.Join(',', Enumerable.Range(1, 128));

        _evaluator.Evaluate($"=FORECAST.ETS.SEASONALITY({{{values}}},{{{timeline}}})", _sheet)
            .Should().Be(new NumberValue(32));
    }

    [Fact]
    public void ForecastEtsStat_CalendarDateStepSizeMatchesExcelTimelineUnits()
    {
        // Excel 16.0 build 20625 returns the median serial-day step for these calendar timelines.
        // The dates are generated identically in an unsaved workbook and read from STAT type 8.
        var scenarios = new (int MonthStride, int Count, double ExpectedDays)[]
        {
            (1, 24, 31),
            (2, 24, 61),
            (3, 16, 90),
            (4, 24, 120),
            (5, 24, 153),
            (6, 24, 181),
            (7, 24, 212),
            (8, 24, 242),
            (9, 24, 273),
            (10, 24, 303),
            (11, 24, 334),
            (12, 24, 365)
        };

        foreach (var (monthStride, count, expectedDays) in scenarios)
        {
            var start = new DateTime(2020, 1, 1);
            var values = string.Join(',', Enumerable.Range(0, count)
                .Select(index => (100 + index).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            var timeline = string.Join(',', Enumerable.Range(0, count)
                .Select(index => start.AddMonths(index * monthStride).ToOADate()
                    .ToString(System.Globalization.CultureInfo.InvariantCulture)));

            _evaluator.Evaluate($"=FORECAST.ETS.STAT({{{values}}},{{{timeline}}},8)", _sheet)
                .Should().Be(new NumberValue(expectedDays), $"for {monthStride}-month date steps");
        }
    }

    [Theory]
    [InlineData("=FORECAST.ETS(4,{10,20,30},{1,2,3},-1)", "#NUM!")]
    [InlineData("=FORECAST.ETS(6,{10,20,30},{1,2,5},0)", "#NUM!")]
    [InlineData("=FORECAST.ETS(4,{10,20},{1,2,3},0)", "#N/A")]
    [InlineData("=FORECAST.ETS(2,{10,20,30},{1,2,3},0)", "#NUM!")]
    [InlineData("=FORECAST.ETS(3,{4,8,10},{1,1,2},0,1,0)", "#NUM!")]
    [InlineData("=FORECAST.ETS(3,{4,8},{1,2},0,1,0)", "#NUM!")]
    public void ForecastEts_ValidatesSeasonalityTimelineAndTarget(string formula, string expected)
    {
        var result = _evaluator.Evaluate(formula, _sheet);

        result.Should().BeOfType<ErrorValue>().Which.Code.Should().Be(expected);
    }

    [Fact]
    public void ForecastEts_ZeroTimelineValuesMatchMicrosoftExcel()
    {
        // Excel 16.0 build 20625 accepts a numeric timeline starting at zero.
        _evaluator.Evaluate("=FORECAST.ETS(3,{10,20,30},{0,1,2},0)", _sheet)
            .Should().Be(new NumberValue(40));
        _evaluator.Evaluate("=FORECAST.ETS.CONFINT(3,{10,20,30},{0,1,2})", _sheet)
            .Should().Be(new NumberValue(0));
        _evaluator.Evaluate("=FORECAST.ETS.SEASONALITY({10,20,30},{0,1,2})", _sheet)
            .Should().Be(new NumberValue(0));
        _evaluator.Evaluate("=FORECAST.ETS.STAT({10,20,30},{0,1,2},1)", _sheet)
            .Should().Be(new NumberValue(0.9));
        _evaluator.Evaluate("=FORECAST.ETS.STAT({10,20,30},{0,1,2},2)", _sheet)
            .Should().Be(new NumberValue(0.001));
        _evaluator.Evaluate("=FORECAST.ETS.STAT({10,20,30},{0,1,2},3)", _sheet)
            .Should().Be(new NumberValue(Math.BitIncrement(1d) - 1d));
    }

    [Fact]
    public void ForecastEts_SortsTimelineAndAggregatesDuplicateDates()
    {
        var sorted = _evaluator.Evaluate("=FORECAST.ETS(5,{30,10,20,40},{3,1,2,4},0)", _sheet);
        var duplicate = _evaluator.Evaluate("=FORECAST.ETS(3,{10,10,30},{1,1,2},0)", _sheet);

        sorted.Should().Be(new NumberValue(50));
        duplicate.Should().Be(new NumberValue(50));
    }

    [Theory]
    [InlineData(1, 14)]
    [InlineData(2, 0)]
    [InlineData(3, 0)]
    [InlineData(4, 12)]
    [InlineData(5, 14)]
    [InlineData(6, 16)]
    [InlineData(7, 8)]
    public void ForecastEts_AggregationCodesMatchExcelOrder(int aggregation, double expected)
    {
        _evaluator.Evaluate($"=FORECAST.ETS(3,{{4,8,10}},{{1,1,2}},0,1,{aggregation})", _sheet)
            .Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(3, 0)]
    public void ForecastEts_CountAndCountAHandleTextDifferently(int aggregation, double expected)
    {
        _evaluator.Evaluate($"=FORECAST.ETS(3,{{4,\"x\",10}},{{1,1,2}},0,1,{aggregation})", _sheet)
            .Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void ForecastEts_CompletesTwoMissingPointsByInterpolationAndCanFillThemWithZero()
    {
        for (uint index = 0; index < 7; index++)
            _sheet.SetCell(new CellAddress(_sheet.Id, index + 1, 1), new NumberValue(index + 1));
        _sheet.SetCell(new CellAddress(_sheet.Id, 1, 2), new NumberValue(10));
        _sheet.SetCell(new CellAddress(_sheet.Id, 4, 2), new NumberValue(40));
        _sheet.SetCell(new CellAddress(_sheet.Id, 5, 2), new NumberValue(50));
        _sheet.SetCell(new CellAddress(_sheet.Id, 6, 2), new NumberValue(60));
        _sheet.SetCell(new CellAddress(_sheet.Id, 7, 2), new NumberValue(70));

        var completedByDefault = _evaluator.Evaluate("=FORECAST.ETS(8,B1:B7,A1:A7,0,1)", _sheet);
        var explicitInterpolation = _evaluator.Evaluate(
            "=FORECAST.ETS(8,{10,20,30,40,50,60,70},{1,2,3,4,5,6,7},0,1)", _sheet);
        var completedWithZeros = _evaluator.Evaluate("=FORECAST.ETS(8,B1:B7,A1:A7,0,0)", _sheet);
        var explicitZeros = _evaluator.Evaluate(
            "=FORECAST.ETS(8,{10,0,0,40,50,60,70},{1,2,3,4,5,6,7},0,1)", _sheet);

        completedByDefault.Should().Be(new NumberValue(80));
        completedByDefault.Should().Be(explicitInterpolation);
        completedWithZeros.Should().Be(explicitZeros);
    }

    [Fact]
    public void ForecastEts_AcceptsThirtyPercentMissingDataButRejectsMore()
    {
        var sheet = new Sheet(SheetId.New(), "Completion");
        var evaluator = new FormulaEvaluator();
        for (uint index = 0; index < 10; index++)
            sheet.SetCell(new CellAddress(sheet.Id, index + 1, 1), new NumberValue(index + 1));

        foreach (var index in new uint[] { 1, 4, 7 })
            sheet.SetCell(new CellAddress(sheet.Id, index + 1, 2), BlankValue.Instance);
        for (uint index = 0; index < 10; index++)
            if (index is not (1 or 4 or 7))
                sheet.SetCell(new CellAddress(sheet.Id, index + 1, 2), new NumberValue((index + 1) * 10));

        evaluator.Evaluate("=FORECAST.ETS(11,B1:B10,A1:A10,0,1)", sheet)
            .Should().BeOfType<NumberValue>();

        foreach (var index in new uint[] { 1, 3, 5, 7 })
        {
            var row = index + 1;
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), BlankValue.Instance);
        }

        evaluator.Evaluate("=FORECAST.ETS(11,B1:B10,A1:A10,0,1)", sheet)
            .Should().BeOfType<ErrorValue>().Which.Code.Should().Be("#NUM!");
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(3, 0)]
    public void ForecastEts_CountAIncludesBooleanValuesButCountDoesNot(int aggregation, double expected)
    {
        _evaluator.Evaluate($"=FORECAST.ETS(3,{{4,TRUE,10}},{{1,1,2}},0,1,{aggregation})", _sheet)
            .Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void ForecastEts_MatchesMicrosoftSampleWorkbookForecastsAndIntervals()
    {
        // Cached results are from Microsoft's downloadable Forecast.ets example workbook,
        // evaluated in Excel 16.0 build 20625.0. The sample contains 23 forecasts and matching
        // 95% confidence bounds; keep the full horizon as the regression control.
        SeedMicrosoftPassengerSeries();
        var targetDates = new[]
        {
            41548d, 41579, 41609, 41640, 41671, 41699, 41730, 41760, 41791, 41821, 41852, 41883,
            41913, 41944, 41974, 42005, 42036, 42064, 42095, 42125, 42156, 42186, 42217
        };
        var expectedForecasts = new[]
        {
            3858196.3569040108, 3562679.8147925721, 3633798.4729250954, 3366457.3612811649,
            3110902.6240295651, 3614670.2108763144, 3666432.117738775, 3960805.0319508724,
            4182885.9611527501, 4367447.1020644996, 4363455.1675175149, 3954015.4254007861,
            4031043.7823047969, 3735527.2401933582, 3806645.8983258815, 3539304.7866819515,
            3283750.0494303512, 3787517.6362771005, 3839279.5431395615, 4133652.4573516585,
            4355733.3865535362, 4540294.5274652867, 4536302.592918301
        };
        var expectedLower = new[]
        {
            3695827.071337596, 3395234.3290626127, 3461387.5968217924, 3189182.4444287894,
            2928856.7472351794, 3427939.1790022892, 3475095.2945883656, 3764936.0480073574,
            3982553.3179673976, 4162714.691868763, 4154382.7227156921, 3740658.9096208187,
            3813423.808088656, 3513725.7444141367, 3580709.4021058688, 3309277.1877112389,
            3049672.8310821415, 3549430.0544170653, 3597218.7935858236, 3887653.8264740822,
            4105830.3871314777, 4286519.0215908252, 4278684.903490141
        };
        var expectedUpper = new[]
        {
            4020565.6424704255, 3730125.3005225314, 3806209.3490283983, 3543732.2781335404,
            3292948.5008239509, 3801401.2427503397, 3857768.9408891844, 4156674.0158943874,
            4383218.604338103, 4572179.5122602358, 4572527.6123193381, 4167371.9411807535,
            4248663.7565209372, 3957328.7359725796, 4032582.3945458941, 3769332.3856526641,
            3517827.267778561, 4025605.2181371357, 4081340.2926938236, 4379651.0882292343,
            4605636.3859755946, 4794070.0333397482, 4793920.282346461
        };

        _evaluator.Evaluate("=FORECAST.ETS.SEASONALITY(B4:B60,A4:A60,1,1)", _sheet)
            .Should().Be(new NumberValue(12));
        var alpha = _evaluator.Evaluate("=FORECAST.ETS.STAT(B4:B60,A4:A60,1,12,1,1)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;
        var beta = _evaluator.Evaluate("=FORECAST.ETS.STAT(B4:B60,A4:A60,2,12,1,1)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;
        var gamma = _evaluator.Evaluate("=FORECAST.ETS.STAT(B4:B60,A4:A60,3,12,1,1)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;
        var residualStandardError = _evaluator.Evaluate("=FORECAST.ETS.STAT(B4:B60,A4:A60,7,12,1,1)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;

        var forecastValues = new List<double>(targetDates.Length);
        var intervalValues = new List<double>(targetDates.Length);
        for (var index = 0; index < targetDates.Length; index++)
        {
            var target = targetDates[index];
            var forecast = _evaluator.Evaluate($"=FORECAST.ETS({target},B4:B60,A4:A60,1,1)", _sheet)
                .Should().BeOfType<NumberValue>().Which.Value;
            var interval = _evaluator.Evaluate($"=FORECAST.ETS.CONFINT({target},B4:B60,A4:A60,0.95,1,1)", _sheet)
                .Should().BeOfType<NumberValue>().Which.Value;
            forecastValues.Add(forecast);
            intervalValues.Add(interval);
        }

        var forecastErrors = forecastValues.Select((value, index) => value - expectedForecasts[index]).ToArray();
        var intervalErrors = intervalValues.Select((value, index) => value - (expectedUpper[index] - expectedLower[index]) / 2).ToArray();
        var errorSummary = $"Excel alpha=0.251, FreeX alpha={alpha:F9}, beta={beta:F9}, gamma={gamma:F9}, residualSE={residualStandardError:F3}; " +
            $"forecast errors=[{string.Join(", ", forecastErrors.Select(error => error.ToString("F3")))}]; " +
            $"interval errors=[{string.Join(", ", intervalErrors.Select(error => error.ToString("F3")))}]";
        Math.Max(forecastErrors.Max(Math.Abs), intervalErrors.Max(Math.Abs)).Should().BeLessThan(0.01, errorSummary);
    }

    [Theory]
    [InlineData(24, 0.126, 0.001, 0.001, 30410.50408638134, 2938855.0055151256, 3095030.4926784257)]
    [InlineData(48, 0.9, 0.001, 0.099, 60439.12890276455, 3165737.3115605162, 3347373.9572973377)]
    [InlineData(51, 0.666667, 0.001, 0.166667, 77005.77461605918, 3637904.166054475, 3817245.2489504013)]
    [InlineData(57, 0.251, 0.001, 0.001, 117922.59746755386, 3858196.3569040108, 4031043.782304797)]
    public void ForecastEts_SeasonalFitAndForecastMatchMicrosoftMonthlyPrefixControls(
        int observationCount,
        double expectedAlpha,
        double expectedBeta,
        double expectedGamma,
        double expectedResidualStandardError,
        double expectedOneStepForecast,
        double expectedThirteenStepForecast)
    {
        // Black-boxed in Excel 16.0 build 20625, using explicit seasonality 12,
        // data completion 1 and aggregation 1 on prefixes of Microsoft's sample workbook.
        SeedMicrosoftPassengerSeries();
        var lastRow = observationCount + 3;
        var values = $"B4:B{lastRow}";
        var timeline = $"A4:A{lastRow}";
        double Stat(int type) => _evaluator.Evaluate(
                $"=FORECAST.ETS.STAT({values},{timeline},{type},12,1,1)", _sheet)
            .Should().BeOfType<NumberValue>().Which.Value;
        double Forecast(int monthsAhead)
        {
            var targetDate = DateTime.FromOADate(39814).AddMonths(observationCount - 1 + monthsAhead).ToOADate();
            var targetText = targetDate.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            return _evaluator.Evaluate($"=FORECAST.ETS({targetText},{values},{timeline},12,1,1)", _sheet)
                .Should().BeOfType<NumberValue>().Which.Value;
        }

        var comparisons = new[]
        {
            (Name: "alpha", Actual: Stat(1), Expected: expectedAlpha, Tolerance: 1e-8),
            (Name: "beta", Actual: Stat(2), Expected: expectedBeta, Tolerance: 1e-8),
            (Name: "gamma", Actual: Stat(3), Expected: expectedGamma, Tolerance: 1e-8),
            (Name: "residual standard error", Actual: Stat(7), Expected: expectedResidualStandardError, Tolerance: 1e-6),
            (Name: "one-step forecast", Actual: Forecast(1), Expected: expectedOneStepForecast, Tolerance: 1e-7),
            (Name: "thirteen-step forecast", Actual: Forecast(13), Expected: expectedThirteenStepForecast, Tolerance: 1e-7)
        };
        var mismatches = comparisons
            .Where(item => !double.IsFinite(item.Actual) || Math.Abs(item.Actual - item.Expected) > item.Tolerance)
            .Select(item => $"{item.Name}: actual {item.Actual:R}, expected {item.Expected:R}")
            .ToArray();
        mismatches.Should().BeEmpty(string.Join("; ", mismatches));
    }

    [Fact]
    public void ForecastEts_FourSeasonPlusTailMatchesExcelAcrossAllTwelveMonthRemainders()
    {
        // Black-boxed in Excel 16.0 build 20625. The deterministic signal covers every
        // four-season partial tail (r=1..11) and uses an irregular additive component.
        var seasonalOffsets = new[] { 2000d, -500d, 1600d, -1200d, 900d, -800d, 2200d, -1300d, 700d, -1700d, 1100d, -300d };
        var controls = new (int ObservationCount, double Alpha, double Beta, double Gamma, double OneStep, double ThirteenStep)[]
        {
            (49, 0.126, 0.001, 0.001, 32137.92461001502, 35156.707417361285),
            (50, 0.126, 0.001, 0.001, 35039.66132015599, 37982.36957430303),
            (51, 0.126, 0.001, 0.001, 29826.55140789417, 32670.85968621881),
            (52, 0.126, 0.001, 0.001, 32872.186369117255, 35767.65928275626),
            (53, 0.126, 0.001, 0.001, 31315.769144807364, 34164.16811355315),
            (54, 0.126, 0.001, 0.001, 33746.4233060163, 36551.69513499763),
            (55, 0.126, 0.001, 0.001, 31716.64496410137, 34585.55984602381),
            (56, 0.126, 0.001, 0.001, 33440.31764249381, 36280.529046020856),
            (57, 0.126, 0.001, 0.001, 32259.677404866383, 35084.084896111715),
            (58, 0.126, 0.001, 0.001, 35338.78178847363, 38199.74670098084),
            (59, 0.126, 0.001, 0.001, 34013.35800778487, 36859.114613681646)
        };

        for (var index = 0; index < 59; index++)
        {
            var seed = index * 73 + 19;
            var noise = (seed * seed % 997 - 498) * 4;
            var value = 20_000 + 240 * index + seasonalOffsets[index % 12] + noise;
            var date = new DateTime(2000, 1, 1).AddMonths(index).ToOADate();
            _sheet.SetCell(new CellAddress(_sheet.Id, (uint)(index + 4), 1), new NumberValue(date));
            _sheet.SetCell(new CellAddress(_sheet.Id, (uint)(index + 4), 2), new NumberValue(value));
        }

        foreach (var control in controls)
        {
            var lastRow = control.ObservationCount + 3;
            var values = $"B4:B{lastRow}";
            var timeline = $"A4:A{lastRow}";
            double Stat(int type) => _evaluator.Evaluate(
                    $"=FORECAST.ETS.STAT({values},{timeline},{type},12,1,1)", _sheet)
                .Should().BeOfType<NumberValue>().Which.Value;
            double Forecast(int monthsAhead)
            {
                var target = new DateTime(2000, 1, 1)
                    .AddMonths(control.ObservationCount - 1 + monthsAhead)
                    .ToOADate();
                var targetText = target.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                return _evaluator.Evaluate(
                        $"=FORECAST.ETS({targetText},{values},{timeline},12,1,1)", _sheet)
                    .Should().BeOfType<NumberValue>().Which.Value;
            }

            Stat(1).Should().BeApproximately(control.Alpha, 1e-8, $"alpha for {control.ObservationCount} points");
            Stat(2).Should().BeApproximately(control.Beta, 1e-8, $"beta for {control.ObservationCount} points");
            Stat(3).Should().BeApproximately(control.Gamma, 1e-8, $"gamma for {control.ObservationCount} points");
            Forecast(1).Should().BeApproximately(control.OneStep, 1e-6, $"one-step forecast for {control.ObservationCount} points");
            Forecast(13).Should().BeApproximately(control.ThirteenStep, 1e-6, $"thirteen-step forecast for {control.ObservationCount} points");
        }
    }

    private void SeedMicrosoftPassengerSeries()
    {
        // Public sample workbook source values and expected results are documented by Microsoft.
        var dates = new double[] { 39814,39845,39873,39904,39934,39965,39995,40026,40057,40087,40118,40148,40179,40210,40238,40269,40299,40330,40360,40391,40422,40452,40483,40513,40544,40575,40603,40634,40664,40695,40725,40756,40787,40817,40848,40878,40909,40940,40969,41000,41030,41061,41091,41122,41153,41183,41214,41244,41275,41306,41334,41365,41395,41426,41456,41487,41518 };
        var passengers = new double[] { 2644539,2359800,2925918,3024973,3177100,3419595,3649702,3650668,3191526,3249428,2971484,3074209,2785466,2515361,3105958,3139059,3380355,3612886,3765824,3771842,3356365,3490100,3163659,3167124,2883810,2610667,3129205,3200527,3547804,3766323,3935589,3917884,3564970,3602455,3326859,3441693,3211600,2998119,3472440,3563007,3820570,4107195,4284443,4356216,3819379,3844987,3478890,3443039,3204637,2966477,3593364,3604104,3933016,4146797,4176486,4347059,3781168 };
        for (var index = 0; index < dates.Length; index++)
        {
            _sheet.SetCell(new CellAddress(_sheet.Id, (uint)(index + 4), 1), new NumberValue(dates[index]));
            _sheet.SetCell(new CellAddress(_sheet.Id, (uint)(index + 4), 2), new NumberValue(passengers[index]));
        }

    }
}
