using Avalonia.Controls;
using Free.Shared.AppServices;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsOpenRecentMenuTests
{
    [Fact]
    public async Task RecentMenu_RefreshesPinnedFirstWithoutMissingOrDuplicateFiles()
    {
        using var temp = new TestTemporaryDirectory("FreeW.NativeRecent-");
        var first = Path.Combine(temp.Path, "first.docx");
        var second = Path.Combine(temp.Path, "second.docx");
        var missing = Path.Combine(temp.Path, "missing.docx");
        File.WriteAllText(first, "first");
        File.WriteAllText(second, "second");
        var now = DateTimeOffset.UtcNow;
        RecentFileEntry[] entries =
        [
            new() { Path = second, LastOpened = now },
            new() { Path = first, LastOpened = now.AddDays(-1), IsPinned = true },
            new() { Path = Path.Combine(temp.Path, ".", "first.docx"), LastOpened = now },
            new() { Path = missing, LastOpened = now, IsPinned = true }
        ];

        var ran = await HeadlessUiThread.Run(() =>
        {
            var menu = new NativeMenu();
            var opened = new List<string>();
            MainWindow.RefreshMacOsOpenRecentMenu(menu, entries, opened.Add);
            var items = menu.Items.OfType<NativeMenuItem>().ToArray();
            Assert.Equal(new[] { "first.docx", "second.docx" }, items.Select(item => item.Header));
            Assert.All(items, item => Assert.Null(item.Gesture));
            items[0].Command!.Execute(null);
            items[1].Command!.Execute(null);
            Assert.Equal(new[] { first, second }, opened);

            File.Delete(first);
            MainWindow.RefreshMacOsOpenRecentMenu(menu, entries, opened.Add);
            Assert.Equal("second.docx", Assert.Single(menu.Items.OfType<NativeMenuItem>()).Header);
            File.Delete(second);
            MainWindow.RefreshMacOsOpenRecentMenu(menu, entries, opened.Add);
            var empty = Assert.Single(menu.Items.OfType<NativeMenuItem>());
            Assert.False(empty.IsEnabled);
            Assert.Null(empty.Command);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task RecentMenu_DisambiguatesEqualFileNames()
    {
        using var temp = new TestTemporaryDirectory("FreeW.NativeRecentNames-");
        var a = Path.Combine(temp.Path, "a", "same.docx");
        var b = Path.Combine(temp.Path, "b", "same.docx");
        Directory.CreateDirectory(Path.GetDirectoryName(a)!);
        Directory.CreateDirectory(Path.GetDirectoryName(b)!);
        File.WriteAllText(a, "a");
        File.WriteAllText(b, "b");
        var ran = await HeadlessUiThread.Run(() =>
        {
            var menu = new NativeMenu();
            MainWindow.RefreshMacOsOpenRecentMenu(menu,
                [new() { Path = a }, new() { Path = b }], _ => { });
            Assert.Equal(new[] { a, b }, menu.Items.OfType<NativeMenuItem>().Select(item => item.Header));
        });
        Assert.True(ran);
    }
}
