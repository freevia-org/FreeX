using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed class FillColorGalleryTests
{
    [Fact]
    public void Gallery_ImmediatelyAppliesThemeAndStandardSwatchesOrClearsFill()
    {
        StaTestRunner.Run(() =>
        {
            var menu = new ContextMenu();
            CellColorSwatch? selected = null;
            var selections = 0;
            FillColorGalleryBuilder.Populate(menu, WorkbookTheme.Office, swatch =>
            {
                selected = swatch;
                selections++;
            }, (_, _) => { });

            var palette = ((MenuItem)menu.Items[0]).Header.Should().BeOfType<StackPanel>().Subject;
            var themeGrid = palette.Children[1].Should().BeOfType<UniformGrid>().Subject;
            var standardGrid = palette.Children[3].Should().BeOfType<UniformGrid>().Subject;
            themeGrid.Columns.Should().Be(10);
            themeGrid.Children.Count.Should().Be(60);
            standardGrid.Children.Count.Should().Be(10);

            ((Button)themeGrid.Children[4]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            selected.Should().Be(CellColorPalettePlanner.BuildThemePalette(WorkbookTheme.Office)[4].Shades[0]);
            selected!.ThemeColor.Should().NotBeNull();

            ((Button)standardGrid.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            selected.Should().Be(CellColorPalettePlanner.BuildStandardSwatches()[0]);
            selected!.ThemeColor.Should().BeNull();

            ((MenuItem)menu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            selected.Should().BeNull();
            selections.Should().Be(3);
        });
    }

    [Fact]
    public void Gallery_MoreColorsInvokesPickerWithoutApplyingASwatch()
    {
        StaTestRunner.Run(() =>
        {
            var menu = new ContextMenu();
            var applied = false;
            var picker = false;
            FillColorGalleryBuilder.Populate(menu, WorkbookTheme.Office, _ => applied = true, (_, _) => picker = true);
            ((MenuItem)menu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            picker.Should().BeTrue();
            applied.Should().BeFalse();
        });
    }
}
