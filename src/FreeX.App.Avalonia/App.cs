using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;
using FreeX.App.Localization;
using FreeX.App.Services;
using FreeX.App.Services.Updates;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using Free.Shared.Theme;
using Free.Shared.Theme.Avalonia;

namespace FreeX.App.Avalonia;

public sealed partial class App : Application
{
    private const string ApplicationTitle = "FreeX";

    public App()
    {
        // Native backends read the name after application setup, before framework completion.
        // Setting it later leaves macOS's app/quit menu named "Avalonia Application".
        Name = ApplicationTitle;
        // The macOS native exporter reads the application menu right after setup; without one it
        // installs Avalonia's own "About Avalonia" item. Other backends ignore this menu.
        InstallMacOsApplicationMenu();
    }

    public static IReadOnlyList<string> StartupArguments { get; set; } = [];

    internal static Func<WorkbookSessionFactory, double, double, bool, WorkbookSession>?
        ExternalStartupSessionFactory { get; set; }

    internal static Action<MainWindow, LocalAppDiagnostics?>? ExternalStartupCoordinator { get; set; }

    internal static Func<AppOptions>? ExternalOptionsFixtureFactory { get; set; }

    /// <summary>
    /// Capture/validation-only replacement for the product identity, so a harness run keeps its
    /// recovery snapshots, recent files and options out of the user's real FreeX folder.
    /// </summary>
    internal static AppProductIdentity? ExternalProductIdentity { get; set; }

    internal static LocalAppDiagnostics? Diagnostics { get; set; }

    /// <summary>
    /// The active brand theme selected at startup (default: <see cref="BrandThemes.FreeX"/>).
    /// Stored so that tests and diagnostics can verify the selected palette.
    /// </summary>
    internal static Theme ActiveTheme { get; private set; } = BrandThemes.FreeX;

