using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Avalonia;

namespace FreeW.App.Avalonia.Tests;

public sealed class InsertChartDialogVisualParityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Avalonia_uses_the_Wpf_insert_chart_geometry_and_visible_action_contract()
    {
        await Session.Dispatch(() =>
        {
            var dialog = CreateDialog();
            dialog.Width.Should().Be(500);
            dialog.MinHeight.Should().Be(380);

            var buttons = dialog.GetLogicalDescendants()
                .OfType<Button>()
                .Where(button => button is not global::Avalonia.Controls.Primitives.ToggleButton)
                .ToArray();
            buttons.Select(button => AvaloniaActionLabelInspector.Inspect(button).DisplayText)
                .Should().Equal("Add series", "Remove last series", "OK", "Cancel");
            AvaloniaActionLabelInspector.Inspect(buttons.Single(button => button.IsDefault)).DisplayText
                .Should().Be("OK");
            AvaloniaActionLabelInspector.Inspect(buttons.Single(button => button.IsCancel)).DisplayText
                .Should().Be("Cancel");

            dialog.GetLogicalDescendants().OfType<ComboBox>().Should().ContainSingle();
            Field<TextBox>(dialog, "_title").Text.Should().Be("Quarterly Sales");
            ((System.Collections.ICollection)Field<object>(dialog, "_rows")).Count.Should().BeGreaterThan(0);
            Field<StackPanel>(dialog, "_rowsPanel").Children
                .OfType<Grid>()
                .Skip(1)
                .Should()
                .AllSatisfy(row => row.ContextMenu.Should().NotBeNull());
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Series_changes_preserve_existing_grid_values()
    {
        await Session.Dispatch(() =>
        {
            var dialog = CreateDialog();
            var panel = Field<StackPanel>(dialog, "_rowsPanel");
            var firstRow = panel.Children.OfType<Grid>().Skip(1).First();
            firstRow.Children.OfType<TextBox>().First().Text = "Edited category";
            panel.Children.OfType<Grid>().First().Children.OfType<TextBox>().First().Text = "Edited series";
            var change = typeof(InsertChartDialog).GetMethod("ChangeSeries", BindingFlags.Instance | BindingFlags.NonPublic)!;
            change.Invoke(dialog, [null]);
            Field<System.Collections.Generic.List<string>>(dialog, "_seriesNames").Count.Should().Be(2);
            panel.Children.OfType<Grid>().Skip(1).First().Children.OfType<TextBox>().First().Text.Should().Be("Edited category");
            var move = typeof(InsertChartDialog).GetMethod("MoveSeries", BindingFlags.Instance | BindingFlags.NonPublic)!;
            move.Invoke(dialog, [0, 1]);
            Field<System.Collections.Generic.List<string>>(dialog, "_seriesNames")[1].Should().Be("Edited series");
            move.Invoke(dialog, [1, 0]);
            change.Invoke(dialog, [1]);
            Field<System.Collections.Generic.List<string>>(dialog, "_seriesNames").Count.Should().Be(1);
            Field<System.Collections.Generic.List<string>>(dialog, "_seriesNames")[0].Should().Be("Edited series");
            panel.Children.OfType<Grid>().Skip(1).First().Children.OfType<TextBox>().First().Text.Should().Be("Edited category");
        }, CancellationToken.None);
    }

    [Fact]
    public void Visual_harness_keeps_insert_chart_in_the_shared_target_only_route()
    {
        var workspace = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        var source = File.ReadAllText(Path.Combine(
            workspace, "freew", "tools", "FreeW.DialogVisualHarness", "FreeWDialogEvidenceCatalog.cs"));

        source.Should().Contain("Pair(\"insert-chart\", \"InsertChartDialog\")");
    }

    private static InsertChartDialog CreateDialog()
    {
        var constructor = typeof(InsertChartDialog).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(FreeW.Core.Model.Chart)],
            modifiers: null);
        return (InsertChartDialog)constructor!.Invoke([null]);
    }

    private static T Field<T>(InsertChartDialog dialog, string name) where T : class =>
        (T)(typeof(InsertChartDialog).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dialog)
            ?? throw new InvalidOperationException($"Missing InsertChartDialog field {name}."));
}
