using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class ChartDialogTests
{
    [Fact]
    public void SurfaceBandMoreOptions_RoutesToTheSelectedBandDialog()
    {
        var selection = DialogSourceTestSupport.ReadHostSources("MainWindow.ChartElementSelection.cs");
        var pane = DialogSourceTestSupport.ReadHostSources("MainWindow.ChartFormatPane.cs");
        var dialog = DialogSourceTestSupport.ReadHostSources("ChartSurfaceBandFormatDialog.cs");

        selection.Should().Contain("case ChartElementFormatTarget.SurfaceBand:");
        selection.Should().Contain("new ChartSurfaceBandFormatDialog(chart, element)");
        pane.Should().Contain("OpenChartElementFormatDialog(chart, model.Element)");
        pane.Should().NotContain("model.Element.Kind != ChartElementKind.SurfaceBand");
        dialog.Should().Contain("TryPlanSurfaceBandEdits(_chart, _element, edits, out var options)");
        dialog.Should().Contain("value != row.Value");
    }
}
