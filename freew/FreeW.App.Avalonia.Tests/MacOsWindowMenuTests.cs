using Avalonia.Controls;
using Avalonia.Input;
using FreeW.App.Avalonia;
using FreeW.App.Localization;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsWindowMenuTests
{
    [Fact]
    public void WindowList_RefreshesForOpenedClosedAndActiveDocuments()
    {
        var first = new DocumentWindow("First");
        var second = new DocumentWindow("Second");
        var documents = new List<DocumentWindow> { first };
        DocumentWindow current = first;
        var activated = new List<DocumentWindow>();
        var menu = MainWindow.CreateMacOsWindowMenu(
            () => documents.ToArray(), w => w.Title, w => ReferenceEquals(w, current),
            activated.Add, () => { }, () => { }, () => { }, () => true);

        var firstItem = (NativeMenuItem)menu.Items[4];
        Assert.Equal("First", firstItem.Header);
        Assert.True(firstItem.IsChecked);
        var oldCommand = firstItem.Command!;

        documents.Add(second);
        current = second;
        MainWindow.RefreshMacOsWindowMenu(menu, () => documents.ToArray(), w => w.Title,
            w => ReferenceEquals(w, current), activated.Add);
        Assert.Equal(6, menu.Items.Count);
        Assert.False(((NativeMenuItem)menu.Items[4]).IsChecked);
        var secondItem = (NativeMenuItem)menu.Items[5];
        Assert.True(secondItem.IsChecked);
        secondItem.Command!.Execute(null);
        Assert.Same(second, Assert.Single(activated));

        documents.Remove(first);
        oldCommand.Execute(null); // The menu may have been open when First closed.
        Assert.Single(activated);
        MainWindow.RefreshMacOsWindowMenu(menu, () => documents.ToArray(), w => w.Title,
            w => ReferenceEquals(w, current), activated.Add);
        Assert.Equal(5, menu.Items.Count);
        Assert.Equal("Second", ((NativeMenuItem)menu.Items[4]).Header);

        documents.Clear();
        MainWindow.RefreshMacOsWindowMenu(menu, () => documents.ToArray(), w => w.Title,
            w => ReferenceEquals(w, current), activated.Add);
        Assert.Equal(3, menu.Items.Count);
    }

    [Fact]
    public void FixedActions_UseOnlyMinimizeShortcut_AndIgnoreClosedOwner()
    {
        var calls = new List<string>();
        var ownerExists = true;
        var menu = MainWindow.CreateMacOsWindowMenu<DocumentWindow>(
            () => [], w => w.Title, _ => false, _ => { },
            () => calls.Add("minimize"), () => calls.Add("new"), () => calls.Add("arrange"),
            () => ownerExists);
        var minimize = (NativeMenuItem)menu.Items[0];
        Assert.Equal(UiText.Get("MacMenu_Minimize"), minimize.Header);
        Assert.Equal(Key.M, minimize.Gesture!.Key);
        Assert.Equal(KeyModifiers.Meta, minimize.Gesture.KeyModifiers);
        Assert.Null(((NativeMenuItem)menu.Items[1]).Gesture);
        Assert.Null(((NativeMenuItem)menu.Items[2]).Gesture);

        for (var index = 0; index < 3; index++)
            ((NativeMenuItem)menu.Items[index]).Command!.Execute(null);
        Assert.Equal(new[] { "minimize", "new", "arrange" }, calls);
        ownerExists = false;
        ((NativeMenuItem)menu.Items[2]).Command!.Execute(null);
        Assert.Equal(3, calls.Count);
    }

    private sealed record DocumentWindow(string Title);
}
