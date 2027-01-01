using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartFormatPanePlannerTests
{
    [Theory]
    [InlineData(ChartType.Column, ChartElementKind.CategoryAxisTitle, true)]
    [InlineData(ChartType.Column, ChartElementKind.ValueAxisTitle, false)]
    [InlineData(ChartType.Bar, ChartElementKind.CategoryAxisTitle, false)]
    [InlineData(ChartType.Bar, ChartElementKind.ValueAxisTitle, true)]
    public void SelectedAxisTitleEdit_UsesThePhysicalAxisWithoutChangingOtherTitles(
        ChartType type, ChartElementKind kind, bool horizontal)
    {
        var chart = Column();
        chart.Type = type;
        var element = new ChartElementRef(kind);
        var options = ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowText, "Edited")!;
        (horizontal ? options.XAxisTitle : options.YAxisTitle).Should().Be("Edited");
        (horizontal ? options.YAxisTitle : options.XAxisTitle).Should().BeNull();
        options.Title.Should().BeNull();
        options.SecondaryAxisTitle.Should().BeNull();
    }

    [Fact]
    public void SecondaryAxisTitleEdit_DoesNotChangeOtherTitles()
    {
        var chart = Column();
        chart.SecondaryAxisTitle = "Rate";
        var element = new ChartElementRef(ChartElementKind.SecondaryAxisTitle);
        ChartFormatPanePlanner.Build(chart, element).Rows.Single(row => row.Id == ChartFormatPanePlanner.RowText)
            .Value.Should().Be("Rate");
        var options = ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowText, "Margin")!;
        options.SecondaryAxisTitle.Should().Be("Margin");
        options.Title.Should().BeNull();
        options.XAxisTitle.Should().BeNull();
        options.YAxisTitle.Should().BeNull();
    }

    [Theory]
    [InlineData("line")]
    [InlineData("scatter")]
    public void Combo_marker_controls_follow_the_rendered_series(string overlay)
    {
        var chart = Column();
        if (overlay == "line")
        {
            chart.UseComboLineForSecondarySeries = true;
            chart.ComboLineSeriesIndexes = [1];
        }
        else
            chart.ComboScatterSeriesIndexes = [1];

        var series = new ChartElementRef(ChartElementKind.Series, 1);
        var baseSeries = new ChartElementRef(ChartElementKind.Series, 0);
        ChartFormatPanePlanner.Build(chart, series).Rows.Should().Contain(row => row.Id == ChartFormatPanePlanner.RowSeriesMarkerStyle);
        ChartFormatPanePlanner.Build(chart, baseSeries).Rows.Should().NotContain(row => row.Id == ChartFormatPanePlanner.RowSeriesMarkerStyle);
        ChartQuickCommandPlanner.CanApply(chart, ChartQuickCommand.SeriesMarkerSize, 1).Should().BeTrue();
        ChartQuickCommandPlanner.CanApply(chart, ChartQuickCommand.SeriesMarkerSize, 0).Should().BeFalse();
        ChartQuickCommandPlanner.Plan(chart, ChartQuickCommand.SeriesMarkerSize, 1).SeriesFormats.Should()
            .ContainSingle(format => format.SeriesIndex == 1 && format.MarkerStyle == ChartMarkerStyle.Circle);
    }

    [Fact]
    public void Series_label_dialog_preserves_other_formats_and_hidden_points()
    {
        var chart = Column();
        chart.ShowDataLabels = true;
        chart.SeriesDataLabelFormats.Add(new ChartSeriesDataLabelFormat(0, FontSize: 14));
        chart.PointDataLabelFormats.Add(new ChartPointDataLabelFormat(1, 2, IsDeleted: true));
        var input = ChartSeriesDataLabelsPlanner.Read(chart, 1) with { ShowCategoryName = true, FontSize = 18 };
        var options = ChartSeriesDataLabelsPlanner.Plan(chart, 1, input);
        options.ShowDataLabelCategoryName.Should().BeNull();
        options.SeriesDataLabelFormats!.Should().ContainSingle(format => format.SeriesIndex == 1 && format.ShowCategoryName == true && format.FontSize == 18);
        options.SeriesDataLabelFormats.Should().ContainSingle(format => format.SeriesIndex == 0 && format.FontSize == 14);
        options.PointDataLabelFormats.Should().BeNull("unchanged visibility preserves individual point overrides");
    }

    [Fact]
    public void Series_label_options_and_delete_preserve_other_series()
    {
        var chart = Column();
        chart.ShowDataLabels = true;
        chart.SeriesDataLabelFormats.Add(new ChartSeriesDataLabelFormat(0, FontSize: 15));
        chart.PointDataLabelFormats.Add(new ChartPointDataLabelFormat(1, 2, IsDeleted: false));
        var element = ChartElementRef.ForDataLabels(1);
        var options = ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowShowCategory, "true")!;
        options.ShowDataLabelCategoryName.Should().BeNull();
        options.SeriesDataLabelFormats!.Should().ContainSingle(format => format.SeriesIndex == 1 && format.ShowCategoryName == true);
        options.SeriesDataLabelFormats.Should().ContainSingle(format => format.SeriesIndex == 0 && format.FontSize == 15);

        var delete = ChartElementCommandPlanner.PlanDelete(chart, element);
        delete.Options!.ShowDataLabels.Should().BeNull();
        delete.Options.SeriesDataLabelFormats!.Should().ContainSingle(format => format.SeriesIndex == 1 && format.IsDeleted == true);
        delete.Options.PointDataLabelFormats!.Should().ContainSingle(format => format.SeriesIndex == 1 && format.PointIndex == 2 && format.IsDeleted == true);
        chart.SeriesDataLabelFormats = delete.Options.SeriesDataLabelFormats.ToList();
        chart.PointDataLabelFormats = delete.Options.PointDataLabelFormats.ToList();
        ChartDataLabelTextPlanner.ShouldRenderLabel(chart, 1, 2).Should().BeFalse();
        ChartDataLabelTextPlanner.ShouldRenderLabel(chart, 0, 0).Should().BeTrue();
        ChartElementCommandPlanner.PlanDelete(chart, element).Action.Should().Be(ChartElementDeleteAction.None);
        var show = ChartFormatPanePlanner.SetSeriesDataLabelVisibility(chart, 1, true);
        chart.SeriesDataLabelFormats = show.SeriesDataLabelFormats!.ToList();
        chart.PointDataLabelFormats = show.PointDataLabelFormats!.ToList();
        chart.ShowDataLabels = false;
        ChartDataLabelTextPlanner.ShouldRenderLabel(chart, 1, 0).Should().BeTrue();
    }

    [Fact]
    public void Point_label_options_inherit_and_edit_only_the_selected_point()
    {
        var chart = Column();
        chart.ShowDataLabels = true;
        chart.ShowDataLabelCategoryName = true;
        chart.PointDataLabelFormats.Add(new ChartPointDataLabelFormat(0, 0, FontSize: 12));
        chart.PointDataLabelFormats.Add(new ChartPointDataLabelFormat(1, 2, ShowCategoryName: false));
        var point = ChartElementRef.ForDataLabel(1, 2);
        var pane = ChartFormatPanePlanner.Build(chart, point);
        pane.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowShowCategory).Value.Should().Be("false");
        pane.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowShowValue).Value.Should().Be("true");

        var options = ChartFormatPanePlanner.Plan(chart, point, ChartFormatPanePlanner.RowLabelFontSize, "18")!;
        options.PointDataLabelFormats!.Should().ContainSingle(format => format.SeriesIndex == 1 && format.PointIndex == 2 && format.FontSize == 18 && format.ShowCategoryName == false);
        options.PointDataLabelFormats.Should().ContainSingle(format => format.SeriesIndex == 0 && format.PointIndex == 0 && format.FontSize == 12);
        options.ShowDataLabels.Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, point, ChartFormatPanePlanner.RowShowDataLabels, "false")!
            .PointDataLabelFormats!.Single(format => format.SeriesIndex == 1).IsDeleted.Should().BeTrue();
        ChartFormatPanePlanner.Plan(chart, point, ChartFormatPanePlanner.RowLabelFontSize, "100").Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, ChartElementRef.ForDataPoint(1, 99), ChartFormatPanePlanner.RowShowValue, "true").Should().BeNull();
    }

    private static ChartModel Column()
    {
        var sheet = SheetId.New();
        return new()
        {
            Type = ChartType.Column,
            Title = "Sales",
            XAxisTitle = "Quarter",
            YAxisTitle = "Revenue",
            DataRange = new GridRange(new CellAddress(sheet, 1, 1), new CellAddress(sheet, 5, 4)),
        };
    }

    [Fact]
    public void Title_pane_offers_text_formatting_and_reset_position()
    {
        var pane = ChartFormatPanePlanner.Build(Column(), new ChartElementRef(ChartElementKind.ChartTitle));

        pane.Rows.Select(r => r.Id).Should().Equal(
            ChartFormatPanePlanner.RowText, ChartFormatPanePlanner.RowFontSize, ChartFormatPanePlanner.RowTitleBold,
            ChartFormatPanePlanner.RowTitleColor, ChartFormatPanePlanner.RowResetPosition);
        pane.Rows[0].Value.Should().Be("Sales");
        pane.MoreOptionsTarget.Should().Be(ChartElementFormatTarget.ChartTitles);
    }

    [Fact]
    public void Editing_title_text_plans_a_title_change()
    {
        var options = ChartFormatPanePlanner.Plan(Column(), new ChartElementRef(ChartElementKind.ChartTitle), ChartFormatPanePlanner.RowText, "Q4");

        options!.Title.Should().Be("Q4");
    }

    [Fact]
    public void Reset_position_clears_only_that_elements_manual_layout()
    {
        var chart = Column();

        ChartFormatPanePlanner.Plan(chart, new ChartElementRef(ChartElementKind.Legend), ChartFormatPanePlanner.RowResetPosition, "")!
            .ClearManualLayouts.Should().Be(ChartManualLayoutTargets.Legend);
        ChartFormatPanePlanner.Plan(chart, new ChartElementRef(ChartElementKind.CategoryAxisTitle), ChartFormatPanePlanner.RowResetPosition, "")!
            .ClearManualLayouts.Should().Be(ChartManualLayoutTargets.XAxisTitle);
        ChartFormatPanePlanner.Plan(chart, new ChartElementRef(ChartElementKind.ValueAxisTitle), ChartFormatPanePlanner.RowResetPosition, "")!
            .ClearManualLayouts.Should().Be(ChartManualLayoutTargets.YAxisTitle);
    }

    [Fact]
    public void Legend_position_choice_applies_and_none_is_rejected()
    {
        var legend = new ChartElementRef(ChartElementKind.Legend);

        ChartFormatPanePlanner.Plan(Column(), legend, ChartFormatPanePlanner.RowLegendPosition, "Bottom")!
            .LegendPosition.Should().Be(ChartLegendPosition.Bottom);
        ChartFormatPanePlanner.Plan(Column(), legend, ChartFormatPanePlanner.RowLegendPosition, "None").Should().BeNull();
    }

    [Fact]
    public void Axis_pane_hides_bounds_for_category_axes_and_routes_x_y_by_orientation()
    {
        var column = Column();
        var category = ChartFormatPanePlanner.Build(column, new ChartElementRef(ChartElementKind.CategoryAxis));
        var value = ChartFormatPanePlanner.Build(column, new ChartElementRef(ChartElementKind.ValueAxis));

        category.Rows.Select(r => r.Id).Should().NotContain(ChartFormatPanePlanner.RowMinimum);
        value.Rows.Select(r => r.Id).Should().Contain(ChartFormatPanePlanner.RowMinimum);

        ChartFormatPanePlanner.Plan(column, new ChartElementRef(ChartElementKind.ValueAxis), ChartFormatPanePlanner.RowMinimum, "5")!
            .YAxisMinimum.Should().Be(5);
        ChartFormatPanePlanner.Plan(column, new ChartElementRef(ChartElementKind.CategoryAxis), ChartFormatPanePlanner.RowShowLabels, "false")!
            .ShowXAxisLabels.Should().BeFalse();
    }

    [Fact]
    public void Invalid_numbers_are_rejected()
    {
        var value = new ChartElementRef(ChartElementKind.ValueAxis);

        ChartFormatPanePlanner.Plan(Column(), value, ChartFormatPanePlanner.RowMinimum, "abc").Should().BeNull();
        ChartFormatPanePlanner.Plan(Column(), new ChartElementRef(ChartElementKind.ChartTitle), ChartFormatPanePlanner.RowFontSize, "500").Should().BeNull();
    }

    [Fact]
    public void Data_label_pane_offers_percentage_only_for_pie()
    {
        var column = ChartFormatPanePlanner.Build(Column(), ChartElementRef.ForDataLabels(0));
        var pie = ChartFormatPanePlanner.Build(new ChartModel { Type = ChartType.Pie }, ChartElementRef.ForDataLabels(0));

        column.Rows.Select(r => r.Id).Should().NotContain(ChartFormatPanePlanner.RowShowPercentage);
        pie.Rows.Select(r => r.Id).Should().Contain(ChartFormatPanePlanner.RowShowPercentage);
    }

    [Fact]
    public void Percent_stacked_line_label_panes_allow_percentage_at_each_scope()
    {
        var chart = Column();
        chart.Type = ChartType.Line;
        chart.LineGrouping = ChartLineGrouping.PercentStacked;
        foreach (var element in new[]
                 {
                     ChartElementRef.ForDataLabels(0),
                     ChartElementRef.ForDataLabel(0, 0)
                 })
        {
            ChartFormatPanePlanner.Build(chart, element).Rows.Select(row => row.Id)
                .Should().Contain(ChartFormatPanePlanner.RowShowPercentage);
            ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowShowPercentage, "true")
                .Should().NotBeNull();
        }

        chart.LineGrouping = ChartLineGrouping.Standard;
        ChartFormatPanePlanner.Build(chart, ChartElementRef.ForDataLabels(0)).Rows.Select(row => row.Id)
            .Should().NotContain(ChartFormatPanePlanner.RowShowPercentage);
    }

    [Fact]
    public void Every_element_builds_a_pane_and_row_labels_have_resource_keys()
    {
        foreach (var kind in Enum.GetValues<ChartElementKind>())
        {
            var pane = ChartFormatPanePlanner.Build(Column(), new ChartElementRef(kind, 0));
            pane.ElementName.Should().NotBeNull();
            pane.Rows.Should().OnlyContain(r => r.LabelKey.StartsWith("ChartFormatPane_"));
            foreach (var row in pane.Rows.Where(r => r.Kind != ChartFormatRowKind.Button))
            {
                // Blank number rows (auto bounds) have nothing to apply; everything else must plan a change.
                if (row.Kind == ChartFormatRowKind.Number && row.Value.Length == 0)
                    continue;
                ChartFormatPanePlanner.Plan(Column(), new ChartElementRef(kind, 0), row.Id, row.Value)
                    .Should().NotBeNull($"{kind}/{row.Id}");
            }
        }
    }

    [Fact]
    public void Series_pane_lists_the_format_data_series_rows_beyond_more_options()
    {
        var chart = Column();
        chart.SeriesFormats = [new ChartSeriesFormat(1, FillColor: new CellColor(0x12, 0x34, 0x56), StrokeThickness: 2)];

        var pane = ChartFormatPanePlanner.Build(chart, ChartElementRef.ForSeries(1));

        pane.Rows.Select(r => r.Id).Should().Equal(
            ChartFormatPanePlanner.RowSeriesFillColor,
            ChartFormatPanePlanner.RowSeriesFillTransparency,
            ChartFormatPanePlanner.RowSeriesLineColor,
            ChartFormatPanePlanner.RowSeriesLineTransparency,
            ChartFormatPanePlanner.RowSeriesLineWidth,
            ChartFormatPanePlanner.RowSeriesDashStyle,
            ChartFormatPanePlanner.RowShowTrendline,
            ChartFormatPanePlanner.RowShowErrorBars);
        pane.Rows[0].Value.Should().Be("#123456");
        pane.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowSeriesLineWidth).Value.Should().Be("2");
        pane.MoreOptionsTarget.Should().Be(ChartElementFormatTarget.DataSeries);
    }

    [Fact]
    public void Series_pane_on_a_line_chart_adds_marker_rows()
    {
        var chart = Column();
        chart.Type = ChartType.Line;

        var pane = ChartFormatPanePlanner.Build(chart, ChartElementRef.ForSeries(0));

        pane.Rows.Select(r => r.Id).Should().Contain(
            [ChartFormatPanePlanner.RowSeriesMarkerStyle, ChartFormatPanePlanner.RowSeriesMarkerSize]);
    }

    [Fact]
    public void Editing_series_rows_merges_into_that_series_format_only()
    {
        var chart = Column();
        chart.SeriesFormats = [new ChartSeriesFormat(0, StrokeThickness: 3)];
        var element = ChartElementRef.ForSeries(1);

        var fill = ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSeriesFillColor, "#FF8000");
        var dash = ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSeriesDashStyle, "Dot");

        var fillFormats = fill!.SeriesFormats!;
        fillFormats.Single(f => f.SeriesIndex == 0).StrokeThickness.Should().Be(3);
        fillFormats.Single(f => f.SeriesIndex == 1).FillColor.Should().Be(new CellColor(0xFF, 0x80, 0x00));
        dash!.SeriesFormats!.Single(f => f.SeriesIndex == 1).DashStyle.Should().Be(ChartLineDashStyle.Dot);
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSeriesFillColor, "not a color").Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSeriesLineWidth, "-4").Should().BeNull();
    }

    [Fact]
    public void Series_transparency_edits_are_independent_and_preserve_other_formats()
    {
        var chart = Column();
        chart.SeriesFormats =
        [
            new ChartSeriesFormat(0, FillAlpha: 0.6),
            new ChartSeriesFormat(1, FillColor: new CellColor(12, 34, 56), FillAlpha: 0.4, StrokeAlpha: 0.75)
        ];
        var element = ChartElementRef.ForSeries(1);
        var pane = ChartFormatPanePlanner.Build(chart, element);
        pane.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowSeriesFillTransparency).Value.Should().Be("60");
        pane.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowSeriesLineTransparency).Value.Should().Be("25");

        var formats = ChartFormatPanePlanner.Plan(chart, element,
            ChartFormatPanePlanner.RowSeriesFillTransparency, "15")!.SeriesFormats!;
        formats.Single(item => item.SeriesIndex == 0).FillAlpha.Should().Be(0.6);
        var edited = formats.Single(item => item.SeriesIndex == 1);
        edited.FillAlpha.Should().BeApproximately(0.85, 0.00001);
        edited.StrokeAlpha.Should().Be(0.75);
        edited.FillColor.Should().Be(new CellColor(12, 34, 56));

        formats = ChartFormatPanePlanner.Plan(chart, element,
            ChartFormatPanePlanner.RowSeriesLineTransparency, "100")!.SeriesFormats!;
        formats.Single(item => item.SeriesIndex == 1).StrokeAlpha.Should().Be(0);
        formats = ChartFormatPanePlanner.Plan(chart, element,
            ChartFormatPanePlanner.RowSeriesLineTransparency, "")!.SeriesFormats!;
        formats.Single(item => item.SeriesIndex == 1).StrokeAlpha.Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSeriesFillTransparency, "101").Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSeriesFillTransparency, "-1").Should().BeNull();
    }

    [Fact]
    public void Surface_band_pane_edits_only_that_band_and_preserves_other_overrides()
    {
        var chart = Column();
        chart.Type = ChartType.ThreeDSurface;
        chart.SurfaceBandFormats =
        [
            new ChartSurfaceBandFormatModel(1, new ChartSurfaceFormatModel
            {
                FillThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1),
                BorderThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2),
                BorderThickness = 2,
            }),
            new ChartSurfaceBandFormatModel(4, new ChartSurfaceFormatModel { NoFill = true }),
        ];
        var element = ChartElementRef.ForSurfaceBand(1);

        var pane = ChartFormatPanePlanner.Build(chart, element, "10-20");
        pane.Rows.Select(row => row.Id).Should().Equal(
            ChartFormatPanePlanner.RowSurfaceBandFillColor,
            ChartFormatPanePlanner.RowSurfaceBandNoFill,
            ChartFormatPanePlanner.RowSurfaceBandBorderColor,
            ChartFormatPanePlanner.RowSurfaceBandBorderWidth);
        pane.MoreOptionsTarget.Should().Be(ChartElementFormatTarget.SurfaceBand);

        var options = ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSurfaceBandFillColor, "#123456")!;
        var edited = options.SurfaceBandFormats!.Single(band => band.Index == 1).Format;
        edited.FillColor.Should().Be(new CellColor(0x12, 0x34, 0x56));
        edited.FillThemeColor.Should().BeNull();
        edited.BorderThemeColor.Should().Be(new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2));
        edited.BorderThickness.Should().Be(2);
        options.SurfaceBandFormats.Should().Contain(band => band.Index == 4 && band.Format.NoFill);
    }

    [Fact]
    public void Surface_band_dialog_stages_all_edits_without_mutating_other_bands_or_theme_colors()
    {
        var chart = Column();
        chart.Type = ChartType.ThreeDSurface;
        var theme = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2);
        var original = new ChartSurfaceFormatModel { BorderThemeColor = theme, BorderThickness = 1 };
        chart.SurfaceBandFormats =
        [
            new ChartSurfaceBandFormatModel(1, original),
            new ChartSurfaceBandFormatModel(3, new ChartSurfaceFormatModel { NoFill = true }),
        ];
        var element = ChartElementRef.ForSurfaceBand(1);

        ChartFormatPanePlanner.TryPlanSurfaceBandEdits(chart, element,
            [(ChartFormatPanePlanner.RowSurfaceBandFillColor, "#123456"),
             (ChartFormatPanePlanner.RowSurfaceBandBorderWidth, "2.5")], out var options).Should().BeTrue();
        var formats = options!.SurfaceBandFormats!;
        var edited = formats.Single(band => band.Index == 1).Format;
        edited.FillColor.Should().Be(new CellColor(0x12, 0x34, 0x56));
        edited.BorderThemeColor.Should().Be(theme);
        edited.BorderThickness.Should().Be(2.5);
        formats.Should().Contain(band => band.Index == 3 && band.Format.NoFill);
        original.FillColor.Should().BeNull();
        original.BorderThickness.Should().Be(1);

        ChartFormatPanePlanner.TryPlanSurfaceBandEdits(chart, element,
            [(ChartFormatPanePlanner.RowSurfaceBandFillColor, "#123456"),
             (ChartFormatPanePlanner.RowSurfaceBandBorderWidth, "invalid")], out var invalid).Should().BeFalse();
        invalid.Should().BeNull();
        ChartFormatPanePlanner.TryPlanSurfaceBandEdits(chart, element, [], out var unchanged).Should().BeTrue();
        unchanged.Should().BeNull();
    }

    [Fact]
    public void Surface_band_no_fill_clears_only_the_fill_and_invalid_colors_are_rejected()
    {
        var chart = Column();
        chart.Type = ChartType.ThreeDSurface;
        chart.SurfaceBandFormats =
        [new ChartSurfaceBandFormatModel(2, new ChartSurfaceFormatModel
        {
            FillColor = new CellColor(0xAA, 0xBB, 0xCC),
            BorderColor = new CellColor(1, 2, 3),
            BorderThickness = 1.5,
        })];
        var element = ChartElementRef.ForSurfaceBand(2);

        var options = ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSurfaceBandNoFill, "true")!;
        var noFill = options.SurfaceBandFormats!.Single().Format;
        noFill.NoFill.Should().BeTrue();
        noFill.FillColor.Should().BeNull();
        noFill.BorderColor.Should().Be(new CellColor(1, 2, 3));
        noFill.BorderThickness.Should().Be(1.5);
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSurfaceBandBorderColor, "not a color").Should().BeNull();
    }

    [Fact]
    public void Series_pane_trendline_and_error_bar_toggles_target_the_series()
    {
        var element = ChartElementRef.ForSeries(2);

        ChartFormatPanePlanner.Plan(Column(), element, ChartFormatPanePlanner.RowShowTrendline, "true")!
            .TrendlineTargetSeriesIndex.Should().Be(2);
        ChartFormatPanePlanner.Plan(Column(), element, ChartFormatPanePlanner.RowShowErrorBars, "true")!
            .ErrorBarTargetSeriesIndex.Should().Be(2);
    }
}
