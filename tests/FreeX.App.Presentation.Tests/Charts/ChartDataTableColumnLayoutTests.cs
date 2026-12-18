using FluentAssertions;
using FreeX.App.Presentation.Charts;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartDataTableColumnLayoutTests
{
    [Fact]
    public void PlanColumns_ReducesFontBeforeCompressingLongLabels()
    {
        IReadOnlyList<IReadOnlyList<string>> rows =
        [
            ["", "* Very long series name", "* Other series"],
            ["A category", "123456789", "123"]
        ];
        var measurer = new FakeTextMeasurer(1);
        var keys = new Dictionary<int, int> { [1] = 0, [2] = 1 };
        var wide = ChartDataTableLayoutPlanner.PlanColumns(rows, keys, 800, 9, measurer);
        var narrow = ChartDataTableLayoutPlanner.PlanColumns(rows, keys, 250, 9, measurer);

        wide.FontSize.Should().Be(9);
        narrow.FontSize.Should().BeInRange(5, 9);
        narrow.FontSize.Should().BeLessThan(wide.FontSize);
        narrow.Widths.Sum().Should().BeApproximately(250, 0.001);
        narrow.Widths[1].Should().BeGreaterThan(measurer.Measure("Very long series name", null, narrow.FontSize, false, false).Width + 8);
    }

    [Fact]
    public void PlanColumns_HandlesMoreColumnsThanCanFitAtMinimumFontSize()
    {
        var layout = ChartDataTableLayoutPlanner.PlanColumns(
            [new[] { "One", "Two", "Three" }], new Dictionary<int, int>(), 12, 9, new FakeTextMeasurer());

        layout.FontSize.Should().Be(5);
        layout.Widths.Sum().Should().BeApproximately(12, 0.001);
        layout.Widths.Should().OnlyContain(width => width > 0);
    }
}
