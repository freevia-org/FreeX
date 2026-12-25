using FreeX.Core.Formula;
using FreeX.Core.Model;
using System.Globalization;

namespace FreeX.App.Presentation.Charts;

/// <summary>
/// Portable, UI-framework-free formatter for the trendline equation / R-squared annotation text.
/// Mirrors the source (WPF) renderer's <c>ChartRenderer.Trendlines.cs</c> formatting exactly
/// (same equation shapes, same R² precision) so both desktop hosts show identical annotation text
/// when <see cref="ChartModel.ShowTrendlineEquation"/> and/or <see cref="ChartModel.ShowTrendlineRSquared"/>
/// are set.
/// </summary>
public static class TrendlineAnnotationFormatter
{
    /// <summary>
    /// Builds the annotation text lines (equation and/or R²) for the given chart + trendline fit,
    /// or an empty list when neither flag is set or no line can be produced (e.g. degenerate fit).
    /// </summary>
    public static IReadOnlyList<string> BuildAnnotationLines(
        ChartModel chart,
        IReadOnlyList<TrendPoint> sourcePoints,
        IReadOnlyList<TrendPoint> trendPoints)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(sourcePoints);
        ArgumentNullException.ThrowIfNull(trendPoints);

        var lines = new List<string>();
        if (!chart.ShowTrendlineEquation && !chart.ShowTrendlineRSquared)
            return lines;

        if (chart.ShowTrendlineEquation)
            lines.Add(GetEquationText(chart, sourcePoints, trendPoints));

        double rSquared;
        if (chart.ShowTrendlineRSquared
            && (chart.TrendlineType == ChartTrendlineType.Linear && chart.TrendlineIntercept == 0
                ? TrendlineCalculator.TryCalculateZeroInterceptLinearRSquared(sourcePoints, trendPoints, out rSquared)
                : TrendlineCalculator.TryCalculateFittedRSquared(chart.TrendlineType, chart.TrendlineOrder,
                    sourcePoints, trendPoints, out rSquared)))
            lines.Add("R² = " + (string.IsNullOrWhiteSpace(chart.TrendlineLabelNumberFormatCode)
                ? rSquared.ToString("0.0000", CultureInfo.CurrentCulture)
                : NumberFormatter.Format(new NumberValue(rSquared), chart.TrendlineLabelNumberFormatCode)));

