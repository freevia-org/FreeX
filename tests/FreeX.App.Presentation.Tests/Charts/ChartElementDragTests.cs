using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartElementDragTests
{
    private const double W = 400;
    private const double H = 300;
    private static readonly PlotRect Inset = new(50, 40, 300, 200);

    private static (ChartModel Chart, ChartLayout Layout, ChartElementMap Map) Build(
        ChartType type = ChartType.Column,
        Action<ChartModel>? configure = null)
    {
        var chart = Chart(type, c =>
        {
            c.Title = "Sales";
            c.XAxisTitle = "Quarter";
            c.YAxisTitle = "Revenue";
            configure?.Invoke(c);
        });
        var request = Request(chart, ["Q1", "Q2", "Q3"], [Series(0, "North", 10, 20, 30), Series(1, "South", 5, 15, 25)], Inset)
            .WithChartSize(W, H);
        var layout = ChartLayoutEngine.Layout(request);
        var map = ChartElementMapPlanner.Plan(chart, layout, W, H, request.TextMeasurer);
        return (chart, layout, map);
    }

    private static LayoutPoint Center(LayoutRect r) => r.Center;

    [Fact]
    public void Draggable_elements_match_excel()
    {
        foreach (var kind in new[]
                 {
                     ChartElementKind.ChartTitle, ChartElementKind.Legend, ChartElementKind.PlotArea,
                     ChartElementKind.CategoryAxisTitle, ChartElementKind.ValueAxisTitle, ChartElementKind.DataLabels,
                     ChartElementKind.SecondaryAxisTitle,
                 })
        {
            ChartElementDragPlanner.IsDraggable(new ChartElementRef(kind)).Should().BeTrue(kind.ToString());
        }

        ChartElementDragPlanner.IsDraggable(ChartElementRef.ForSeries(0)).Should().BeFalse();
        ChartElementDragPlanner.IsDraggable(new ChartElementRef(ChartElementKind.CategoryAxis)).Should().BeFalse();
        ChartElementDragPlanner.IsDraggable(ChartElementRef.ChartArea).Should().BeFalse();
    }

    [Fact]
    public void Dragging_the_title_stores_an_edge_layout_of_the_new_top_left()
    {
        var (chart, _, map) = Build();
        var element = new ChartElementRef(ChartElementKind.ChartTitle);
        var start = map.GetHighlightBounds(element)[0];

        var session = ChartElementDragPlanner.Begin(chart, map, element, Center(start))!;
        session.Update(new LayoutPoint(Center(start).X + 40, Center(start).Y + 30));
        var options = session.Complete()!;

        options.TitleLayout.Should().NotBeNull();
        options.TitleLayout!.XMode.Should().Be("edge");
        options.TitleLayout.X.Should().BeApproximately((start.Left + 40) / W, 1e-5);
        options.TitleLayout.Y.Should().BeApproximately((start.Top + 30) / H, 1e-5);
        options.TitleLayout.Width.Should().BeNull();
    }

    [Fact]
    public void A_click_without_movement_plans_nothing()
    {
        var (chart, _, map) = Build();
        var element = new ChartElementRef(ChartElementKind.ChartTitle);
        var c = Center(map.GetHighlightBounds(element)[0]);

        var session = ChartElementDragPlanner.Begin(chart, map, element, c)!;
        session.Update(new LayoutPoint(c.X + 1, c.Y));

        session.HasMoved.Should().BeFalse();
        session.Complete().Should().BeNull();
    }

    [Fact]
    public void Drag_is_clamped_inside_the_chart()
    {
        var (chart, _, map) = Build();
        var element = new ChartElementRef(ChartElementKind.ChartTitle);
        var c = Center(map.GetHighlightBounds(element)[0]);

        var session = ChartElementDragPlanner.Begin(chart, map, element, c)!;
        session.Update(new LayoutPoint(c.X + 5000, c.Y + 5000));

        session.CurrentBounds.Right.Should().BeLessThanOrEqualTo(W + 1e-6);
        session.CurrentBounds.Bottom.Should().BeLessThanOrEqualTo(H + 1e-6);
    }

    [Fact]
    public void Axis_titles_map_to_x_and_y_layouts_by_orientation()
    {
        var (chart, _, map) = Build();
        var category = new ChartElementRef(ChartElementKind.CategoryAxisTitle);
        var value = new ChartElementRef(ChartElementKind.ValueAxisTitle);

        var s1 = ChartElementDragPlanner.Begin(chart, map, category, Center(map.GetHighlightBounds(category)[0]))!;
        s1.Update(new LayoutPoint(Center(s1.StartBounds).X + 20, Center(s1.StartBounds).Y - 10));
        s1.Complete()!.XAxisTitleLayout.Should().NotBeNull();

        var s2 = ChartElementDragPlanner.Begin(chart, map, value, Center(map.GetHighlightBounds(value)[0]))!;
        s2.Update(new LayoutPoint(Center(s2.StartBounds).X + 20, Center(s2.StartBounds).Y + 10));
        s2.Complete()!.YAxisTitleLayout.Should().NotBeNull();
    }

    [Fact]
    public void Secondary_axis_title_drag_and_reset_use_its_own_layout()
    {
        var (chart, _, map) = Build(configure: c =>
        {
            c.ShowSecondaryAxis = true;
            c.SecondaryAxisSeriesIndexes = [1];
            c.SecondaryAxisTitle = "Growth";
            c.SecondaryAxisTitleRotation = 1800000;
        });
        var element = new ChartElementRef(ChartElementKind.SecondaryAxisTitle);
        var start = map.GetHighlightBounds(element)[0];
        var drag = ChartElementDragPlanner.Begin(chart, map, element, Center(start))!;
        drag.Update(new LayoutPoint(Center(start).X - 20, Center(start).Y + 15));
        var options = drag.Complete()!;
        options.SecondaryAxisTitleLayout.Should().NotBeNull();
        options.SecondaryAxisTitleLayout!.XMode.Should().Be("edge");
        options.YAxisTitleLayout.Should().BeNull();
        var reset = ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowResetPosition, "");
        reset!.ClearManualLayouts.Should().Be(ChartManualLayoutTargets.SecondaryAxisTitle);
    }

    [Fact]
    public void Bar_chart_category_title_is_the_vertical_y_title()
    {
        var (chart, _, map) = Build(ChartType.Bar);
        var category = new ChartElementRef(ChartElementKind.CategoryAxisTitle);

        var s = ChartElementDragPlanner.Begin(chart, map, category, Center(map.GetHighlightBounds(category)[0]))!;
        s.Update(new LayoutPoint(Center(s.StartBounds).X + 15, Center(s.StartBounds).Y + 15));

        s.Complete()!.YAxisTitleLayout.Should().NotBeNull();
    }

    [Fact]
    public void Dragging_the_legend_stores_position_and_size()
    {
        var (chart, _, map) = Build(configure: c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
        });
        var element = new ChartElementRef(ChartElementKind.Legend);
        var start = map.GetHighlightBounds(element)[0];

        var s = ChartElementDragPlanner.Begin(chart, map, element, Center(start))!;
        s.Update(new LayoutPoint(Center(start).X - 60, Center(start).Y + 20));
        var layout = s.Complete()!.LegendLayout!;

        layout.X.Should().BeApproximately((start.Left - 60) / W, 1e-5);
        layout.Width.Should().BeApproximately(start.Width / W, 1e-5);
    }

    [Fact]
    public void Legend_resize_stores_and_reflows_the_rectangle()
    {
        var chart = Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
        });
        var request = Request(chart, ["Q1", "Q2"],
            [Series(0, "North", 10, 20), Series(1, "South", 5, 15), Series(2, "West", 7, 12)], Inset).WithChartSize(W, H);
        var layout = ChartLayoutEngine.Layout(request);
        var map = ChartElementMapPlanner.Plan(chart, layout, W, H, request.TextMeasurer);
        var legend = new ChartElementRef(ChartElementKind.Legend);
        var start = map.GetHighlightBounds(legend)[0];
        ChartElementDragPlanner.HitTestHandle(map, legend, new LayoutPoint(start.Right, start.Bottom),
            allowLegendResize: true).Should().Be(ChartResizeHandle.BottomRight);
        var session = ChartElementDragPlanner.Begin(chart, map, legend, new LayoutPoint(start.Right, start.Bottom),
            ChartResizeHandle.BottomRight, allowLegendResize: true)!;
        session.Update(new LayoutPoint(start.Right + 30, start.Bottom + 30));
        chart.LegendLayout = session.Complete()!.LegendLayout;
        var resized = ChartLayoutEngine.Layout(request).Legend;
        resized.Bounds.Width.Should().BeApproximately(session.CurrentBounds.Width, .001);
        resized.Bounds.Height.Should().BeApproximately(session.CurrentBounds.Height, .001);
        resized.Entries.Should().NotBeEmpty();
        resized.Entries.Should().OnlyContain(e =>
            e.SwatchRect.Left >= resized.Bounds.Left && e.SwatchRect.Right <= resized.Bounds.Right &&
            e.SwatchRect.Bottom <= resized.Bounds.Bottom && e.LabelRect.Right <= resized.Bounds.Right);
    }

    [Fact]
    public void Small_manual_legend_remains_selectable_when_entries_do_not_fit()
    {
        var chart = Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
            c.LegendLayout = ChartManualLayoutGeometry.FromRect(new LayoutRect(20, 30, 5, 5), W, H);
        });
        var request = Request(chart, ["Q1"], [Series(0, "North", 10)], Inset).WithChartSize(W, H);
        var layout = ChartLayoutEngine.Layout(request);
        layout.Legend.Entries.Should().BeEmpty();
        var map = ChartElementMapPlanner.Plan(chart, layout, W, H, request.TextMeasurer);
        map.GetHighlightBounds(new ChartElementRef(ChartElementKind.Legend)).Should().ContainSingle();
        ChartElementDragPlanner.HitTestHandle(map, new ChartElementRef(ChartElementKind.Legend),
            new LayoutPoint(layout.Legend.Bounds.Right, layout.Legend.Bounds.Bottom), allowLegendResize: true)
            .Should().Be(ChartResizeHandle.BottomRight);
    }

    [Fact]
    public void Plot_area_move_and_resize_store_inner_layout()
    {
        var (chart, _, map) = Build();
        var element = new ChartElementRef(ChartElementKind.PlotArea);
        var start = map.GetHighlightBounds(element)[0];

        var move = ChartElementDragPlanner.Begin(chart, map, element, Center(start))!;
        move.Update(new LayoutPoint(Center(start).X + 10, Center(start).Y + 10));
        var moved = move.Complete()!.PlotAreaLayout!;
        moved.LayoutTarget.Should().Be("inner");
        moved.Width.Should().BeApproximately(start.Width / W, 1e-5);

        var handle = ChartElementDragPlanner.HitTestHandle(map, element, new LayoutPoint(start.Right, start.Bottom));
        handle.Should().Be(ChartResizeHandle.BottomRight);
        var resize = ChartElementDragPlanner.Begin(chart, map, element, new LayoutPoint(start.Right, start.Bottom), handle)!;
        resize.Update(new LayoutPoint(start.Right - 50, start.Bottom - 40));
        resize.IsResize.Should().BeTrue();
        var resized = resize.Complete()!.PlotAreaLayout!;
        resized.X.Should().BeApproximately(start.Left / W, 1e-5);
        resized.Width.Should().BeApproximately((start.Width - 50) / W, 1e-5);
        resized.Height.Should().BeApproximately((start.Height - 40) / H, 1e-5);
    }

    [Fact]
    public void Plot_resize_never_collapses_below_the_minimum()
    {
        var (chart, _, map) = Build();
        var element = new ChartElementRef(ChartElementKind.PlotArea);
        var start = map.GetHighlightBounds(element)[0];

        var s = ChartElementDragPlanner.Begin(chart, map, element, new LayoutPoint(start.Right, start.Bottom), ChartResizeHandle.BottomRight)!;
        s.Update(new LayoutPoint(start.Left - 500, start.Top - 500));

        s.CurrentBounds.Width.Should().BeGreaterThanOrEqualTo(ChartElementDragPlanner.MinPlotSize);
        s.CurrentBounds.Height.Should().BeGreaterThanOrEqualTo(ChartElementDragPlanner.MinPlotSize);
    }

    [Fact]
    public void Dragging_a_data_label_stores_a_per_point_factor_offset()
    {
        var (chart, layout, map) = Build(configure: c => c.ShowDataLabels = true);
        var box = layout.DataLabels.First(l => l.SeriesIndex == 0 && l.PointIndex == 1);
        var element = ChartElementRef.ForDataLabels(0);

        var s = ChartElementDragPlanner.Begin(chart, map, element, box.Bounds.Center)!;
        s.Update(new LayoutPoint(box.Bounds.Center.X + 8, box.Bounds.Center.Y + 12));
        var options = s.Complete()!;

        var format = options.PointDataLabelFormats!.Single();
        format.SeriesIndex.Should().Be(0);
        format.PointIndex.Should().Be(1);
        format.Layout!.XMode.Should().Be("factor");
        format.Layout.X.Should().BeApproximately(8 / W, 1e-5);
        format.Layout.Y.Should().BeApproximately(12 / H, 1e-5);
    }

    [Theory]
    [InlineData("edge", "factor", 0.25, 0.02)]
    [InlineData("factor", "edge", 0.02, 0.25)]
    [InlineData("edge", "factor", null, 0.02)]
    [InlineData("factor", "edge", 0.02, null)]
    public void Data_label_layout_resolves_each_coordinate_independently(string xMode, string yMode, double? x, double? y)
    {
        var (_, automatic, _) = Build(configure: c => c.ShowDataLabels = true);
        var original = automatic.DataLabels.Single(l => l.SeriesIndex == 0 && l.PointIndex == 1).Bounds;
        var (_, positioned, _) = Build(configure: c =>
        {
            c.ShowDataLabels = true;
            c.PointDataLabelFormats = [new ChartPointDataLabelFormat(0, 1)
            {
                Layout = new ChartManualLayoutModel { XMode = xMode, YMode = yMode, X = x, Y = y }
            }];
        });
        var actual = positioned.DataLabels.Single(l => l.SeriesIndex == 0 && l.PointIndex == 1).Bounds;
        var expected = ChartManualLayoutGeometry.ClampInside(new LayoutRect(
            x is { } xx ? (xMode == "edge" ? xx * W : original.Left + xx * W) : original.Left,
            y is { } yy ? (yMode == "edge" ? yy * H : original.Top + yy * H) : original.Top,
            original.Width, original.Height), W, H);
        actual.Left.Should().BeApproximately(expected.Left, 1e-6);
        actual.Top.Should().BeApproximately(expected.Top, 1e-6);
        positioned.DataLabels.Single(l => l.SeriesIndex == 0 && l.PointIndex == 0).Bounds
            .Should().Be(automatic.DataLabels.Single(l => l.SeriesIndex == 0 && l.PointIndex == 0).Bounds);
    }

    [Theory]
    [InlineData("edge", "factor")]
    [InlineData("factor", "edge")]
    public void Redragging_a_mixed_mode_data_label_preserves_both_modes(string xMode, string yMode)
    {
        var (chart, _, _) = Build(configure: c => c.ShowDataLabels = true);
        chart.PointDataLabelFormats =
        [
            new ChartPointDataLabelFormat(0, 1)
            {
                Layout = new ChartManualLayoutModel { XMode = xMode, YMode = yMode, X = 0.1, Y = 0.1 }
            }
        ];
        var request = Request(chart, ["Q1", "Q2", "Q3"],
            [Series(0, "North", 10, 20, 30), Series(1, "South", 5, 15, 25)], Inset).WithChartSize(W, H);
        var layout = ChartLayoutEngine.Layout(request);
        var map = ChartElementMapPlanner.Plan(chart, layout, W, H, request.TextMeasurer);
        var box = layout.DataLabels.First(l => l.SeriesIndex == 0 && l.PointIndex == 1);
        var session = ChartElementDragPlanner.Begin(chart, map, ChartElementRef.ForDataLabels(0), box.Bounds.Center)!;
        session.Update(new LayoutPoint(box.Bounds.Center.X + 8, box.Bounds.Center.Y + 12));
        var updated = session.Complete()!.PointDataLabelFormats!.Single().Layout!;
        updated.XMode.Should().Be(xMode);
        updated.YMode.Should().Be(yMode);
        updated.X.Should().BeApproximately(xMode == "edge" ? session.CurrentBounds.Left / W : 0.1 + 8 / W, 1e-6);
        updated.Y.Should().BeApproximately(yMode == "edge" ? session.CurrentBounds.Top / H : 0.1 + 12 / H, 1e-6);
    }

    [Fact]
    public void Data_label_drag_off_a_label_does_not_start()
    {
        var (chart, _, map) = Build(configure: c => c.ShowDataLabels = true);

        ChartElementDragPlanner.Begin(chart, map, ChartElementRef.ForDataLabels(0), new LayoutPoint(1, 1)).Should().BeNull();
    }

    [Fact]
    public void Manual_plot_and_legend_layouts_move_the_laid_out_geometry()
    {
        var chart = Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
            c.LegendLayout = ChartManualLayoutGeometry.FromOrigin(new LayoutPoint(20, 250), W, H);
            c.PlotAreaLayout = ChartManualLayoutGeometry.FromPlotArea(new LayoutRect(60, 50, 280, 150), W, H);
        });
        var request = Request(chart, ["Q1", "Q2"], [Series(0, "North", 10, 20)], Inset).WithChartSize(W, H);

        var layout = ChartLayoutEngine.Layout(request);

        layout.PlotArea.X.Should().BeApproximately(60, 1e-4);
        layout.PlotArea.Width.Should().BeApproximately(280, 1e-4);
        layout.PlotArea.Height.Should().BeApproximately(150, 1e-4);
        layout.Legend.Bounds.Left.Should().BeApproximately(20, 1e-4);
        layout.Legend.Bounds.Bottom.Should().BeLessThanOrEqualTo(H + 1e-6);
        layout.Legend.Entries[0].SwatchRect.Left.Should().BeGreaterThan(layout.Legend.Bounds.Left - 1e-6);
    }

    [Fact]
    public void Manual_plot_size_and_legend_position_can_specify_only_one_axis()
    {
        var chart = Chart(ChartType.Column, c =>
        {
            c.ShowLegend = true;
            c.LegendPosition = ChartLegendPosition.Right;
            c.LegendLayout = new ChartManualLayoutModel { YMode = "edge", Y = .5 };
            c.PlotAreaLayout = new ChartManualLayoutModel { LayoutTarget = "inner", Width = .5 };
        });
        var request = Request(chart, ["Q1", "Q2"], [Series(0, "North", 10, 20)], Inset).WithChartSize(W, H);
        var layout = ChartLayoutEngine.Layout(request);
        layout.PlotArea.Width.Should().BeApproximately(W * .5, 1e-4);
        layout.Legend.Bounds.Top.Should().BeApproximately(H * .5, 1e-4);
    }

    [Fact]
    public void Manual_layouts_are_ignored_when_chart_size_is_unknown()
    {
        var chart = Chart(ChartType.Column, c =>
            c.PlotAreaLayout = ChartManualLayoutGeometry.FromPlotArea(new LayoutRect(60, 50, 280, 150), W, H));
        var request = Request(chart, ["Q1"], [Series(0, "North", 10)], Inset);

        ChartLayoutEngine.Layout(request).PlotArea.Should().Be(Inset.ToRect());
    }

    [Theory]
    [InlineData("edge", "factor")]
    [InlineData("factor", "edge")]
    public void Manual_data_label_resolves_each_coordinate_mode(string xMode, string yMode)
    {
        var chart = Chart(ChartType.Column, c => c.ShowDataLabels = true);
        var request = Request(chart, ["Q1", "Q2"], [Series(0, "North", 10, 20)], Inset).WithChartSize(W, H);
        var original = ChartLayoutEngine.Layout(request).DataLabels[1];
        chart.PointDataLabelFormats =
        [
            new ChartPointDataLabelFormat(0, 1)
            {
                Layout = new ChartManualLayoutModel { XMode = xMode, YMode = yMode, X = 0.1, Y = 0.1 }
            }
        ];

        var moved = ChartLayoutEngine.Layout(request).DataLabels[1];
        var expectedX = xMode == "edge" ? W * 0.1 : original.Bounds.Left + W * 0.1;
        var expectedY = yMode == "edge" ? H * 0.1 : original.Bounds.Top + H * 0.1;
        moved.Bounds.Left.Should().BeApproximately(expectedX, 1e-6);
        moved.Bounds.Top.Should().BeApproximately(expectedY, 1e-6);
        moved.Anchor.X.Should().BeApproximately(original.Anchor.X + expectedX - original.Bounds.Left, 1e-6);
        moved.Anchor.Y.Should().BeApproximately(original.Anchor.Y + expectedY - original.Bounds.Top, 1e-6);
    }

    [Fact]
    public void Manual_data_label_offset_moves_the_label_box()
    {
        var chart = Chart(ChartType.Column, c => c.ShowDataLabels = true);
        var plain = ChartLayoutEngine.Layout(
            Request(chart, ["Q1", "Q2"], [Series(0, "North", 10, 20)], Inset).WithChartSize(W, H)).DataLabels[1];
        chart.PointDataLabelFormats =
        [
            new ChartPointDataLabelFormat(0, 1) { Layout = ChartManualLayoutGeometry.FromOffset(10, -5, W, H) },
        ];

        var moved = ChartLayoutEngine.Layout(
            Request(chart, ["Q1", "Q2"], [Series(0, "North", 10, 20)], Inset).WithChartSize(W, H)).DataLabels[1];

        moved.Bounds.Left.Should().BeApproximately(plain.Bounds.Left + 10, 1e-4);
        moved.Bounds.Top.Should().BeApproximately(plain.Bounds.Top - 5, 1e-3);
    }

    [Fact]
    public void Map_reports_manual_title_position()
    {
        var chart = Chart(ChartType.Column, c =>
        {
            c.Title = "Sales";
            c.TitleLayout = ChartManualLayoutGeometry.FromOrigin(new LayoutPoint(300, 200), W, H);
        });
        var request = Request(chart, ["Q1"], [Series(0, "North", 10)], Inset).WithChartSize(W, H);
        var layout = ChartLayoutEngine.Layout(request);

        var map = ChartElementMapPlanner.Plan(chart, layout, W, H, request.TextMeasurer);

        map.HitTest(new LayoutPoint(305, 203)).Should().Be(new ChartElementRef(ChartElementKind.ChartTitle));
    }

    [Fact]
    public void Geometry_round_trips_edge_and_factor_layouts()
    {
        var edge = ChartManualLayoutGeometry.FromRect(new LayoutRect(40, 30, 100, 60), W, H);
        ChartManualLayoutGeometry.TryResolveRect(edge, W, H, new LayoutRect(0, 0, 1, 1), out var rect).Should().BeTrue();
        rect.Should().Be(new LayoutRect(40, 30, 100, 60));

        var factor = ChartManualLayoutGeometry.FromOffset(20, -10, W, H);
        ChartManualLayoutGeometry.TryResolveOrigin(factor, W, H, new LayoutPoint(100, 100), out var origin).Should().BeTrue();
        origin.X.Should().BeApproximately(120, 1e-2);
        origin.Y.Should().BeApproximately(90, 1e-2);

        ChartManualLayoutGeometry.TryResolveOrigin(null, W, H, new LayoutPoint(1, 1), out _).Should().BeFalse();
    }
}
