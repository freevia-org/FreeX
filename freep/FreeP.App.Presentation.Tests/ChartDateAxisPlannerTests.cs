namespace FreeP.App.Compositor.Tests;

public sealed class ChartDateAxisPlannerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ColumnLineCombo_SharesDatePositionsAndFallsBackForIndependentAxes(bool reversed)
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered, Categories = { "2024-02-28", "2024-02-29", "2024-03-03" } };
        chart.CategoryAxis.IsDateAxis = true;
        chart.CategoryAxis.ReverseOrder = reversed;
        chart.CategoryAxis.MajorUnit = 1;
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.LineMarkers, DataLabels = new ChartDataLabels { ShowValue = true } });
        chart.Series.Add(new ChartSeries { Values = { 2, 4, 3 } });
        chart.Series.Add(new ChartSeries { OverrideChartType = ChartType.LineMarkers, PlotGroupIndex = 1, Values = { 1, 2, 3 } });
        chart.DataLabels = new ChartDataLabels { ShowValue = true };
        var axis = ChartDateAxisPlanner.TryPlan(chart)!;
        axis.MajorTicks.Select(t => t.Date).Should().Contain(new DateTime(2024, 2, 29));
        var plot = new ChartPlanRect(0, 0, 400, 300);
        var columns = ChartRenderPlanner.BuildColumnPrimitives(chart, plot).OrderBy(p => p.CategoryIndex)
            .Select(p => p.Bounds.X + p.Bounds.Width / 2).ToArray();
        var line = ChartRenderPlanner.BuildComboOverrideLineSeriesPrimitives(chart, plot).Single()
            .Points.Select(p => p!.Value.X).ToArray();
        line.Should().HaveCount(3);
        for (int i = 0; i < line.Length; i++)
        {
            line[i].Should().BeApproximately(plot.X + axis.CategoryFractions[i] * plot.Width, 1e-8);
            columns[i].Should().BeApproximately(line[i], 1);
        }
        ((line[1] - line[0]) / (line[2] - line[0])).Should().BeApproximately(0.25, 1e-8);
        (line[2] < line[0]).Should().Be(reversed);
        var labels = ChartRenderPlanner.BuildDataLabelPlans(chart, plot).Where(p => p.SeriesIndex == 1)
            .OrderBy(p => p.CategoryIndex).ToArray();
        labels.Should().HaveCount(3);
        for (int i = 0; i < labels.Length; i++)
            (labels[i].Bounds.X + labels[i].Bounds.Width / 2).Should().BeApproximately(line[i], 1e-8);
        chart.AdditionalPlotGroups[0].XAxis = new ChartAxis { IsDateAxis = true };
        ChartDateAxisPlanner.TryPlan(chart).Should().BeNull();
        chart.AdditionalPlotGroups[0].XAxis = null;
        chart.Categories[1] = "invalid";
        ChartDateAxisPlanner.TryPlan(chart).Should().BeNull();
    }

    [Theory]
    [InlineData(ChartType.Area, false)]
    [InlineData(ChartType.Area, true)]
    [InlineData(ChartType.AreaStacked, false)]
    [InlineData(ChartType.AreaStacked, true)]
    public void AreaGeometry_UsesCalendarPositionsForEverySeries(ChartType type, bool reversed)
    {
        var chart = new ChartShape { ChartType = type, Categories = { "2024-02-28", "2024-02-29", "2024-03-03" } };
        chart.CategoryAxis.IsDateAxis = true;
        chart.CategoryAxis.ReverseOrder = reversed;
        chart.CategoryAxis.MajorUnit = 1;
        chart.Series.Add(new ChartSeries { Values = { 2, 3, 4 } });
        chart.Series.Add(new ChartSeries { Values = { 1, 2, 3 } });
        var plot = new ChartPlanRect(0, 0, 400, 300);
        var areas = ChartRenderPlanner.BuildAreaSeriesPrimitives(chart, plot);
        areas.Should().HaveCount(2);
        foreach (var area in areas)
        {
            double start = area.Points[0].X;
            double end = area.Points[2].X;
            ((area.Points[1].X - start) / (end - start)).Should().BeApproximately(0.25, 1e-8);
            (end < start).Should().Be(reversed);
        }

        chart.Categories[1] = "invalid";
        ChartDateAxisPlanner.TryPlan(chart).Should().BeNull();
        var fallback = ChartRenderPlanner.BuildAreaSeriesPrimitives(chart, plot).First().Points;
        ((fallback[1].X - fallback[0].X) / (fallback[2].X - fallback[0].X))
            .Should().BeApproximately(0.5, 1e-8);
    }

    [Theory]
    [InlineData(ChartType.LineMarkers, false)]
    [InlineData(ChartType.LineMarkers, true)]
    [InlineData(ChartType.ColumnClustered, false)]
    [InlineData(ChartType.ColumnClustered, true)]
    public void Scene_ProjectsIrregularDatesAndReverses(ChartType type, bool reversed)
    {
        var chart = new ChartShape { ChartType = type, Categories = { "2024-02-28", "2024-02-29", "2024-03-03" } };
        chart.CategoryAxis.IsDateAxis = true;
        chart.CategoryAxis.BaseTimeUnit = ChartDateAxisTimeUnit.Days;
        chart.CategoryAxis.MajorTimeUnit = ChartDateAxisTimeUnit.Days;
        chart.CategoryAxis.MajorUnit = 1;
        chart.CategoryAxis.ReverseOrder = reversed;
        chart.Series.Add(new ChartSeries { Values = { 1, 2, 3 } });
        var axis = ChartDateAxisPlanner.TryPlan(chart)!;
        double start = axis.CategoryFractions[0];
        double end = axis.CategoryFractions[2];
        ((axis.CategoryFractions[1] - start) / (end - start)).Should().BeApproximately(0.25, 1e-8);
        (end < start).Should().Be(reversed);
        axis.MajorTicks.Select(t => t.Date).Should().Contain(new DateTime(2024, 2, 29));
        var plot = new ChartPlanRect(0, 0, 400, 300);
        var xs = type == ChartType.LineMarkers
            ? ChartRenderPlanner.BuildLineSeriesPrimitives(chart, plot, true).Single().Points.Select(p => p!.Value.X).ToArray()
            : ChartRenderPlanner.BuildColumnPrimitives(chart, plot).OrderBy(p => p.CategoryIndex)
                .Select(p => p.Bounds.X + p.Bounds.Width / 2).ToArray();
        ((xs[1] - xs[0]) / (xs[2] - xs[0])).Should().BeApproximately(0.25, 1e-8);
    }

    [Fact]
    public void CalendarMonths_AdvanceFromOriginalAnchorAcrossLeapFebruary()
    {
        var chart = new ChartShape { ChartType = ChartType.Line, Categories = { "2024-01-31", "2024-03-31" } };
        chart.CategoryAxis.IsDateAxis = true;
        chart.CategoryAxis.BaseTimeUnit = ChartDateAxisTimeUnit.Months;
        chart.CategoryAxis.MajorTimeUnit = ChartDateAxisTimeUnit.Months;
        chart.CategoryAxis.MajorUnit = 1;
        var axis = ChartDateAxisPlanner.TryPlan(chart)!;
        axis.MajorTicks.Select(t => t.Date).Should()
            .Equal(new DateTime(2024, 1, 31), new DateTime(2024, 2, 29), new DateTime(2024, 3, 31));
    }

    [Fact]
    public void CalendarYearsAndMinorMonths_RespectBoundsAndLeapDay()
    {
        var chart = new ChartShape { ChartType = ChartType.Line, Categories = { "2020-02-29", "2024-02-29" } };
        var axis = chart.CategoryAxis;
        axis.IsDateAxis = true;
        axis.BaseTimeUnit = ChartDateAxisTimeUnit.Years;
        axis.MajorTimeUnit = ChartDateAxisTimeUnit.Years;
        axis.MajorUnit = 1;
        axis.MinorTimeUnit = ChartDateAxisTimeUnit.Months;
        axis.MinorUnit = 6;
        var plan = ChartDateAxisPlanner.TryPlan(chart)!;
        plan.MajorTicks.Select(t => t.Date).Should().Equal(
            new DateTime(2020, 2, 29), new DateTime(2021, 2, 28), new DateTime(2022, 2, 28),
            new DateTime(2023, 2, 28), new DateTime(2024, 2, 29));
        plan.MinorTicks.Select(t => t.Date).Should().Contain(new DateTime(2020, 8, 29));
        plan.MinorTicks.Should().OnlyContain(t => t.Fraction >= 0 && t.Fraction <= 1);
    }

    [Fact]
    public void SerialDates_Respect1904AndRejectFictitious1900LeapDay()
    {
        var chart = new ChartShape { ChartType = ChartType.Line, ChartDate1904 = true, Categories = { "0", "1", "3" } };
        chart.CategoryAxis.IsDateAxis = true;
        chart.CategoryAxis.MajorUnit = 1;
        var axis = ChartDateAxisPlanner.TryPlan(chart)!;
        axis.MajorTicks[0].Date.Should().Be(new DateTime(1904, 1, 1));
        axis.CategoryFractions[1].Should().BeApproximately(1.0 / 3, 1e-8);
        chart.ChartDate1904 = false;
        chart.Categories[1] = "60";
        ChartDateAxisPlanner.TryPlan(chart).Should().BeNull();
    }

    [Fact]
    public void TinyIntervals_AreBoundedAndInvalidCategoriesFallBack()
    {
        var chart = new ChartShape { ChartType = ChartType.Line, Categories = { "2020-01-01", "2025-01-01" } };
        chart.CategoryAxis.IsDateAxis = true;
        chart.CategoryAxis.MajorUnit = 0.00001;
        ChartDateAxisPlanner.TryPlan(chart)!.MajorTicks.Count.Should().BeLessThanOrEqualTo(256);
        chart.Categories[1] = "not a date";
        ChartDateAxisPlanner.TryPlan(chart).Should().BeNull();
    }
}
