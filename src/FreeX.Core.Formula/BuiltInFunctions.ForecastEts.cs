using FreeX.Core.Model;

namespace FreeX.Core.Formula;

// FORECAST.ETS, FORECAST.ETS.CONFINT, FORECAST.ETS.SEASONALITY and FORECAST.ETS.STAT: additive error, additive
// trend, additive seasonality (AAA) exponential triple smoothing, as Excel describes these functions.
//
// Excel does not publish its fitting procedure, so the model here is the textbook additive Holt-Winters model:
// the smoothing parameters are chosen to minimise the in-sample one-step squared error (a grid search refined by
// shrinking coordinate steps), the season length is detected from the autocorrelation of the detrended series,
// and the confidence interval uses the standard prediction-variance formula for the additive model. Results
// follow Excel's shape and error rules; the fitted numbers can differ from Excel's in the later decimals.
public static partial class BuiltInFunctions
{
    private const int EtsMaxSeasonality = 8760;
    private const double EtsMaxMissingShare = 0.3;

    private sealed class EtsSeries
    {
        public required double[] Values { get; init; }
        public required double StartTime { get; init; }
        public required double Step { get; init; }
        public required bool Monthly { get; init; }
        public required int StartMonthIndex { get; init; }
    }

    private sealed class EtsFit
    {
        public double Alpha, Beta, Gamma;
        public int Period;
        public double Level, Trend;
        public double[] Season = [];
        public double Sse;
        public int ErrorCount;
        public double AbsoluteErrorSum, SmapeSum, NaiveAbsoluteSum;
        public int NaiveCount;
    }

    // FORECAST.ETS(target_date, values, timeline, [seasonality], [data_completion], [aggregation])
    private static ScalarValue ForecastEts(IReadOnlyList<ScalarValue> args, IEvalContext ctx) =>
        EtsGuard(() =>
        {
            var series = EtsReadSeries(args[1], args[2], EtsOptional(args, 4), EtsOptional(args, 5));
            double horizon = EtsHorizon(series, args[0]);
            var fit = EtsFitModel(series.Values, EtsSeasonalityArgument(EtsOptional(args, 3), series.Values));
            return NumberResult(EtsForecastAt(fit, series.Values.Length, horizon));
        });

    // FORECAST.ETS.CONFINT(target_date, values, timeline, [confidence_level], [seasonality], [data_completion], [aggregation])
    private static ScalarValue ForecastEtsConfint(IReadOnlyList<ScalarValue> args, IEvalContext ctx) =>
        EtsGuard(() =>
        {
            double confidence = 0.95;
            if (EtsOptional(args, 3) is { } confidenceArg)
            {
                confidence = EtsScalarNumber(confidenceArg);
                if (!(confidence > 0 && confidence < 1)) return ErrorValue.Num;
            }
            var series = EtsReadSeries(args[1], args[2], EtsOptional(args, 5), EtsOptional(args, 6));
            double horizon = EtsHorizon(series, args[0]);
            var fit = EtsFitModel(series.Values, EtsSeasonalityArgument(EtsOptional(args, 4), series.Values));
            double z = NormSInv(0.5 + confidence / 2);
            return NumberResult(z * EtsForecastStandardError(fit, horizon));
        });

    // FORECAST.ETS.SEASONALITY(values, timeline, [data_completion], [aggregation])
    private static ScalarValue ForecastEtsSeasonality(IReadOnlyList<ScalarValue> args, IEvalContext ctx) =>
        EtsGuard(() =>
        {
            var series = EtsReadSeries(args[0], args[1], EtsOptional(args, 2), EtsOptional(args, 3));
            int period = EtsDetectPeriod(series.Values);
            return new NumberValue(period > 1 ? period : 0);
        });