    public override void OnFrameworkInitializationCompleted()
    {
        // Install FreeX's product identity before any shared storage helper resolves a path
        // (settings, recent files, autosave, diagnostics) — mirrors the WPF host/Program.cs's
        // Main(), which sets this before WPF's App runs. Without it, AppProduct.Current stays at
        // its neutral "FreeApp" default and autosave/recovery below would read/write under the
        // wrong app-data folder. This must run before `new MainWindow(...)` below, since
        // MainWindow's field initializers (e.g. RecentFilesStore.Load()) already read storage
        // paths derived from AppProduct.Current.
        AppProduct.Current = ExternalProductIdentity ?? FreeXApplicationStartupDescriptor.ProductIdentity;

        // Route the shared shell's OK/Cancel button text and generic message-box titles
        // (AvaloniaDialogButtonRowFactory.CreateOkCancel, AvaloniaUserMessageDialog) through
        // FreeX's own localized resource catalog instead of the shared shell's neutral-English
        // ShellStrings.Current default — mirrors the WPF host's
        // AppLocalization.Bootstrap.InstallSharedSeams() (App.xaml.cs). Must run before any
        // window/dialog can be shown, so it goes first, ahead of even the brand theme setup below.
        AvaloniaAppLocalizationBootstrap.InstallSharedSeams(UiText.Get, UiText.Format, UiText.CreateAutomationName);

        // r189: apply the persisted application language, as the WPF host does in App.xaml.cs. The
        // Options dialog on this platform offers the field and shows a restart notice, so without
        // this the app promised a restart would change a setting nothing read.
        // "System default" follows the Mac's preferred-language order (System Settings > Language &
        // Region, or the per-app language), not .NET's CurrentUICulture, which macOS .NET derives
        // from the Region setting: English-first with a German region showed a German UI. No-op
        // on Windows/Linux, where the preferred list is empty.
        var systemUiCulture = AppLanguageCatalog.ResolvePreferredSystemCulture(
            MacOsPreferredLanguages.Read(),
            CultureInfo.CurrentUICulture);
        AvaloniaAppLocalizationBootstrap.ApplyAppLanguage(
            new FreeXOptionsRuntimeSession().LiveOptions.AppLanguage,
            name => AppLanguageCatalog.ResolveCulture(name, systemUiCulture),
            systemUiCulture);

        // ThemeVariant.Default (not a hardcoded Light) lets Avalonia's FluentTheme resolve each
        // control's actual variant from the platform's live color-scheme preference (OS-wide
        // dark-mode/high-contrast) instead of ignoring it (r139 avalonia-hardcoded-light-theme).
        // Mirrors the identical fix in the shared SisterAvaloniaAppBootstrap.Initialize used by
        // FreeW/FreeP -- FreeX duplicates the theme-variant assignment here instead of routing
        // through it.
        RequestedThemeVariant = ThemeVariant.Default;
        Styles.Add(new FluentTheme());

        // App-wide compact dialog control styles: override Avalonia Fluent's oversized defaults for
        // CheckBox, RadioButton, TabItem, and ListBox/ListBoxItem to match the WPF shell's compact look.
        // Applied AFTER FluentTheme so they override its defaults.  The ribbon's own TabControl.Styles
        // block (AvaloniaRibbonRenderer.ApplyRibbonTheme) is a local style collection with higher
        // priority than application-level styles, so it is unaffected by this block.
        foreach (var style in DialogControlStyles.Build())
            Styles.Add(style);

        // FreeX's WPF dialogs caption every group box in ordinary text ink, not the accent.
        AvaloniaCompactDialogChrome.DefaultGroupBoxCaptionBrush = global::Avalonia.Media.Brushes.Black;

        // FreeX's WPF dialogs use the native control look throughout: one push-button style,
        // 12 px text, the system selection colours. Installed for dialog windows only.
        DialogWindowDefaults.Install();

        // macOS only (empty elsewhere): context menus and menu flyouts otherwise fall back to the
        // platform default face instead of the chain the ribbon and dialogs resolve to.
        foreach (var style in AvaloniaCompactDialogChrome.BuildPlatformMenuFontStyles())
            Styles.Add(style);

        // WPF-shaped control chrome for every code-built dialog: square corners (Fluent rounds
        // buttons, text boxes and combo boxes by 3-4px; newer dialogs already zero it per control)
        // and a disabled text box that stays white with a pale border instead of Fluent's solid
        // grey slab. Application.Resources wins over the FluentTheme dictionaries for these keys.
        Resources["ControlCornerRadius"] = new CornerRadius(0);
        Resources["TextControlBackgroundDisabled"] = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(255, 255, 255));
        // WPF's disabled push button: #F4F4F4 face, #ADB2B5 border, #838383 text (Fluent paints a
        // mid-grey slab with no border).
        Resources["ButtonBackgroundDisabled"] = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(244, 244, 244));
        Resources["ButtonBorderBrushDisabled"] = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(173, 178, 181));
        Resources["ButtonForegroundDisabled"] = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(131, 131, 131));
        Resources["TextControlBorderBrushDisabled"] =new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(217, 217, 217));

        // Select the active brand theme and register token brushes into Application.Resources
        // so that chrome surfaces can look them up by key.  FREEX_THEME=midnight swaps in the
        // alternate palette; otherwise the default FreeX palette applies (values are identical
        // to the existing inline colors so the default appearance is unchanged).
        FreeXApplicationStartupDescriptor.Theme.Apply(
            System.Environment.GetEnvironmentVariable,
            theme => ActiveTheme = theme,
            (theme, resourceKeyPrefix) =>
                Resources.MergedDictionaries.Add(
                    AvaloniaThemeApplier.BuildResources(theme, resourceKeyPrefix)));

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Register the process-wide crash hooks BEFORE constructing the window. Window
            // construction is itself a crash site (it builds the whole shell), and a fault there used
            // to happen with no handler installed, so no emergency snapshot ran for work in flight.
            // TryEmergencySnapshots is static and simply finds no coordinator to snapshot when one has
            // not attached yet, so registering this early is safe.
            AppCrashHandlers.Register(
                recordCrash: (exception, source) => Diagnostics?.RecordCrash(exception, source),
                subscribeDispatcher: handler =>
                    Dispatcher.UIThread.UnhandledException += (_, args) =>
                        args.Handled = AppCrashHandlers.HandleDispatcherException(args.Exception, handler),
                onAfterFault: AvaloniaAutosaveCoordinator.TryEmergencySnapshots);

            var mainWindow = new MainWindow(StartupArguments, deferStartupFileOpen: true);
            desktop.MainWindow = mainWindow;

            // R133-avalonia-multi-file-startup-args: the MainWindow ctor above defers opening any
            // startup-argument file into the primary window -- real Excel opens every file argument,
            // each in its own window, e.g. when multiple files are dragged onto the taskbar icon in
            // one launch (the OS delivers that as one process launch with multiple path arguments).
            // That full plan -- the first resolvable path into this primary window, every remaining
            // one into a brand-new window -- is realized once, below, by CompleteStartupAsync's call
            // to StartupFileOpenPlanner.Plan(StartupArguments, ...), mirroring the WPF host's single
            // App.xaml.cs plan-and-open pass. Do not also open the additional paths here: this method
            // used to run its own separate pass over StartupArguments first (via a loader helper
            // that returned every openable path past the first), which opened every one of those
            // paths a second time once CompleteStartupAsync's plan ran on the very same (unfiltered)
            // StartupArguments list -- two unsynchronized windows editing the same file.

            Diagnostics?.RecordEvent("app_ready", new Dictionary<string, string?>
            {
                ["source"] = "avalonia",
                ["scope"] = "app",
                ["status"] = "ready"
            });

            // Self-update is best-effort: when the app is not Velopack-installed the service
            // degrades to Unavailable and the indicator simply never appears. Mac App Store
            // builds never self-update; the store owns updates.
            var updateService = UpdateFeed.CreateForCurrentChannel(
                AppHelpInfo.ReleaseChannel,
                AppHelpInfo.LatestReleaseUrl,
                AppHelpInfo.HelpUrl);
            mainWindow.AttachUpdateService(updateService);

            // Autosave / crash-recovery: mirrors the WPF host/App.xaml.cs's snapshot-store +
            // crash-handler + periodic-timer wiring so a Linux/macOS session gets the same
            // data-loss protection as Windows: periodic best-effort snapshotting of the live
            // session while dirty, an emergency snapshot on crash, startup recovery of any
            // snapshot left behind by a crashed previous launch, and snapshot cleanup on both a
            // clean save and a normal window close.
            var snapshotStore = AutosaveSnapshotStore.CreateDefault(PlatformApplicationDataPathProvider.LocalInstance);
            var autosaveCoordinator = new AvaloniaAutosaveCoordinator(mainWindow, snapshotStore);
            mainWindow.AttachAutosaveCoordinator(autosaveCoordinator);
            // Crash hooks were registered above, before the window was constructed.
            autosaveCoordinator.Start();
            mainWindow.Closed += (_, _) => autosaveCoordinator.OnWindowClosed();

            // Startup recovery must run after the window is visible (it hosts the confirmation
            // dialog), so defer it to the next UI-thread dispatch rather than running inline here.
            Dispatcher.UIThread.Post(() => _ = CompleteStartupAsync(mainWindow, snapshotStore, StartupArguments));

            if (this.TryGetFeature<IActivatableLifetime>() is { } activatableLifetime)
                activatableLifetime.Activated += (_, args) => _ = OnActivatedAsync(args);

            ExternalStartupCoordinator?.Invoke(mainWindow, Diagnostics);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task CompleteStartupAsync(
        MainWindow mainWindow,
        AutosaveSnapshotStore snapshotStore,
        IReadOnlyList<string> startupArguments)
    {
        try
        {
            var recoveryAccepted = await OfferStartupRecoveryAsync(mainWindow, snapshotStore);
            var startupFilePlan = StartupFileOpenPlanner.Plan(startupArguments, recoveryAccepted);

            foreach (var entry in startupFilePlan.Entries)
            {
                var targetWindow = entry.OpenInNewWindow
                    ? OpenIndependentWindow()
                    : mainWindow;
                await targetWindow.OpenStartupFileAsync(entry.Path);
            }

            if (startupFilePlan.ShouldReportMissingPath)
                mainWindow.ReportStartupFileNotFound(startupFilePlan.FirstMissingPath!);
        }
        catch (OperationCanceledException)
        {
            Diagnostics?.RecordEvent("startup_open_canceled", new Dictionary<string, string?>
            {
                ["source"] = "avalonia",
                ["scope"] = "startup",
                ["status"] = "canceled"
            });
        }
        catch (Exception ex)
        {
            Diagnostics?.RecordEvent("startup_open_failed", new Dictionary<string, string?>
            {
                ["source"] = "avalonia",
                ["scope"] = "startup",
                ["status"] = "error",
                ["reason"] = ex.GetType().Name
            });
        }
    }

    // Wraps the fire-and-forget activation handler so an exception cannot escape an async-void
    // event handler and tear the process down; failures are routed to diagnostics instead.
    private static async Task OnActivatedAsync(ActivatedEventArgs args)
    {
        try
        {
            if (args is FileActivatedEventArgs { Kind: ActivationKind.File } fileArgs)
                await OpenNativeActivatedFilesAsync(fileArgs.Files);
            else if (args.Kind == ActivationKind.Reopen)
                ActivateNativeWorkbookWindow();
        }
        catch (Exception ex)
        {
            Diagnostics?.RecordEvent("activation_failed", new Dictionary<string, string?>
            {
                ["source"] = "avalonia",
                ["scope"] = "activation",
                ["status"] = "error",
                ["reason"] = ex.GetType().Name
            });
        }
    }

    internal static MainWindow ActivateNativeWorkbookWindow() =>
        MainWindow.ActivateRegisteredWorkbookWindow() ?? OpenIndependentWindow();

    internal static async Task OpenNativeActivatedFilesAsync(IReadOnlyList<IStorageItem> files)
    {
        if (files.Count == 0)
            return;

        // The original startup window can have closed while sibling workbook views remain.
        // Resolve the target when AppKit delivers the request, never retain that old instance.
        // File activation is an external document open. Inspect the current window without
        // focusing its worksheet or settling an editor in an existing document.
        var target = MainWindow.FindRegisteredWorkbookWindow() ?? CreateIndependentWindow(show: false);
        var openableFiles = target.ResolveNativeActivatedFiles(files);
        if (openableFiles.Count == 0)
        {
            target.ActivateForNativeWorkbookOpen();
            await target.OpenActivatedFilesAsync(files);
            return;
        }

        await OpenFilesInIndependentWindowsAsync(target, openableFiles);
    }

    internal static async Task OpenFilesInIndependentWindowsAsync(
        MainWindow target, IReadOnlyList<IStorageItem> openableFiles)
    {
        for (var index = 0; index < openableFiles.Count; index++)
        {
            var reusePlaceholder = index == 0 && target.CanReuseStartupPlaceholderForNativeActivation;
            var window = reusePlaceholder ? target : CreateIndependentWindow(show: false);
            // Identity/bookmark creation can await before the normal Open busy flag is set.
            // Reserve every selected window so another native request gets its own document.
            window.BeginNativeFileActivation();
            try
            {
                window.ActivateForNativeWorkbookOpen();
                // Retain the actual storage item: on macOS its bookmark grants subsequent access.
                await window.OpenActivatedFilesAsync([openableFiles[index]]);
            }
            finally
            {
                window.EndNativeFileActivation();
            }
        }
    }

    /// <summary>
    /// Checks for crash-recovery snapshots from previous (now-dead) sessions and offers each one
    /// individually, loading accepted candidates into live windows. Mirrors
    /// <c>the WPF host.App.xaml.cs</c>'s <c>OfferStartupRecovery</c>: candidates are first collapsed
    /// by <see cref="AutosaveRecoveryCandidateProcessor"/> so that multiple autosave snapshots which all
    /// belong to the SAME underlying document (e.g. "New Window" siblings over one shared
    /// <c>WorkbookSession</c> — see <c>MainWindow.WindowManagement.cs</c>'s <c>NewWindow()</c>, which
    /// gives every sibling its own <see cref="AvaloniaAutosaveCoordinator"/> and therefore its own
    /// snapshot file) collapse to a single, newest-per-document candidate. What remains after that
    /// are provably INDEPENDENT documents (different <c>Workbook.Id</c>/<see cref="AutosaveSidecar.DocumentId"/>),
    /// e.g. a sibling window that was detached via File &gt; Open or File &gt; New
    /// (<c>MainWindow.cs</c>'s <c>ReplaceSession</c> call sites) before the crash — each of those is
    /// offered on its own, never silently discarded in favor of another. Candidates whose original
    /// on-disk file was saved more recently than the snapshot is then dropped by the same processor,
    /// so recovery never offers to silently
    /// overwrite a newer manual save with stale snapshot content (R120, porting the WPF host's
    /// R74-services-autosave-recovery-4-1 fix). The first accepted candidate
    /// is restored into <paramref name="mainWindow"/>; any further accepted candidates are restored
    /// into freshly opened windows so accepting more than one recovery never overwrites another.
    /// Declined candidates are retired; a failed restore keeps its snapshot. Must never throw —
    /// startup recovery is best-effort and must not affect normal startup.
    /// </summary>
    private static async Task<bool> OfferStartupRecoveryAsync(MainWindow mainWindow, AutosaveSnapshotStore snapshotStore)
    {
        var host = new StartupRecoveryWorkflowHost<MainWindow>(
            PrimaryTarget: mainWindow,
            OfferAsync: async (offer, _) => await mainWindow.ShowRecoveryPromptAsync(
                UiText.Format(offer.PromptKey, offer.PromptArguments),
                UiText.Get(offer.TitleKey)),
            CreateAdditionalTargetAsync: _ => ValueTask.FromResult(OpenRecoveryWindow()),
            RestoreAsync: (target, candidate, _) => target.LoadRecoveryCandidateAsync(candidate),
            ExecuteRestoreAsync: (operation, _) => new ValueTask(operation()),
            DeleteCandidate: AutosaveSnapshotStore.DeleteCandidate);

        return await StartupRecoveryWorkflow.RunAsync(snapshotStore, host);
    }

    /// <summary>
    /// Opens a brand-new, independent <see cref="MainWindow"/> (its own fresh default session, NOT
    /// a shared sibling view) to host a subsequent accepted recovery candidate, wiring its autosave
    /// coordinator exactly like <c>MainWindow.WindowManagement.cs</c>'s <c>NewWindow()</c> /
    /// <see cref="OnFrameworkInitializationCompleted"/> already do for every other live window.
    /// </summary>
    private static MainWindow OpenRecoveryWindow() => OpenIndependentWindow();

    private static MainWindow OpenIndependentWindow() => CreateIndependentWindow(show: true);

    /// <summary>Opens a new, independent workbook window (Data Analysis "New Workbook" output).</summary>
    internal static MainWindow OpenNewDocumentWindow() => CreateIndependentWindow(show: true);

    private static MainWindow CreateIndependentWindow(bool show)
    {
        var window = new MainWindow([], deferStartupFileOpen: true);
        var snapshotStore = AutosaveSnapshotStore.CreateDefault(PlatformApplicationDataPathProvider.LocalInstance);
        var autosaveCoordinator = new AvaloniaAutosaveCoordinator(window, snapshotStore);
        window.AttachAutosaveCoordinator(autosaveCoordinator);
        window.Closed += (_, _) => autosaveCoordinator.OnWindowClosed();
        autosaveCoordinator.Start();
        if (show)
        {
            window.Show();
            window.Activate();
        }
        return window;
    }
}

