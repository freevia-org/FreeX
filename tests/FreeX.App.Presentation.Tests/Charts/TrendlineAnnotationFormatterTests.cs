using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

/// <summary>
/// Unit tests for <see cref="TrendlineAnnotationFormatter"/> — the portable equation / R-squared
/// annotation text builder (F18). Mirrors the source (WPF) renderer's
/// <c>ChartRenderer.Trendlines.cs</c> equation formatting.
/// </summary>
public sealed class TrendlineAnnotationFormatterTests
{
    private static IReadOnlyList<TrendPoint> Points(params (double X, double Y)[] points) =>
        points.Select(p => new TrendPoint(p.X, p.Y)).ToArray();

    [Fact]
    public void Neither_flag_set_returns_no_lines()
    {
        var chart = new ChartModel { ShowTrendlineEquation = false, ShowTrendlineRSquared = false };
        var source = Points((0, 1), (1, 3), (2, 5));
        var trend = Points((0, 1), (2, 5));

        var lines = TrendlineAnnotationFormatter.BuildAnnotationLines(chart, source, trend);

        lines.Should().BeEmpty();
    }

    [Fact]
    public void ShowTrendlineEquation_linear_fit_formats_as_y_equals_mx_plus_b()
    {
        var chart = new ChartModel
        {
            ShowTrendlineEquation = true,
            TrendlineType = ChartTrendlineType.Linear,
        };
        // y = 2x + 1 exactly.
        var source = Points((0, 1), (1, 3), (2, 5), (3, 7));
        var trend = Points((0, 1), (3, 7));

        var lines = TrendlineAnnotationFormatter.BuildAnnotationLines(chart, source, trend);

        lines.Should().ContainSingle();
        lines[0].Should().Be("y = 2x + 1");
    }

    [Fact]
    public void ShowTrendlineRSquared_perfect_fit_reports_R_squared_of_one()
    {
        using var cultureScope = TestCultureScope.InvariantCurrentCulture();
        var chart = new ChartModel
        {
            ShowTrendlineRSquared = true,
            TrendlineType = ChartTrendlineType.Linear,
        };
        var source = Points((0, 1), (1, 3), (2, 5), (3, 7));
        var trend = Points((0, 1), (3, 7));

        var lines = TrendlineAnnotationFormatter.BuildAnnotationLines(chart, source, trend);

        lines.Should().ContainSingle();
        lines[0].Should().Be("R² = 1.0000");
    }

    [Theory]
    [InlineData("0.00%", "R² = 100.00%")]
    [InlineData("0.000", "R² = 1.000")]
    public void RSquared_honors_the_trendline_label_number_format(string format, string expected)
    {
        using var cultureScope = TestCultureScope.InvariantCurrentCulture();
        var chart = new ChartModel
        {
            ShowTrendlineRSquared = true,
            TrendlineType = ChartTrendlineType.Linear,
            TrendlineLabelNumberFormatCode = format,
            TrendlineLabelNumberFormatSourceLinked = false
        };
        var source = Points((0, 1), (1, 3), (2, 5));
        var trend = Points((0, 1), (2, 5));

        TrendlineAnnotationFormatter.BuildAnnotationLines(chart, source, trend)
            .Should().Equal(expected);
    }

    [Theory]
    [InlineData("bg-BG")]
    [InlineData("de-DE")]
    public void Annotation_numbers_follow_the_current_decimal_comma_culture(string cultureName)
    {
        using var cultureScope = TestCultureScope.CurrentCulture(cultureName);
        var chart = new ChartModel
        {
            ShowTrendlineEquation = true,
            ShowTrendlineRSquared = true,
            TrendlineType = ChartTrendlineType.Linear,
        };
        var source = Points((0, 1.25), (1, 3.75), (2, 6.25));
        var trend = Points((0, 1.25), (2, 6.25));

        var lines = TrendlineAnnotationFormatter.BuildAnnotationLines(chart, source, trend);

        lines.Should().Equal("y = 2,5x + 1,25", "R² = 1,0000");
    }

