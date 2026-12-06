extern alias ProductionAvalonia;

using System.Collections;
using System.Reflection;
using Avalonia.Headless;
using Avalonia.Threading;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;
using FreeX.App.Services;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests.Parity;

/// <summary>Registration evidence from the shipping window, with all constructor stores isolated.</summary>
internal static class ShippingRibbonBindingInventory
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    public static Task<IReadOnlySet<string>> ReadRegisteredIdsAsync() => Session.Dispatch(async () =>
    {
        using var directory = new TestTemporaryDirectory("freex-shipping-ribbon-inventory-");
        var product = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        IReadOnlySet<string>? registered = null;
        try
        {
            var profile = Path.Combine(directory.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "recent-colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            AppOptionsStore.StorePath.Should().Be(Path.Combine(profile, "options.json"));
            RecentColorsStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent-colors.json"));

            window = new ShippingMainWindow([]);
            var registry = (IRibbonCommandRegistry)typeof(ShippingMainWindow)
                .GetField("_ribbonCommandRegistry", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            registered = SurfaceCatalog.RegisteredCanonicalIds(registry);
        }
        finally
        {
            try
            {
                if (window is not null)
                {
                    window.AllowCloseWithoutDirtyPromptForParityCapture();
                    window.Close();
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
                    var windows = typeof(ShippingMainWindow).GetField("WindowRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                    ((IEnumerable)windows.GetType().GetProperty("Windows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(windows)!)
                        .Cast<ShippingMainWindow>().Should().NotContain(window, "the inventory must release its owned shipping window");
                }
            }
            finally
            {
                AppProduct.Current = product;
                Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, options);
                Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, colors);
            }
        }
        return registered!;
    }, CancellationToken.None);
}

file static class ShippingRibbonInventoryWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
