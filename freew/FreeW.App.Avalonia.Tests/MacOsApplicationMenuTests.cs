using Avalonia.Input;
using FreeW.App.Localization;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsApplicationMenuTests
{
    [Fact]
    public void Settings_item_uses_localized_label_and_command_comma()
    {
        var invoked = 0;
        var item = App.CreateSettingsMenuItem(() => invoked++);

        Assert.Equal(UiText.Get("MacMenu_Settings"), item.Header);
        Assert.Equal(Key.OemComma, item.Gesture!.Key);
        Assert.Equal(KeyModifiers.Meta, item.Gesture!.KeyModifiers);
        Assert.True(item.Command!.CanExecute(null));
        item.Command!.Execute(null);
        Assert.Equal(1, invoked);
    }

    [Fact]
    public void Settings_action_resolves_the_visible_owner_when_invoked()
    {
        var main = new MenuOwner(true, false);
        var active = new MenuOwner(true, true);
        var hidden = new MenuOwner(false, true);
        var windows = new List<MenuOwner> { hidden, main };
        MenuOwner? openedFor = null;
        var item = App.CreateSettingsMenuItem(() => openedFor = App.ResolveApplicationMenuOwner(
            windows, main, window => window.Visible, window => window.Active));

        windows.Add(active);
        item.Command!.Execute(null);
        Assert.Same(active, openedFor);
        windows.Remove(active);
        item.Command!.Execute(null);
        Assert.Same(main, openedFor);
    }

    [Fact]
    public void Owner_resolution_ignores_hidden_windows_and_falls_back_to_first_visible()
    {
        var hidden = new MenuOwner(false, true);
        var first = new MenuOwner(true, false);
        var main = new MenuOwner(true, false);
        static MenuOwner? Resolve(IEnumerable<MenuOwner> windows, MenuOwner? mainWindow) =>
            App.ResolveApplicationMenuOwner(windows, mainWindow, window => window.Visible, window => window.Active);

        Assert.Same(main, Resolve([hidden, first, main], main));
        Assert.Same(first, Resolve([hidden, first], hidden));
        Assert.Null(Resolve([hidden], hidden));
        Assert.Null(Resolve([], null));
    }

    private sealed record MenuOwner(bool Visible, bool Active);
}
