using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FreeX.App.Host;
using FreeX.App.Services;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class OptionsDialogSourceTests
{
    [Fact]
    public void OptionsDialog_ControlTabCyclesCategoriesAndUpdatesTheVisiblePanel()
    {
        StaTestRunner.Run(() =>
        {
            var dialog = new OptionsDialog(new AppOptions());
            try
            {
                var categories = GetControl<ListBox>(dialog, "TabList");
                var general = GetControl<StackPanel>(dialog, "PanelGeneral");
                var formulas = GetControl<StackPanel>(dialog, "PanelFormulas");
                categories.SelectedIndex.Should().Be(0);

                dialog.TryHandleCategoryShortcut(Key.Tab, ModifierKeys.Control).Should().BeTrue();
                categories.SelectedIndex.Should().Be(1);
                general.Visibility.Should().Be(Visibility.Collapsed);
                formulas.Visibility.Should().Be(Visibility.Visible);

                dialog.TryHandleCategoryShortcut(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift).Should().BeTrue();
                categories.SelectedIndex.Should().Be(0);
                dialog.TryHandleCategoryShortcut(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift).Should().BeTrue();
                categories.SelectedIndex.Should().Be(categories.Items.Count - 1);
                dialog.TryHandleCategoryShortcut(Key.Tab, ModifierKeys.Control).Should().BeTrue();
                categories.SelectedIndex.Should().Be(0);

                dialog.TryHandleCategoryShortcut(Key.Tab, ModifierKeys.None).Should().BeFalse();
                dialog.TryHandleCategoryShortcut(Key.Tab, ModifierKeys.Shift).Should().BeFalse();
                dialog.TryHandleCategoryShortcut(Key.Tab, ModifierKeys.Control | ModifierKeys.Alt).Should().BeFalse();
                dialog.TryHandleCategoryShortcut(Key.Enter, ModifierKeys.Control).Should().BeFalse();
                categories.SelectedIndex.Should().Be(0);
            }
            finally
            {
                dialog.Close();
            }
        });
    }
}
