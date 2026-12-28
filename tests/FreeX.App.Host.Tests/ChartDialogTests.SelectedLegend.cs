using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class ChartDialogTests
{
    [Fact]
    public void SelectedLegendMoreOptions_OpensLegendOnlyAndPlansOnlyLegendChanges()
    {
        var selection = DialogSourceTestSupport.ReadHostSources("MainWindow.ChartElementSelection.cs");
        var dialog = DialogSourceTestSupport.ReadHostSources("ChartFormatDialogs.cs");

        selection.Should().Contain("if (element.Kind == ChartElementKind.Legend)");
        selection.Should().Contain("new ChartAreaLegendDialog(chart, legendOnly: true)");
        selection.Should().Contain("ChartAreaFormatPlanner.PlanLegend(chart, dialog.Result)");
        dialog.Should().Contain("if (!_legendOnly)");
        dialog.Should().Contain("Keyboard.Focus(_legendPositionBox)");
    }
}
