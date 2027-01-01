using FreeP.App.Compositor;
using FreeP.Core.Model;
using FreeP.Core.IO;

namespace FreeP.App.Compositor.Tests;

public sealed class ChartRenderCommandPlannerTests
{
    [Theory]
    [InlineData(ChartType.ColumnClustered, false)]
    [InlineData(ChartType.ColumnClustered, true)]
    [InlineData(ChartType.BarClustered, false)]
    [InlineData(ChartType.BarClustered, true)]
    [InlineData(ChartType.Line, false)]
    public void CategoryMajorGridlines_AlignWithCategoryCentersInBothProfiles(ChartType type, bool reversed)
    {
        var chart = new ChartShape { ChartType = type, Categories = { "A", "B", "C" } };
        chart.CategoryAxis.HasMajorGridlines = true;
        chart.CategoryAxis.ReverseOrder = reversed;
        chart.ValueAxis.HasMajorGridlines = false;
        chart.Series.Add(new ChartSeries { Values = { 1, 2, 3 } });
        foreach (var candidate in new[] { chart, RoundTripChart(chart) })
        {
            var scene = ChartRenderPlanner.BuildScenePlan(candidate, new ChartPlanRect(0, 0, 400, 300));
            var plot = scene.Frame.Plot;
            var lines = scene.GridLines.GridLines;
            Assert.Equal(3, lines.Count);
            for (int i = 0; i < 3; i++)
            {
                double fraction = (i + 0.5) / 3;
                if (type == ChartType.BarClustered)
                    Assert.Equal(plot.Bottom - fraction * plot.Height, lines[i].Start.Y, 8);
                else
                    Assert.Equal(plot.X + fraction * plot.Width, lines[i].Start.X, 8);
            }
            foreach (var profile in new[] { ChartRenderExecutionProfile.Wpf, ChartRenderExecutionProfile.Avalonia })
            {
                var commands = ChartRenderCommandPlanner.Plan(scene, profile).OfType<ChartRenderCommand.Line>().ToArray();
                foreach (var line in lines)
                    Assert.Contains(commands, c => c.Primitive.Start == line.Start && c.Primitive.End == line.End &&
                        c.Primitive.Stroke == scene.GridLines.Stroke);
            }
        }
    }

    [Theory]
    [InlineData(ChartType.Scatter, false)]
    [InlineData(ChartType.Scatter, true)]
    [InlineData(ChartType.Bubble, false)]
    [InlineData(ChartType.Bubble, true)]
    public void XyTicks_RespectIndependentMarksAndReversalInBothProfiles(ChartType type, bool reversed)
    {
        var chart = new ChartShape
        {
            ChartType = type,
            CategoryAxis = new ChartAxis { Min = 0, Max = 10, MajorUnit = 5, MinorUnit = 2,
                MajorTickMark = ChartTickMark.None, MinorTickMark = ChartTickMark.Cross, ReverseOrder = reversed },
            ValueAxis = new ChartAxis { Min = 0, Max = 10, MajorUnit = 5, MinorUnit = 1,
                MajorTickMark = ChartTickMark.Out, MinorTickMark = ChartTickMark.None }
        };
        chart.Series.Add(new ChartSeries { XValues = { 0, 10 }, Values = { 0, 10 }, BubbleSizes = { 1, 2 } });
        foreach (var candidate in new[] { chart, RoundTripChart(chart) })
        {
            var scene = ChartRenderPlanner.BuildScenePlan(candidate, new ChartPlanRect(0, 0, 400, 300));
            var plot = scene.Frame.Plot;
            var xTicks = scene.AxisTicks.CategoryTicks;
            var yTicks = scene.AxisTicks.ValueTicks;
            Assert.Equal(4, xTicks.Count);
            Assert.Equal(3, yTicks.Count);
            Assert.Equal(plot.X + (reversed ? 0.8 : 0.2) * plot.Width, xTicks[0].Start.X, 8);
            Assert.True(xTicks[0].Start.Y < plot.Bottom && xTicks[0].End.Y > plot.Bottom);
            foreach (var profile in new[] { ChartRenderExecutionProfile.Wpf, ChartRenderExecutionProfile.Avalonia })
            {
                var commands = ChartRenderCommandPlanner.Plan(scene, profile).OfType<ChartRenderCommand.Line>().ToArray();
                foreach (var tick in xTicks.Concat(yTicks))
                    Assert.Contains(commands, c => c.Primitive.Start == tick.Start && c.Primitive.End == tick.End &&
                        c.Primitive.Stroke == scene.AxisTicks.Stroke);
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void DateMinorGridlines_UseCalendarTicksInBothProfiles(bool reversed, bool major)
    {
        var chart = new ChartShape { ChartType = ChartType.Line, Categories = { "2024-02-28", "2024-03-03" } };
        var axis = chart.CategoryAxis;
        axis.IsDateAxis = true;
        axis.ReverseOrder = reversed;
        axis.HasMajorGridlines = major;
        axis.HasMinorGridlines = true;
        axis.MajorUnit = 2;
        axis.MinorUnit = 1;
        axis.BaseTimeUnit = ChartDateAxisTimeUnit.Days;
        chart.ValueAxis.HasMinorGridlines = false;
        chart.Series.Add(new ChartSeries { Values = { 1, 2 } });
        foreach (var candidate in new[] { chart, RoundTripChart(chart) })
        {
            var scene = ChartRenderPlanner.BuildScenePlan(candidate, new ChartPlanRect(0, 0, 400, 300));
            var dates = ChartDateAxisPlanner.TryPlan(candidate)!;
            var expected = dates.MinorTicks.Where(t => !major ||
                !dates.MajorTicks.Any(m => Math.Abs(m.Fraction - t.Fraction) < 1e-9)).ToArray();
            Assert.NotEmpty(expected);
            Assert.Equal(expected.Length, scene.MinorGridLines.GridLines.Count);
            for (int i = 0; i < expected.Length; i++)
                Assert.Equal(scene.Frame.Plot.X + expected[i].Fraction * scene.Frame.Plot.Width,
                    scene.MinorGridLines.GridLines[i].Start.X, 8);
            foreach (var profile in new[] { ChartRenderExecutionProfile.Wpf, ChartRenderExecutionProfile.Avalonia })
            {
                var commands = ChartRenderCommandPlanner.Plan(scene, profile);
                foreach (var line in scene.MinorGridLines.GridLines)
                    Assert.Contains(commands.OfType<ChartRenderCommand.Line>(), c =>
                        c.Primitive.Start == line.Start && c.Primitive.End == line.End &&
                        c.Primitive.Stroke == scene.MinorGridLines.Stroke);
            }
        }
    }

    [Theory]
    [InlineData(ChartType.Scatter, false, false)]
    [InlineData(ChartType.Scatter, true, false)]
    [InlineData(ChartType.Scatter, false, true)]
    [InlineData(ChartType.Scatter, true, true)]
    [InlineData(ChartType.Bubble, false, false)]
    [InlineData(ChartType.Bubble, true, false)]
    [InlineData(ChartType.Bubble, false, true)]
    [InlineData(ChartType.Bubble, true, true)]
    public void XyMinorGridlines_AreIndependentBeforeAndAfterImport(ChartType type, bool x, bool y)
    {
        var chart = new ChartShape
        {
            ChartType = type,
            CategoryAxis = new ChartAxis { Min = 0, Max = 10, MajorUnit = 5, MinorUnit = 1, HasMinorGridlines = x },
            ValueAxis = new ChartAxis { Min = 0, Max = 10, MajorUnit = 5, MinorUnit = 2, HasMinorGridlines = y }
        };
        chart.Series.Add(new ChartSeries { XValues = { 0, 10 }, Values = { 0, 10 }, BubbleSizes = { 1, 2 } });
        foreach (var candidate in new[] { chart, RoundTripChart(chart) })
        {
            var scene = ChartRenderPlanner.BuildScenePlan(candidate, new ChartPlanRect(0, 0, 400, 300));
            var lines = scene.MinorGridLines.GridLines;
            Assert.Equal(x, lines.Any(line => line.Start.X == line.End.X));
            Assert.Equal(y, lines.Any(line => line.Start.Y == line.End.Y));
            Assert.Equal(x ? 8 : 0, lines.Count(line => line.Start.X == line.End.X));
            Assert.Equal(y ? 4 : 0, lines.Count(line => line.Start.Y == line.End.Y));
            foreach (var profile in new[] { ChartRenderExecutionProfile.Wpf, ChartRenderExecutionProfile.Avalonia })
            {
                var commands = ChartRenderCommandPlanner.Plan(scene, profile);
                foreach (var line in lines)
                    Assert.Contains(commands.OfType<ChartRenderCommand.Line>(), command =>
                        command.Primitive.Start == line.Start && command.Primitive.End == line.End &&
                        command.Primitive.Stroke == scene.MinorGridLines.Stroke);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SecondaryMarkedXy_NullYUsesWriterAxisBeforeAndAfterRoundTrip(bool hasNonXySecondary)
    {
        var chart = new ChartShape
        {
            ChartType = ChartType.ColumnClustered,
            ValueAxis = new ChartAxis { Min = 0, Max = 10, MajorUnit = 5 },
            SecondaryValueAxis = new ChartAxis { Min = 100, Max = 200, MajorUnit = 50 }
        };
        var primary = new ChartSeries();
        primary.Values.Add(1);
        chart.Series.Add(primary);
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.Scatter });
        var xy = new ChartSeries { OverrideChartType = ChartType.Scatter, PlotGroupIndex = 1, OnSecondaryAxis = true };
        xy.XValues.Add(1);
        xy.Values.Add(hasNonXySecondary ? 150 : 5);
        chart.Series.Add(xy);
        if (hasNonXySecondary)
        {
            chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.Line });
            var line = new ChartSeries { OverrideChartType = ChartType.Line, PlotGroupIndex = 2, OnSecondaryAxis = true };
            line.Values.Add(150);
            chart.Series.Add(line);
        }

        foreach (var candidate in new[] { chart, RoundTripChart(chart) })
        {
            var scene = ChartRenderPlanner.BuildScenePlan(candidate, new ChartPlanRect(0, 0, 400, 300));
            var plot = scene.Frame.Plot;
            var point = scene.ComboScatterSeries.Single().Points[0]!.Value;
            point.Y.Should().BeApproximately(plot.Y + plot.Height / 2, 0.0001);
        }
    }

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Doughnut)]
    public void AxislessPrimary_DoesNotReserveXyAxisIds_AfterRoundTrip(ChartType type)
    {
        var chart = new ChartShape
        {
            ChartType = type,
            CategoryAxis = new ChartAxis { AxisId = 41, Min = 0, Max = 10, MajorUnit = 5 },
            ValueAxis = new ChartAxis { AxisId = 42, Min = 0, Max = 10, MajorUnit = 5 }
        };
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup
        {
            ChartType = ChartType.Scatter, XAxis = chart.CategoryAxis, YAxis = chart.ValueAxis
        });
        var primary = new ChartSeries();
        primary.Values.Add(1);
        chart.Series.Add(primary);
        var series = new ChartSeries { OverrideChartType = ChartType.Scatter, PlotGroupIndex = 1 };
        series.XValues.Add(2);
        series.Values.Add(7);
        chart.Series.Add(series);

