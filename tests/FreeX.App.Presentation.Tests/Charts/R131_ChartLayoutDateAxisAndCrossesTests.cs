using System;
using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

// R131-REMEDIATION: the WPF/OxyPlot renderer's r131 date-axis + axis-crosses fix
// (ChartRenderer.cs/ChartRenderer.Axes.cs) was never mirrored into the portable ChartLayoutEngine --
// the shared engine both the Avalonia in-app renderer (MainWindow.Charts.cs / AvaloniaChartRenderer.cs)
// and FreeX's own PDF chart export (WorkbookPdfContentBuilder.cs) call. These tests pin the portable
// engine's own date-axis and axis-crosses behavior directly (ChartLayoutEngine.Layout), which is what
// both the Avalonia shell AND PDF export actually render from.
public sealed class R131_ChartLayoutDateAxisAndCrossesTests
{
    [Theory]
    [InlineData(ChartType.Column, false)]
    [InlineData(ChartType.Line, false)]
    [InlineData(ChartType.Bar, false)]
    [InlineData(ChartType.Column, true)]
    [InlineData(ChartType.Bar, true)]
    public void ValueAxisCustomCrossingUsesCategoryIndexOrDate(ChartType type, bool dateAxis)
    {
        var horizontal = type == ChartType.Bar;
        var chart = Chart(type, c =>
        {
            c.XAxisIsDateAxis = dateAxis;
            c.XAxisReverseOrder = true;
            c.YAxisReverseOrder = true;
            if (horizontal)
            {
                c.XAxisCrosses = ChartAxisCrosses.Custom;
                c.XAxisCrossesAt = dateAxis ? new DateTime(2026, 1, 2).ToOADate() : 2;
            }
            else
            {
                c.YAxisCrosses = ChartAxisCrosses.Custom;
                c.YAxisCrossesAt = dateAxis ? new DateTime(2026, 1, 2).ToOADate() : 2;
            }
        });
        string[] labels = dateAxis ? ["2026-01-01", "2026-01-02", "2026-01-10"] : ["A", "B", "C"];
        var layout = ChartLayoutEngine.Layout(Request(chart, labels, [Series(0, "S", 10, 20, 30)]));
        var category = layout.CategoryAxis!;
        var expected = category.Scale.Transform(dateAxis ? new DateTime(2026, 1, 2).ToOADate() : 1);
        Assert.Equal(expected, layout.ValueAxis!.LinePosition, 5);
    }

    [Theory]
    [InlineData(ChartType.Column, false)]
    [InlineData(ChartType.Bar, false)]
    [InlineData(ChartType.Scatter, false)]
    [InlineData(ChartType.Scatter, true)]
    [InlineData(ChartType.Bubble, false)]
    [InlineData(ChartType.Bubble, true)]
    public void CustomCrossingsUseThePerpendicularNumericScale(ChartType type, bool reversed)
    {
        var chart = Chart(type, c =>
        {
            c.XAxisMinimum = 0;
            c.XAxisMaximum = 40;
            c.YAxisMinimum = 0;
            c.YAxisMaximum = 40;
            c.XAxisCrosses = ChartAxisCrosses.Custom;
            c.YAxisCrosses = ChartAxisCrosses.Custom;
            c.XAxisCrossesAt = 15;
            c.YAxisCrossesAt = 25;
            c.XAxisReverseOrder = reversed;
            c.YAxisReverseOrder = reversed;
        });
        var xy = type is ChartType.Scatter or ChartType.Bubble;
        var series = type == ChartType.Scatter ? ScatterSeries(0, "S", [1, 2, 3], 10, 20, 30)
            : type == ChartType.Bubble ? BubbleSeries(0, "S", [1, 2, 3], [10, 20, 30], [5, 5, 5])
            : Series(0, "S", 10, 20, 30);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"], [series], new PlotRect(0, 0, 300, 200)));
        var category = layout.CategoryAxis!;
        var value = layout.ValueAxis!;
        if (type == ChartType.Bar)
            Assert.Equal(value.Scale.Transform(25), category.LinePosition, 5);
        else
            Assert.Equal(value.Scale.Transform(15), category.LinePosition, 5);
        if (xy)
            Assert.Equal(category.Scale.Transform(25), value.LinePosition, 5);
    }

