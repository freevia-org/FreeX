using FluentAssertions;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

/// <summary>
/// The Insert Chart / Change Chart Type pickers offer Excel's whole Line gallery: Line, Stacked Line,
/// 100% Stacked Line, the same three "with Markers", then 3-D Line.
/// </summary>
public sealed class ChartLineSubtypePickerTests
{
    [Fact]
    public void Line_category_lists_every_excel_line_subtype_in_gallery_order()
    {
        var line = ChartTypePickerPlanner.GetCategories().Single(category => category.NameKey == "ChartTypeCategory_Line");

        line.Options.Select(option => (option.Type, option.LineGrouping, option.LineMarkers, option.DisplayNameKey)).Should().Equal(
            (ChartType.Line, ChartLineGrouping.Standard, (bool?)false, "ChartType_Line"),
            (ChartType.Line, ChartLineGrouping.Stacked, (bool?)false, "ChartType_StackedLine"),
            (ChartType.Line, ChartLineGrouping.PercentStacked, (bool?)false, "ChartType_PercentStackedLine"),
            (ChartType.Line, ChartLineGrouping.Standard, (bool?)true, "ChartType_LineWithMarkers"),
            (ChartType.Line, ChartLineGrouping.Stacked, (bool?)true, "ChartType_StackedLineWithMarkers"),
            (ChartType.Line, ChartLineGrouping.PercentStacked, (bool?)true, "ChartType_PercentStackedLineWithMarkers"),
            (ChartType.ThreeDLine, ChartLineGrouping.Standard, (bool?)null, "ChartType_ThreeDLine"));
        line.Options.Where(option => option.IsRecommended).Should().ContainSingle()
            .Which.DisplayNameKey.Should().Be("ChartType_Line");
    }

    [Fact]
    public void Stock_picker_exposes_all_dimensions_and_recognizes_the_current_subtype()
    {
        var stock = ChartTypePickerPlanner.GetCategories(includeStockSubtypes: true)
            .Single(category => category.NameKey == "ChartTypeCategory_Stock");
        stock.Options.Select(option => option.StockSubtype).Should().Equal(
            StockChartSubtype.HighLowClose, StockChartSubtype.OpenHighLowClose,
            StockChartSubtype.VolumeHighLowClose, StockChartSubtype.VolumeOpenHighLowClose);
        stock.Options.Select(option => option.DisplayNameKey).Should().OnlyHaveUniqueItems();
        var chart = new ChartModel { Type = ChartType.Stock, StockSubtype = StockChartSubtype.VolumeHighLowClose };
        ChartTypeChangePlanner.MatchesSubtype(chart, ChartType.Stock, ChartLineGrouping.Standard, null,
            StockChartSubtype.VolumeHighLowClose).Should().BeTrue();
        ChartTypeChangePlanner.Plan(chart, ChartType.Stock, ChartLineGrouping.Standard, null,
            StockChartSubtype.VolumeOpenHighLowClose).HasChange.Should().BeTrue();
    }

    [Fact]
    public void Gallery_choices_carry_the_line_subtype()
    {
        var choices = ChartTypePickerPlanner.GetGalleryChoices("ChartTypeCategory_Line");

        choices.Should().Contain(choice =>
            choice.Type == ChartType.Line
            && choice.LineGrouping == ChartLineGrouping.PercentStacked
            && choice.LineMarkers == true
            && choice.SubtypeNameKey == "ChartType_PercentStackedLineWithMarkers");
    }

    [Fact]
    public void PivotChart_picker_can_leave_out_the_line_subtypes()
    {
        var line = ChartTypePickerPlanner.GetCategories(includeLineSubtypes: false)
            .Single(category => category.NameKey == "ChartTypeCategory_Line");

        line.Options.Select(option => option.Type).Should().Equal(ChartType.Line, ChartType.ThreeDLine);
        line.Options.Should().OnlyContain(option => option.LineGrouping == ChartLineGrouping.Standard && option.LineMarkers == null);
    }

    [Fact]
    public void Plan_treats_a_grouping_or_marker_switch_as_a_real_change()
    {
        var chart = new ChartModel { Type = ChartType.Line };

        ChartTypeChangePlanner.Plan(chart, ChartType.Line, ChartLineGrouping.Standard, false).HasChange.Should().BeFalse();

        var stacked = ChartTypeChangePlanner.Plan(chart, ChartType.Line, ChartLineGrouping.Stacked, false);
        stacked.HasChange.Should().BeTrue();
        stacked.AppliedType.Should().Be(ChartType.Line);
        stacked.AppliedLineGrouping.Should().Be(ChartLineGrouping.Stacked);
        stacked.AppliedLineMarkers.Should().BeFalse();

        var markers = ChartTypeChangePlanner.Plan(chart, ChartType.Line, ChartLineGrouping.Standard, true);
        markers.HasChange.Should().BeTrue();
        markers.AppliedLineMarkers.Should().BeTrue();

        chart.LineGrouping = ChartLineGrouping.PercentStacked;
        chart.SeriesFormats.Add(new ChartSeriesFormat(0, MarkerStyle: ChartMarkerStyle.Auto));
        ChartTypeChangePlanner.Plan(chart, ChartType.Line, ChartLineGrouping.PercentStacked, true).HasChange.Should().BeFalse();
        ChartTypeChangePlanner.Plan(chart, ChartType.Column, ChartLineGrouping.Standard, null).AppliedLineGrouping.Should().BeNull();
    }

    [Fact]
    public void Display_names_follow_the_subtype()
    {
        ChartTypeChangePlanner.DisplayName(ChartType.Line, ChartLineGrouping.Stacked, false).Should().Be("Stacked Line");
        ChartTypeChangePlanner.DisplayName(ChartType.Line, ChartLineGrouping.PercentStacked, true).Should().Be("100% Stacked Line with Markers");
        ChartTypeChangePlanner.DisplayName(ChartType.Line).Should().Be("Line");
        ChartTypeChangePlanner.DisplayName(ChartType.Column, ChartLineGrouping.Stacked, null).Should().Be("Clustered Column");

        var chart = new ChartModel { Type = ChartType.Line, LineGrouping = ChartLineGrouping.Stacked };
        ChartTypeChangePlanner.DisplayName(chart).Should().Be("Stacked Line");
    }
}