        foreach (var candidate in new[] { chart, RoundTripChart(chart) })
        {
            var scene = ChartRenderPlanner.BuildScenePlan(candidate, new ChartPlanRect(0, 0, 400, 300));
            scene.ComboXyAxes.Single().Labels.Select(l => l.Text).Should().Equal("0", "5", "10", "0", "5", "10");
        }
    }

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.ColumnClustered)]
    public void NullXyXAxis_UsesNumericFallbackRatherThanCategoryScale_AfterRoundTrip(ChartType type)
    {
        var chart = new ChartShape
        {
            ChartType = type,
            CategoryAxis = new ChartAxis { Min = 100, Max = 200, ReverseOrder = true },
            ValueAxis = new ChartAxis { Min = 0, Max = 10, MajorUnit = 5 }
        };
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.Scatter });
        var primary = new ChartSeries();
        primary.Values.Add(1);
        chart.Series.Add(primary);
        var series = new ChartSeries { OverrideChartType = ChartType.Scatter, PlotGroupIndex = 1 };
        series.XValues.AddRange([2, 8]);
        series.Values.AddRange([3, 7]);
        chart.Series.Add(series);

        double[] Fractions(ChartShape candidate)
        {
            var scene = ChartRenderPlanner.BuildScenePlan(candidate, new ChartPlanRect(0, 0, 400, 300));
            var plot = scene.Frame.Plot;
            return scene.ComboScatterSeries.Single().Points.Select(p => (p!.Value.X - plot.X) / plot.Width).ToArray();
        }

        foreach (var candidate in new[] { chart, RoundTripChart(chart) })
        {
            var fractions = Fractions(candidate);
            fractions[0].Should().BeLessThan(fractions[1]);
            fractions[0].Should().BeInRange(0, 1);
            fractions[1].Should().BeInRange(0, 1);
        }
    }

    private static ChartShape RoundTripChart(ChartShape chart)
    {
        var presentation = new Presentation();
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape { Id = 1, Kind = SlideShapeKind.Chart, Chart = chart });
        presentation.Slides.Add(slide);
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        stream.Position = 0;
        return PptxPackageReader.Read(stream).Slides[0].Shapes.Single(s => s.Kind == SlideShapeKind.Chart).Chart!;
    }

    [Fact]
    public void SharedUnnumberedAxes_AccumulateAcrossGroups()
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered };
        var x = new ChartAxis();
        var y = new ChartAxis();
        for (int i = 1; i <= 2; i++)
        {
            chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.Scatter, XAxis = x, YAxis = y });
            var series = new ChartSeries { OverrideChartType = ChartType.Scatter, PlotGroupIndex = i };
            series.XValues.Add(i * 10);
            series.Values.Add(i * 20);
            chart.Series.Add(series);
        }
        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300));
        scene.ComboXyAxes.Should().HaveCount(1);
        scene.ComboXyAxes[0].Labels.Select(t => t.Text).Should().Contain("40");
    }

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Doughnut)]
    public void AxislessPrimaryValues_DoNotExpandImplicitXyValueAxis_AfterRoundTrip(ChartType type)
    {
        var chart = new ChartShape { ChartType = type };
        var primary = new ChartSeries();
        primary.Values.Add(1_000_000);
        chart.Series.Add(primary);
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.Scatter });
        var xy = new ChartSeries { OverrideChartType = ChartType.Scatter, PlotGroupIndex = 1 };
        xy.XValues.AddRange([1, 2]);
        xy.Values.AddRange([3, 8]);
        chart.Series.Add(xy);

        foreach (var candidate in new[] { chart, RoundTripChart(chart) })
        {
            var scene = ChartRenderPlanner.BuildScenePlan(candidate, new ChartPlanRect(0, 0, 400, 300));
            var points = scene.ComboScatterSeries.Single().Points;
            // The writer may materialize an independent numeric axis on reload.
            // Either way the pie's million-scale values must not flatten the XY marks.
            (points[0]!.Value.Y - points[1]!.Value.Y)
                .Should().BeGreaterThan(scene.Frame.Plot.Height * 0.3);
        }
        ChartRenderPlanner.ComputePrimaryValueAxisRange(chart).max.Should().BeInRange(8, 100);
    }

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Doughnut)]
    public void PiePointLabels_InheritFlagsLayoutAndLeaderOverrides(ChartType type)
    {
        var chart = new ChartShape { ChartType = type, DataLabels = new ChartDataLabels
            { ShowValue = true, ShowLeaderLines = true, Position = DataLabelPosition.OutsideEnd } };
        var series = new ChartSeries();
        series.Values.AddRange([1, 2]);
        chart.Series.Add(series);
        chart.PointDataLabels[0] = new ChartDataLabels
        {
            ShowCategoryName = true, ShowLeaderLines = false,
            ManualLayout = new ChartManualLayout { XMode = ChartManualLayoutMode.Edge, X = 0.1 }
        };
        chart.Categories.AddRange(["A", "B"]);
        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300));
        var label = scene.DataLabels.Single(l => l.CategoryIndex == 0);
        label.Text.Should().Contain("A").And.Contain("1");
        label.Bounds.X.Should().BeApproximately(40, 0.001);
        scene.DataLabelLeaderLines.Should().OnlyContain(line => line.StartPointIndex == 1);
        scene.DataLabelLeaderLines.Should().NotBeEmpty();
        foreach (var profile in new[] { ChartRenderExecutionProfile.Wpf, ChartRenderExecutionProfile.Avalonia })
            ChartRenderCommandPlanner.Plan(scene, profile).OfType<ChartRenderCommand.Text>()
                .Where(c => c.Plan.Role == ChartTextRole.DataLabel).Select(c => c.Plan.Label.Text)
                .Should().Contain(label.Text);
    }

    [Fact]
    public void SharedXyAxes_AreEmittedOnceAndUseCombinedRanges()
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered };
        chart.Categories.Add("A");
        var column = new ChartSeries();
        column.Values.Add(1);
        chart.Series.Add(column);
        for (int i = 1; i <= 2; i++)
        {
            var series = new ChartSeries { OverrideChartType = ChartType.Scatter, PlotGroupIndex = i };
            series.XValues.Add(i * 5);
            series.Values.Add(i * 10);
            chart.Series.Add(series);
            chart.AdditionalPlotGroups.Add(new ChartPlotGroup
            {
                ChartType = ChartType.Scatter,
                XAxis = new ChartAxis { AxisId = 101, Min = 0, MajorUnit = 5, AxisPosition = "t" },
                YAxis = new ChartAxis { AxisId = 102, Min = 0, MajorUnit = 10, AxisPosition = "r" }
            });
        }
        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300));
        scene.ComboXyAxes.Should().HaveCount(1);
        scene.ComboXyAxes[0].Labels.Select(t => t.Text).Should().Contain("20");
        scene.ComboXyAxes[0].Labels.Select(t => t.Text).Should().Contain("10");
    }

    [Theory]
    [InlineData(ChartTickLabelPosition.Low, ChartTickMark.In)]
    [InlineData(ChartTickLabelPosition.High, ChartTickMark.Out)]
    [InlineData(ChartTickLabelPosition.NextTo, ChartTickMark.Cross)]
    [InlineData(ChartTickLabelPosition.Low, ChartTickMark.None)]
    public void XyAxes_RespectPositionAndTickDirection(ChartTickLabelPosition labelPosition, ChartTickMark mark)
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered };
        var series = new ChartSeries { OverrideChartType = ChartType.Scatter, PlotGroupIndex = 1 };
        series.XValues.Add(5);
        series.Values.Add(5);
        chart.Series.Add(series);
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup
        {
            ChartType = ChartType.Scatter,
            XAxis = new ChartAxis { Min = 0, Max = 10, MajorUnit = 5, AxisPosition = "t", TickLabelPosition = labelPosition, MajorTickMark = mark },
            YAxis = new ChartAxis { Min = 0, Max = 10, MajorUnit = 5, AxisPosition = "r", TickLabelPosition = labelPosition, MajorTickMark = mark }
        });
        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300));
        var plot = scene.Frame.Plot;
        var axes = scene.ComboXyAxes.Single();
        bool high = labelPosition != ChartTickLabelPosition.Low;
        (axes.Labels[0].Bounds.Y < plot.Y).Should().Be(high);
        (axes.Labels[3].Bounds.X > plot.Right).Should().Be(high);
        if (mark == ChartTickMark.None)
        {
            axes.Ticks.Should().BeEmpty();
            return;
        }
        var xTick = axes.Ticks[0];
        var yTick = axes.Ticks[3];
        (xTick.Start.Y < plot.Y).Should().Be(mark != ChartTickMark.In);
        (xTick.End.Y > plot.Y).Should().Be(mark != ChartTickMark.Out);
        (yTick.Start.X < plot.Right).Should().Be(mark != ChartTickMark.Out);
        (yTick.End.X > plot.Right).Should().Be(mark != ChartTickMark.In);
    }

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public void PrimaryXyRangesAndBubbleSizes_IgnoreOtherPlotGroups(ChartType type)
    {
        var chart = new ChartShape { ChartType = type };
        var primary = new ChartSeries();
        primary.XValues.AddRange([1, 4]);
        primary.Values.AddRange([2, 5]);
        primary.BubbleSizes.AddRange([10, 20]);
        chart.Series.Add(primary);
        var plot = new ChartPlanRect(0, 0, 400, 300);
        var xRange = ChartRenderPlanner.ComputeScatterAxisRange(chart, useX: true);
        var yRange = ChartRenderPlanner.ComputePrimaryValueAxisRange(chart);
        var before = type == ChartType.Bubble
            ? ChartRenderPlanner.BuildBubblePrimitivePlan(chart, plot).Bubbles.Select(b => (b.Center, b.Radius)).ToArray()
            : Array.Empty<(ChartPlanPoint, double)>();
        var other = new ChartSeries { OverrideChartType = type, PlotGroupIndex = 1 };
        other.XValues.Add(1000);
        other.Values.Add(2000);
        other.BubbleSizes.Add(10000);
        chart.Series.Add(other);
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup
        {
            ChartType = type, XAxis = new ChartAxis(), YAxis = new ChartAxis()
        });
        ChartRenderPlanner.ComputeScatterAxisRange(chart, useX: true).Should().Be(xRange);
        ChartRenderPlanner.ComputePrimaryValueAxisRange(chart).Should().Be(yRange);
        if (type == ChartType.Bubble)
            ChartRenderPlanner.BuildBubblePrimitivePlan(chart, plot).Bubbles
                .Select(b => (b.Center, b.Radius)).Should().Equal(before);
    }

    [Theory]
    [InlineData(ChartType.Scatter, ChartType.Scatter)]
    [InlineData(ChartType.Scatter, ChartType.Bubble)]
    [InlineData(ChartType.Bubble, ChartType.Scatter)]
    [InlineData(ChartType.Bubble, ChartType.Bubble)]
    public void SharedPrimaryXyAxes_UseOneRangeForMarksAndTicks(ChartType primaryType, ChartType otherType)
    {
        var chart = new ChartShape
        {
            ChartType = primaryType,
            CategoryAxis = new ChartAxis { AxisId = 101 },
            ValueAxis = new ChartAxis { AxisId = 102 }
        };
        var primary = new ChartSeries();
        primary.XValues.Add(10);
        primary.Values.Add(20);
        primary.BubbleSizes.Add(1);
        chart.Series.Add(primary);
        var shared = new ChartSeries { OverrideChartType = otherType, PlotGroupIndex = 1 };
        shared.XValues.Add(80);
        shared.Values.Add(90);
        shared.BubbleSizes.Add(1);
        chart.Series.Add(shared);
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup
        {
            ChartType = otherType, XAxis = new ChartAxis { AxisId = 101 }, YAxis = new ChartAxis { AxisId = 102 }
        });
        var independent = new ChartSeries { OverrideChartType = otherType, PlotGroupIndex = 2, OnSecondaryAxis = true };
        independent.XValues.Add(1000);
        independent.Values.Add(2000);
        independent.BubbleSizes.Add(1);
        chart.Series.Add(independent);
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup
        {
            ChartType = otherType, XAxis = new ChartAxis { Min = 0, Max = 1000 },
            YAxis = new ChartAxis { Min = 0, Max = 2000 }
        });

        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300));
        var plot = scene.Frame.Plot;
        var (xmin, xmax, _) = ChartRenderPlanner.ComputeScatterAxisRange(chart, true);
        var (ymin, ymax, _) = ChartRenderPlanner.ComputePrimaryValueAxisRange(chart);
        xmax.Should().BeInRange(80, 999);
        ymax.Should().BeInRange(90, 1999);
        var first = primaryType == ChartType.Scatter
            ? scene.Scatter!.Value.Series.Single().Points[0]!.Value
            : scene.Bubble!.Value.Bubbles.Single().Center;
        var second = otherType == ChartType.Scatter
            ? scene.ComboScatterSeries.Single(s => s.SeriesIndex == 1).Points[0]!.Value
            : scene.ComboBubbles.Single(b => b.SeriesIndex == 1).Center;
        first.X.Should().BeApproximately(plot.X + (10 - xmin) / (xmax - xmin) * plot.Width, 0.0001);
        second.X.Should().BeApproximately(plot.X + (80 - xmin) / (xmax - xmin) * plot.Width, 0.0001);
        first.Y.Should().BeApproximately(plot.Bottom - (20 - ymin) / (ymax - ymin) * plot.Height, 0.0001);
        second.Y.Should().BeApproximately(plot.Bottom - (90 - ymin) / (ymax - ymin) * plot.Height, 0.0001);
        scene.ComboXyAxes.Should().HaveCount(1); // Only the independent axes need additional ticks.
    }

    [Fact]
    public void ComboXy_SharedValueAxisIncludesPrimaryNonXySeries()
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered };
        var column = new ChartSeries();
        column.Values.Add(80);
        chart.Series.Add(column);
        var xy = new ChartSeries { OverrideChartType = ChartType.Scatter, PlotGroupIndex = 1 };
        xy.XValues.Add(5);
        xy.Values.Add(20);
        chart.Series.Add(xy);
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = ChartType.Scatter });
        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300));
        var (_, max, _) = ChartRenderPlanner.ComputePrimaryValueAxisRange(chart);
        var point = scene.ComboScatterSeries.Single().Points[0]!.Value;
        point.Y.Should().BeApproximately(scene.Frame.Plot.Bottom - 20 / max * scene.Frame.Plot.Height, 0.0001);
    }

    [Fact]
    public void IndependentXyGroups_UseTheirOwnReversedScalesAndTicks()
    {
        var chart = new ChartShape
        {
            ChartType = ChartType.ColumnClustered,
            SecondaryValueAxis = new ChartAxis { Max = 9999 }
        };
        chart.Categories.Add("A");
        var column = new ChartSeries();
        column.Values.Add(3);
        chart.Series.Add(column);
        var scatter = new ChartSeries { OverrideChartType = ChartType.Scatter, PlotGroupIndex = 1, OnSecondaryAxis = true };
        scatter.XValues.Add(2);
        scatter.Values.Add(5);
        chart.Series.Add(scatter);
        var bubble = new ChartSeries { OverrideChartType = ChartType.Bubble, PlotGroupIndex = 2, OnSecondaryAxis = true };
        bubble.XValues.Add(200);
        bubble.Values.Add(500);
        bubble.BubbleSizes.Add(10);
        chart.Series.Add(bubble);
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup
        {
            ChartType = ChartType.Scatter, ScatterStyle = ScatterStyle.Marker,
            XAxis = new ChartAxis { Min = 0, Max = 10, ReverseOrder = true },
            YAxis = new ChartAxis { Min = 0, Max = 20 }
        });
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup
        {
            ChartType = ChartType.Bubble,
            XAxis = new ChartAxis { Min = 0, Max = 1000, NumberFormatCode = "General" },
            YAxis = new ChartAxis { Min = 0, Max = 2000, NumberFormatCode = "General" }
        });
        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300));
        var plot = scene.Frame.Plot;
        var point = scene.ComboScatterSeries.Single().Points[0]!.Value;
        point.X.Should().BeApproximately(plot.X + plot.Width * 0.8, 0.0001);
        scene.ComboBubbles.Single().Center.X.Should().BeApproximately(plot.X + plot.Width * 0.2, 0.0001);
        scene.ComboXyAxes.Should().HaveCount(2);
        var firstTick = scene.ComboXyAxes[0].Labels[0];
        firstTick.Text.Should().Be("0");
        (firstTick.Bounds.X + firstTick.Bounds.Width / 2).Should().BeApproximately(plot.Right, 0.0001);
        scene.ComboXyAxes[0].Labels.Select(t => t.Text).Should().Contain("20");
        scene.ComboXyAxes[1].Labels.Select(t => t.Text).Should().Contain("2000");
        (scene.SecondaryAxis.Labels?.Count ?? 0).Should().Be(0);
        foreach (var profile in new[] { ChartRenderExecutionProfile.Wpf, ChartRenderExecutionProfile.Avalonia })
            ChartRenderCommandPlanner.Plan(scene, profile).OfType<ChartRenderCommand.Text>()
                .Where(c => c.Plan.Role == ChartTextRole.SecondaryAxisLabel)
                .Select(c => c.Plan.Label.Text).Should().Contain("2000");
    }

    [Fact]
    public void BubblePointLabels_UseScopedLayoutsInBothHostProfiles()
    {
        var chart = new ChartShape { ChartType = ChartType.Bubble, DataLabels = new ChartDataLabels { ShowValue = true } };
        var series = new ChartSeries();
        series.XValues.Add(1);
        series.Values.Add(3);
        series.BubbleSizes.Add(5);
        chart.Series.Add(series);
        var second = new ChartSeries();
        second.XValues.AddRange([null, 2]);
        second.Values.AddRange([null, 4]);
        second.BubbleSizes.AddRange([null, 6]);
        chart.Series.Add(second);
        chart.PointDataLabels[0] = new ChartDataLabels
        {
            ManualLayout = new ChartManualLayout { XMode = ChartManualLayoutMode.Edge, X = 0.1 }
        };
        chart.PointDataLabels[1] = new ChartDataLabels
        {
            ManualLayout = new ChartManualLayout { XMode = ChartManualLayoutMode.Edge, X = 0.3 }
        };
        series.PointStyles[0] = new ChartPointStyle
        {
            DataLabels = new ChartDataLabels
            {
                ManualLayout = new ChartManualLayout { XMode = ChartManualLayoutMode.Edge, X = 0.7 }
            }
        };
        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300));
        var labels = scene.Bubble!.Value.DataLabels;
        labels.Select(label => label.Bounds.X).Should().Equal(280, 120);
        foreach (var profile in new[] { ChartRenderExecutionProfile.Wpf, ChartRenderExecutionProfile.Avalonia })
        {
            var texts = ChartRenderCommandPlanner.Plan(scene, profile).OfType<ChartRenderCommand.Text>()
                .Where(command => command.Plan.Role == ChartTextRole.DataLabel).Select(command => command.Plan).ToArray();
            texts.Should().HaveCount(2);
            texts.Select(text => text.Label.Bounds.X).Should().Equal(280, 120);
        }
    }

    [Fact]
    public void BubbleLabels_UseRadiusForAutomaticAndFactorPositions()
    {
        var chart = new ChartShape { ChartType = ChartType.Bubble, DataLabels = new ChartDataLabels { ShowValue = true } };
        var series = new ChartSeries();
        series.XValues.AddRange([1, 2]);
        series.Values.AddRange([3, 4]);
        series.BubbleSizes.AddRange([1, 100]);
        chart.Series.Add(series);
        var bounds = new ChartPlanRect(0, 0, 400, 300);
        var automatic = ChartRenderPlanner.BuildScenePlan(chart, bounds).Bubble!.Value;
        var bubble = automatic.Bubbles[1];
        var label = automatic.DataLabels[1];
        label.Bounds.Bottom.Should().BeApproximately(bubble.Center.Y - bubble.Radius - 3, 0.0001);
        series.PointStyles[1] = new ChartPointStyle
        {
            DataLabels = new ChartDataLabels { ManualLayout = new ChartManualLayout { Y = 0.1 } }
        };
        var positioned = ChartRenderPlanner.BuildScenePlan(chart, bounds).Bubble!.Value.DataLabels[1];
        positioned.Bounds.Y.Should().BeApproximately(label.Bounds.Y + 30, 0.0001);
    }

    [Fact]
    public void SeriesLabelCollection_DoesNotInheritGroupPointOverrides()
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered, DataLabels = new ChartDataLabels { ShowValue = true } };
        var series = new ChartSeries { DataLabels = new ChartDataLabels { ShowValue = true } };
        series.Values.AddRange([10, 20]);
        chart.Categories.AddRange(["A", "B"]);
        chart.Series.Add(series);
        chart.PointDataLabels[1] = new ChartDataLabels
        {
            ManualLayout = new ChartManualLayout { XMode = ChartManualLayoutMode.Edge, X = 0.8 }
        };
        var plot = new ChartPlanRect(0, 0, 200, 100);
        var withGroup = ChartRenderPlanner.BuildDataLabelPlans(chart, plot);
        chart.PointDataLabels.Clear();
        withGroup.Should().Equal(ChartRenderPlanner.BuildDataLabelPlans(chart, plot));
    }

    [Fact]
    public void ExplicitPointOnlySeriesLabels_DoNotInheritGroupDefaults()
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered, DataLabels = new ChartDataLabels { ShowValue = true } };
        chart.Categories.AddRange(["A", "B"]);
        var series = new ChartSeries { HasExplicitDataLabels = true };
        series.Values.AddRange([10, 20]);
        series.PointStyles[1] = new ChartPointStyle { DataLabels = new ChartDataLabels { ShowValue = true } };
        chart.Series.Add(series);
        var labels = ChartRenderPlanner.BuildDataLabelPlans(chart, new ChartPlanRect(0, 0, 200, 100));
        labels.Select(label => label.CategoryIndex).Should().Equal(1);
    }

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public void SecondaryXyLabels_UseXCoordinatesAndBubbleExtents(ChartType type)
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered };
        chart.Categories.AddRange(["A", "B"]);
        var columns = new ChartSeries();
        columns.Values.AddRange([2, 4]);
        chart.Series.Add(columns);
        var xy = new ChartSeries { OverrideChartType = type, PlotGroupIndex = 1 };
        xy.XValues.AddRange([1, 8]);
        xy.Values.AddRange([3, 5]);
        xy.BubbleSizes.AddRange([1, 100]);
        chart.Series.Add(xy);
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup { ChartType = type, DataLabels = new ChartDataLabels { ShowValue = true } });
        var plot = new ChartPlanRect(0, 0, 400, 300);
        var labels = ChartRenderPlanner.BuildDataLabelPlans(chart, plot).Where(p => p.SeriesIndex == 1).ToArray();
        labels.Should().HaveCount(2);
        labels[1].Bounds.X.Should().BeGreaterThan(labels[0].Bounds.X);
        if (type == ChartType.Bubble)
            (labels[0].Bounds.Y - labels[1].Bounds.Y).Should().NotBe(0);
    }

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public void SecondaryXyMarksAndLabels_ShareGeometryAndSecondaryMaximum(ChartType type)
    {
        var chart = new ChartShape
        {
            ChartType = ChartType.ColumnClustered,
            ShowDataLabelsOverMaximum = false,
            ValueAxis = new ChartAxis { Max = 4 },
            SecondaryValueAxis = new ChartAxis { Max = 10 }
        };
        chart.Categories.AddRange(["A", "B"]);
        var columns = new ChartSeries();
        columns.Values.AddRange([2, 4]);
        chart.Series.Add(columns);
        var xy = new ChartSeries { OverrideChartType = type, PlotGroupIndex = 1, OnSecondaryAxis = true };
        xy.XValues.AddRange([2, 8]);
        xy.Values.AddRange([9, 15]);
        xy.BubbleSizes.AddRange([25, 100]);
        chart.Series.Add(xy);
        chart.AdditionalPlotGroups.Add(new ChartPlotGroup
        {
            ChartType = type, XAxis = new ChartAxis { Min = 0, Max = 10 },
            YAxis = new ChartAxis { Min = 0, Max = 10 },
            ScatterStyle = ScatterStyle.Marker, DataLabels = new ChartDataLabels { ShowValue = true }
        });
        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 400, 300));
        var label = scene.DataLabels.Single();
        label.CategoryIndex.Should().Be(0);
        ChartPlanPoint center;
        double radius = 0;
        if (type == ChartType.Bubble)
        {
            scene.ComboBubbles.Should().HaveCount(2);
            center = scene.ComboBubbles[0].Center;
            radius = scene.ComboBubbles[0].Radius;
        }
        else
        {
            var scatter = scene.ComboScatterSeries.Single();
            scatter.Markers.Should().HaveCount(2);
            center = scatter.Points[0]!.Value;
        }
        (label.Bounds.X + label.Bounds.Width / 2).Should().BeApproximately(center.X, 0.0001);
        label.Bounds.Bottom.Should().BeApproximately(center.Y - radius - 3, 0.0001);
        foreach (var profile in new[] { ChartRenderExecutionProfile.Wpf, ChartRenderExecutionProfile.Avalonia })
        {
            var commands = ChartRenderCommandPlanner.Plan(scene, profile);
            commands.OfType<ChartRenderCommand.Text>().Count(c => c.Plan.Role == ChartTextRole.DataLabel).Should().Be(1);
            if (type == ChartType.Bubble)
                commands.OfType<ChartRenderCommand.Bubble>().Should().HaveCount(2);
            else
                commands.OfType<ChartRenderCommand.Marker>().Should().HaveCount(2);
        }
    }

    [Fact]
    public void ComboLabels_ResolveOnlyTheirOwnPlotGroup()
    {
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered, DataLabels = new ChartDataLabels { ShowValue = true } };
        chart.Categories.AddRange(["A", "B"]);
        var columns = new ChartSeries();
        columns.Values.AddRange([10, 20]);
        var line = new ChartSeries { PlotGroupIndex = 1, OverrideChartType = ChartType.Line };
        line.Values.AddRange([15, 25]);
        chart.Series.Add(columns);
        chart.Series.Add(line);
        chart.PointDataLabels[0] = new ChartDataLabels
        {
            ManualLayout = new ChartManualLayout { XMode = ChartManualLayoutMode.Edge, X = 0.1 }
        };
        var group = new ChartPlotGroup { ChartType = ChartType.Line, DataLabels = new ChartDataLabels { ShowValue = true } };
        group.PointDataLabels[0] = new ChartDataLabels
        {
            ManualLayout = new ChartManualLayout { XMode = ChartManualLayoutMode.Edge, X = 0.7 }
        };
        chart.AdditionalPlotGroups.Add(group);
        var labels = ChartRenderPlanner.BuildDataLabelPlans(chart, new ChartPlanRect(0, 0, 200, 100));
        labels.Single(p => p.SeriesIndex == 0 && p.CategoryIndex == 0).Bounds.X.Should().Be(20);
        labels.Single(p => p.SeriesIndex == 1 && p.CategoryIndex == 0).Bounds.X.Should().Be(140);
    }

    [Fact]
    public void Plan_AppliesOnlyTheMeasuredNativeProfileDifferences()
    {
        var scene = WithScene(
            BaseScene(),
            title: Text("Stock", new ChartPlanRect(10, 12, 80, 20)),
            valueLabels: [Text("10", new ChartPlanRect(2, 40, 20, 10))]);
        scene = new ChartScenePlan
        {
            Frame = scene.Frame,
            GeometryKind = ChartSceneGeometryKind.Empty,
            PlotAreaOutline = Stroke(),
            Title = scene.Title,
            UsesStockLineFallback = true,
            DrawFlatGrid = true,
            UseWpfPixelSnappedImportedGrid = true,
            GridLines = new ChartMajorGridLinePrimitivePlan(
                [new ChartGridLinePlan(new ChartPlanPoint(10, 30), new ChartPlanPoint(90, 30))],
                Stroke()),
            ValueAxisLabels = scene.ValueAxisLabels,
        };

        var wpf = ChartRenderCommandPlanner.Plan(scene, ChartRenderExecutionProfile.Wpf);
        var avalonia = ChartRenderCommandPlanner.Plan(scene, ChartRenderExecutionProfile.Avalonia);

        wpf.OfType<ChartRenderCommand.Rectangle>()
            .Should().NotContain(command => command.Role == ChartRectangleRole.PlotArea);
        avalonia.OfType<ChartRenderCommand.Rectangle>()
            .Should().ContainSingle(command => command.Role == ChartRectangleRole.PlotArea);
        wpf.OfType<ChartRenderCommand.Line>().First().PixelSnapHorizontal.Should().BeTrue();
        avalonia.OfType<ChartRenderCommand.Line>().First().PixelSnapHorizontal.Should().BeFalse();

        FindText(wpf, ChartTextRole.Title).Label.Bounds.Should().Be(new ChartPlanRect(15, 14, 80, 20));
        FindText(avalonia, ChartTextRole.Title).Label.Bounds.Should().Be(new ChartPlanRect(10, 12, 80, 20));
        FindText(wpf, ChartTextRole.ValueAxisLabel).Label.Bounds.Should().Be(new ChartPlanRect(12, 46, 20, 10));
        FindText(avalonia, ChartTextRole.ValueAxisLabel).Label.Bounds.Should().Be(new ChartPlanRect(2, 40, 20, 10));
    }

    [Fact]
    public void Plan_UsesSharedAlternateSurfaceFacetsForBothRenderers()
    {
        var defaultFacet = new ChartSurfaceFacetPrimitive(
            SeriesIndex: 0,
            CategoryIndex: 0,
            Points:
            [
                new ChartPlanPoint(10, 20),
                new ChartPlanPoint(30, 20),
                new ChartPlanPoint(30, 40),
            ],
            Fill: new ChartFillPlan(new SrgbColor(10, 20, 30), 255),
            Stroke: Stroke(),
            AverageValue: 10,
            AverageNormalizedValue: 0.25);
        var alternateFacet = defaultFacet with
        {
            Fill = new ChartFillPlan(new SrgbColor(200, 100, 50), 255),
        };
        var surface = new ChartSurfaceGeometryPlan(
            Cells: [],
            Points: [],
            Facets: [defaultFacet],
            WireframeSegments: [],
            ContourSegments: [])
        {
            RenderFacets = [defaultFacet],
            AlternateRenderFacets = [alternateFacet],
        };
        var scene = new ChartScenePlan
        {
            Frame = Frame(),
            GeometryKind = ChartSceneGeometryKind.Surface,
            Surface = surface,
        };

        foreach (var profile in new[]
        {
            ChartRenderExecutionProfile.Wpf,
            ChartRenderExecutionProfile.Avalonia,
        })
        {
            var facet = ChartRenderCommandPlanner.Plan(scene, profile)
                .OfType<ChartRenderCommand.SurfaceFacet>()
                .Single();

            facet.Primitive.Should().Be(alternateFacet,
                "both platform consumers must use the shared alternate facet projection");
        }
    }

    [Fact]
    public void Plan_ExpandsThreeDColumnBeforeBodyAndKeepsConnectorOrder()
    {
        var fill = new ChartFillPlan(new SrgbColor(100, 80, 40), 255);
        var rectangle = new ChartRectPrimitive(
            0,
            0,
            new ChartPlanRect(10, 20, 30, 40),
            fill,
            Stroke())
        {
            Depth = new ChartBarDepthPlan(100, 6, -4, false, false) { IsThreeD = true },
        };
        var seriesLine = Line(1, 2);
        var waterfallLine = Line(3, 4);
        var scene = new ChartScenePlan
        {
            Frame = Frame(),
            GeometryKind = ChartSceneGeometryKind.Column,
            Rectangles = [rectangle],
            SeriesLines = [seriesLine],
            WaterfallConnectorLines = [waterfallLine],
        };

        var commands = ChartRenderCommandPlanner.Plan(scene, ChartRenderExecutionProfile.Avalonia);

        commands.Select(command => command.GetType()).Should().Equal(
            typeof(ChartRenderCommand.Frame),
            typeof(ChartRenderCommand.Path),
            typeof(ChartRenderCommand.Path),
            typeof(ChartRenderCommand.Rectangle),
            typeof(ChartRenderCommand.Line),
            typeof(ChartRenderCommand.Line));
        var paths = commands.OfType<ChartRenderCommand.Path>().ToArray();
        paths[0].Primitive.Fill!.Value.Color.Should().Be(new SrgbColor(60, 48, 24));
        paths[1].Primitive.Fill!.Value.Color.Should().Be(new SrgbColor(75, 60, 30));
        commands.OfType<ChartRenderCommand.Line>().Select(command => command.Primitive)
            .Should().Equal(seriesLine, waterfallLine);
    }

    [Fact]
    public void Plan_EmitsPieDepthSidewallBeforeTheBody()
    {
        var primitive = new ChartPieSlicePrimitive(
            0,
            2,
            new ChartPlanPoint(50, 50),
            0,
            20,
            0,
            Math.PI,
            new ChartFillPlan(new SrgbColor(200, 100, 50), 255))
        {
            DepthFill = new ChartFillPlan(new SrgbColor(160, 80, 40), 255),
            DepthOffsetY = 8,
            DrawDepthSidewalls = true,
            VerticalScale = 0.7,
        };
        var scene = new ChartScenePlan
        {
            Frame = Frame(),
            GeometryKind = ChartSceneGeometryKind.Pie,
            PieSlices = [primitive],
        };

        var commands = ChartRenderCommandPlanner.Plan(scene, ChartRenderExecutionProfile.Wpf)
            .OfType<ChartRenderCommand.PieSlice>()
            .ToArray();

        commands.Select(command => command.Pass).Should().Equal(
            ChartPieSliceRenderPass.DepthSidewall,
            ChartPieSliceRenderPass.Body);
        commands[0].StartAngle.Should().Be(0);
        commands[0].EndAngle.Should().Be(Math.PI);
        commands[0].Fill.Should().NotBe(primitive.DepthFill!.Value);
        commands[0].DepthSidewallGeometry.Should().NotBeNull();
        commands[0].Stroke.Should().BeNull();
        commands[1].Stroke.Should().Be(new ChartStrokePlan(SrgbColor.White, 255, 0.8));
        var sidewall = commands[0].DepthSidewallGeometry!.Value;
        sidewall.TopStart.X.Should().BeApproximately(70, 0.000001);
        sidewall.TopStart.Y.Should().BeApproximately(50, 0.000001);
        sidewall.TopEnd.X.Should().BeApproximately(30, 0.000001);
        sidewall.TopEnd.Y.Should().BeApproximately(50, 0.000001);
        sidewall.BottomEnd.Should().Be(new ChartPlanPoint(sidewall.TopEnd.X, sidewall.TopEnd.Y + 8));
        sidewall.BottomStart.Should().Be(new ChartPlanPoint(sidewall.TopStart.X, sidewall.TopStart.Y + 8));
        sidewall.RadiusX.Should().Be(20);
        sidewall.RadiusY.Should().Be(14);
        commands[1].Fill.Should().Be(primitive.Fill!.Value);
    }

    [Fact]
    public void Plan_ResolvesRoundedFrameRadiusIntoThePortableCommand()
    {
        var roundedScene = new ChartScenePlan
        {
            Frame = Frame() with
            {
                Bounds = new ChartPlanRect(0, 0, 10, 6),
            },
            GeometryKind = ChartSceneGeometryKind.Empty,
            RoundedCorners = true,
        };
        var squareScene = new ChartScenePlan
        {
            Frame = Frame(),
            GeometryKind = ChartSceneGeometryKind.Empty,
            RoundedCorners = false,
        };

        ChartRenderCommandPlanner.Plan(roundedScene, ChartRenderExecutionProfile.Wpf)
            .OfType<ChartRenderCommand.Frame>().Single().CornerRadius.Should().Be(3);
        ChartRenderCommandPlanner.Plan(squareScene, ChartRenderExecutionProfile.Avalonia)
            .OfType<ChartRenderCommand.Frame>().Single().CornerRadius.Should().Be(0);
    }

    [Fact]
    public void Plan_PreservesPostGeometryTextOrderClippingAndRotation()
    {
        var tableCellBounds = new ChartPlanRect(10, 80, 60, 16);
        var verticalTitle = new ChartAxisTitlePlan(
            Text("Value", new ChartPlanRect(2, 20, 12, 80)) with
            {
                IsItalic = true,
                FontFamily = "Aptos",
                HorizontalScale = 0.8,
            },
            ChartAxisTitleOrientation.VerticalCounterclockwise,
            ChartAxisKind.Value);
        var scene = new ChartScenePlan
        {
            Frame = Frame(),
            GeometryKind = ChartSceneGeometryKind.Empty,
            DataLabels =
            [
                new ChartDataLabelPlan(0, 0, "Data", new ChartPlanRect(20, 20, 40, 12), false, 8, ChartPlanTextAlignment.Center)
                {
                    LegendKeyBounds = new ChartPlanRect(15, 22, 4, 4),
                    LegendKeyFill = Fill(),
                    WrapText = true,
                },
            ],
            DataTable = new ChartDataTablePrimitivePlan(
                new ChartPlanRect(8, 76, 80, 24),
                Fill(),
                [new ChartDataTableCellPlan(0, 0, "Cell", tableCellBounds, tableCellBounds, false, true, true, 7, SrgbColor.Black, ChartPlanTextAlignment.Left, new ChartPlanRect(12, 84, 4, 4), Fill(), "Aptos")],
                [],
                [],
                [],
                Stroke()),
            SecondaryAxis = new ChartSecondaryValueAxisPrimitivePlan(
                [Text("Secondary", new ChartPlanRect(90, 20, 20, 10))],
                [],
                Stroke(),
                verticalTitle),
            CategoryAxisLabels = [Text("Category", new ChartPlanRect(20, 102, 40, 10))],
            ValueAxisLabels = [Text("Value label", new ChartPlanRect(0, 40, 30, 10))],
            SurfaceSeriesAxisLabels = [Text("Series", new ChartPlanRect(70, 100, 30, 10))],
            AxisTitles = [verticalTitle],
            LegendItems = [new ChartLegendItemPlan(new ChartPlanRect(90, 80, 10, 10), Text("Legend", new ChartPlanRect(102, 80, 40, 10)), Fill())],
            Trendlines = [new ChartTrendlinePrimitive(0, ChartTrendlineType.Linear, [], Stroke(), false, false, [Text("y=x", new ChartPlanRect(40, 40, 20, 10))])],
        };

        var commands = ChartRenderCommandPlanner.Plan(scene, ChartRenderExecutionProfile.Avalonia);
        var text = commands.OfType<ChartRenderCommand.Text>().Select(command => command.Plan).ToArray();

        text.Select(plan => plan.Role).Should().Equal(
            ChartTextRole.DataLabel,
            ChartTextRole.DataTableCell,
            ChartTextRole.SecondaryAxisLabel,
            ChartTextRole.AxisTitle,
            ChartTextRole.CategoryAxisLabel,
            ChartTextRole.ValueAxisLabel,
            ChartTextRole.SurfaceSeriesAxisLabel,
            ChartTextRole.AxisTitle,
            ChartTextRole.LegendLabel,
            ChartTextRole.TrendlineLabel);
        text[0].MaxLineCount.Should().Be(2);
        text[1].ClipBounds.Should().Be(tableCellBounds);
        text[3].RotationDegrees.Should().Be(-90);
        text[3].Label.Bounds.Should().Be(new ChartPlanRect(-32, 54, 80, 12));
        text[3].Label.HorizontalScale.Should().Be(1);
        text[4].Label.FontFamily.Should().BeNull();
        text[8].Label.HorizontalScale.Should().Be(1);
    }

    [Fact]
    public void PlanMarker_ExpandsFilledSymbolsIntoNeutralGeometry()
    {
        var fill = new ChartFillPlan(new SrgbColor(20, 40, 60), 210);
        var stroke = new ChartStrokePlan(new SrgbColor(70, 80, 90), 180, 1.25);

        var square = (ChartMarkerRenderPrimitive.Rectangle)ChartRenderCommandPlanner
            .PlanMarker(Marker(ChartMarkerPrimitiveSymbol.Square, fill, stroke))
            .Primitives.Single();
        square.Bounds.Should().Be(new ChartPlanRect(4, 14, 12, 12));
        square.Fill.Should().Be(fill);
        square.Stroke.Should().Be(stroke);

        var diamond = (ChartMarkerRenderPrimitive.Path)ChartRenderCommandPlanner
            .PlanMarker(Marker(ChartMarkerPrimitiveSymbol.Diamond, fill, stroke))
            .Primitives.Single();
        diamond.Geometry.Points.Should().Equal(
            new ChartPlanPoint(10, 14),
            new ChartPlanPoint(16, 20),
            new ChartPlanPoint(10, 26),
            new ChartPlanPoint(4, 20));
        diamond.Geometry.IsClosed.Should().BeTrue();
        diamond.Geometry.Fill.Should().Be(fill);
        diamond.Stroke.Should().Be(stroke);

        var triangle = (ChartMarkerRenderPrimitive.Path)ChartRenderCommandPlanner
            .PlanMarker(Marker(ChartMarkerPrimitiveSymbol.Triangle, fill, stroke))
            .Primitives.Single();
        triangle.Geometry.Points.Should().Equal(
            new ChartPlanPoint(10, 14),
            new ChartPlanPoint(16, 26),
            new ChartPlanPoint(4, 26));

        foreach (var symbol in new[]
        {
            ChartMarkerPrimitiveSymbol.Circle,
            ChartMarkerPrimitiveSymbol.Dot,
            (ChartMarkerPrimitiveSymbol)999,
        })
        {
            var ellipse = (ChartMarkerRenderPrimitive.Ellipse)ChartRenderCommandPlanner
                .PlanMarker(Marker(symbol, fill, stroke))
                .Primitives.Single();
            ellipse.Center.Should().Be(new ChartPlanPoint(10, 20));
            ellipse.RadiusX.Should().Be(6);
            ellipse.RadiusY.Should().Be(6);
            ellipse.Fill.Should().Be(fill);
            ellipse.Stroke.Should().Be(stroke);
        }
    }

    [Fact]
    public void PlanMarker_ExpandsLineSymbolsAndPreservesFallbackStroke()
    {
        var fill = new ChartFillPlan(new SrgbColor(30, 60, 90), 200);
        var authoredStroke = new ChartStrokePlan(new SrgbColor(90, 60, 30), 170, 1.75);

        var dash = ChartRenderCommandPlanner
            .PlanMarker(Marker(ChartMarkerPrimitiveSymbol.Dash, fill, Stroke: null))
            .Primitives.Cast<ChartMarkerRenderPrimitive.Line>()
            .Single();
        dash.Start.Should().Be(new ChartPlanPoint(4, 20));
        dash.End.Should().Be(new ChartPlanPoint(16, 20));
        dash.Stroke.Should().Be(new ChartStrokePlan(fill.Color, fill.Alpha, 2));

        foreach (var symbol in new[] { ChartMarkerPrimitiveSymbol.Plus })
        {
            var lines = ChartRenderCommandPlanner
                .PlanMarker(Marker(symbol, fill, authoredStroke))
                .Primitives.Cast<ChartMarkerRenderPrimitive.Line>()
                .ToArray();
            lines.Should().HaveCount(2);
            lines[0].Should().Be(new ChartMarkerRenderPrimitive.Line(
                new ChartPlanPoint(4, 20),
                new ChartPlanPoint(16, 20),
                authoredStroke));
            lines[1].Should().Be(new ChartMarkerRenderPrimitive.Line(
                new ChartPlanPoint(10, 14),
                new ChartPlanPoint(10, 26),
                authoredStroke));
        }

        var xLines = ChartRenderCommandPlanner
            .PlanMarker(Marker(ChartMarkerPrimitiveSymbol.X, fill, authoredStroke))
            .Primitives.Cast<ChartMarkerRenderPrimitive.Line>()
            .ToArray();
        xLines.Should().Equal(
            new ChartMarkerRenderPrimitive.Line(
                new ChartPlanPoint(4, 14),
                new ChartPlanPoint(16, 26),
                authoredStroke),
            new ChartMarkerRenderPrimitive.Line(
                new ChartPlanPoint(16, 14),
                new ChartPlanPoint(4, 26),
                authoredStroke));

        ChartRenderCommandPlanner
            .PlanMarker(Marker(ChartMarkerPrimitiveSymbol.X, Fill: null, Stroke: null))
            .Primitives.Should().BeEmpty();
    }

    [Fact]
    public void Plan_ResolvesThreeDLinePathDepthBeforeNativeExecution()
    {
        var path = new ChartLinePathFigurePrimitive(
            new ChartPlanPoint(2, 3),
            [
                new ChartLinePathSegmentPrimitive(
                    ChartLinePathSegmentKind.CubicBezier,
                    new ChartPlanPoint(8, 9),
                    new ChartPlanPoint(4, 5),
                    new ChartPlanPoint(6, 7)),
            ],
            new ChartStrokePlan(new SrgbColor(10, 20, 30), 255, 2));
        var series = new ChartLineSeriesPrimitive(
            0,
            WithMarkers: false,
            Points: [],
            path.Stroke,
            MarkerFill: null,
            MarkerStroke: null,
            MarkerRadius: 0,
            LineSegments: [],
            LinePaths: [path],
            Markers: [],
            IsSmoothed: true)
        {
            Depth = new ChartClassicThreeDDepthPlan(5, -2, StrokeAlpha: 120, FillAlpha: 80),
        };
        var scene = new ChartScenePlan
        {
            Frame = Frame(),
            GeometryKind = ChartSceneGeometryKind.Line,
            LineSeries = [series],
        };

        var paths = ChartRenderCommandPlanner.Plan(scene, ChartRenderExecutionProfile.Wpf)
            .OfType<ChartRenderCommand.LinePath>()
            .Select(command => command.Primitive)
            .ToArray();

        paths.Should().HaveCount(2);
        paths[0].Start.Should().Be(new ChartPlanPoint(7, 1));
        paths[0].Segments[0].End.Should().Be(new ChartPlanPoint(13, 7));
        paths[0].Segments[0].Control1.Should().Be(new ChartPlanPoint(9, 3));
        paths[0].Segments[0].Control2.Should().Be(new ChartPlanPoint(11, 5));
        paths[0].Stroke.Alpha.Should().Be(120);
        paths[1].Should().Be(path);
    }

    [Fact]
    public void RendererSources_KeepTraversalAndDecisionPolicyInPresentationCore()
    {
        var planner = ReadWorkspaceFile("freep", "FreeP.App.Presentation", "Core", "ChartRenderCommandPlanner.cs");
        var dispatcher = ReadWorkspaceFile("freep", "FreeP.App.Presentation", "Core", "ChartRenderCommandDispatcher.cs");
        var wpf = ReadWorkspaceFile("freep", "FreeP.App.Rendering.Wpf", "SlideCanvas.ChartExecution.cs");
        var avalonia = ReadWorkspaceFile("freep", "FreeP.App.Rendering.Avalonia", "SlideCanvas.ChartExecution.cs");
        var wpfCanvas = ReadWorkspaceFile("freep", "FreeP.App.Rendering.Wpf", "SlideCanvas.cs");
        var avaloniaCanvas = ReadWorkspaceFile("freep", "FreeP.App.Rendering.Avalonia", "SlideCanvas.cs");

        planner.Should().Contain("switch (scene.GeometryKind)");
        planner.Should().Contain("AddDataTable(commands, scene.DataTable)");
        planner.Should().Contain("AddLegend(commands, scene.LegendItems)");
        planner.Should().Contain("AddErrorBars(commands, scene.ErrorBars)");
        foreach (var source in new[] { wpf, avalonia })
        {
            source.Should().Contain("ChartRenderCommandPlanner.Build(");
            source.Should().Contain("ChartRenderCommandDispatcher.Dispatch(plan.Commands");
            source.Should().Contain("IChartRenderCommandSink");
            source.Should().NotContain("foreach (var command in plan.Commands)");
            source.Should().NotContain("switch (command)");
            source.Should().NotContain("ChartRenderPlanner.BuildScenePlan(");
            source.Should().NotContain("switch (scene.GeometryKind)");
            source.Should().NotContain("foreach (var primitive in scene.");
            source.Should().NotContain("RenderColumnChart");
            source.Should().NotContain("RenderChartDataTable");
        }
        dispatcher.Should().Contain("foreach (var command in commands)");
        dispatcher.Should().Contain("switch (command)");
        dispatcher.Should().Contain("case ChartRenderCommand.Text value: sink.Render(value); break;");

        planner.Should().Contain("PlanMarker(marker)");
        planner.Should().Contain("ChartMarkerRenderPrimitive");
        foreach (var source in new[] { wpfCanvas, avaloniaCanvas })
        {
            source.Should().Contain("ChartMarkerRenderPrimitiveDispatcher.Dispatch(");
            source.Should().Contain("IChartMarkerRenderPrimitiveSink");
            source.Should().Contain("ChartMarkerRenderPrimitive.Ellipse");
            source.Should().NotContain("switch (marker.Symbol)");
            source.Should().NotContain("ChartMarkerPrimitiveSymbol");
            source.Should().NotContain("MarkerPolygonGeometry");
            source.Should().NotContain("private static ChartPathPrimitive OffsetPath(");
        }
        wpfCanvas.Should().Contain("ToMarkerGeometry(path.Geometry)");
        wpfCanvas.Should().Contain("private static StreamGeometry ToMarkerGeometry(");
        // The Avalonia canvas draws marker paths through the one ChartPathPrimitive converter;
        // a byte-identical ToMarkerGeometry twin must not come back.
        avaloniaCanvas.Should().Contain("ToGeometry(path.Geometry)");
        avaloniaCanvas.Should().NotContain("ToMarkerGeometry(");
        dispatcher.Should().Contain("foreach (var primitive in primitives)");
        dispatcher.Should().Contain("switch (primitive)");
        dispatcher.Should().Contain("case ChartMarkerRenderPrimitive.Ellipse value: sink.Render(value); break;");
        wpfCanvas.Should().Contain("ctx.LineTo(point, isStroked: true, isSmoothJoin: false);");
        planner.Split("private static ChartPathPrimitive OffsetPath(").Should().HaveCount(2);
    }

    private static ChartScenePlan BaseScene() => new()
    {
        Frame = Frame(),
        GeometryKind = ChartSceneGeometryKind.Empty,
    };

    private static ChartScenePlan WithScene(
        ChartScenePlan scene,
        ChartTextPlan? title = null,
        IReadOnlyList<ChartTextPlan>? valueLabels = null) => new()
    {
        Frame = scene.Frame,
        GeometryKind = scene.GeometryKind,
        Title = title,
        ValueAxisLabels = valueLabels ?? [],
    };

    private static ChartFramePlan Frame() => new(
        new ChartPlanRect(0, 0, 120, 120),
        new ChartPlanRect(10, 20, 90, 80),
        null,
        false,
        false,
        0,
        0,
        ChartRenderFamily.Cartesian);

    private static ChartTextPlan Text(string text, ChartPlanRect bounds) =>
        new(text, bounds, false, 8, ChartPlanTextAlignment.Left);

    private static ChartFillPlan Fill() => new(new SrgbColor(30, 60, 90), 255);

    private static ChartStrokePlan Stroke() => new(SrgbColor.Black, 255, 1);

    private static ChartLineSegmentPrimitive Line(double startX, double endX) =>
        new(-1, -1, -1, new ChartPlanPoint(startX, 10), new ChartPlanPoint(endX, 10), Stroke());

    private static ChartCirclePrimitive Marker(
        ChartMarkerPrimitiveSymbol symbol,
        ChartFillPlan? Fill,
        ChartStrokePlan? Stroke) =>
        new(-1, -1, new ChartPlanPoint(10, 20), 6, symbol, Fill, Stroke);

    private static ChartTextRenderPlan FindText(
        IReadOnlyList<ChartRenderCommand> commands,
        ChartTextRole role) =>
        commands.OfType<ChartRenderCommand.Text>().Single(command => command.Plan.Role == role).Plan;

    private static string ReadWorkspaceFile(params string[] relativeParts) =>
        TestWorkspaceFileLocator.ReadAllText(relativeParts);
}