/// <summary>
/// Avalonia-shell lifetime wiring around the portable <see cref="AutosaveService"/> used by WPF.
/// Periodic snapshotting while dirty, an emergency snapshot on crash, startup recovery (via
/// <see cref="App.OfferStartupRecoveryAsync"/>), and snapshot cleanup on both a clean save
/// (<see cref="NotifyAutosaveSaved"/>) and a normal window close (<see cref="OnWindowClosed"/>) are
/// all wired.
///
/// <para>
/// Recovery loads into a fresh <c>WorkbookSession</c>, associates the original file path, and
/// explicitly marks the recovered document dirty so the modified indicator and close prompt are
/// preserved. Each live workbook view has its own coordinator and snapshot identity; crash
/// handling fans out to all coordinators.
/// </para>
/// </summary>
internal sealed class AvaloniaAutosaveCoordinator
{
    private static readonly EmergencySnapshotFanOut<AvaloniaAutosaveCoordinator> EmergencySnapshots =
        new(static coordinator => coordinator._service.TryEmergencySnapshot());

    private readonly IDisposable _emergencySnapshotRegistration;
    private readonly AutosaveService _service;
    private readonly MainWindow _mainWindow;
    private DispatcherTimer? _timer;
    private bool _closed;

    public AvaloniaAutosaveCoordinator(MainWindow mainWindow, AutosaveSnapshotStore store)
    {
        ArgumentNullException.ThrowIfNull(mainWindow);
        ArgumentNullException.ThrowIfNull(store);

        _mainWindow = mainWindow;
        _service = new AutosaveService(store);
        _service.Attach(mainWindow, Guid.NewGuid());
        _emergencySnapshotRegistration = EmergencySnapshots.Register(this);
    }

