using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FluentAssertions;
using FreeX.App.Presentation.Charts.Editing;

namespace FreeX.App.Host.Tests;

public sealed class ChartComboDialogTests
{
    [Fact]
    public void ChartComboDialog_InitializesAndReadsEachSeriesIndependently()
    {
        StaTestRunner.Run(() =>
        {
            var initial = new ChartComboInput([
                new ChartComboSeriesInput(0, false, true),
                new ChartComboSeriesInput(1, true, false),
                new ChartComboSeriesInput(2, false, false)]);
            var dialog = new ChartComboDialog(initial, index => index == 1 ? "Revenue" : null);
            try
            {
                var checks = Descendants(dialog).OfType<CheckBox>()
                    .ToDictionary(AutomationProperties.GetAutomationId);
                checks.Should().HaveCount(6);
                checks["ChartComboLineCheck1"].IsChecked.Should().BeTrue();
                checks["ChartComboSecondaryCheck0"].IsChecked.Should().BeTrue();
                Descendants(dialog).OfType<TextBlock>().Select(text => text.Text).Should().Contain("Revenue");

                checks["ChartComboLineCheck0"].IsChecked = true;
                checks["ChartComboSecondaryCheck0"].IsChecked = false;
                checks["ChartComboSecondaryCheck2"].IsChecked = true;
                dialog.ReadInput().Series.Should().Equal(
                    new ChartComboSeriesInput(0, true, false),
                    new ChartComboSeriesInput(1, true, false),
                    new ChartComboSeriesInput(2, false, true));
                dialog.Result.Series.Should().Equal(initial.Series);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void ChartComboContextMenu_RoutesToTheSharedPlannerAndUndoableLayoutCommand()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.WorksheetContextMenu.cs", "MainWindow.ChartCombo.cs");
        source.Should().Contain("targetKind == WorksheetContextMenuTargetKind.Chart");
        source.Should().Contain("AddChartComboContextMenuItem(menu)");
        source.Should().Contain("item.Click += (_, _) => ShowChartComboDialog()");
        source.Should().Contain("ChartComboPlanner.Read(chart)");
        source.Should().Contain("ChartComboPlanner.Plan(dialog.Result, chart)");
        source.Should().Contain("ApplyChartLayoutDialogResult(");
        source.Should().Contain("if (dialog.ShowDialog() != true)");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
}
