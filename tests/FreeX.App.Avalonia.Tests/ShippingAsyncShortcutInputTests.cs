extern alias ProductionAvalonia;

using System.Reflection;
using FluentAssertions;
using Xunit;
using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Controls.Platform;
using global::Avalonia.Headless;
using global::Avalonia.Input;
using global::Avalonia.Interactivity;
using global::Avalonia.Platform.Storage;
using global::Avalonia.Threading;
using Free.Shared.AppServices;
using FreeX.App.Presentation.Shell;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Claims are checked before the real shipping async route settles, as native dispatch requires.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingAsyncShortcutInputTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(Key.S, KeyModifiers.Meta, PhysicalKey.None)]
    [InlineData(Key.S, KeyModifiers.Control, PhysicalKey.None)]
    [InlineData(Key.F24, KeyModifiers.Shift, PhysicalKey.F12)]
    public Task SavePacket_IsClaimedBeforeActualPickerCallbackAndBeforeAwait(
        Key key, KeyModifiers modifiers, PhysicalKey physicalKey) => Run(async f =>
    {
        var before = f.Capture();
        var packet = f.StartSave(key, modifiers, physicalKey);

        packet.Handled.Should().BeTrue("native dispatch reads Handled before the async picker completes");
        f.Provider.Calls.Should().Be(1);
        f.Provider.HandledAtEntry.Should().BeTrue("even normalized input must claim the original packet before invoking Save");
        f.Provider.Gate.Task.IsCompleted.Should().BeFalse();
        f.IsSaving.Should().BeTrue();
        f.AssertNoDraftOrMutation(before);

        f.Provider.Cancel();
        await f.WaitIdleAsync();
        packet.Handled.Should().BeTrue();
        f.AssertNoDraftOrMutation(before);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CanceledOrFaultedPicker_DoesNotTypeTheShortcut_AndTheNextSaveCanStart(bool fault) => Run(async f =>
    {
        var before = f.Capture();
        var packet = f.StartSave(Key.S, KeyModifiers.Meta);
        packet.Handled.Should().BeTrue();
        f.Provider.HandledAtEntry.Should().BeTrue();
        if (fault) f.Provider.Gate.TrySetException(new IOException("synthetic picker failure"));
        else f.Provider.Cancel();
        await f.WaitIdleAsync();
        f.Window.OwnedWindows.Should().BeEmpty("the actual guarded picker fault reports status and must leave no modal blocking a retry");
        f.AssertNoDraftOrMutation(before);

        f.Provider.Reset();
        var next = f.StartSave(Key.S, KeyModifiers.Meta);
        next.Handled.Should().BeTrue();
        f.Provider.Calls.Should().Be(2);
        f.Provider.HandledAtEntry.Should().BeTrue();
        f.Provider.Gate.Task.IsCompleted.Should().BeFalse();
        f.Provider.Cancel();
        await f.WaitIdleAsync();
        f.AssertNoDraftOrMutation(before);
    });

    [MacShortcutFact]
    public Task NormalizedMacAsyncRoute_ClaimsOriginalPacketInsideBoundCallback_AndPreservesCallbackPayload() => Run(async f =>
    {
        var before = f.Capture();
        var packet = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Source = f.Grid,
            Key = Key.V,
            KeyModifiers = KeyModifiers.Control | KeyModifiers.Meta,
        };
        var bindings = new WorkbookApplicationCommandBindings();
        var entered = false;
        bool? originalHandledAtEntry = null;
        KeyEventArgs? callbackPacket = null;
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.EndpointGate = gate;
        bindings.BindAsync(WorkbookApplicationCommandIntent.PasteSpecial, invocation =>
        {
            entered = true;
            originalHandledAtEntry = packet.Handled;
            callbackPacket = invocation.NativeEventArgs as KeyEventArgs;
            invocation.NativeSource.Should().BeNull("normalized callback Source remains the prior unset value");
            return gate.Task;
        });
        f.ReplaceBindings(bindings);
        f.RaiseKey(packet);

        entered.Should().BeTrue();
        originalHandledAtEntry.Should().BeTrue();
        packet.Handled.Should().BeTrue();
        callbackPacket.Should().NotBeNull().And.NotBeSameAs(packet);
        callbackPacket!.Key.Should().Be(Key.V);
        callbackPacket.KeyModifiers.Should().Be(KeyModifiers.Meta | KeyModifiers.Alt);
        callbackPacket.Handled.Should().BeTrue();
        gate.Task.IsCompleted.Should().BeFalse();
        f.AssertNoDraftOrMutation(before);
        gate.TrySetResult(true);
        await DrainAsync();
        f.AssertNoDraftOrMutation(before);
    });

    [Fact]
    public Task BusyWorksheetTextPacket_IsConsumedWithoutStartingAnInlineDraft() => Run(async f =>
    {
        var before = f.Capture();
        f.StartSave(Key.S, KeyModifiers.Meta).Handled.Should().BeTrue();
        f.IsSaving.Should().BeTrue();
        var text = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Source = f.Grid, Text = "s" };
        f.Grid.RaiseEvent(text);

        text.Handled.Should().BeTrue();
        f.AssertNoDraftOrMutation(before);
        f.Provider.Cancel();
        await f.WaitIdleAsync();
    });

    [Fact]
    public Task BusyWindowTextBoundary_LeavesTextBoxOriginPacketForItsLocalHandler() => Run(async f =>
    {
        var before = f.Capture();
        f.StartSave(Key.S, KeyModifiers.Meta);
        f.IsSaving.Should().BeTrue();
        var text = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Source = f.FormulaBox, Text = "s" };
        // Check the actual window boundary; this does not claim that a disabled TextBox accepts edits.
        typeof(ShippingMainWindow).GetMethod("MainWindow_TextInput", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(f.Window, [f.Window, text]);
        text.Handled.Should().BeFalse("the window must retain the existing TextBox early return");
        f.AssertNoDraftOrMutation(before);
        f.Provider.Cancel();
        await f.WaitIdleAsync();
    });

    [Fact]
    public Task UnboundPlainKey_StillTypesThroughTheRealWorksheetTextRoute_AndEscapeDoesNotCommit() => Run(async f =>
    {
        var before = f.Capture();
        var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = f.Grid, Key = Key.A };
        f.RaiseKey(key);
        key.Handled.Should().BeFalse();
        f.Provider.Calls.Should().Be(0);
        var text = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Source = f.Grid, Text = "a" };
        f.Grid.RaiseEvent(text);
        await DrainAsync();
        var inline = f.InlineEditor;
        inline.Should().NotBeNull();
        inline!.Text.Should().Be("a");
        f.Capture().Should().Be(before);
        var escape = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = inline, Key = Key.Escape };
        inline.RaiseEvent(escape);
        await DrainAsync();
        escape.Handled.Should().BeTrue();
        f.AssertNoDraftOrMutation(before);
    });

    [Fact]
    public async Task RegistryClaim_PrecedesBoundCallback_WhileFalseCompletionResultIsRetained()
    {
        var bindings = new WorkbookApplicationCommandBindings();
        var claims = 0;
        var observedClaims = 0;
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bindings.BindHandledAsync(WorkbookApplicationCommandIntent.SaveWorkbook, _ =>
        {
            observedClaims = claims;
            return gate.Task;
        });
        var pending = bindings.TryExecuteAsync(SaveRoute(), onBound: () => claims++).AsTask();
        try
        {
            claims.Should().Be(1);
            observedClaims.Should().Be(1);
            pending.IsCompleted.Should().BeFalse();
            gate.SetResult(false);
            var result = await pending;
            result.IsBound.Should().BeTrue();
            result.Handled.Should().BeFalse("claim timing must not rewrite the callback's completion result");
        }
        finally
        {
            gate.TrySetResult(false);
            await pending;
        }
    }

    [Fact]
    public async Task UnboundRegistryRoute_DoesNotClaimOrInvokeAnAction()
    {
        var bindings = new WorkbookApplicationCommandBindings();
        var claims = 0;
        var pending = bindings.TryExecuteAsync(SaveRoute(), onBound: () => claims++);
        pending.IsCompleted.Should().BeTrue();
        var result = await pending;
        claims.Should().Be(0);
        result.IsBound.Should().BeFalse();
        result.Handled.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegistryFaultOrCancellation_RetainsThePriorSynchronousClaim(bool cancel)
    {
        var bindings = new WorkbookApplicationCommandBindings();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var claims = 0;
        bindings.BindHandledAsync(WorkbookApplicationCommandIntent.SaveWorkbook, _ => gate.Task);
        var work = bindings.TryExecuteAsync(SaveRoute(), onBound: () => claims++).AsTask();
        try
        {
            claims.Should().Be(1);
            work.IsCompleted.Should().BeFalse();
            if (cancel) gate.SetCanceled();
            else gate.SetException(new IOException("synthetic action failure"));
            Func<Task> awaitWork = async () => { await work; };
            if (cancel) await awaitWork.Should().ThrowAsync<OperationCanceledException>();
            else await awaitWork.Should().ThrowAsync<IOException>();
            claims.Should().Be(1);
        }
        finally
        {
            gate.TrySetCanceled();
            try { await work; }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }
    }

    private static WorkbookApplicationCommandRoute SaveRoute()
    {
        WorkbookApplicationCommandRouter.TryRouteShortcut(WorkbookShortcutRoute.SaveWorkbook, out var route).Should().BeTrue();
        return route!;
    }

    private static Task Run(Func<Fixture, Task> test) => Headless.Dispatch(async () =>
    {
        using var temp = new TestTemporaryDirectory("freex-async-key-");
        var product = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        var provider = new GatedStorageProvider();
        using var locator = ScopedStorageProviderFactoryOverride.Enter(new ProviderFactory(provider.Interface));
        ShippingMainWindow? window = null;
        Fixture? fixture = null;
        try
        {
            var profile = Path.Combine(temp.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            window = new ShippingMainWindow([]);
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            await DrainAsync();
            fixture = new Fixture(window, provider);
            window.StorageProvider.Should().BeSameAs(provider.Interface);
            await test(fixture);
        }
        finally
        {
            try
            {
                provider.Cancel();
                fixture?.EndpointGate?.TrySetResult(true);
                await DrainAsync();
                if (window is not null)
                {
                    try
                    {
                        if (fixture is not null) await fixture.WaitIdleAsync();
                        CloseOwned(window);
                        await DrainAsync();
                    }
                    finally
                    {
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                        await DrainAsync();
                    }
                }
            }
            finally
            {
                AppProduct.Current = product;
                Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, options);
                Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, colors);
            }
        }
        return true;
    }, CancellationToken.None);

    private sealed class Fixture
    {
        public Fixture(ShippingMainWindow window, GatedStorageProvider provider)
        {
            Window = window;
            Provider = provider;
            Session.ExecuteReviewCommand(EditCellsCommand.ForValue(Session.ActiveSheet.Id, Session.ActiveCell, new TextValue("synthetic-key-marker")))
                .Success.Should().BeTrue();
            typeof(ShippingMainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, ["Ready"]);
            Grid.Focus().Should().BeTrue();
        }
        public ShippingMainWindow Window { get; }
        public GatedStorageProvider Provider { get; }
        public TaskCompletionSource<bool>? EndpointGate { get; set; }
        public WorkbookSession Session => Field<WorkbookSession>("_session");
        public Control Grid => Field<Control>("_sheetGridHost");
        public TextBox FormulaBox => Field<TextBox>("_formulaBox");
        public TextBox? InlineEditor => typeof(ShippingMainWindow).GetField("_inlineCellEditor", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Window) as TextBox;
        public bool IsSaving => Field<bool>("_isSaving");
        private T Field<T>(string name) => (T)typeof(ShippingMainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Window)!;
        public void ReplaceBindings(WorkbookApplicationCommandBindings bindings) => typeof(ShippingMainWindow)
            .GetField("_workbookApplicationCommandBindings", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Window, bindings);
        public void RaiseKey(KeyEventArgs packet)
        {
            Grid.Focus().Should().BeTrue();
            Grid.RaiseEvent(packet);
        }
        public KeyEventArgs StartSave(Key key, KeyModifiers modifiers, PhysicalKey physicalKey = PhysicalKey.None)
        {
            var packet = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = Grid, Key = key, KeyModifiers = modifiers, PhysicalKey = physicalKey };
            Provider.ObservedPacket = packet;
            RaiseKey(packet);
            return packet;
        }
        public async Task WaitIdleAsync()
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (IsSaving && DateTime.UtcNow < deadline) { await Task.Delay(10); await DrainAsync(); }
            IsSaving.Should().BeFalse();
            await DrainAsync();
        }
        public Snapshot Capture() => new(Session.ActiveSheet.GetCell(Session.ActiveCell)?.FormulaText,
            Session.ActiveSheet.GetValue(Session.ActiveCell), Session.UndoStackDepth, Session.UndoStackVersion,
            Session.IsDirty, Session.DirtyGeneration);
        public void AssertNoDraftOrMutation(Snapshot before)
        {
            InlineEditor.Should().BeNull();
            Session.FormulaEditAddress.Should().BeNull();
            Capture().Should().Be(before);
            FormulaBox.Text.Should().Be("synthetic-key-marker");
        }
    }

    private sealed record Snapshot(string? Formula, ScalarValue? Value, int UndoDepth, long UndoVersion, bool Dirty, int Generation);
    private sealed class ProviderFactory(IStorageProvider provider) : IStorageProviderFactory
    {
        public IStorageProvider CreateProvider(TopLevel topLevel) => provider;
    }
    private sealed class GatedStorageProvider
    {
        public GatedStorageProvider()
        {
            Interface = DispatchProxy.Create<IStorageProvider, StorageProviderProxy>();
            ((StorageProviderProxy)(object)Interface).Handler = Invoke;
        }
        public IStorageProvider Interface { get; }
        private object? Invoke(MethodInfo method, object?[]? args) => method.Name switch
        {
            "get_CanOpen" => CanOpen,
            "get_CanSave" => CanSave,
            "get_CanPickFolder" => CanPickFolder,
            nameof(IStorageProvider.SaveFilePickerAsync) => SaveFilePickerAsync((FilePickerSaveOptions)args![0]!),
            nameof(IStorageProvider.SaveFilePickerWithResultAsync) => SaveFilePickerWithResultAsync((FilePickerSaveOptions)args![0]!),
            nameof(IStorageProvider.OpenFilePickerAsync) => OpenFilePickerAsync((FilePickerOpenOptions)args![0]!),
            nameof(IStorageProvider.OpenFolderPickerAsync) => OpenFolderPickerAsync((FolderPickerOpenOptions)args![0]!),
            nameof(IStorageProvider.OpenFileBookmarkAsync) => OpenFileBookmarkAsync((string)args![0]!),
            nameof(IStorageProvider.OpenFolderBookmarkAsync) => OpenFolderBookmarkAsync((string)args![0]!),
            nameof(IStorageProvider.TryGetFileFromPathAsync) => TryGetFileFromPathAsync((Uri)args![0]!),
            nameof(IStorageProvider.TryGetFolderFromPathAsync) => TryGetFolderFromPathAsync((Uri)args![0]!),
            nameof(IStorageProvider.TryGetWellKnownFolderAsync) => TryGetWellKnownFolderAsync((WellKnownFolder)args![0]!),
            // Includes Avalonia's intentionally injected non-client-implementable metadata member.
            _ => throw new NotSupportedException("Unsupported synthetic storage provider member: " + method.Name),
        };
        public TaskCompletionSource<IStorageFile?> Gate { get; private set; } = NewGate();
        public KeyEventArgs? ObservedPacket { get; set; }
        public bool? HandledAtEntry { get; private set; }
        public int Calls { get; private set; }
        public bool CanOpen => false;
        public bool CanSave => true;
        public bool CanPickFolder => false;
        private static TaskCompletionSource<IStorageFile?> NewGate() => new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Cancel() => Gate.TrySetResult(null);
        public void Reset() { Gate.Task.IsCompleted.Should().BeTrue(); Gate = NewGate(); HandledAtEntry = null; }
        public Task<IStorageFile?> SaveFilePickerAsync(FilePickerSaveOptions options)
        {
            Calls++;
            HandledAtEntry = ObservedPacket?.Handled;
            return Gate.Task;
        }
        public async Task<SaveFilePickerResult> SaveFilePickerWithResultAsync(FilePickerSaveOptions options) =>
            new() { File = await SaveFilePickerAsync(options) };
        public Task<IReadOnlyList<IStorageFile>> OpenFilePickerAsync(FilePickerOpenOptions options) => Task.FromResult<IReadOnlyList<IStorageFile>>([]);
        public Task<IReadOnlyList<IStorageFolder>> OpenFolderPickerAsync(FolderPickerOpenOptions options) => Task.FromResult<IReadOnlyList<IStorageFolder>>([]);
        public Task<IStorageBookmarkFile?> OpenFileBookmarkAsync(string bookmark) => Task.FromResult<IStorageBookmarkFile?>(null);
        public Task<IStorageBookmarkFolder?> OpenFolderBookmarkAsync(string bookmark) => Task.FromResult<IStorageBookmarkFolder?>(null);
        public Task<IStorageFile?> TryGetFileFromPathAsync(Uri path) => Task.FromResult<IStorageFile?>(null);
        public Task<IStorageFolder?> TryGetFolderFromPathAsync(Uri path) => Task.FromResult<IStorageFolder?>(null);
        public Task<IStorageFolder?> TryGetWellKnownFolderAsync(WellKnownFolder folder) => Task.FromResult<IStorageFolder?>(null);
    }
    // BCL DispatchProxy supplies the actual interface implementation, including framework metadata.
    // This public nonsealed base is visible to the generated dynamic assembly; it owns no resources.
    public class StorageProviderProxy : DispatchProxy
    {
        public StorageProviderProxy() { }
        internal Func<MethodInfo, object?[]?, object?>? Handler { get; set; }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            (Handler ?? throw new InvalidOperationException("Synthetic provider is not bound."))(
                targetMethod ?? throw new InvalidOperationException("Missing storage provider method."), args);
    }

    private static void CloseOwned(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray()) { CloseOwned(child); child.Close(); }
    }
    private static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }
}

file static class ShippingAsyncShortcutWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
}

file sealed class MacShortcutFactAttribute : FactAttribute
{
    public MacShortcutFactAttribute()
    {
        if (!OperatingSystem.IsMacOS())
            Skip = "The shipping Control+Meta alias is intentionally macOS-only; portable Save routes run separately.";
    }
}