    [Fact]
    public void Both_flags_set_returns_equation_then_rsquared_in_order()
    {
        var chart = new ChartModel
        {
            ShowTrendlineEquation = true,
            ShowTrendlineRSquared = true,
            TrendlineType = ChartTrendlineType.Linear,
        };
        var source = Points((0, 1), (1, 3), (2, 5), (3, 7));
        var trend = Points((0, 1), (3, 7));

        var lines = TrendlineAnnotationFormatter.BuildAnnotationLines(chart, source, trend);

        lines.Should().HaveCount(2);
        lines[0].Should().StartWith("y = ");
        lines[1].Should().StartWith("R² = ");
    }

    [Fact]
    public void Equation_coefficients_honor_the_trendline_label_number_format()
    {
        using var cultureScope = TestCultureScope.InvariantCurrentCulture();
        var chart = new ChartModel
        {
            ShowTrendlineEquation = true,
            ShowTrendlineRSquared = true,
            TrendlineType = ChartTrendlineType.Linear,
            TrendlineLabelNumberFormatCode = "0.00"
        };
        var source = Points((0, -1), (1, 1), (2, 3));
        var trend = Points((0, -1), (2, 3));

        TrendlineAnnotationFormatter.BuildAnnotationLines(chart, source, trend)
            .Should().Equal("y = 2.00x - 1.00", "R² = 1.00");
    }

    [Fact]
    public void Polynomial_coefficients_honor_the_trendline_label_number_format()
    {
        using var cultureScope = TestCultureScope.InvariantCurrentCulture();
        var chart = new ChartModel
        {
            ShowTrendlineEquation = true,
            TrendlineType = ChartTrendlineType.Polynomial,
            TrendlineOrder = 2,
            TrendlineLabelNumberFormatCode = "0.00"
        };
        var source = Points((-1, 4), (0, 1), (1, 0), (2, 1));
        var trend = TrendlineCalculator.Calculate(ChartTrendlineType.Polynomial, source, 2, 2);

        TrendlineAnnotationFormatter.BuildAnnotationLines(chart, source, trend)
            .Should().ContainSingle().Which.Should().Be("y = 1.00x² - 2.00x + 1.00");
    }

    [Fact]
    public void MovingAverage_equation_reports_the_period()
    {
        var chart = new ChartModel
        {
            ShowTrendlineEquation = true,
            TrendlineType = ChartTrendlineType.MovingAverage,
            TrendlinePeriod = 3,
        };
        var source = Points((0, 1), (1, 2), (2, 3), (3, 4));
        var trend = Points((2, 2), (3, 3));

        var lines = TrendlineAnnotationFormatter.BuildAnnotationLines(chart, source, trend);

        lines.Should().ContainSingle();
        lines[0].Should().Be("Moving average (3)");
    }

    [Fact]
    public void Polynomial_equation_uses_fitted_coefficients()
    {
        var chart = new ChartModel
        {
            ShowTrendlineEquation = true,
            TrendlineType = ChartTrendlineType.Polynomial,
            TrendlineOrder = 3,
        };
        var source = Points((0, 1), (1, 2), (2, 3), (3, 4));
        var trend = Points((0, 1), (1, 2), (2, 3), (3, 4));

        var lines = TrendlineAnnotationFormatter.BuildAnnotationLines(chart, source, trend);

        lines.Should().ContainSingle();
        lines[0].Should().Be("y = x + 1");
    }
    [Fact]
    public void Polynomial_equation_uses_all_terms_and_handles_singular_data()
    {
        var chart = new ChartModel { ShowTrendlineEquation = true, TrendlineType = ChartTrendlineType.Polynomial, TrendlineOrder = 2 };
        var source = Points((-2, 9), (-1, 4), (0, 1), (1, 0), (2, 1));
        var trend = TrendlineCalculator.Calculate(ChartTrendlineType.Polynomial, source, 2, 2);
        TrendlineAnnotationFormatter.BuildAnnotationLines(chart, source, trend)
            .Should().ContainSingle().Which.Should().Be("y = x² - 2x + 1");

        var singular = Points((1, 2), (1, 3), (1, 4));
        TrendlineAnnotationFormatter.BuildAnnotationLines(chart, singular, [])
            .Should().ContainSingle().Which.Should().Be("Polynomial Trendline");
    }

}
