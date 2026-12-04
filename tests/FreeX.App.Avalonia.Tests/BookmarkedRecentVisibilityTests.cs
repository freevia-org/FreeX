extern alias ProductionAvalonia;

using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class BookmarkedRecentVisibilityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task NativeRecent_SettledUnscopedFalse_BookmarkedAvailabilityRemainsSelectable() => Run(context =>
    {
        var menu = CreateRecentMenu(context.Window);
        FindMenuItem(menu, context.MissingPath).Should().BeNull("ordinary missing paths still use the existence filter");
        FindMenuItem(menu, context.PinnedPath).Should().BeNull("the native menu's existing path-only missing policy is unchanged");
        AssertRecentStoreUnchanged(context);

        var item = FindMenuItem(menu, context.BookmarkedPath);
        item.Should().NotBeNull(
            "an unscoped false probe does not resolve a stored bookmark's availability; the entry must remain reachable for scoped Open");
        item!.IsEnabled.Should().BeTrue();
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BackstageRecent_SettledUnscopedFalse_BookmarkedAvailabilityRemainsSelectable(bool openPane) => Run(async context =>
    {
        await ShowPane(context.Window, openPane);
        FindRecentButton(context.Window, context.MissingPath).Should().BeNull();
        AssertRecentStoreUnchanged(context);

        var button = FindRecentButton(context.Window, context.BookmarkedPath);
        button.Should().NotBeNull(
            "a persisted bookmark must be offered for a scoped availability check rather than hidden by an unscoped false probe");
        button!.IsEnabled.Should().BeTrue();
    });

    [Fact]
    public Task NativeRecent_PathOnlyMissingControls_RemainFiltered() => Run(context =>
    {
        var menu = CreateRecentMenu(context.Window);
        FindMenuItem(menu, context.MissingPath).Should().BeNull();
        FindMenuItem(menu, context.PinnedPath).Should().BeNull();
        AssertRecentStoreUnchanged(context);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BackstageRecent_PathOnlyMissingControl_RemainsFiltered(bool openPane) => Run(async context =>
    {
        await ShowPane(context.Window, openPane);
        FindRecentButton(context.Window, context.MissingPath).Should().BeNull();
        AssertRecentStoreUnchanged(context);
    });

    [Fact]
    public Task BackstagePinned_PathOnlyMissingControl_RemainsReachableForUnpinOrRemove() => Run(async context =>
    {
        await ShowPane(context.Window, openPane: false);
        var pinnedTab = context.Window.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetAutomationId(button) == "SsPinnedTabButton");
        pinnedTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Layout(context.Window);

        var pinned = FindRecentButton(context.Window, context.PinnedPath);
        pinned.Should().NotBeNull("the existing pinned-entry exception must remain intact");
        pinned!.IsEnabled.Should().BeTrue();
        AssertRecentStoreUnchanged(context);
    });

    private static Task Run(Func<VisibilityContext, Task> test) => Session.Dispatch(async () =>
    {
        using var directory = new TestTemporaryDirectory("freex-bookmarked-recent-");
        var originalProduct = AppProduct.Current;
        var originalOptions = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var originalColors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        try
        {
            var profile = Path.Combine(directory.Path, "profile");
            var recentPath = Path.Combine(profile, "recent.json");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "recent-colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(recentPath);
            AppOptionsStore.StorePath.Should().Be(Path.Combine(profile, "options.json"));
            RecentColorsStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent-colors.json"));
            window = new ShippingMainWindow([]);
            var store = GetField<RecentFilesStore>(window, "_recentFiles");
            GetField<string>(store, "_storePath").Should().Be(recentPath);
            store.Snapshot().Should().BeEmpty();

            var bookmarked = WriteWorkbook(directory.Path);
            var missing = Path.Combine(directory.Path, "PathOnlyMissing.fxl");
            var pinned = Path.Combine(directory.Path, "PinnedMissing.fxl");
            store.AddOrUpdate(bookmarked, new WorkbookFileAccessIdentity(
                bookmarked, "macos-security-scoped-bookmark", "synthetic-bookmark-token"));
            store.AddOrUpdate(missing);
            store.AddOrUpdate(pinned);
            store.Pin(pinned);

            // A controlled false result models availability unknown until scoped Open. The token
            // is synthetic: these tests neither resolve a native bookmark nor prove an OS grant.
            // Seed after construction so the original constructor cache never probes these entries.
            var paths = new[] { bookmarked, missing, pinned };
            var remaining = paths.Length;
            var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cache = new RecentFilePathExistenceCache(probe: _ => false, onProbed: _ =>
            {
                if (Interlocked.Decrement(ref remaining) == 0)
                    completed.TrySetResult(true);
            });
            Field("_recentFilePathExistenceCache").SetValue(window, cache);
            foreach (var path in paths)
                cache.Exists(path).Should().BeTrue("the first result is the cache's optimistic default");
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            foreach (var path in paths)
                cache.Exists(path).Should().BeFalse("the controlled probe must be settled before UI projection");

            window.Show();
            await Layout(window);
            await test(new VisibilityContext(window, recentPath, bookmarked, missing, pinned));
        }
        finally
        {
            try
            {
                if (window is not null)
                {
                    try
                    {
                        foreach (var owned in window.OwnedWindows.ToArray())
                            owned.Close();
                    }
                    finally
                    {
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                        await DrainInputAsync();
                    }
                }
            }
            finally
            {
                AppProduct.Current = originalProduct;
                try
                {
                    Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, originalOptions);
                }
                finally
                {
                    Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, originalColors);
                }
            }
        }
        return true;
    }, CancellationToken.None);

    private static void AssertRecentStoreUnchanged(VisibilityContext context)
    {
        var persisted = RecentFilesStore.Load(context.RecentPath);
        persisted.LastLoadError.Should().BeNull();
        var entries = persisted.Snapshot();
        entries.Should().HaveCount(3, "UI filtering must not be confused with persisted MRU deletion");
        var identity = entries.Single(entry => entry.Path == context.BookmarkedPath).FileAccessIdentity;
        identity.Should().NotBeNull();
        identity!.HasBookmark.Should().BeTrue();
        identity.BookmarkKind.Should().Be("macos-security-scoped-bookmark");
        identity.BookmarkPayload.Should().Be("synthetic-bookmark-token");
        entries.Single(entry => entry.Path == context.MissingPath).FileAccessIdentity.Should().BeNull();
        entries.Single(entry => entry.Path == context.PinnedPath).IsPinned.Should().BeTrue();
    }

    private static NativeMenu CreateRecentMenu(ShippingMainWindow window) =>
        (NativeMenu)Method("CreateNativeOpenRecentMenu").Invoke(window, [true])!;

    private static NativeMenuItem? FindMenuItem(NativeMenu menu, string path) =>
        menu.Items.OfType<NativeMenuItem>().SingleOrDefault(item =>
            item.Header?.ToString()?.Contains(Path.GetFileName(path), StringComparison.Ordinal) == true);

    private static Button? FindRecentButton(ShippingMainWindow window, string path) =>
        window.GetVisualDescendants().OfType<Button>().SingleOrDefault(button =>
            AutomationProperties.GetAutomationId(button) == "BackstageRecentFileButton" &&
            string.Equals(ToolTip.GetTip(button)?.ToString(), path, StringComparison.Ordinal));

    private static async Task ShowPane(ShippingMainWindow window, bool openPane)
    {
        Method(openPane ? "ShowBackstageOpenPane" : "ShowBackstageOverlay").Invoke(window, null);
        GetField<Control>(window, "_backstageOverlay").IsVisible.Should().BeTrue();
        await Layout(window);
    }

    private static async Task Layout(ShippingMainWindow window)
    {
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        window.UpdateLayout();
        await DrainInputAsync();
    }

    private static async Task DrainInputAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    private static string WriteWorkbook(string directory)
    {
        var workbook = WorkbookFactory.Create();
        var sheet = workbook.GetSheet("Sheet1")!;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("synthetic-recent"));
        var path = Path.Combine(directory, "Bookmarked.fxl");
        using var stream = File.Create(path);
        new NativeJsonAdapter().Save(workbook, stream);
        return path;
    }

    private static T GetField<T>(object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private static FieldInfo Field(string name) =>
        typeof(ShippingMainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static MethodInfo Method(string name) =>
        typeof(ShippingMainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private sealed record VisibilityContext(
        ShippingMainWindow Window, string RecentPath, string BookmarkedPath, string MissingPath, string PinnedPath);
}

file static class ShippingRecentVisibilityWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window)
    {
        var field = typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The shipping window close guard was not found.");
        field.SetValue(window, true);
    }
}