    // FORECAST.ETS.STAT(values, timeline, statistic_type, [seasonality], [data_completion], [aggregation])
    private static ScalarValue ForecastEtsStat(IReadOnlyList<ScalarValue> args, IEvalContext ctx) =>
        EtsGuard(() =>
        {
            double rawType = EtsScalarNumber(args[2]);
            int statistic = (int)Math.Truncate(rawType);
            if (statistic is < 1 or > 8) return ErrorValue.Num;
            var series = EtsReadSeries(args[0], args[1], EtsOptional(args, 4), EtsOptional(args, 5));
            if (statistic == 8) return NumberResult(series.Step);
            var fit = EtsFitModel(series.Values, EtsSeasonalityArgument(EtsOptional(args, 3), series.Values));
            double count = Math.Max(1, fit.ErrorCount);
            return statistic switch
            {
                1 => NumberResult(fit.Alpha),
                2 => NumberResult(fit.Beta),
                3 => NumberResult(fit.Gamma),
                4 => fit.NaiveCount == 0 || fit.NaiveAbsoluteSum == 0
                    ? ErrorValue.DivByZero
                    : NumberResult(fit.AbsoluteErrorSum / count / (fit.NaiveAbsoluteSum / fit.NaiveCount)),
                5 => NumberResult(fit.SmapeSum / count),
                6 => NumberResult(fit.AbsoluteErrorSum / count),
                _ => NumberResult(Math.Sqrt(fit.Sse / count)),
            };
        });

    private static ScalarValue EtsGuard(Func<ScalarValue> body)
    {
        try
        {
            return body();
        }
        catch (FormulaEvalException ex)
        {
            return new ErrorValue(ex.ErrorCode);
        }
    }

    private static ScalarValue? EtsOptional(IReadOnlyList<ScalarValue> args, int index) =>
        index < args.Count && args[index] is not (BlankValue or OmittedLambdaArgumentValue) ? args[index] : null;

    private static double EtsScalarNumber(ScalarValue value)
    {
        if (!TryGetScalarControlArgument(value, out var scalar, out var error))
            throw new FormulaEvalException(((ErrorValue)error).Code, "ETS argument");
        if (scalar is ErrorValue e) throw new FormulaEvalException(e.Code, "ETS argument");
        double number = ToNumber(scalar);
        if (!double.IsFinite(number)) throw new FormulaEvalException("#NUM!", "ETS argument");
        return number;
    }

    private static IReadOnlyList<ScalarValue> EtsCells(ScalarValue value) => value switch
    {
        ErrorValue e => throw new FormulaEvalException(e.Code, "ETS range"),
        RangeValue range => range.Flatten(),
        _ => [value],
    };

    private static EtsSeries EtsReadSeries(ScalarValue valuesArg, ScalarValue timelineArg, ScalarValue? completionArg, ScalarValue? aggregationArg)
    {
        int completion = 1;
        if (completionArg is not null)
        {
            completion = (int)Math.Truncate(EtsScalarNumber(completionArg));
            if (completion is not (0 or 1)) throw new FormulaEvalException("#NUM!", "data_completion");
        }
        // Excel's worksheet-function aggregation codes are 1–7. Omitting the argument
        // selects AVERAGE; explicitly passing 0 returns #NUM! in Excel 16.0.
        int aggregation = 1;
        if (aggregationArg is not null)
        {
            aggregation = (int)Math.Truncate(EtsScalarNumber(aggregationArg));
            if (aggregation is < 1 or > 7) throw new FormulaEvalException("#NUM!", "aggregation");
        }

        var values = EtsCells(valuesArg);
        var timeline = EtsCells(timelineArg);
        if (values.Count != timeline.Count) throw new FormulaEvalException("#N/A", "size mismatch");

        // Group the points by time (duplicate times are combined with the aggregation method).
        var byTime = new SortedDictionary<double, List<double>>();
        for (int i = 0; i < timeline.Count; i++)
        {
            double time = timeline[i] switch
            {
                NumberValue n => n.Value,
                DateTimeValue d => d.Value,
                ErrorValue e => throw new FormulaEvalException(e.Code, "timeline"),
                _ => throw new FormulaEvalException("#VALUE!", "timeline"),
            };
            if (!byTime.TryGetValue(time, out var bucket)) byTime[time] = bucket = [];
            switch (values[i])
            {
                case NumberValue n: bucket.Add(n.Value); break;
                case DateTimeValue d: bucket.Add(d.Value); break;
                case BlankValue: break;
                case ErrorValue e: throw new FormulaEvalException(e.Code, "values");
                default: throw new FormulaEvalException("#VALUE!", "values");
            }
        }

        var times = byTime.Keys.ToArray();
        if (times.Length < 2) throw new FormulaEvalException("#NUM!", "too few points");
        var aggregated = byTime.Values.Select(bucket => EtsAggregate(bucket, aggregation)).ToArray();

        // Place each time on a constant-step grid: a numeric step first, then calendar months.
        var positions = EtsGridPositions(times, out double step, out bool monthly, out int startMonthIndex);
        int length = positions[^1] + 1;
        int missing = length - times.Length;
        if (missing > EtsMaxMissingShare * length) throw new FormulaEvalException("#NUM!", "too much missing data");

        var series = new double[length];
        var known = new bool[length];
        for (int i = 0; i < times.Length; i++)
        {
            if (double.IsNaN(aggregated[i])) continue;
            series[positions[i]] = aggregated[i];
            known[positions[i]] = true;
        }
        EtsCompleteMissing(series, known, completion);

        return new EtsSeries
        {
            Values = series,
            StartTime = times[0],
            Step = step,
            Monthly = monthly,
            StartMonthIndex = startMonthIndex,
        };
    }

