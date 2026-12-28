using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class ChartTrendlineRenderTests
{
    [Theory]
    [InlineData(0.000002, "2E-6x")]
    [InlineData(-0.000002, "-2E-6x")]
    [InlineData(2e10, "2E+10x")]
    public void Equation_PreservesNonzeroCoefficientsOutsideFixedPrecision(double slope, string term)
    {
        var chart = new ChartShape { ChartType = ChartType.Scatter };
        var series = new ChartSeries
        {
            Trendline = new ChartTrendline { Intercept = 0, DisplayEquation = true }
        };
        series.XValues.AddRange([1, 2, 3]);
        series.Values.AddRange([slope, 2 * slope, 3 * slope]);
        chart.Series.Add(series);

        var trend = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300)).Trendlines.Single();
        trend.Labels.Single().Text.Should().Be($"y = {term}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Trendline_ForecastSegmentsMeetHorizontalPlotBounds(bool reversed)
    {
        var chart = new ChartShape { ChartType = ChartType.Scatter };
        chart.CategoryAxis.ReverseOrder = reversed;
        var series = new ChartSeries
        {
            Trendline = new ChartTrendline { Backward = 10, Forward = 10 }
        };
        series.XValues.AddRange([1, 2, 3]);
        series.Values.AddRange([2, 4, 6]);
        chart.Series.Add(series);
        var plot = new ChartPlanRect(20, 30, 400, 200);

        var segments = ChartRenderPlanner.BuildTrendlinePrimitives(
            chart, plot, ChartSceneGeometryKind.Scatter).Single().Segments;

        segments[0].Start.X.Should().BeApproximately(reversed ? plot.Right : plot.X, 0.001);
        segments[^1].End.X.Should().BeApproximately(reversed ? plot.X : plot.Right, 0.001);
        segments.Should().OnlyContain(segment =>
            segment.Start.X >= plot.X && segment.Start.X <= plot.Right &&
            segment.End.X >= plot.X && segment.End.X <= plot.Right);
    }

    [Theory]
    [InlineData(ChartTrendlineType.Exponential)]
    [InlineData(ChartTrendlineType.Power)]
    public void ScenePlan_LogResponseTrendlinesDisplayRSquaredInFitSpace(ChartTrendlineType type)
    {
        var chart = new ChartShape { ChartType = ChartType.Scatter };
        var series = new ChartSeries
        {
            Trendline = new ChartTrendline { Type = type, DisplayRSquared = true }
        };
        series.XValues.AddRange(type == ChartTrendlineType.Power ? [1, 2, 4] : [1, 2, 3]);
        series.Values.AddRange([1, 2, 8]);
        chart.Series.Add(series);

        var trend = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300)).Trendlines.Single();
        trend.Labels.Single().Text.Should().Be("R^2 = 0.964");
    }

    [Fact]
    public void ScenePlan_ExponentialUsesPositiveAuthoredIntercept()
    {
        var chart = new ChartShape { ChartType = ChartType.LineMarkers, Categories = { "A", "B", "C" } };
        var series = new ChartSeries
        {
            Trendline = new ChartTrendline { Type = ChartTrendlineType.Exponential, Intercept = 2, DisplayEquation = true },
        };
        series.Values.AddRange(new double?[] { 4, 8, 16 });
        chart.Series.Add(series);
        var trend = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300)).Trendlines.Single();
        trend.Labels.Single().Text.Should().StartWith("y = 2e^");
        trend.Labels.Single().Text.Should().Contain("0.693");

        series.Trendline!.Intercept = 0;
        ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300)).Trendlines.Should().BeEmpty();
    }

    [Theory]
    [InlineData(ChartTrendlineType.Linear)]
    [InlineData(ChartTrendlineType.Polynomial)]
    public void ScenePlan_UsesAuthoredInterceptWithOneBasedCategories(ChartTrendlineType type)
    {
        var chart = new ChartShape { ChartType = ChartType.LineMarkers, Categories = { "A", "B", "C", "D" } };
        var series = new ChartSeries
        {
            Trendline = new ChartTrendline { Type = type, PolynomialOrder = 2, Intercept = 1, DisplayEquation = true },
        };
        series.Values.AddRange(new double?[] { 3, 5, 7, 9 });
        chart.Series.Add(series);
        var trend = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300)).Trendlines.Single();
        trend.Labels.Single().Text.Should().Contain("+ 1");
        trend.Labels.Single().Text.Should().Contain("2x");
    }

    [Theory]
    [InlineData(ChartType.Line, ChartSceneGeometryKind.Line)]
    [InlineData(ChartType.Scatter, ChartSceneGeometryKind.Scatter)]
    [InlineData(ChartType.Bubble, ChartSceneGeometryKind.Bubble)]
    public void Trendline_ReverseHorizontalAxisMirrorsProjection(ChartType type, ChartSceneGeometryKind kind)
    {
        var chart = new ChartShape { ChartType = type };
        chart.Categories.AddRange(["A", "B", "C"]);
        var series = new ChartSeries { Trendline = new ChartTrendline() };
        series.XValues.AddRange([1, 2, 3]);
        series.Values.AddRange([2, 4, 6]);
        chart.Series.Add(series);
        var plot = new ChartPlanRect(20, 30, 400, 200);
        var normal = ChartRenderPlanner.BuildTrendlinePrimitives(chart, plot, kind).Single().Segments;

        chart.CategoryAxis.ReverseOrder = true;
        var reversed = ChartRenderPlanner.BuildTrendlinePrimitives(chart, plot, kind).Single().Segments;
        reversed.Count.Should().Be(normal.Count);
        for (int i = 0; i < normal.Count; i++)
        {
            reversed[i].Start.X.Should().BeApproximately(plot.X + plot.Right - normal[i].Start.X, 0.001);
            reversed[i].End.X.Should().BeApproximately(plot.X + plot.Right - normal[i].End.X, 0.001);
            reversed[i].Start.Y.Should().BeApproximately(normal[i].Start.Y, 0.001);
        }
    }

    [Fact]
    public void ScenePlan_RendersLinearTrendlineAcrossCategoryPlot()
    {
        var chart = new ChartShape { ChartType = ChartType.Line };
        chart.Categories.AddRange(["Q1", "Q2", "Q3", "Q4"]);
        var series = new ChartSeries { Name = "Revenue", Trendline = new ChartTrendline() };
        series.Values.AddRange([1, 2, 3, 4]);
        chart.Series.Add(series);

        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 480, 300));

        scene.Trendlines.Should().ContainSingle();
        var trendline = scene.Trendlines[0];
        trendline.Type.Should().Be(ChartTrendlineType.Linear);
        trendline.Segments.Should().NotBeEmpty();
        trendline.Segments.First().Start.X.Should().BeApproximately(scene.Frame.Plot.X, 0.001);
        trendline.Segments.Last().End.X.Should().BeApproximately(scene.Frame.Plot.Right, 0.001);
        trendline.Segments.First().Start.Y.Should().BeGreaterThan(trendline.Segments.Last().End.Y);
    }

    [Theory]
    [InlineData(ChartTrendlineType.Exponential)]
    [InlineData(ChartTrendlineType.Logarithmic)]
    [InlineData(ChartTrendlineType.Power)]
    [InlineData(ChartTrendlineType.Polynomial)]
    [InlineData(ChartTrendlineType.MovingAverage)]
    public void ScenePlan_ResolvesEachTrendlineFamily(ChartTrendlineType type)
    {
        var chart = new ChartShape { ChartType = ChartType.Scatter };
        var series = new ChartSeries
        {
            Trendline = new ChartTrendline
            {
                Type = type,
                PolynomialOrder = type == ChartTrendlineType.Polynomial ? 2 : null,
                MovingAveragePeriod = type == ChartTrendlineType.MovingAverage ? 3 : null,
                DisplayEquation = true,
                DisplayRSquared = true
            }
        };
        series.XValues.AddRange([1, 2, 3, 4, 5]);
        series.Values.AddRange([2, 3, 5, 8, 13]);
        chart.Series.Add(series);

        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 640, 360));

        scene.Trendlines.Should().ContainSingle();
        var trendline = scene.Trendlines[0];
        trendline.Type.Should().Be(type);
        trendline.Segments.Should().NotBeEmpty();
        trendline.DisplayEquation.Should().BeTrue();
        trendline.DisplayRSquared.Should().BeTrue();
        if (type == ChartTrendlineType.MovingAverage)
        {
            trendline.Labels.Should().BeEmpty();
        }
        else
        {
            trendline.Labels.Should().HaveCount(2);
            trendline.Labels[0].Text.Should().StartWith("y = ");
            trendline.Labels[1].Text.Should().StartWith("R^2 = ");
        }
    }

    [Fact]
    public void ScenePlan_DoesNotCreateTrendlineForPieChart()
    {
        var chart = new ChartShape { ChartType = ChartType.Pie };
        var series = new ChartSeries { Trendline = new ChartTrendline() };
        series.Values.AddRange([1, 2, 3]);
        chart.Series.Add(series);

        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300));

        scene.Trendlines.Should().BeEmpty();
    }

    [Fact]
    public void MovingAverage_PeriodThree_StartsAtFirstCompleteWindow()
    {
        (double X, double Y)[] samples = [(4, 2), (7, 4), (11, 8), (18, 16)];

        var values = ChartRenderPlanner.BuildMovingAverageTrendlineValues(samples, authoredPeriod: 3);

        values.Select(value => value.X).Should().Equal(11, 18);
        values[0].Y.Should().BeApproximately(14.0 / 3.0, 1e-12);
        values[1].Y.Should().BeApproximately(28.0 / 3.0, 1e-12);
    }

    [Fact]
    public void MovingAverage_PeriodOverSampleCount_HasNoCompleteWindow()
    {
        (double X, double Y)[] samples = [(1, 2), (2, 4), (3, 8), (4, 16)];

        var values = ChartRenderPlanner.BuildMovingAverageTrendlineValues(samples, authoredPeriod: 100);

        values.Should().BeEmpty();
    }

    [Fact]
    public void MovingAverage_NullPeriod_UsesDefaultPeriodTwo()
    {
        (double X, double Y)[] samples = [(1, 2), (2, 4), (3, 8), (4, 16)];

        var values = ChartRenderPlanner.BuildMovingAverageTrendlineValues(samples, authoredPeriod: null);

        values.Select(value => value.Y).Should().Equal(3, 6, 12);
    }

    [Fact]
    public void MovingAverage_SourceGuard_KeepsLinearRollingWindow()
    {
        var source = TestWorkspaceFileLocator.ReadAllText(
            "freep", "FreeP.App.Presentation", "ChartRenderPlanner.cs");
        int start = source.IndexOf(
            "internal static IReadOnlyList<(double X, double Y)> BuildMovingAverageTrendlineValues(",
            StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        int end = source.IndexOf("private static bool TryBuildTrendlineFit(", start, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        var method = source[start..end];
        source.Should().Contain("return BuildMovingAverageTrendlineValues(samples, trendline.MovingAveragePeriod);");
        method.Should().Contain("if (period > samples.Count)")
            .And.Contain("new (double X, double Y)[samples.Count - period + 1]")
            .And.Contain("rollingSum += samples[index].Y")
            .And.Contain("rollingSum -= samples[index - period].Y")
            .And.NotContain(".Skip(")
            .And.NotContain(".Take(")
            .And.NotContain(".Average(");
    }
}
