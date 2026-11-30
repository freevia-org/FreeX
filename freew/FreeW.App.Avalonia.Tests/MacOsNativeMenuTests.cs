using Avalonia;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Automation;
using Avalonia.Threading;
using Avalonia.Headless;
using Avalonia.Input;
using Free.Shared.AppServices;
using FreeW.App.Avalonia;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsNativeMenuTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task ApplicationConstructionAttachesTheProductAboutMenuBeforeDesktopStartup()
    {
        await Session.Dispatch(() =>
        {
            var application = new global::FreeW.App.Avalonia.App();
            application.Name.Should().Be("FreeW");
            var menu = NativeMenu.GetMenu(application);
            menu.Should().NotBeNull("the macOS exporter otherwise installs its framework About dialog");
            var about = menu!.Items.Should().ContainSingle().Which.Should().BeOfType<NativeMenuItem>().Subject;
            about.Header.Should().Be("About FreeW");
            about.Command.Should().NotBeNull();
            about.Menu.Should().BeNull();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ApplicationAboutCommandUsesTheExistingOwnedProductDialogWithoutEditingTheDocument()
    {
        // Showing the real wrapped About text requires a real text renderer, rather than the
        // assembly's BareMinimum headless glyph stub. Keep that default fixture unchanged.
        await using var session = HeadlessUnitTestSession.StartNew(typeof(FreeWNativeMenuHeadlessApp));
        await session.Dispatch(async () =>
        {
            var application = new global::FreeW.App.Avalonia.App();
            var window = CreateWindow();
            try
            {
                window.Show();
                window.Editor.InsertText("unsaved document");
                var document = window.Editor.Document;
                var before = document.PlainText;
                application.InstallMacOsApplicationMenu(() => window);
                var about = NativeMenu.GetMenu(application)!.Items.OfType<NativeMenuItem>().Single();
                about.Command!.CanExecute(null).Should().BeTrue();
                about.Command.Execute(null);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

                var dialog = window.OwnedWindows.OfType<AboutDialog>().Should().ContainSingle().Which;
                dialog.Title.Should().Be("About FreeW");
                AutomationProperties.GetAutomationId(dialog).Should().Be("AboutFreeWDialog");
                dialog.Owner.Should().BeSameAs(window);
                window.Editor.Document.Should().BeSameAs(document);
                document.PlainText.Should().Be(before);
                window.Editor.CanUndo.Should().BeTrue();
                dialog.Close();
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
                window.Close();
            }
            return true; // Select the session's awaited Func<Task<T>> overload.
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ApplicationAboutDisplayedAvailabilityFollowsNativeUpdatesAndTheCurrentLiveOwner()
    {
        // Showing the real wrapped About text requires a real text renderer, rather than the
        // assembly's BareMinimum headless glyph stub. Keep that default fixture unchanged.
        await using var session = HeadlessUnitTestSession.StartNew(typeof(FreeWNativeMenuHeadlessApp));
        await session.Dispatch(async () =>
        {
            // Construct the real app/menu before any window or desktop lifetime exists, as native
            // export does at startup. Populate the pinned lifetime's window collection explicitly;
            // this fixture must not start a second application event loop in the headless session.
            var application = new global::FreeW.App.Avalonia.App();
            var menu = NativeMenu.GetMenu(application)!;
            var about = menu.Items.OfType<NativeMenuItem>().Single();
            about.IsEnabled.Should().BeFalse();
            using var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            application.ApplicationLifetime = lifetime;
            var windows = Assert.IsAssignableFrom<IList<Window>>(lifetime.Windows);
            var first = CreateWindow();
            var second = CreateWindow();
            // The pinned reference assembly does not expose this private-platform callback to
            // clients. Invoke its real implementation, as IAvnMenu does, rather than calling the
            // command directly or mutating the item's cached IsEnabled value in the test.
            void UpdateNativeMenu()
            {
                var bridge = typeof(NativeMenu).GetInterfaceMap(typeof(INativeMenuExporterEventsImplBridge));
                var callback = Array.FindIndex(bridge.InterfaceMethods, method => method.Name == "RaiseNeedsUpdate");
                Assert.True(callback >= 0);
                bridge.TargetMethods[callback].Invoke(menu, null);
            }
            void ClickNativeAbout() => ((INativeMenuItemExporterEventsImplBridge)about).RaiseClicked();
            try
            {
                UpdateNativeMenu();
                about.IsEnabled.Should().BeFalse();
                ClickNativeAbout();
                first.OwnedWindows.Should().BeEmpty(); second.OwnedWindows.Should().BeEmpty();

                first.Show(); windows.Add(first);
                UpdateNativeMenu();
                about.IsEnabled.Should().BeTrue("a late first window must enable the already-exported About item");
                ClickNativeAbout();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                first.OwnedWindows.OfType<AboutDialog>().Should().ContainSingle().Which.Owner.Should().BeSameAs(first);
                first.OwnedWindows.OfType<AboutDialog>().Single().Close();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                first.Close();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                first.IsVisible.Should().BeFalse();
                windows.Remove(first);
                UpdateNativeMenu();
                about.IsEnabled.Should().BeFalse("closing the last live owner must disable the displayed item");
                ClickNativeAbout();
                first.OwnedWindows.Should().BeEmpty(); second.OwnedWindows.Should().BeEmpty();

                second.Show(); windows.Add(second);
                UpdateNativeMenu();
                about.IsEnabled.Should().BeTrue();
                ClickNativeAbout();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                second.OwnedWindows.OfType<AboutDialog>().Should().ContainSingle().Which.Owner.Should().BeSameAs(second);
                first.OwnedWindows.Should().BeEmpty();
                second.OwnedWindows.OfType<AboutDialog>().Single().Close();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                second.Hide();
                UpdateNativeMenu();
                about.IsEnabled.Should().BeFalse("a retained but hidden owner is not a live native menu target");
            }
            finally
            {
                foreach (var dialog in first.OwnedWindows.Concat(second.OwnedWindows).ToArray()) dialog.Close();
                first.Close(); second.Close();
                windows.Clear();
                application.ApplicationLifetime = null;
            }
            return true; // Select the session's awaited Func<Task<T>> overload.
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(Key.N, KeyModifiers.Meta, FreeWKeyboardCommand.NewDocument)]
    [InlineData(Key.O, KeyModifiers.Meta, FreeWKeyboardCommand.OpenDocument)]
    [InlineData(Key.S, KeyModifiers.Meta, FreeWKeyboardCommand.SaveDocument)]
    [InlineData(Key.S, KeyModifiers.Meta | KeyModifiers.Shift, FreeWKeyboardCommand.SaveDocumentAs)]
    [InlineData(Key.P, KeyModifiers.Meta, FreeWKeyboardCommand.PrintDocument)]
    public async Task NativeFileCommandsUseTheExistingApplicationRoutes(
        Key key, KeyModifiers modifiers, FreeWKeyboardCommand expected)
    {
        await Session.Dispatch(() =>
        {
            FreeWKeyboardCommand? executed = null;
            var closed = false;
            var menu = MainWindow.CreateMacOsMenu(
                command => executed = command, () => closed = true, _ => true);

            Find(menu, key, modifiers).Command!.Execute(null);

            executed.Should().Be(expected);
            closed.Should().BeFalse();
            Find(menu, Key.W, KeyModifiers.Meta).Command!.Execute(null);
            closed.Should().BeTrue();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NativeReplaceUsesControlHAndPreservesCommandHForHide()
    {
        await Session.Dispatch(() =>
        {
            FreeWKeyboardCommand? executed = null;
            var menu = MainWindow.CreateMacOsMenu(
                command => executed = command, () => { }, _ => true);

            Find(menu, Key.H, KeyModifiers.Control).Command!.Execute(null);

            executed.Should().Be(FreeWKeyboardCommand.Replace);
            menu.Items.OfType<NativeMenuItem>()
                .SelectMany(item => item.Menu!.Items.OfType<NativeMenuItem>())
                .Should().NotContain(item => item.Gesture != null && item.Gesture.Key == Key.H
                    && item.Gesture.KeyModifiers == KeyModifiers.Meta);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NativeUndoAndRedoUseDocumentHistoryAndCommandShiftZ()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateWindow();
            try
            {
                var menu = window.BuildMacOsMenu();
                var undo = Find(menu, Key.Z, KeyModifiers.Meta).Command!;
                var redo = Find(menu, Key.Z, KeyModifiers.Meta | KeyModifiers.Shift).Command!;
                undo.CanExecute(null).Should().BeFalse();
                redo.CanExecute(null).Should().BeFalse();
                var original = window.Editor.Document.PlainText;
                window.Editor.InsertText("native menu edit");
                var edited = window.Editor.Document.PlainText;

                undo.CanExecute(null).Should().BeTrue();
                undo.Execute(null);
                window.Editor.Document.PlainText.Should().Be(original);
                redo.CanExecute(null).Should().BeTrue();
                redo.Execute(null);
                window.Editor.Document.PlainText.Should().Be(edited);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NativeEditingCommandsRespectTheFocusedTextField()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateWindow();
            try
            {
                var field = new TextBox { Text = "Find this phrase" };
                window.Content = field;
                window.Show();
                field.Focus().Should().BeTrue();
                var documentText = window.Editor.Document.PlainText;

                Find(window.BuildMacOsMenu(), Key.A, KeyModifiers.Meta).Command!.Execute(null);

                field.SelectedText.Should().Be("Find this phrase");
                window.Editor.SelectedText.Should().BeEmpty();
                window.Editor.Document.PlainText.Should().Be(documentText);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NativeMenuCaptionsFollowTheCurrentUiLanguage()
    {
        await Session.Dispatch(() =>
        {
            var original = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
                var menu = MainWindow.CreateMacOsMenu(_ => { }, () => { }, _ => true);

                menu.Items.OfType<NativeMenuItem>().Select(item => item.Header)
                    .Should().Equal("Fichier", "Édition");
                Find(menu, Key.Z, KeyModifiers.Meta | KeyModifiers.Shift).Header
                    .Should().Be("Rétablir");
            }
            finally
            {
                CultureInfo.CurrentUICulture = original;
            }
        }, CancellationToken.None);
    }

    private static MainWindow CreateWindow() => new(
        [], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
        promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
        suppressStartupRecoveryOffer: true);

    private static NativeMenuItem Find(NativeMenu menu, Key key, KeyModifiers modifiers) =>
        menu.Items.OfType<NativeMenuItem>()
            .SelectMany(item => item.Menu!.Items.OfType<NativeMenuItem>())
            .Single(item => item.Gesture is { } gesture && gesture.Key == key
                && gesture.KeyModifiers == modifiers);
}

// This session is scoped and disposed by the two real-dialog cases above; it never creates
// a desktop windowing backend or replaces the assembly's existing headless application.
public sealed class FreeWNativeMenuHeadlessApp : HeadlessFluentApplication
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<FreeWNativeMenuHeadlessApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