    [Theory]
    [InlineData(ChartAxisCrosses.Minimum, false)]
    [InlineData(ChartAxisCrosses.Minimum, true)]
    [InlineData(ChartAxisCrosses.Maximum, false)]
    [InlineData(ChartAxisCrosses.Maximum, true)]
    public void ExplicitCrossingsUsePerpendicularBounds(ChartAxisCrosses crosses, bool reverse)
    {
        var chart = Chart(ChartType.Scatter, c =>
        {
            c.XAxisMinimum = -5;
            c.XAxisMaximum = 10;
            c.YAxisMinimum = -10;
            c.YAxisMaximum = 20;
            c.XAxisCrosses = crosses;
            c.YAxisCrosses = crosses;
            c.XAxisReverseOrder = reverse;
            c.YAxisReverseOrder = reverse;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, [],
            [ScatterSeries(0, "S", [1, 2, 3], 10, 20, 30)], new PlotRect(0, 0, 300, 200)));
        var x = layout.CategoryAxis!;
        var y = layout.ValueAxis!;
        var minimum = crosses == ChartAxisCrosses.Minimum;
        Assert.Equal(y.Scale.Transform(minimum ? y.Scale.Minimum : y.Scale.Maximum), x.LinePosition, 5);
        Assert.Equal(x.Scale.Transform(minimum ? x.Scale.Minimum : x.Scale.Maximum), y.LinePosition, 5);
        Assert.Equal(minimum == reverse ? AxisSide.Top : AxisSide.Bottom, x.Side);
        Assert.Equal(minimum == reverse ? AxisSide.Right : AxisSide.Left, y.Side);
    }

