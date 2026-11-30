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
    public async Task ApplicationMenuNativeClickDispatchesTheLiveOwnerToItsAboutAction()
    {
        await Session.Dispatch(async () =>
        {
            var application = new global::FreeW.App.Avalonia.App();
            using var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            application.ApplicationLifetime = lifetime;
            var windows = Assert.IsAssignableFrom<IList<Window>>(lifetime.Windows);
            var window = CreateWindow();
            var dispatched = new List<MainWindow>();
            // This callback verifies command ownership, not dialog realization. The production
            // installer binds the existing About flow; that real dialog is checked by native QA.
            var menu = application.CreateMacOsApplicationMenu(dispatched.Add);
            NativeMenu.SetMenu(application, menu);
            try
            {
                window.Show(); windows.Add(window);
                var about = menu.Items.OfType<NativeMenuItem>().Single();
                ((INativeMenuItemExporterEventsImplBridge)about).RaiseClicked();
                dispatched.Should().Equal(window);
            }
            finally
            {
                await CloseWindowAsync(window);
                windows.Clear();
                application.ApplicationLifetime = null;
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ApplicationAboutDisplayedAvailabilityFollowsNativeUpdatesAndTheCurrentLiveOwner()
    {
        await Session.Dispatch(async () =>
        {
            // Construct before a desktop lifetime or window exists, matching native export.
            var application = new global::FreeW.App.Avalonia.App();
            var dispatched = new List<MainWindow>();
            var menu = application.CreateMacOsApplicationMenu(dispatched.Add);
            NativeMenu.SetMenu(application, menu);
            var about = menu.Items.OfType<NativeMenuItem>().Single();
            about.IsEnabled.Should().BeFalse();
            using var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            application.ApplicationLifetime = lifetime;
            var windows = Assert.IsAssignableFrom<IList<Window>>(lifetime.Windows);
            var first = CreateWindow();
            var second = CreateWindow();
            // Invoke the same private-platform implementation as IAvnMenu. The pinned reference
            // API hides this callback; querying Command.CanExecute alone misses cached IsEnabled.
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
                dispatched.Should().BeEmpty();

                first.Show(); windows.Add(first);
                UpdateNativeMenu();
                about.IsEnabled.Should().BeTrue("a late first window must enable the already-exported About item");
                ClickNativeAbout();
                dispatched.Should().Equal(first);
                await CloseWindowAsync(first);
                first.IsVisible.Should().BeFalse();
                windows.Remove(first);
                UpdateNativeMenu();
                about.IsEnabled.Should().BeFalse("closing the last live owner must disable the displayed item");
                ClickNativeAbout();
                dispatched.Should().Equal(first);

                second.Show(); windows.Add(second);
                UpdateNativeMenu();
                about.IsEnabled.Should().BeTrue();
                ClickNativeAbout();
                dispatched.Should().Equal(first, second);
                second.Hide();
                UpdateNativeMenu();
                about.IsEnabled.Should().BeFalse("a retained but hidden owner is not a live native menu target");
                ClickNativeAbout();
                dispatched.Should().Equal(first, second);
            }
            finally
            {
                if (windows.Contains(first)) await CloseWindowAsync(first);
                await CloseWindowAsync(second);
                windows.Clear();
                application.ApplicationLifetime = null;
            }
            return true;
        }, CancellationToken.None);
    }

    private static async Task CloseWindowAsync(Window window)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnClosed(object? sender, EventArgs args) => closed.TrySetResult();
        window.Closed += OnClosed;
        try
        {
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally { window.Closed -= OnClosed; }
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