    // Aggregation codes, as Excel applies them to worksheet formulas: 1 AVERAGE, 2 COUNT,
    // 3 COUNTA, 4 MAX, 5 MEDIAN, 6 MIN, 7 SUM. Omitted aggregation defaults to code 1.
    // A time whose values are all empty stays missing (NaN) and is filled by data completion.
    private static double EtsAggregate(List<double> bucket, int aggregation)
    {
        if (aggregation is 2 or 3) return bucket.Count;
        if (bucket.Count == 0) return double.NaN;
        switch (aggregation)
        {
            case 1: return bucket.Average();
            case 4: return bucket.Max();
            case 5:
            {
                var sorted = bucket.OrderBy(v => v).ToArray();
                int mid = sorted.Length / 2;
                return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
            }
            case 6: return bucket.Min();
            case 7: return bucket.Sum();
            default: throw new FormulaEvalException("#NUM!", "aggregation");
        }
    }

    private static int[] EtsGridPositions(double[] times, out double step, out bool monthly, out int startMonthIndex)
    {
        monthly = false;
        startMonthIndex = 0;
        var diffs = new double[times.Length - 1];
        for (int i = 1; i < times.Length; i++) diffs[i - 1] = times[i] - times[i - 1];
        step = diffs.Min();
        if (step > 0 && EtsTryMultiples(diffs, step, out var positions)) return positions;

        // Calendar months: every date on the same day of the month (or every one on a month end), whole days.
        if (times.All(t => t == Math.Floor(t) && t >= 1))
        {
            var dates = times.Select(t => ExcelDateSystem.SerialToDate(t)).ToArray();
            bool sameDay = dates.All(d => d.Day == dates[0].Day);
            bool monthEnds = dates.All(d => d.Day == DateTime.DaysInMonth(d.Year, d.Month));
            if (sameDay || monthEnds)
            {
                var months = dates.Select(d => d.Year * 12 + d.Month - 1).ToArray();
                var monthDiffs = new double[months.Length - 1];
                for (int i = 1; i < months.Length; i++) monthDiffs[i - 1] = months[i] - months[i - 1];
                double monthStep = monthDiffs.Min();
                if (monthStep > 0 && EtsTryMultiples(monthDiffs, monthStep, out positions))
                {
                    monthly = true;
                    step = monthStep;
                    startMonthIndex = months[0];
                    return positions;
                }
            }
        }

        throw new FormulaEvalException("#NUM!", "no constant step");
    }

    private static bool EtsTryMultiples(double[] diffs, double step, out int[] positions)
    {
        positions = new int[diffs.Length + 1];
        for (int i = 0; i < diffs.Length; i++)
        {
            double ratio = diffs[i] / step;
            double rounded = Math.Round(ratio);
            if (rounded < 1 || Math.Abs(ratio - rounded) > 1e-6 * Math.Max(1, rounded)) return false;
            if (positions[i] + rounded > int.MaxValue / 2) return false;
            positions[i + 1] = positions[i] + (int)rounded;
        }
        return true;
    }

