using System.Runtime.CompilerServices;
using Free.Shared.AppServices;
using Free.Shared.Shell;

namespace FreeX.App.Host.Tests;

// Installs FreeX's product identity for this test assembly (mirrors Program.Main) so the
// shared storage/diagnostics helpers resolve the "FreeX"/"FREEX_DIAGNOSTICS" footprint that
// the path tests assert. Runs once on assembly load, before any test.
internal static class AppProductTestDefaults
{
    [ModuleInitializer]
    public static void Initialize()
    {
        AppProduct.Current = new AppProductIdentity("FreeX", "FREEX_DIAGNOSTICS", "FreeX");
        // The neutral backstage planners (greeting, recent-file list) now live in the shared
        // shell and resolve strings via BackstageStrings.Current; install FreeX's catalog so
        // their assertions match UiText, exactly as App.xaml.cs does at runtime.
        BackstageStrings.Current = new ResourceBackstageStrings(UiText.Get, UiText.Format);

        // A message box no test expected must not block the run on a modal window.
        HeadlessMessageBox.FallbackHandler = HeadlessMessageBox.Dismiss;

        // Windows created by these tests load and save FreeX options. Point them at a file of this
        // test run, so a test that toggles a saved option (Formula Bar, user name) neither rewrites
        // the developer's own %APPDATA%\FreeX\options.json nor leaks into the next run.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable)))
        {
            Environment.SetEnvironmentVariable(
                AppOptionsStore.OptionsPathEnvironmentVariable,
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FreeX.App.Host.Tests", $"options-{Environment.ProcessId}.json"));
        }
    }
}
