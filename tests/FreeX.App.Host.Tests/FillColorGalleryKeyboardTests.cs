using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed class FillColorGalleryKeyboardTests
{
    [Fact]
    public void KeyboardNavigation_TraversesGridAndFooterAndInvokesTheSelectedAction()
    {
        StaTestRunner.Run(() =>
        {
            var menu = new ContextMenu();
            CellColorSwatch? selected = null;
            var selections = 0;
            var more = 0;
            FillColorGalleryBuilder.Populate(menu, WorkbookTheme.Office, swatch =>
            {
                selected = swatch;
                selections++;
            }, (_, _) => more++, new CellColor(255, 255, 0));
            var navigation = menu.Tag.Should().BeOfType<FillColorGalleryKeyboardNavigation>().Subject;
            navigation.CurrentIndex.Should().Be(63);

            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Up).Should().BeTrue();
            navigation.CurrentIndex.Should().Be(53);
            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Down).Should().BeTrue();
            navigation.CurrentIndex.Should().Be(63);
            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Down).Should().BeTrue();
            navigation.CurrentIndex.Should().Be(70);
            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Up).Should().BeTrue();
            navigation.CurrentIndex.Should().Be(63);

            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Home).Should().BeTrue();
            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Right).Should().BeTrue();
            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Down).Should().BeTrue();
            navigation.CurrentIndex.Should().Be(11);
            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Enter).Should().BeTrue();
            selected.Should().Be(CellColorPalettePlanner.BuildThemePalette(WorkbookTheme.Office)[1].Shades[1]);
            selections.Should().Be(1);

            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.End).Should().BeTrue();
            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Space).Should().BeTrue();
            more.Should().Be(1);
            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Up).Should().BeTrue();
            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Enter).Should().BeTrue();
            selected.Should().BeNull();
            selections.Should().Be(2);
            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Escape).Should().BeFalse();
        });
    }

    [Fact]
    public void RebuildingGallery_ReplacesNavigationAndKeepsThemeSelectionIdentity()
    {
        StaTestRunner.Run(() =>
        {
            var menu = new ContextMenu();
            var swatch = CellColorPalettePlanner.BuildThemePalette(WorkbookTheme.Office)[4].Shades[2];
            FillColorGalleryBuilder.Populate(menu, WorkbookTheme.Office, _ => { }, (_, _) => { });
            var previous = menu.Tag;
            CellColorSwatch? selected = null;
            FillColorGalleryBuilder.Populate(menu, WorkbookTheme.Office, value => selected = value, (_, _) => { },
                swatch.Color, swatch.ThemeColor);

            menu.Tag.Should().NotBeSameAs(previous);
            menu.Tag.Should().BeOfType<FillColorGalleryKeyboardNavigation>().Subject.CurrentIndex.Should().Be(24);
            FillColorGalleryKeyboardNavigation.TryHandleKey(menu, Key.Enter).Should().BeTrue();
            selected.Should().Be(swatch);
        });
    }
}