    /// <summary>Starts the periodic autosave timer. Safe to call once, on the UI thread.</summary>
    public void Start()
    {
        if (_timer is not null || _closed)
            return;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = AutosaveService.DefaultInterval
        };
        _timer.Tick += (_, _) => OnTimerTick();
        _timer.Start();
    }

    internal void OnTimerTick()
    {
        if (_closed || _mainWindow.ShouldSkipAutosaveTickForSave)
            return;

        _service.OnTimerTick();
    }

    /// <summary>Attempts an emergency snapshot for every live workbook view.</summary>
    public static void TryEmergencySnapshots() => EmergencySnapshots.TrySnapshotAll();

    /// <summary>
    /// Called on a normal window close. Stops the timer and deletes the session's snapshot —
    /// there is nothing left to recover from a clean shutdown.
    /// </summary>
    public void OnWindowClosed()
    {
        if (_closed)
            return;

        _closed = true;
        _timer?.Stop();
        _timer = null;
        _emergencySnapshotRegistration.Dispose();
        _service.DeleteSnapshot();
        _service.Dispose();
    }

    /// <summary>
    /// Called from <see cref="MainWindow"/>'s save-completion path immediately after a clean save.
    /// A just-saved workbook has nothing left to recover — delete the snapshot right away instead
    /// of waiting for <see cref="OnWindowClosed"/>, mirroring the WPF host's
    /// <c>NotifyAutosaveSaved</c> (called from <c>MarkWorkbookSaved</c>). Safe to call even if no
    /// snapshot was ever written (the underlying delete is a best-effort no-op in that case).
    /// </summary>
    public void NotifyAutosaveSaved() => _service.DeleteSnapshot();
}