    // data_completion 1 fills a missing point from its neighbours (linear across a gap), 0 with zero.
    private static void EtsCompleteMissing(double[] series, bool[] known, int completion)
    {
        if (completion == 0) return; // unknown points are already 0
        int previous = -1;
        for (int i = 0; i < series.Length; i++)
        {
            if (!known[i]) continue;
            if (previous >= 0 && i - previous > 1)
            {
                for (int j = previous + 1; j < i; j++)
                    series[j] = series[previous] + (series[i] - series[previous]) * (j - previous) / (i - previous);
            }
            else if (previous < 0)
            {
                for (int j = 0; j < i; j++) series[j] = series[i];
            }
            previous = i;
        }
        if (previous < 0) throw new FormulaEvalException("#NUM!", "no values");
        for (int j = previous + 1; j < series.Length; j++) series[j] = series[previous];
    }

    // Steps ahead of the last historical point; a target before the end of the timeline is #NUM!.
    private static double EtsHorizon(EtsSeries series, ScalarValue targetArg)
    {
        double target = EtsScalarNumber(targetArg);
        double position;
        if (series.Monthly)
        {
            if (target < 1) throw new FormulaEvalException("#NUM!", "target");
            var date = ExcelDateSystem.SerialToDate(Math.Floor(target));
            double monthIndex = date.Year * 12 + date.Month - 1 +
                (date.Day - 1 + (target - Math.Floor(target))) / DateTime.DaysInMonth(date.Year, date.Month);
            var start = ExcelDateSystem.SerialToDate(series.StartTime);
            double startIndex = series.StartMonthIndex + (start.Day - 1.0) / DateTime.DaysInMonth(start.Year, start.Month);
            position = (monthIndex - startIndex) / series.Step;
        }
        else
        {
            position = (target - series.StartTime) / series.Step;
        }
        double horizon = position - (series.Values.Length - 1);
        if (horizon < -1e-9) throw new FormulaEvalException("#NUM!", "target before end of timeline");
        return Math.Max(0, horizon);
    }

    private static int EtsSeasonalityArgument(ScalarValue? seasonalityArg, double[] values)
    {
        if (seasonalityArg is null) return EtsDetectPeriod(values);
        double raw = EtsScalarNumber(seasonalityArg);
        if (raw < 0 || raw > EtsMaxSeasonality) throw new FormulaEvalException("#NUM!", "seasonality");
        int period = (int)Math.Truncate(raw);
        if (period == 1) return EtsDetectPeriod(values);
        if (period == 0) return 1;
        if (values.Length < 2 * period) throw new FormulaEvalException("#NUM!", "seasonality longer than half the data");
        return period;
    }

    // Season length from the autocorrelation of the linearly detrended series: the shortest lag whose
    // autocorrelation peak is (nearly) the strongest one and clearly significant. 1 means no seasonality.
    private static int EtsDetectPeriod(double[] values)
    {
        int n = values.Length;
        if (n < 6) return 1;

        double meanX = (n - 1) / 2.0, meanY = values.Average();
        double sxy = 0, sxx = 0;
        for (int i = 0; i < n; i++)
        {
            sxy += (i - meanX) * (values[i] - meanY);
            sxx += (i - meanX) * (i - meanX);
        }
        double slope = sxx == 0 ? 0 : sxy / sxx;
        var residuals = new double[n];
        for (int i = 0; i < n; i++) residuals[i] = values[i] - (meanY + slope * (i - meanX));
        double variance = residuals.Sum(r => r * r);
        if (variance <= 1e-12 * Math.Max(1, values.Sum(v => v * v))) return 1;

        int maxLag = Math.Min(n / 2, EtsMaxSeasonality);
        var acf = new double[maxLag + 2];
        for (int lag = 1; lag <= Math.Min(maxLag + 1, n - 1); lag++)
        {
            double sum = 0;
            for (int i = lag; i < n; i++) sum += residuals[i] * residuals[i - lag];
            acf[lag] = sum / variance;
        }

        double threshold = Math.Max(0.2, 2.0 / Math.Sqrt(n));
        var peaks = new List<int>();
        for (int lag = 2; lag <= maxLag; lag++)
        {
            bool peak = acf[lag] > acf[lag - 1] && acf[lag] >= acf[lag + 1];
            if (peak && acf[lag] > threshold) peaks.Add(lag);
        }
        if (peaks.Count == 0) return 1;
        double best = peaks.Max(lag => acf[lag]);
        return peaks.First(lag => acf[lag] >= 0.9 * best);
    }

