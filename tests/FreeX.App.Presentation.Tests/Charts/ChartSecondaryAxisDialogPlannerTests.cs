using FluentAssertions;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartSecondaryAxisDialogPlannerTests
{
    [Fact]
    public void Read_uses_effective_secondary_style_and_preserves_inheritance_on_unrelated_edit()
    {
        var chart = new ChartModel
        {
            ChartDefaultFontSize = 17,
            YAxisLabelFontSize = 23,
            YAxisLabelTextColor = new CellColor(1, 2, 3),
            YAxisLineColor = new CellColor(4, 5, 6),
            YAxisLineThickness = 2,
            ShowYAxisLabels = false
        };

        var original = ChartAxisPlanner.Read(chart, useXAxis: false, useSecondaryAxis: true);
        original.LabelFontSize.Should().Be(17);
        original.LabelTextColor.Should().Be(new CellColor(1, 2, 3));
        original.LineColor.Should().Be(new CellColor(4, 5, 6));
        original.LineThickness.Should().Be(2);
        original.ShowLabels.Should().BeFalse();

        var options = ChartAxisPlanner.PlanEdit(original, original with { Maximum = 2000 });
        options.SecondaryAxisLabelFontSize.Should().BeNull();
        options.SecondaryAxisLabelTextColor.Should().BeNull();
        options.SecondaryAxisLineColor.Should().BeNull();
        options.SecondaryAxisLineThickness.Should().BeNull();
        options.SecondaryAxisShowLabels.Should().BeNull();
        options.ClearSecondaryAxisLabelTextColor.Should().BeFalse();
        options.ClearSecondaryAxisLineColor.Should().BeFalse();
        options.ClearSecondaryAxisLabelFontSize.Should().BeFalse();
        options.ClearSecondaryAxisLineThickness.Should().BeFalse();
    }

    [Fact]
    public void Edits_are_routed_only_to_secondary_axis_and_can_clear_colors()
    {
        var chart = new ChartModel
        {
            SecondaryAxisLabelFontSize = 14,
            SecondaryAxisLabelTextColor = new CellColor(11, 12, 13),
            SecondaryAxisLineColor = new CellColor(21, 22, 23),
            SecondaryAxisLineThickness = 2,
            SecondaryAxisShowLabels = true
        };
        var original = ChartAxisPlanner.Read(chart, useXAxis: false, useSecondaryAxis: true);
        var edited = original with
        {
            LabelFontSize = 19,
            LabelTextColor = new CellColor(31, 32, 33),
            LineColor = new CellColor(41, 42, 43),
            LineThickness = 3.5,
            ShowLabels = false
        };
        var options = ChartAxisPlanner.PlanEdit(original, edited);
        options.SecondaryAxisLabelFontSize.Should().Be(19);
        options.SecondaryAxisLabelTextColor.Should().Be(new CellColor(31, 32, 33));
        options.SecondaryAxisLineColor.Should().Be(new CellColor(41, 42, 43));
        options.SecondaryAxisLineThickness.Should().Be(3.5);
        options.SecondaryAxisShowLabels.Should().BeFalse();
        options.YAxisLabelFontSize.Should().BeNull();
        options.YAxisLabelTextColor.Should().BeNull();
        options.YAxisLineColor.Should().BeNull();
        options.YAxisLineThickness.Should().BeNull();
        options.ShowYAxisLabels.Should().BeNull();

        var clear = ChartAxisPlanner.PlanEdit(original, original with
        {
            LabelTextColor = null, LineColor = null, LabelFontSize = null, LineThickness = null
        });
        clear.ClearSecondaryAxisLabelTextColor.Should().BeTrue();
        clear.ClearSecondaryAxisLineColor.Should().BeTrue();
        clear.ClearSecondaryAxisLabelFontSize.Should().BeTrue();
        clear.ClearSecondaryAxisLineThickness.Should().BeTrue();
    }
}
