extern alias ProductionAvalonia;

using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Free.Shared.AppServices;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaBackstageOpenCompletionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task OpenFromVisibleBackstage_AfterWorkbookAndRecentFileApply_DismissesBackstage() => Run(async context =>
    {
        var path = WriteWorkbook(context.Directory);
        var originalSession = GetSession(context.Window);
        var originalTitle = context.Window.Title;
        ShowOpenPane(context.Window);

        // The native picker hands this path to the same guarded production entry point. This
        // baseline retains its real loader, apply callback, and real recent-file registration.
        await OpenPathAsync(context.Window, path);
        await DrainInputAsync();

        var openedSession = GetSession(context.Window);
        openedSession.Should().NotBeSameAs(originalSession);
        openedSession.CurrentFilePath.Should().Be(path);
        var sheet = openedSession.ActiveSheet;
        var cell = sheet.GetCell(new CellAddress(sheet.Id, 1, 1));
        cell.Should().NotBeNull();
        cell!.Value.Should().Be(new TextValue("synthetic-open"));
        context.Window.Title.Should().NotBe(originalTitle).And.Contain(Path.GetFileName(path));
        GetField<bool>(context.Window, "_isOpening").Should().BeFalse();

        // Prove the protected-native MRU denial is absent before checking overlay dismissal:
        // registration must reach the actual scoped store and survive a fresh disk reload.
        var entry = context.RecentFiles.Snapshot().Should().ContainSingle().Which;
        entry.Path.Should().Be(path);
        File.Exists(context.RecentPath).Should().BeTrue();
        var persisted = RecentFilesStore.Load(context.RecentPath);
        persisted.LastLoadError.Should().BeNull();
        persisted.Snapshot().Should().ContainSingle().Which.Path.Should().Be(path);

        Backstage(context.Window).IsVisible.Should().BeFalse(
            "successful Browse completion must reveal the loaded worksheet, as the WPF apply callback does");
    });

    [Fact]
    public Task OpenFromVisibleBackstage_InvalidWorkbook_LeavesOriginalWorkbookAndBackstage() => Run(async context =>
    {
        var path = Path.Combine(context.Directory, "Invalid.xlsx");
        await File.WriteAllTextAsync(path, "synthetic invalid workbook");
        var originalSession = GetSession(context.Window);
        var originalTitle = context.Window.Title;
        ShowOpenPane(context.Window);

        await OpenPathAsync(context.Window, path);
        await DrainInputAsync();

        GetSession(context.Window).Should().BeSameAs(originalSession);
        context.Window.Title.Should().Be(originalTitle);
        context.RecentFiles.Snapshot().Should().BeEmpty();
        File.Exists(context.RecentPath).Should().BeFalse();
        GetField<bool>(context.Window, "_isOpening").Should().BeFalse();
        Backstage(context.Window).IsVisible.Should().BeTrue(
            "a pre-apply load failure must not dismiss the user's Open pane");
    });

    [Fact]
    public Task OpenFromVisibleBackstage_CancelDirtyConfirmation_LeavesOriginalWorkbookAndBackstage() => Run(async context =>
    {
        var path = WriteWorkbook(context.Directory);
        var originalSession = GetSession(context.Window);
        originalSession.AddSheet();
        originalSession.IsDirty.Should().BeTrue();
        var originalTitle = context.Window.Title;
        ShowOpenPane(context.Window);

        var openTask = OpenPathAsync(context.Window, path);
        await DrainInputAsync();
        var confirmation = context.Window.OwnedWindows.Should().ContainSingle().Which;
        GetField<bool>(context.Window, "_isOpening").Should().BeTrue();
        // Escape closes the real confirmation window synchronously; do not send a release to
        // the already-closed dialog (the existing R68 busy-state tests use this same route).
        confirmation.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await DrainInputAsync();
        await openTask;

        GetSession(context.Window).Should().BeSameAs(originalSession);
        originalSession.IsDirty.Should().BeTrue();
        context.Window.Title.Should().Be(originalTitle);
        context.RecentFiles.Snapshot().Should().BeEmpty();
        File.Exists(context.RecentPath).Should().BeFalse();
        GetField<bool>(context.Window, "_isOpening").Should().BeFalse();
        Backstage(context.Window).IsVisible.Should().BeTrue(
            "canceling before load must preserve the Open pane and the dirty workbook");
    });

    private static Task Run(Func<OpenContext, Task> test) => Session.Dispatch(async () =>
    {
        using var directory = new TestTemporaryDirectory("freex-backstage-open-");
        var originalProduct = AppProduct.Current;
        var originalOptionsPath = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var originalColorsPath = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        try
        {
            // App startup is not run by this headless host. Scope constructor-time stores as well
            // as Open's MRU store, before constructing the shipping MainWindow. An absolute test
            // product directory makes the existing Path.Combine policy resolve below our temp root.
            var profileDirectory = Path.Combine(directory.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profileDirectory, "FREEX_DIAGNOSTICS", "FreeX");
            var recentPath = Path.Combine(profileDirectory, "recent.json");
            var optionsPath = Path.Combine(profileDirectory, "options.json");
            var colorsPath = Path.Combine(profileDirectory, "recent-colors.json");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, optionsPath);
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, colorsPath);
            RecentFilesStore.DefaultStorePath.Should().Be(recentPath);
            AppOptionsStore.StorePath.Should().Be(optionsPath);
            RecentColorsStore.DefaultStorePath.Should().Be(colorsPath);

            window = new ShippingMainWindow([]);
            var recentFiles = GetField<RecentFilesStore>(window, "_recentFiles");
            GetField<string>(recentFiles, "_storePath").Should().Be(recentPath);
            recentFiles.Snapshot().Should().BeEmpty();
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            await DrainInputAsync();
            await test(new OpenContext(window, directory.Path, recentPath, recentFiles));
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
                    Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, originalOptionsPath);
                }
                finally
                {
                    Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, originalColorsPath);
                }
            }
        }
        return true;
    }, CancellationToken.None);

    private static void ShowOpenPane(ShippingMainWindow window)
    {
        GetMethod("ShowBackstageOpenPane").Invoke(window, null);
        Backstage(window).IsVisible.Should().BeTrue();
    }

    private static string WriteWorkbook(string directory)
    {
        var workbook = WorkbookFactory.Create();
        var sheet = workbook.GetSheet("Sheet1")!;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("synthetic-open"));
        var path = Path.Combine(directory, "SyntheticOpen.xlsx");
        using var stream = File.Create(path);
        new XlsxFileAdapter().Save(workbook, stream);
        return path;
    }

    private static Task OpenPathAsync(ShippingMainWindow window, string path) =>
        (Task)GetMethod("OpenWorkbookPathAsync").Invoke(window, [path, null, true])!;

    private static WorkbookSession GetSession(ShippingMainWindow window) => GetField<WorkbookSession>(window, "_session");

    private static Control Backstage(ShippingMainWindow window) => GetField<Control>(window, "_backstageOverlay");

    private static T GetField<T>(object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private static MethodInfo GetMethod(string name) =>
        typeof(ShippingMainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static async Task DrainInputAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    private sealed record OpenContext(
        ShippingMainWindow Window,
        string Directory,
        string RecentPath,
        RecentFilesStore RecentFiles);
}

file static class ShippingBackstageOpenWindowLifetime
{
    // Shipping windows omit the capture-only helper. Keep teardown compatible with the source
    // close-guard contract while suppressing the actual shipping dirty-workbook confirmation.
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window)
    {
        var field = typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The shipping window close guard was not found.");
        field.SetValue(window, true);
    }
}