    private static EtsFit EtsFitModel(double[] y, int period)
    {
        if (period > 1 && y.Length < 2 * period) period = 1;
        bool seasonal = period > 1;
        int holdout = seasonal
            ? Math.Min((int)Math.Floor(0.4 * y.Length), Math.Max(10, Math.Max(2 * period, (int)Math.Round(0.2 * y.Length))))
            : 0;

        double bestSse = double.PositiveInfinity, bestA = 0.5, bestB = 0.1, bestG = seasonal ? 0.1 : 0;
        const int grid = 10;
        for (int ia = 0; ia <= grid; ia++)
            for (int ib = 0; ib <= grid; ib++)
                for (int ig = 0; ig <= (seasonal ? grid : 0); ig++)
                {
                    double a = ia / (double)grid, b = ib / (double)grid, g = ig / (double)grid;
                    double sse = seasonal
                        ? EtsSeasonalValidationCost(y, period, a, b, g, holdout)
                        : EtsRun(y, period, a, b, g, null);
                    if (sse < bestSse) (bestSse, bestA, bestB, bestG) = (sse, a, b, g);
                }

        // A perfectly linear series has zero in-sample error for every alpha/beta pair.
        // Excel 16.0 resolves that tie to alpha=.9 and beta=.001; the grid's first point
        // (0,0) is otherwise an arbitrary winner.
        if (!seasonal && bestSse == 0)
        {
            bestA = 0.9;
            bestB = 0.001;
        }

        // Refine with shrinking coordinate steps.
        for (double step = 0.05; step >= 1e-4; step /= 2)
        {
            bool improved = true;
            while (improved)
            {
                improved = false;
                foreach (var (da, db, dg) in new[] { (step, 0.0, 0.0), (-step, 0.0, 0.0), (0.0, step, 0.0), (0.0, -step, 0.0), (0.0, 0.0, step), (0.0, 0.0, -step) })
                {
                    if (!seasonal && dg != 0) continue;
                    double a = Math.Clamp(bestA + da, 0, 1), b = Math.Clamp(bestB + db, 0, 1), g = Math.Clamp(bestG + dg, 0, 1);
                    double sse = seasonal
                        ? EtsSeasonalValidationCost(y, period, a, b, g, holdout)
                        : EtsRun(y, period, a, b, g, null);
                    if (sse < bestSse - 1e-12 * Math.Max(1, bestSse))
                    {
                        (bestSse, bestA, bestB, bestG) = (sse, a, b, g);
                        improved = true;
                    }
                }
            }
        }

        var fit = new EtsFit { Alpha = bestA, Beta = bestB, Gamma = seasonal ? bestG : Math.BitIncrement(1d) - 1d, Period = period };
        EtsRun(y, period, bestA, bestB, fit.Gamma, fit);
        return fit;
    }

    private static double EtsSeasonalValidationCost(double[] values, int period, double alpha, double beta, double gamma, int holdout)
    {
        int trainingLength = values.Length - holdout;
        if (holdout <= 0 || trainingLength <= period) return EtsRun(values, period, alpha, beta, gamma, null);

        var training = values[..trainingLength];
        var fit = new EtsFit { Alpha = alpha, Beta = beta, Gamma = gamma, Period = period };
        EtsRun(training, period, alpha, beta, gamma, fit);
        double cost = 0;
        for (int step = 1; step <= holdout; step++)
        {
            double error = values[trainingLength + step - 1] - EtsForecastAt(fit, trainingLength, step);
            cost += error * error;
        }
        return cost;
    }

