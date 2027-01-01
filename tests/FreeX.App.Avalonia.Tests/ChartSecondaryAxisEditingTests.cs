using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class ChartSecondaryAxisEditingTests
{
    [Fact]
    public void SelectedSeriesTogglePreservesImplicitSecondaryAssignments()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel
        {
            Type = ChartType.Line,
            DataRange = new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse("D4", sheet.Id)),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            ShowSecondaryAxis = true,
            SecondaryAxisSeriesIndexes = []
        };

        var removed = ChartQuickCommandPlanner.PlanSecondaryAxisForSeries(chart, 1);
        Assert.True(removed.ShowSecondaryAxis);
        Assert.Equal(new[] { 2 }, removed.SecondaryAxisSeriesIndexes);
        var added = ChartQuickCommandPlanner.PlanSecondaryAxisForSeries(chart, 0);
        Assert.Equal(new[] { 0, 1, 2 }, added.SecondaryAxisSeriesIndexes);

        chart.ShowSecondaryAxis = false;
        chart.SecondaryAxisSeriesIndexes = [2];
        var enabled = ChartQuickCommandPlanner.PlanSecondaryAxisForSeries(chart, 0);
        Assert.Equal(new[] { 0 }, enabled.SecondaryAxisSeriesIndexes);
    }
}