        return lines;
    }

    private static string GetEquationText(ChartModel chart, IReadOnlyList<TrendPoint> sourcePoints, IReadOnlyList<TrendPoint> trendPoints)
    {
        if (chart.TrendlineType == ChartTrendlineType.MovingAverage)
            return $"Moving average ({Math.Max(2, chart.TrendlinePeriod)})";
        if (chart.TrendlineType == ChartTrendlineType.Polynomial)
        {
            var coefficients = TrendlineCalculator.GetPolynomialCoefficients(sourcePoints, chart.TrendlineOrder);
            return coefficients is null
                ? GetTitle(chart.TrendlineType)
                : FormatPolynomialEquation(chart, coefficients, sourcePoints);
        }
        if (trendPoints.Count < 2)
            return GetTitle(chart.TrendlineType);

        var first = trendPoints[0];
        var last = trendPoints[^1];
        var dx = last.X - first.X;
        if (Math.Abs(dx) < double.Epsilon)
            return GetTitle(chart.TrendlineType);

        return chart.TrendlineType switch
        {
            ChartTrendlineType.Exponential when first.Y > 0 && last.Y > 0 =>
                FormatExponentialEquation(chart, first, last, dx),
            ChartTrendlineType.Logarithmic when first.X > 0 && last.X > 0 =>
                FormatLogarithmicEquation(chart, first, last),
            ChartTrendlineType.Power when first.X > 0 && last.X > 0 && first.Y > 0 && last.Y > 0 =>
                FormatPowerEquation(chart, first, last),
            _ => FormatLinearEquation(chart, first, last, dx),
        };
    }

    private static string FormatNumber(ChartModel chart, double value, string defaultFormat) =>
        string.IsNullOrWhiteSpace(chart.TrendlineLabelNumberFormatCode)
            ? value.ToString(defaultFormat, CultureInfo.CurrentCulture)
            : NumberFormatter.Format(new NumberValue(value), chart.TrendlineLabelNumberFormatCode);

    private static string FormatPolynomialEquation(ChartModel chart, IReadOnlyList<double> coefficients, IReadOnlyList<TrendPoint> source)
    {
        var maxX = Math.Max(1, source.Max(p => Math.Abs(p.X)));
        var yScale = Math.Max(1, source.Max(p => Math.Abs(p.Y)));
        var terms = new List<string>();
        var powers = new[] { "", "", "²", "³", "⁴", "⁵", "⁶" };
        for (var power = coefficients.Count - 1; power >= 0; power--)
        {
            var coefficient = coefficients[power];
            // Ignore numerical noise only when its contribution across the data range is negligible.
            if (Math.Abs(coefficient) * Math.Pow(maxX, power) <= yScale * 1e-10)
                continue;
            var magnitude = Math.Abs(coefficient);
            var number = FormatNumber(chart, magnitude, "G6");
            var term = power == 0 ? number : (number == "1" ? "" : number) + "x" + powers[power];
            terms.Add(terms.Count == 0 ? (coefficient < 0 ? "-" : "") + term
                : (coefficient < 0 ? " - " : " + ") + term);
        }
        return "y = " + (terms.Count == 0 ? "0" : string.Concat(terms));
    }

    private static string FormatLinearEquation(ChartModel chart, TrendPoint first, TrendPoint last, double dx)
    {
        var slope = (last.Y - first.Y) / dx;
        var intercept = first.Y - (slope * first.X);
        return $"y = {FormatNumber(chart, slope, "0.###")}x {FormatSigned(chart, intercept)}";
    }

    private static string FormatExponentialEquation(ChartModel chart, TrendPoint first, TrendPoint last, double dx)
    {
        var b = Math.Log(last.Y / first.Y) / dx;
        var a = first.Y / Math.Exp(b * first.X);
        return $"y = {FormatNumber(chart, a, "0.###")}e^({FormatNumber(chart, b, "0.###")}x)";
    }

    private static string FormatLogarithmicEquation(ChartModel chart, TrendPoint first, TrendPoint last)
    {
        var dLogX = Math.Log(last.X) - Math.Log(first.X);
        if (Math.Abs(dLogX) < double.Epsilon)
            return "Logarithmic Trendline";

        var b = (last.Y - first.Y) / dLogX;
        var a = first.Y - (b * Math.Log(first.X));
        return $"y = {FormatNumber(chart, b, "0.###")}ln(x) {FormatSigned(chart, a)}";
    }

    private static string FormatPowerEquation(ChartModel chart, TrendPoint first, TrendPoint last)
    {
        var dLogX = Math.Log(last.X) - Math.Log(first.X);
        if (Math.Abs(dLogX) < double.Epsilon)
            return "Power Trendline";

        var b = Math.Log(last.Y / first.Y) / dLogX;
        var a = first.Y / Math.Pow(first.X, b);
        return $"y = {FormatNumber(chart, a, "0.###")}x^{FormatNumber(chart, b, "0.###")}";
    }

    private static string FormatSigned(ChartModel chart, double value) =>
        value < 0 ? $"- {FormatNumber(chart, Math.Abs(value), "0.###")}" : $"+ {FormatNumber(chart, value, "0.###")}";

    /// <summary>
    /// The legend text Excel shows for a series' trendline: the user-given name when set, otherwise
    /// "Linear (Series)", "Expon. (Series)", "Log. (Series)", "Poly. (Series)", "Power (Series)" or
    /// "N per. Mov. Avg. (Series)" (verified against Excel's <c>Trendline.Name</c>).
    /// </summary>
    public static string GetLegendName(ChartModel trendlineStyle, string seriesName)
    {
        ArgumentNullException.ThrowIfNull(trendlineStyle);
        if (!string.IsNullOrWhiteSpace(trendlineStyle.TrendlineName))
            return trendlineStyle.TrendlineName!;

        var prefix = trendlineStyle.TrendlineType switch
        {
            ChartTrendlineType.Exponential => "Expon.",
            ChartTrendlineType.Logarithmic => "Log.",
            ChartTrendlineType.Polynomial => "Poly.",
            ChartTrendlineType.Power => "Power",
            ChartTrendlineType.MovingAverage => $"{Math.Max(2, trendlineStyle.TrendlinePeriod)} per. Mov. Avg.",
            _ => "Linear",
        };
        return $"{prefix} ({seriesName})";
    }

    public static string GetTitle(ChartTrendlineType type) =>
        type switch
        {
            ChartTrendlineType.Exponential => "Exponential Trendline",
            ChartTrendlineType.Logarithmic => "Logarithmic Trendline",
            ChartTrendlineType.Power => "Power Trendline",
            ChartTrendlineType.MovingAverage => "Moving Average",
            ChartTrendlineType.Polynomial => "Polynomial Trendline",
            _ => "Linear Trendline",
        };
}