    // Runs the additive Holt-Winters recursions and returns the sum of squared one-step errors. The first
    // season initialises the level, trend and seasonal states (for no seasonality, the first two points).
    private static double EtsRun(double[] y, int period, double alpha, double beta, double gamma, EtsFit? capture)
    {
        int n = y.Length;
        double level, trend;
        var season = new double[Math.Max(1, period)];
        int start;
        if (period > 1)
        {
            double first = 0, second = 0;
            for (int i = 0; i < period; i++)
            {
                first += y[i];
                if (i + period < n) second += y[i + period];
            }
            first /= period;
            if (n >= 2 * period)
            {
                second /= period;
                trend = (second - first) / period;
            }
            else
            {
                double meanIndex = (period - 1) / 2.0, numerator = 0, denominator = 0;
                for (int i = 0; i < period; i++)
                {
                    numerator += (i - meanIndex) * (y[i] - first);
                    denominator += (i - meanIndex) * (i - meanIndex);
                }
                trend = denominator == 0 ? 0 : numerator / denominator;
            }
            for (int i = 0; i < period; i++) season[i] = y[i] - first;
            // The first season's mean sits at its centre; carry the level forward to its last point.
            level = first + trend * (period - 1) / 2.0;
            for (int i = 0; i < period; i++) season[i] -= trend * (i - (period - 1) / 2.0);
            start = period;
        }
        else
        {
            level = y[0];
            trend = y[1] - y[0];
            start = 1;
        }

        double sse = 0, absSum = 0, smape = 0, naive = 0;
        int count = 0, naiveCount = 0;
        for (int t = start; t < n; t++)
        {
            int phase = t % season.Length;
            double s = period > 1 ? season[phase] : 0;
            double forecast = level + trend + s;
            double error = y[t] - forecast;
            sse += error * error;
            count++;
            if (capture is not null)
            {
                absSum += Math.Abs(error);
                double denominator = (Math.Abs(y[t]) + Math.Abs(forecast)) / 2;
                if (denominator > 0) smape += Math.Abs(error) / denominator;
                naive += Math.Abs(y[t] - y[t - 1]);
                naiveCount++;
            }

            double newLevel = alpha * (y[t] - s) + (1 - alpha) * (level + trend);
            trend = beta * (newLevel - level) + (1 - beta) * trend;
            if (period > 1) season[phase] = gamma * (y[t] - newLevel) + (1 - gamma) * s;
            level = newLevel;
        }

        if (capture is not null)
        {
            capture.Level = level;
            capture.Trend = trend;
            capture.Season = season;
            capture.Sse = sse;
            capture.ErrorCount = count;
            capture.AbsoluteErrorSum = absSum;
            capture.SmapeSum = smape;
            capture.NaiveAbsoluteSum = naive;
            capture.NaiveCount = naiveCount;
        }
        return sse;
    }

    private static double EtsForecastAt(EtsFit fit, int length, double horizon)
    {
        double At(int h)
        {
            int last = length - 1;
            double s = fit.Period > 1 ? fit.Season[(last + h) % fit.Period] : 0;
            // h = 0 is the smoothed value at the last historical point.
            return fit.Level + h * fit.Trend + s;
        }
        int lower = (int)Math.Floor(horizon);
        double fraction = horizon - lower;
        double value = At(lower);
        return fraction < 1e-12 ? value : value + fraction * (At(lower + 1) - value);
    }

    // Standard error of an h-step forecast of the additive model:
    // sigma^2 * (1 + sum_{j=1}^{h-1} (alpha*(1 + j*beta) + gamma*[j mod m == 0])^2).
    private static double EtsForecastStandardError(EtsFit fit, double horizon)
    {
        double sigma2 = fit.ErrorCount > 0 ? fit.Sse / fit.ErrorCount : 0;
        int h = Math.Max(1, (int)Math.Ceiling(horizon - 1e-12));
        double sum = 1;
        for (int j = 1; j < h; j++)
        {
            double c = fit.Alpha * (1 + j * fit.Beta) + (fit.Period > 1 && j % fit.Period == 0 ? fit.Gamma : 0);
            sum += c * c;
        }
        return Math.Sqrt(sigma2 * sum);
    }
}
