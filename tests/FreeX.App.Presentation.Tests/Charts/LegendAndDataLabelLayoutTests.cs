using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class LegendAndDataLabelLayoutTests
{
    [Fact]
    public void Hidden_legend_leaves_the_plot_rectangle_untouched()
    {
        var request = Request(Chart(ChartType.Column, c => c.ShowLegend = false),
            ["A"], [Series(0, "S1", 10)]);
        var layout = ChartLayoutEngine.Layout(request);

        layout.Legend.Position.Should().Be(ChartLegendPosition.None);
        layout.PlotArea.Should().Be(StandardPlot.ToRect());
    }

    [Fact]
    public void Right_legend_reserves_a_gutter_on_the_right()
    {
        var request = Request(Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
        }), ["A", "B"], [Series(0, "Series One", 10, 20), Series(1, "Series Two", 30, 40)]);
        var layout = ChartLayoutEngine.Layout(request);

        layout.Legend.Position.Should().Be(ChartLegendPosition.Right);
        layout.Legend.Entries.Should().HaveCount(2);
        // Plot narrows; legend sits to the right of the (narrowed) plot area.
        layout.PlotArea.Width.Should().BeLessThan(StandardPlot.Width);
        layout.Legend.Bounds.Left.Should().BeApproximately(layout.PlotArea.Right, 1e-6);
    }

    [Fact]
    public void Bottom_legend_reserves_a_gutter_at_the_bottom()
    {
        var request = Request(Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Bottom;
        }), ["A"], [Series(0, "S1", 10), Series(1, "S2", 20)]);
        var layout = ChartLayoutEngine.Layout(request);

        layout.PlotArea.Height.Should().BeLessThan(StandardPlot.Height);
        layout.Legend.Bounds.Top.Should().BeApproximately(layout.PlotArea.Bottom, 1e-6);
    }

    [Fact]
    public void Overlay_legend_does_not_shrink_the_plot()
    {
        var request = Request(Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
            c.LegendOverlay = true;
        }), ["A"], [Series(0, "S1", 10)]);
        var layout = ChartLayoutEngine.Layout(request);

        layout.PlotArea.Width.Should().Be(StandardPlot.Width);
        layout.Legend.Entries.Should().HaveCount(1);
    }

    [Fact]
    public void Legend_entry_swatch_sits_left_of_its_label()
    {
        var request = Request(Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
        }), ["A"], [Series(0, "Apples", 10)]);
        var layout = ChartLayoutEngine.Layout(request);

        var entry = layout.Legend.Entries[0];
        entry.Label.Should().Be("Apples");
        entry.SwatchRect.Right.Should().BeLessThanOrEqualTo(entry.LabelRect.Left);
    }

    [Fact]
    public void Wider_labels_produce_a_wider_vertical_legend()
    {
        ChartLayoutRequest Build(string name) => Request(Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
        }), ["A"], [Series(0, name, 10)]);

        var narrow = ChartLayoutEngine.Layout(Build("X")).Legend.Bounds.Width;
        var wide = ChartLayoutEngine.Layout(Build("A very long series name")).Legend.Bounds.Width;
        wide.Should().BeGreaterThan(narrow, "the measurer reports a wider label");
    }

    [Theory]
    [InlineData(ChartLegendPosition.Left)]
    [InlineData(ChartLegendPosition.Right)]
    [InlineData(ChartLegendPosition.TopRight)]
    public void Long_side_legend_labels_stay_inside_the_gutter_and_leave_room_for_the_plot(ChartLegendPosition position)
    {
        var chart = Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = position;
        });
        var request = Request(chart, ["A"], [Series(0, new string('W', 160), 10)]);
        var layout = ChartLayoutEngine.Layout(request);
        layout.Legend.Bounds.Width.Should().BeLessThanOrEqualTo(StandardPlot.Width / 2);
        layout.PlotArea.Width.Should().BeGreaterThanOrEqualTo(StandardPlot.Width / 2);
        var entry = layout.Legend.Entries.Should().ContainSingle().Subject;
        entry.LabelRect.Right.Should().BeLessThanOrEqualTo(layout.Legend.Bounds.Right);
        layout.Legend.Bounds.Left.Should().BeGreaterThanOrEqualTo(StandardPlot.X);
        layout.Legend.Bounds.Right.Should().BeLessThanOrEqualTo(StandardPlot.Right);
    }

    [Fact]
    public void Bottom_legend_wraps_entries_and_keeps_each_label_inside_the_chart()
    {
        const double chartWidth = 220;
        var chart = Chart(ChartType.Line, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Bottom;
        });
        var request = Request(chart,
            ["A", "B"],
            [Series(0, "North Region Net Revenue", 10, 20), Series(1, "South Region Net Revenue", 15, 25)],
            new PlotRect(0, 0, chartWidth, 140))
            .WithChartSize(chartWidth, 180);

        var layout = ChartLayoutEngine.Layout(request);

        layout.Legend.Entries.Should().HaveCount(2);
        layout.Legend.Entries.Select(entry => entry.LabelRect.Top).Distinct().Should().HaveCount(2,
            "the two long labels cannot share a horizontal row");
        layout.Legend.Entries.Should().OnlyContain(entry =>
            entry.SwatchRect.Left >= layout.Legend.Bounds.Left &&
            entry.LabelRect.Right <= layout.Legend.Bounds.Right + 0.001 &&
            entry.LabelRect.Right <= chartWidth + 0.001);
        layout.Legend.Bounds.Left.Should().BeGreaterThanOrEqualTo(0);
        layout.Legend.Bounds.Right.Should().BeLessThanOrEqualTo(chartWidth);
    }

    [Theory]
    [InlineData(ChartLegendPosition.Left)]
    [InlineData(ChartLegendPosition.Right)]
    [InlineData(ChartLegendPosition.TopRight)]
    public void Tall_side_legends_flow_into_columns_inside_the_chart(ChartLegendPosition position)
    {
        var chart = Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = position;
        });
        var series = Enumerable.Range(0, 12).Select(i => Series(i, $"Series {i}", i + 1)).ToArray();
        var request = Request(chart, ["A"], series, new PlotRect(0, 0, 400, 90)).WithChartSize(400, 110);
        var layout = ChartLayoutEngine.Layout(request);
        layout.Legend.Entries.Should().HaveCount(12);
        layout.Legend.Entries.Select(e => e.SwatchRect.Left).Distinct().Count().Should().BeGreaterThan(1);
        foreach (var entry in layout.Legend.Entries)
        {
            entry.SwatchRect.Left.Should().BeGreaterThanOrEqualTo(layout.Legend.Bounds.Left);
            entry.LabelRect.Right.Should().BeLessThanOrEqualTo(layout.Legend.Bounds.Right + 1e-6);
            entry.SwatchRect.Bottom.Should().BeLessThanOrEqualTo(layout.Legend.Bounds.Bottom + 1e-6);
            entry.LabelRect.Bottom.Should().BeLessThanOrEqualTo(layout.Legend.Bounds.Bottom + 1e-6);
        }
    }

    [Fact]
    public void TopRight_legend_is_vertical_and_anchored_to_the_plot_corner()
    {
        const double chartWidth = 220;
        var plot = new PlotRect(20, 20, 180, 120);
        var request = Request(Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.TopRight;
        }), ["A", "B"], [Series(0, "North", 10, 20), Series(1, "South", 15, 25)], plot)
            .WithChartSize(chartWidth, 180);

        var layout = ChartLayoutEngine.Layout(request);

        layout.Legend.Position.Should().Be(ChartLegendPosition.TopRight);
        layout.Legend.Entries.Should().HaveCount(2);
        layout.Legend.Entries[0].LabelRect.Top.Should().BeLessThan(layout.Legend.Entries[1].LabelRect.Top);
        layout.Legend.Bounds.Top.Should().Be(plot.Top);
        layout.Legend.Bounds.Right.Should().BeApproximately(plot.Right, 1e-6);
        layout.PlotArea.Right.Should().BeApproximately(layout.Legend.Bounds.Left, 1e-6);
        layout.Legend.Bounds.Right.Should().BeLessThanOrEqualTo(chartWidth);
    }

    [Theory]
    [InlineData(45)]
    [InlineData(-45)]
    [InlineData(90)]
    public void Rotated_outside_column_labels_clear_the_bar_end(double angle)
    {
        ChartLayout Build(double rotation)
        {
            var chart = Chart(ChartType.Column, c =>
            {
                c.ShowDataLabels = true;
                c.ShowDataLabelCategoryName = true;
                c.DataLabelPosition = ChartDataLabelPosition.OutsideEnd;
                c.DataLabelAngle = rotation;
            });
            return ChartLayoutEngine.Layout(Request(chart, ["Long category label"], [Series(0, "S", 10)]));
        }

        var normal = Build(0).DataLabels.Single();
        var rotated = Build(angle).DataLabels.Single();
        var radians = angle * Math.PI / 180;
        var projectedHeight = Math.Abs(Math.Sin(radians)) * rotated.Bounds.Width +
                              Math.Abs(Math.Cos(radians)) * rotated.Bounds.Height;
        var originalBarGap = normal.Bounds.Height / 2;
        (rotated.Anchor.Y + projectedHeight / 2).Should()
            .BeApproximately(normal.Anchor.Y + originalBarGap, 1e-6);
    }

    [Fact]
    public void Rotated_pie_outside_labels_keep_their_projected_edge_clear_of_the_leader()
    {
        var chart = Chart(ChartType.Pie, c =>
        {
            c.ShowDataLabels = true;
            c.ShowDataLabelCategoryName = true;
            c.DataLabelPosition = ChartDataLabelPosition.OutsideEnd;
            c.DataLabelAngle = 90;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["North region", "South region"],
            [Series(0, "Share", 30, 70)]));
        foreach (var label in layout.DataLabels)
        {
            var end = label.LeaderLinePoints!.Last();
            var projectedHalfWidth = label.Bounds.Height / 2;
            Math.Abs(label.Anchor.X - end.X).Should().BeApproximately(4 + projectedHalfWidth, 1e-6);
        }
    }

    [Fact]
    public void Pie_outside_labels_have_radial_and_horizontal_leader_segments()
    {
        var chart = Chart(ChartType.Pie, c =>
        {
            c.ShowDataLabels = true;
            c.ShowDataLabelCategoryName = true;
            c.DataLabelPosition = ChartDataLabelPosition.OutsideEnd;
        });
        var layout = ChartLayoutEngine.Layout(Request(
            chart,
            ["North", "East", "South", "West"],
            [Series(0, "Share", 10, 20, 30, 40)],
            new PlotRect(0, 0, 320, 240),
            widthFactor: 0.6).WithChartSize(320, 240));

        layout.DataLabels.Should().HaveCount(4);
        foreach (var label in layout.DataLabels)
        {
            var points = label.LeaderLinePoints;
            points.Should().NotBeNull().And.HaveCount(3);
            var leaderPoints = points!;
            var radialX = leaderPoints[1].X - leaderPoints[0].X;
            var radialY = leaderPoints[1].Y - leaderPoints[0].Y;
            Math.Sqrt((radialX * radialX) + (radialY * radialY)).Should().BeApproximately(6, 1e-6);
            var horizontalX = leaderPoints[2].X - leaderPoints[1].X;
            var horizontalY = leaderPoints[2].Y - leaderPoints[1].Y;
            Math.Abs(horizontalX).Should().BeApproximately(8, 1e-6);
            horizontalY.Should().BeApproximately(0, 1e-6);
            if (leaderPoints[2].X > 160)
                label.Bounds.Left.Should().BeApproximately(leaderPoints[2].X + 4, 1e-6);
            else
                label.Bounds.Right.Should().BeApproximately(leaderPoints[2].X - 4, 1e-6);
        }
    }

    [Fact]
    public void Pie_legend_lists_categories_not_series()
    {
        var request = Request(Chart(ChartType.Pie, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
        }), ["North", "South", "East"], [Series(0, "Region", 1, 2, 3)]);
        var layout = ChartLayoutEngine.Layout(request);

        layout.Legend.Entries.Select(e => e.Label).Should().Equal("North", "South", "East");
    }

    [Fact]
    public void Data_labels_off_by_default()
    {
        var request = Request(Chart(ChartType.Column), ["A", "B"], [Series(0, "S1", 10, 20)]);
        ChartLayoutEngine.Layout(request).DataLabels.Should().BeEmpty();
    }

    [Fact]
    public void Value_data_labels_are_emitted_per_point_and_anchored_at_the_value()
    {
        var request = Request(Chart(ChartType.Column, c =>
        {
            c.ShowDataLabels = true;
            c.ShowDataLabelValue = true;
        }), ["A", "B"], [Series(0, "S1", 10, 20)]);
        var layout = ChartLayoutEngine.Layout(request);

        layout.DataLabels.Should().HaveCount(2);
        layout.DataLabels[0].Text.Should().Be("10");
        // Excel parks the default (outside end) label just above the bar end; the box is centred on the anchor.
        var valueY = layout.ValueAxis!.Scale.Transform(10);
        layout.DataLabels[0].Anchor.Y.Should().BeApproximately(valueY - ((layout.DataLabels[0].Bounds.Height / 2.0) + 2.0), 1e-6);
        layout.DataLabels[0].Bounds.Center.Y.Should().BeApproximately(layout.DataLabels[0].Anchor.Y, 1e-6);
    }

    [Fact]
    public void Data_labels_outside_a_two_dimensional_value_axis_range_follow_the_chart_flag()
    {
        ChartLayout Build(bool showOutside) => ChartLayoutEngine.Layout(Request(Chart(ChartType.Column, chart =>
        {
            chart.ShowDataLabels = true;
            chart.ShowDataLabelValue = true;
            chart.ShowDataLabelsOverMaximum = showOutside;
            chart.YAxisMinimum = 0;
            chart.YAxisMaximum = 10;
        }), ["Below", "Inside", "Above"], [Series(0, "S1", -5, 5, 15)]));

        Build(showOutside: false).DataLabels.Select(label => label.Text).Should().Equal("5");
        Build(showOutside: true).DataLabels.Select(label => label.Text).Should().Equal("-5", "5", "15");
    }

    [Fact]
    public void Horizontal_bar_data_labels_use_the_horizontal_value_axis_bounds()
    {
        var request = Request(Chart(ChartType.Bar, chart =>
        {
            chart.ShowDataLabels = true;
            chart.ShowDataLabelValue = true;
            chart.XAxisMinimum = 0;
            chart.XAxisMaximum = 10;
        }), ["Below", "Inside", "Above"], [Series(0, "S1", -5, 5, 15)]);

        ChartLayoutEngine.Layout(request).DataLabels.Select(label => label.Text).Should().Equal("5");
    }

    [Fact]
    public void Stacked_data_labels_use_their_plotted_segment_position_for_axis_bounds()
    {
        var request = Request(Chart(ChartType.StackedColumn, chart =>
        {
            chart.ShowDataLabels = true;
            chart.ShowDataLabelValue = true;
            chart.YAxisMinimum = 0;
            chart.YAxisMaximum = 10;
        }), ["A"], [Series(0, "First", 8), Series(1, "Second", 8)]);

        ChartLayoutEngine.Layout(request).DataLabels.Select(label => label.SeriesIndex).Should().Equal(0);
    }

    [Fact]
    public void Combo_data_labels_use_their_assigned_value_axis_bounds()
    {
        var request = Request(Chart(ChartType.Line, chart =>
        {
            chart.ShowDataLabels = true;
            chart.ShowDataLabelValue = true;
            chart.YAxisMinimum = 0;
            chart.YAxisMaximum = 10;
            chart.SecondaryAxisMinimum = 0;
            chart.SecondaryAxisMaximum = 20;
            chart.SecondaryAxisSeriesIndexes = [1];
            chart.ShowSecondaryAxis = true;
        }), ["Primary", "Secondary"], [Series(0, "Primary", 15, 5), Series(1, "Secondary", 15, 15)]);

        ChartLayoutEngine.Layout(request).DataLabels.Select(label => (label.SeriesIndex, label.Text))
            .Should().Equal((0, "5"), (1, "15"), (1, "15"));
    }

    [Fact]
    public void Three_dimensional_chart_data_labels_ignore_the_two_dimensional_flag()
    {
        var request = Request(Chart(ChartType.ThreeDColumn, chart =>
        {
            chart.ShowDataLabels = true;
            chart.ShowDataLabelValue = true;
            chart.YAxisMinimum = 0;
            chart.YAxisMaximum = 10;
        }), ["Below", "Inside", "Above"], [Series(0, "S1", -5, 5, 15)]);

        ChartLayoutEngine.Layout(request).DataLabels.Select(label => label.Text).Should().Equal("-5", "5", "15");
    }

    [Fact]
    public void Category_name_data_labels_use_the_category_text()
    {
        var request = Request(Chart(ChartType.Column, c =>
        {
            c.ShowDataLabels = true;
            c.ShowDataLabelValue = false;
            c.ShowDataLabelCategoryName = true;
        }), ["Alpha", "Beta"], [Series(0, "S1", 10, 20)]);
        var layout = ChartLayoutEngine.Layout(request);

        layout.DataLabels.Select(d => d.Text).Should().Equal("Alpha", "Beta");
    }

    [Fact]
    public void Pie_percentage_data_labels_format_as_percent()
    {
        var request = Request(Chart(ChartType.Pie, c =>
        {
            c.ShowDataLabels = true;
            c.ShowDataLabelValue = false;
            c.ShowDataLabelPercentage = true;
        }), ["A", "B"], [Series(0, "S1", 25, 75)]);
        var layout = ChartLayoutEngine.Layout(request);

        layout.DataLabels.Select(d => d.Text).Should().Equal("25%", "75%");
    }
}