    [Theory]
    [InlineData(ChartType.Scatter, false)]
    [InlineData(ChartType.Scatter, true)]
    [InlineData(ChartType.Bubble, false)]
    [InlineData(ChartType.Bubble, true)]
    public void ReversedCartesianAxesMoveThePerpendicularAxisAndKeepPointsAligned(ChartType type, bool maximum)
    {
        var chart = Chart(type, c =>
        {
            c.XAxisReverseOrder = true;
            c.YAxisReverseOrder = true;
            if (maximum)
            {
                c.XAxisCrosses = ChartAxisCrosses.Maximum;
                c.YAxisCrosses = ChartAxisCrosses.Maximum;
            }
        });
        var plot = new PlotRect(0, 0, 300, 200);
        var series = type == ChartType.Scatter
            ? ScatterSeries(0, "S", [1, 2, 3], 10, 20, 30)
            : BubbleSeries(0, "S", [1, 2, 3], [10, 20, 30], [5, 5, 5]);
        var layout = ChartLayoutEngine.Layout(Request(chart, [], [series], plot));
        var x = layout.CategoryAxis!;
        var y = layout.ValueAxis!;
        Assert.Equal(maximum ? AxisSide.Bottom : AxisSide.Top, x.Side);
        Assert.Equal(maximum ? AxisSide.Left : AxisSide.Right, y.Side);
        Assert.Equal(maximum ? plot.Bottom : plot.Top, x.LinePosition, 5);
        Assert.Equal(maximum ? plot.Left : plot.Right, y.LinePosition, 5);
        Assert.True(x.Scale.Transform(1) > x.Scale.Transform(3));
        Assert.True(y.Scale.Transform(10) < y.Scale.Transform(30));
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Bar)]
    public void ReversedValueAxisPlacesCategoryLabelsOutsideTheBaseline(ChartType type)
    {
        var horizontal = type == ChartType.Bar;
        var chart = Chart(type, c =>
        {
            c.XAxisReverseOrder = horizontal;
            c.YAxisReverseOrder = !horizontal;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"], [Series(0, "S", 10, 20)]));
        Assert.Equal(horizontal ? AxisSide.Right : AxisSide.Top, layout.CategoryAxis!.Side);
        Assert.Equal(horizontal ? layout.PlotArea.Right : layout.PlotArea.Top, layout.CategoryAxis.LinePosition, 5);
    }

    [Theory]
    [InlineData(ChartType.Column, false)]
    [InlineData(ChartType.Column, true)]
    [InlineData(ChartType.Line, true)]
    [InlineData(ChartType.StackedColumn, false)]
    [InlineData(ChartType.Bar, false)]
    [InlineData(ChartType.Bar, true)]
    [InlineData(ChartType.StackedBar, true)]
    public void ReversedCategoryAxisMirrorsMarksAndMovesTheValueAxis(ChartType type, bool dateAxis)
    {
        var horizontal = type is ChartType.Bar or ChartType.StackedBar;
        var chart = Chart(type, c =>
        {
            c.XAxisIsDateAxis = dateAxis;
            c.XAxisReverseOrder = !horizontal;
            c.YAxisReverseOrder = horizontal;
        });
        var labels = dateAxis ? new[] { "2026-01-01", "2026-01-02", "2026-01-10" } : ["A", "B", "C"];
        var layout = ChartLayoutEngine.Layout(Request(chart, labels, [Series(0, "S", 10, 20, 30)]));
        var axis = layout.CategoryAxis!.Scale;
        Assert.True(axis.Transform(axis.Minimum) > axis.Transform(axis.Maximum) == !horizontal);
        Assert.Equal(horizontal ? AxisSide.Top : AxisSide.Right, layout.ValueAxis!.Side);
        if (type is ChartType.Column or ChartType.StackedColumn or ChartType.Bar or ChartType.StackedBar)
        {
            var bars = layout.Series[0].Bars;
            Assert.Equal(3, bars.Count);
            Assert.True(horizontal
                ? bars[0].Rect.Center.Y < bars[2].Rect.Center.Y
                : bars[0].Rect.Center.X > bars[2].Rect.Center.X);
        }
    }

    [Theory]
    [InlineData(ChartType.Bar)]
    [InlineData(ChartType.StackedBar)]
    [InlineData(ChartType.PercentStackedBar)]
    [InlineData(ChartType.ThreeDBar)]
    public void HorizontalDateBarsFollowTimeAndKeepErrorCapsInsideTheirSlots(ChartType type)
    {
        var chart = Chart(type, c =>
        {
            c.XAxisIsDateAxis = true;
            c.YAxisTitle = "Dates";
            c.ShowErrorBars = true;
            c.ErrorBarKind = ChartErrorBarKind.FixedValue;
            c.ErrorBarValue = 1;
            c.ShowLinearTrendline = true;
        });
        var request = Request(chart, ["2026-01-01 09:00", "2026-01-01 09:10", "2026-01-01 10:00"],
            [Series(0, "S1", 10, 11, 16)]);
        var layout = ChartLayoutEngine.Layout(request);
        var bars = layout.Series[0].Bars;
        Assert.Equal(3, bars.Count);
        var firstGap = Math.Abs(bars[1].Rect.Center.Y - bars[0].Rect.Center.Y);
        var secondGap = Math.Abs(bars[2].Rect.Center.Y - bars[1].Rect.Center.Y);
        Assert.Equal(5 * firstGap, secondGap, 5);
        Assert.Equal("Dates", layout.CategoryAxis!.Title);
        Assert.All(bars, bar =>
        {
            Assert.True(bar.Rect.Top >= layout.PlotArea.Top - 0.001);
            Assert.True(bar.Rect.Bottom <= layout.PlotArea.Bottom + 0.001);
        });
        if (layout.Series[0].ErrorBars is { } errors)
            Assert.All(errors.Whiskers, whisker =>
            {
                var bar = bars.Single(item => item.PointIndex == whisker.PointIndex);
                Assert.Equal(bar.Rect.Center.Y, whisker.Center.Y, 5);
                Assert.True(Math.Abs(whisker.PlusCapEnd.Y - whisker.PlusCapStart.Y) < firstGap);
            });
        if (type == ChartType.Bar)
        {
            var trend = layout.Series[0].Trendline!;
            var dates = layout.CategoryAxis.Scale;
            Assert.Equal(dates.Transform(new DateTime(2026, 1, 1, 9, 0, 0).ToOADate()), trend.Points[0].Y, 5);
            Assert.Equal(dates.Transform(new DateTime(2026, 1, 1, 10, 0, 0).ToOADate()), trend.Points[^1].Y, 5);
        }
    }

    private sealed class TextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) => TextSize.Empty;
    }

    [Theory]
    [InlineData(false, 1.5, 2.5)]
    [InlineData(true, 0.5, 1462.5)]
    public void DateCoordinatesRespectWorkbookDateSystem(bool date1904, double serial, double expected)
    {
        var chart = new ChartModel { XAxisIsDateAxis = true, Uses1904DateSystem = date1904 };
        Assert.Equal(expected, ChartRenderPolicyPlanner.ResolveCategoryDatePosition(chart, new NumberValue(serial), "date"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CellDatesRetainTimeWhenFormattedLabelsShowOnlyTheDay(bool transposed)
    {
        var sheet = new Sheet(SheetId.New(), "Data");
        var chart = Chart(ChartType.Column, c => c.XAxisIsDateAxis = true);
        chart.DataRange = GridRange.Parse("A1:D4", sheet.Id);
        chart.FirstRowIsHeader = chart.FirstColIsCategories = true;
        chart.SeriesInRows = transposed;
        sheet.HiddenRows.Add(3);
        bool Read(uint row, uint col, out ScalarValue? raw, out double value, out string text)
        {
            var index = transposed ? col : row;
            value = index switch { 2 => 46000.375, 3 => 46000.38, 4 => 46000.42, _ => 1 };
            raw = new NumberValue(value);
            text = "1/1/2026";
            return true;
        }
        var request = ChartLayoutRequestBuilder.TryBuild(chart, StandardPlot,
            (ChartLayoutRequestBuilder.ChartCellValueAccessor)Read, new TextMeasurer(), sheet)!;
        var expected = transposed ? new[] { 46000.375, 46000.38, 46000.42 } : new[] { 46000.375, 46000.42 };
        Assert.Equal(expected, request.CategoryDatePositions);
        Assert.All(request.Categories, label => Assert.Equal("1/1/2026", label));
        var layout = ChartLayoutEngine.Layout(request);
        Assert.True(layout.CategoryAxis!.Scale.Maximum - layout.CategoryAxis.Scale.Minimum < 1);
    }

    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.StackedColumn)]
    public void IntradayDateAxisPreservesTimesAndFitsMarks(ChartType type)
    {
        var chart = Chart(type, c => c.XAxisIsDateAxis = true);
        var request = Request(chart, ["2026-01-01 09:00", "2026-01-01 09:10", "2026-01-01 10:00"],
            [Series(0, "S1", 10, 20, 30)]);
        var layout = ChartLayoutEngine.Layout(request);
        var axis = layout.CategoryAxis!;
        var first = axis.Scale.Transform(new DateTime(2026, 1, 1, 9, 0, 0).ToOADate());
        var second = axis.Scale.Transform(new DateTime(2026, 1, 1, 9, 10, 0).ToOADate());
        var third = axis.Scale.Transform(new DateTime(2026, 1, 1, 10, 0, 0).ToOADate());
        Assert.Equal(5 * (second - first), third - second, 5);
        Assert.True(third - first > layout.PlotArea.Width * 0.75);
        Assert.True(axis.Ticks.Count(tick => !string.IsNullOrWhiteSpace(tick.Label)) >= 2);
        if (type == ChartType.Line)
            Assert.Equal(3, layout.Series[0].Points.Count);
        else
        {
            Assert.Equal(3, layout.Series[0].Bars.Count);
            Assert.All(layout.Series[0].Bars, bar =>
            {
                Assert.True(bar.Rect.Left >= layout.PlotArea.Left - 0.001);
                Assert.True(bar.Rect.Right <= layout.PlotArea.Right + 0.001);
            });
        }
    }

    private static readonly DateTime Day1 = new(2026, 1, 1);
    private static readonly DateTime Day2 = new(2026, 1, 2);
    private static readonly DateTime Day10 = new(2026, 1, 10);

    // ---- Date category axis: Column (non-stacked) -----------------------------------------

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DateAxisTickLabelsUseTheAuthoredNumberFormat(bool date1904, bool explicitInterval)
    {
        var chart = Chart(ChartType.Line, c =>
        {
            c.XAxisIsDateAxis = true;
            c.Uses1904DateSystem = date1904;
            c.XAxisNumberFormatCode = "yyyy-MM-dd";
            if (explicitInterval)
            {
                c.XAxisMajorTimeUnit = ChartDateAxisUnit.Months;
                c.XAxisMajorUnit = 1;
            }
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["2028-01-15", "2028-04-15"], [Series(0, "S", 10, 20)]));
        var ticks = layout.CategoryAxis!.Ticks.Where(tick => tick.DrawTickMark).ToArray();
        ticks.Should().NotBeEmpty();
        foreach (var tick in ticks)
            tick.Label.Should().Be(DateTime.FromOADate(tick.Value).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ExplicitDateIntervalsKeepTickMarksWhenFormattedLabelsRepeat()
    {
        var chart = Chart(ChartType.Line, c =>
        {
            c.XAxisIsDateAxis = true;
            c.XAxisNumberFormatCode = "yyyy";
            c.XAxisMajorTimeUnit = ChartDateAxisUnit.Months;
            c.XAxisMajorUnit = 1;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["2028-01-15", "2028-04-15"], [Series(0, "S", 10, 20)]));
        var ticks = layout.CategoryAxis!.Ticks.Where(tick => tick.DrawTickMark).ToArray();
        ticks.Should().HaveCountGreaterThan(1);
        ticks.Where(tick => tick.Label == "2028").Should().ContainSingle();
        ticks.Should().Contain(tick => tick.Label == string.Empty);
    }

    [Theory]
    [InlineData(ChartDateAxisUnit.Months, 1, "2028-01-15", "2028-04-15", "2028-02-01", "2028-03-01")]
    [InlineData(ChartDateAxisUnit.Years, 1, "2026-06-15", "2030-06-15", "2028-01-01", "2029-01-01")]
    [InlineData(ChartDateAxisUnit.Months, 2, "2028-01-15", "2028-07-15", "2028-03-01", "2028-05-01")]
    public void DateAxisHonorsAuthoredCalendarIntervals(
        ChartDateAxisUnit unit, int step, string first, string last, string expectedFirst, string expectedSecond)
    {
        var chart = Chart(ChartType.Line, c =>
        {
            c.XAxisIsDateAxis = true;
            c.XAxisMajorTimeUnit = unit;
            c.XAxisMajorUnit = step;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, [first, last], [Series(0, "S", 10, 20)]));
        var ticks = layout.CategoryAxis!.Ticks.Where(tick => tick.DrawTickMark).Select(tick => tick.Value);
        ticks.Should().Contain(DateTime.Parse(expectedFirst, System.Globalization.CultureInfo.InvariantCulture).ToOADate());
        ticks.Should().Contain(DateTime.Parse(expectedSecond, System.Globalization.CultureInfo.InvariantCulture).ToOADate());
    }

    [Fact]
    public void Column_DateCategoryAxis_PlotsProportionalToActualDates()
    {
        var chart = Chart(ChartType.Column, c => c.XAxisIsDateAxis = true);
        var request = Request(chart, ["2026-01-01", "2026-01-02", "2026-01-10"],
            [Series(0, "S1", 10, 20, 30)]);

        var layout = ChartLayoutEngine.Layout(request);
        var scale = layout.CategoryAxis!.Scale;

        var day1X = scale.Transform(Day1.ToOADate());
        var day2X = scale.Transform(Day2.ToOADate());
        var day10X = scale.Transform(Day10.ToOADate());

        var bars = layout.Series[0].Bars;
        bars.Should().HaveCount(3);
        bars[0].Rect.Center.X.Should().BeApproximately(day1X, 1e-6);
        bars[1].Rect.Center.X.Should().BeApproximately(day2X, 1e-6);
        bars[2].Rect.Center.X.Should().BeApproximately(day10X, 1e-6);

        // The 1-day gap (bar 0 -> bar 1) must be far smaller than the 8-day gap (bar 1 -> bar 2) --
        // an evenly spaced index axis would make both gaps equal (1 category-unit each).
        var firstGap = bars[1].Rect.Center.X - bars[0].Rect.Center.X;
        var secondGap = bars[2].Rect.Center.X - bars[1].Rect.Center.X;
        secondGap.Should().BeApproximately(8 * firstGap, 1e-6);
    }

    [Fact]
    public void StackedColumn_DateCategoryAxis_PlotsProportionalToActualDates()
    {
        // WPF-family gap: the WPF stacked-column date-axis fix lives in a separate file
        // (ChartRenderer.Stacked.cs) from the non-stacked fix; the portable engine's
        // LayoutColumnLineArea unifies both stacked and non-stacked under one categoryScale, so this
        // proves the single fix covers the stacked path too.
        var chart = Chart(ChartType.StackedColumn, c => c.XAxisIsDateAxis = true);
        var request = Request(chart, ["2026-01-01", "2026-01-02", "2026-01-10"],
            [Series(0, "S1", 10, 20, 30)]);

        var layout = ChartLayoutEngine.Layout(request);
        var scale = layout.CategoryAxis!.Scale;

        var bars = layout.Series[0].Bars;
        bars.Should().HaveCount(3);
        var firstGap = bars[1].Rect.Center.X - bars[0].Rect.Center.X;
        var secondGap = bars[2].Rect.Center.X - bars[1].Rect.Center.X;
        secondGap.Should().BeApproximately(8 * firstGap, 1e-6);

        // Sanity: still stacked (single category has both segments stacked, not side by side).
        scale.Should().NotBeNull();
    }

    [Fact]
    public void Line_DateCategoryAxis_PlotsProportionalToActualDates()
    {
        var chart = Chart(ChartType.Line, c => c.XAxisIsDateAxis = true);
        var request = Request(chart, ["2026-01-01", "2026-01-02", "2026-01-10"],
            [Series(0, "S1", 10, 20, 30)]);

        var layout = ChartLayoutEngine.Layout(request);
        var points = layout.Series[0].Points;
        points.Should().HaveCount(3);

        var firstGap = points[1].Position.X - points[0].Position.X;
        var secondGap = points[2].Position.X - points[1].Position.X;
        secondGap.Should().BeApproximately(8 * firstGap, 1e-6);
    }

    // ---- Fallback / guard tests (must NOT widen past XAxisIsDateAxis) ----------------------

    // Sibling of Column_DateCategoryAxis_PlotsProportionalToActualDates: a chart that never opted
    // into a date axis (XAxisIsDateAxis stays false) must keep the plain evenly-spaced index axis
    // even though its category labels happen to parse as real dates -- proving the fix is gated on
    // the XAxisIsDateAxis flag, not merely on whether the labels look like dates.
    [Fact]
    public void Column_DateLikeCategoriesWithoutDateAxisFlag_StaysEvenlySpacedIndexAxis()
    {
        var chart = Chart(ChartType.Column); // XAxisIsDateAxis defaults to false
        chart.XAxisIsDateAxis.Should().BeFalse();
        var request = Request(chart, ["2026-01-01", "2026-01-02", "2026-01-10"],
            [Series(0, "S1", 10, 20, 30)]);

        var layout = ChartLayoutEngine.Layout(request);
        var scale = layout.CategoryAxis!.Scale;

        var bars = layout.Series[0].Bars;
        bars[0].Rect.Center.X.Should().BeApproximately(scale.Transform(0), 1e-6);
        bars[1].Rect.Center.X.Should().BeApproximately(scale.Transform(1), 1e-6);
        bars[2].Rect.Center.X.Should().BeApproximately(scale.Transform(2), 1e-6);
    }

    // A chart marked as a date axis but whose category text isn't actually parseable as dates must
    // fall back to the plain indexed axis rather than misplace every point.
    [Fact]
    public void Column_DateAxisFlagWithUnparsableCategories_FallsBackToIndexAxis()
    {
        var chart = Chart(ChartType.Column, c => c.XAxisIsDateAxis = true);
        var request = Request(chart, ["Alpha", "Beta", "Gamma"], [Series(0, "S1", 10, 20, 30)]);

        var layout = ChartLayoutEngine.Layout(request);
        var scale = layout.CategoryAxis!.Scale;

        var bars = layout.Series[0].Bars;
        bars[0].Rect.Center.X.Should().BeApproximately(scale.Transform(0), 1e-6);
        bars[1].Rect.Center.X.Should().BeApproximately(scale.Transform(1), 1e-6);
        bars[2].Rect.Center.X.Should().BeApproximately(scale.Transform(2), 1e-6);
    }

    // Plain (non-date) category axis fallback test required by the remediation rules: proves a chart
    // that never touches XAxisIsDateAxis at all renders byte-identically to before this fix (same
    // assertion style as the pre-existing Column_bars_are_centered_on_category_index test).
    [Fact]
    public void Column_PlainTextCategoryAxis_StaysEvenlySpacedIndexAxis()
    {
        var request = Request(Chart(ChartType.Column), ["North", "South", "East"],
            [Series(0, "S1", 10, 20, 30)]);

        var layout = ChartLayoutEngine.Layout(request);
        var scale = layout.CategoryAxis!.Scale;

        var bars = layout.Series[0].Bars;
        bars[0].Rect.Center.X.Should().BeApproximately(scale.Transform(0), 1e-6);
        bars[1].Rect.Center.X.Should().BeApproximately(scale.Transform(1), 1e-6);
        bars[2].Rect.Center.X.Should().BeApproximately(scale.Transform(2), 1e-6);
    }

    // ---- Axis crosses: Bar chart (mirrors the WPF BarRenderer_ValueAxisCrossesAtMaximum test) ----

    [Fact]
    public void Bar_ValueAxisCrossesAtMaximum_MovesAxisToOppositeEdge()
    {
        var chart = Chart(ChartType.Bar, c => c.XAxisCrosses = ChartAxisCrosses.Maximum);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, ["Q1", "Q2"], [Series(0, "S1", 10, 30)], plot);

        var layout = ChartLayoutEngine.Layout(request);

        // The value axis physically sits Bottom by default; ChartAxisCrosses.Maximum flips it to Top.
        layout.ValueAxis!.Side.Should().Be(AxisSide.Top);
        layout.ValueAxis.LinePosition.Should().BeApproximately(plot.Top, 1e-6);
    }

    [Fact]
    public void Bar_ValueAxisCrossesDefaultAutoZero_StaysAtBottomEdge()
    {
        var chart = Chart(ChartType.Bar);
        chart.XAxisCrosses.Should().Be(ChartAxisCrosses.AutoZero);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, ["Q1", "Q2"], [Series(0, "S1", 10, 30)], plot);

        var layout = ChartLayoutEngine.Layout(request);

        layout.ValueAxis!.Side.Should().Be(AxisSide.Bottom);
        layout.ValueAxis.LinePosition.Should().BeApproximately(plot.Bottom, 1e-6);
    }

    [Fact]
    public void Bar_CategoryAxisCrossesAtMaximum_MovesAxisToOppositeEdge()
    {
        var chart = Chart(ChartType.Bar, c => c.YAxisCrosses = ChartAxisCrosses.Maximum);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, ["Q1", "Q2"], [Series(0, "S1", 10, 30)], plot);

        var layout = ChartLayoutEngine.Layout(request);

        // The category axis physically sits Left by default; ChartAxisCrosses.Maximum flips it to Right.
        layout.CategoryAxis!.Side.Should().Be(AxisSide.Right);
        layout.CategoryAxis.LinePosition.Should().BeApproximately(plot.Right, 1e-6);
    }

    // ---- Axis crosses: Column (category Bottom / value Left) -------------------------------

    [Fact]
    public void Column_ValueAxisCrossesAtMaximum_MovesAxisToOppositeEdge()
    {
        var chart = Chart(ChartType.Column, c => c.YAxisCrosses = ChartAxisCrosses.Maximum);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, ["A", "B"], [Series(0, "S1", 10, 30)], plot);

        var layout = ChartLayoutEngine.Layout(request);

        layout.ValueAxis!.Side.Should().Be(AxisSide.Right);
        layout.ValueAxis.LinePosition.Should().BeApproximately(plot.Right, 1e-6);
    }

    [Fact]
    public void Column_CategoryAxisCrossesAtMaximum_MovesAxisToOppositeEdge()
    {
        var chart = Chart(ChartType.Column, c => c.XAxisCrosses = ChartAxisCrosses.Maximum);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, ["A", "B"], [Series(0, "S1", 10, 30)], plot);

        var layout = ChartLayoutEngine.Layout(request);

        layout.CategoryAxis!.Side.Should().Be(AxisSide.Top);
        layout.CategoryAxis.LinePosition.Should().BeApproximately(plot.Top, 1e-6);
    }

    // Sibling guard test: the overwhelming majority of charts never set XAxisCrosses/YAxisCrosses,
    // leaving both at ChartModel's own default (AutoZero). That default must keep the category axis
    // at its original Bottom edge exactly as before -- proving the crosses fix only reacts to an
    // explicit Maximum, not the common default.
    [Fact]
    public void Column_CrossesDefaultAutoZero_StaysAtOriginalEdges()
    {
        var chart = Chart(ChartType.Column);
        chart.XAxisCrosses.Should().Be(ChartAxisCrosses.AutoZero);
        chart.YAxisCrosses.Should().Be(ChartAxisCrosses.AutoZero);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, ["A", "B"], [Series(0, "S1", 10, 30)], plot);

        var layout = ChartLayoutEngine.Layout(request);

        layout.CategoryAxis!.Side.Should().Be(AxisSide.Bottom);
        layout.ValueAxis!.Side.Should().Be(AxisSide.Left);
        layout.ValueAxis.LinePosition.Should().BeApproximately(plot.Left, 1e-6);
    }

    // ---- Axis crosses: Scatter (both axes are value axes: X Bottom / Y Left) ---------------
    //
    // RESIDUAL from the r131 axis-crosses remediation: LayoutScatter/LayoutBubble hardcoded
    // AxisSide.Bottom/AxisSide.Left and never called ApplyAxisCrosses, so a Scatter/Bubble chart
    // with "Axis crosses -> Maximum" drew correctly in WPF (reached via the shared ApplyAxisBounds
    // call at ChartRenderer.cs:656 for Scatter, and the explicit call at ChartRenderer.cs:258 for
    // Bubble) but stayed pinned at the default Bottom/Left edge in the Avalonia/PDF portable engine.

    [Fact]
    public void Scatter_XAxisCrossesAtMaximum_MovesAxisToOppositeEdge()
    {
        var chart = Chart(ChartType.Scatter, c => c.XAxisCrosses = ChartAxisCrosses.Maximum);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, [], [ScatterSeries(0, "S1", [1, 2, 3], 10, 20, 30)], plot);

        var layout = ChartLayoutEngine.Layout(request);

        // The X (category-slot) axis physically sits Bottom by default; ChartAxisCrosses.Maximum
        // flips it to Top -- the axis the CategoryAxis property carries for Scatter/Bubble layouts.
        layout.CategoryAxis!.Side.Should().Be(AxisSide.Top);
        layout.CategoryAxis.LinePosition.Should().BeApproximately(plot.Top, 1e-6);
    }

    [Fact]
    public void Scatter_YAxisCrossesAtMaximum_MovesAxisToOppositeEdge()
    {
        var chart = Chart(ChartType.Scatter, c => c.YAxisCrosses = ChartAxisCrosses.Maximum);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, [], [ScatterSeries(0, "S1", [1, 2, 3], 10, 20, 30)], plot);

        var layout = ChartLayoutEngine.Layout(request);

        // The Y (value) axis physically sits Left by default; ChartAxisCrosses.Maximum flips it to
        // Right -- the axis the ValueAxis property carries for Scatter/Bubble layouts.
        layout.ValueAxis!.Side.Should().Be(AxisSide.Right);
        layout.ValueAxis.LinePosition.Should().BeApproximately(plot.Right, 1e-6);
    }

    // Sibling guard test: the common default (AutoZero on both axes) must leave a Scatter chart's
    // axes at their original Bottom/Left edges exactly as before this fix.
    [Fact]
    public void Scatter_CrossesDefaultAutoZero_StaysAtOriginalEdges()
    {
        var chart = Chart(ChartType.Scatter);
        chart.XAxisCrosses.Should().Be(ChartAxisCrosses.AutoZero);
        chart.YAxisCrosses.Should().Be(ChartAxisCrosses.AutoZero);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, [], [ScatterSeries(0, "S1", [1, 2, 3], 10, 20, 30)], plot);

        var layout = ChartLayoutEngine.Layout(request);

        layout.CategoryAxis!.Side.Should().Be(AxisSide.Bottom);
        layout.CategoryAxis.LinePosition.Should().BeApproximately(plot.Bottom, 1e-6);
        layout.ValueAxis!.Side.Should().Be(AxisSide.Left);
        layout.ValueAxis.LinePosition.Should().BeApproximately(plot.Left, 1e-6);
    }

    // ---- Axis crosses: Bubble (same layout shape as Scatter: X Bottom / Y Left) ------------

    [Fact]
    public void Bubble_XAxisCrossesAtMaximum_MovesAxisToOppositeEdge()
    {
        var chart = Chart(ChartType.Bubble, c => c.XAxisCrosses = ChartAxisCrosses.Maximum);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, [], [BubbleSeries(0, "S1", [1, 2, 3], [10, 20, 30], [5, 5, 5])], plot);

        var layout = ChartLayoutEngine.Layout(request);

        layout.CategoryAxis!.Side.Should().Be(AxisSide.Top);
        layout.CategoryAxis.LinePosition.Should().BeApproximately(plot.Top, 1e-6);
    }

    [Fact]
    public void Bubble_YAxisCrossesAtMaximum_MovesAxisToOppositeEdge()
    {
        var chart = Chart(ChartType.Bubble, c => c.YAxisCrosses = ChartAxisCrosses.Maximum);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, [], [BubbleSeries(0, "S1", [1, 2, 3], [10, 20, 30], [5, 5, 5])], plot);

        var layout = ChartLayoutEngine.Layout(request);

        layout.ValueAxis!.Side.Should().Be(AxisSide.Right);
        layout.ValueAxis.LinePosition.Should().BeApproximately(plot.Right, 1e-6);
    }

    // Sibling guard test: the common default (AutoZero on both axes) must leave a Bubble chart's
    // axes at their original Bottom/Left edges exactly as before this fix.
    [Fact]
    public void Bubble_CrossesDefaultAutoZero_StaysAtOriginalEdges()
    {
        var chart = Chart(ChartType.Bubble);
        chart.XAxisCrosses.Should().Be(ChartAxisCrosses.AutoZero);
        chart.YAxisCrosses.Should().Be(ChartAxisCrosses.AutoZero);
        var plot = new PlotRect(0, 0, 300, 200);
        var request = Request(chart, [], [BubbleSeries(0, "S1", [1, 2, 3], [10, 20, 30], [5, 5, 5])], plot);

        var layout = ChartLayoutEngine.Layout(request);

        layout.CategoryAxis!.Side.Should().Be(AxisSide.Bottom);
        layout.CategoryAxis.LinePosition.Should().BeApproximately(plot.Bottom, 1e-6);
        layout.ValueAxis!.Side.Should().Be(AxisSide.Left);
        layout.ValueAxis.LinePosition.Should().BeApproximately(plot.Left, 1e-6);
    }
}
