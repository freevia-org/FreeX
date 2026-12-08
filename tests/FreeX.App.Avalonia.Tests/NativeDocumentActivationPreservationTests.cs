extern alias ProductionAvalonia;

using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingApp = ProductionAvalonia::FreeX.App.Avalonia.App;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

// Exercise the shipping OS-activation coordinator, rather than the capture-only App copy.
// The storage items are ordinary local files: these tests do not claim native permission proof.
[Collection("AvaloniaHeadless")]
public sealed class NativeDocumentActivationPreservationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task CleanLoadedDocument_IsRetainedWhenAnotherDocumentIsActivated() => Run(async context =>
    {
        var a = context.WriteWorkbook("A");
        var b = context.WriteWorkbook("B");
        await context.OpenPathAsync(context.Window, a);
        var original = GetSession(context.Window);
        original.IsDirty.Should().BeFalse();

        var dialogs = await context.ActivateAsync(b);

        GetSession(context.Window).Should().BeSameAs(original, "OS activation must preserve the already loaded document");
        AssertDocument(context.Window, a, "A");
        AssertDocument(Windows().Single(window => window != context.Window), b, "B");
        dialogs.Should().Be(0);
        context.AssertRecentFiles(a, b);
    });

    [Fact]
    public Task DirtyUntitledDocument_IsRetainedWithoutADiscardPrompt() => Run(async context =>
    {
        var original = GetSession(context.Window);
        original.AddSheet();
        original.IsDirty.Should().BeTrue();
        var sheetCount = original.Workbook.Sheets.Count;
        var b = context.WriteWorkbook("B");

        var dialogs = await context.ActivateAsync(b);

        GetSession(context.Window).Should().BeSameAs(original);
        original.CurrentFilePath.Should().BeNull();
        original.IsDirty.Should().BeTrue();
        original.Workbook.Sheets.Count.Should().Be(sheetCount);
        dialogs.Should().Be(0, "opening a separate native document must not ask to discard the current document");
        AssertDocument(Windows().Single(window => window != context.Window), b, "B");
        context.AssertRecentFiles(b);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PendingEditorBuffer_IsRetainedWithoutCommitOrConfirmation(bool formulaBar) => Run(async context =>
    {
        var original = GetSession(context.Window);
        TextBox editor;
        if (formulaBar)
        {
            editor = Field<TextBox>(context.Window, "_formulaBox");
            editor.Focus().Should().BeTrue();
        }
        else
        {
            var cell = context.Window.GetVisualDescendants().OfType<Border>()
                .Single(control => AutomationProperties.GetAutomationId(control) == "Cell_A1");
            cell.Focus().Should().BeTrue();
            Press(context.Window, Key.F2, PhysicalKey.F2);
            await DrainInputAsync();
            editor = Assert.IsAssignableFrom<TextBox>(context.Window.FocusManager!.GetFocusedElement());
        }
        const string pending = "synthetic pending edit";
        editor.Text = pending;
        await DrainInputAsync();
        var editAddress = original.FormulaEditAddress;
        editAddress.Should().NotBeNull();
        original.IsDirty.Should().BeFalse("the text is still an uncommitted editor buffer");
        var b = context.WriteWorkbook("B");

        var dialogs = await context.ActivateAsync(b);

        GetSession(context.Window).Should().BeSameAs(original);
        original.FormulaEditAddress.Should().Be(editAddress, "native activation must not settle an existing editor");
        editor.Text.Should().Be(pending);
        original.IsDirty.Should().BeFalse();
        (original.ActiveSheet.GetCell(original.ActiveCell)?.Value).Should().BeNull();
        dialogs.Should().Be(0);
        AssertDocument(Windows().Single(window => window != context.Window), b, "B");
    });

    [Fact]
    public Task PristineIdleBook1_IsReusedForTheFirstNativeDocument() => Run(async context =>
    {
        var original = GetSession(context.Window);
        original.CurrentFilePath.Should().BeNull();
        original.IsDirty.Should().BeFalse();
        original.FormulaEditAddress.Should().BeNull();
        var b = context.WriteWorkbook("B");

        var dialogs = await context.ActivateAsync(b);

        Windows().Should().ContainSingle().Which.Should().BeSameAs(context.Window);
        GetSession(context.Window).Should().NotBeSameAs(original);
        AssertDocument(context.Window, b, "B");
        dialogs.Should().Be(0);
        context.AssertRecentFiles(b);
    });

    [Fact]
    public Task NativeActivationLoadFailure_ReleasesPristineWindowForTheNextValidDocument() => Run(async context =>
    {
        var original = GetSession(context.Window);
        var invalid = context.WriteInvalidWorkbook();
        var b = context.WriteWorkbook("B");

        (await context.ActivateAsync(invalid)).Should().Be(0);

        Windows().Should().ContainSingle().Which.Should().BeSameAs(context.Window);
        GetSession(context.Window).Should().BeSameAs(original, "the real adapter rejected the invalid workbook before apply");
        original.CurrentFilePath.Should().BeNull();
        original.IsDirty.Should().BeFalse();
        Field<bool>(context.Window, "_isOpening").Should().BeFalse();
        context.AssertRecentFiles();
        File.ReadAllText(invalid).Should().Be("synthetic invalid JSON workbook");

        (await context.ActivateAsync(b)).Should().Be(0);

        Windows().Should().ContainSingle().Which.Should().BeSameAs(context.Window,
            "a failed native load must release its pristine startup-window reservation");
        AssertDocument(context.Window, b, "B");
        Field<bool>(context.Window, "_isOpening").Should().BeFalse();
        context.AssertRecentFiles(b);
    });

    [Fact]
    public Task OccupiedWindowAndBatchActivation_KeepThreeIndependentDocuments() => Run(async context =>
    {
        var a = context.WriteWorkbook("A");
        var b = context.WriteWorkbook("B");
        var c = context.WriteWorkbook("C");
        await context.OpenPathAsync(context.Window, a);
        var original = GetSession(context.Window);

        var dialogs = await context.ActivateAsync(b, c);

        Windows().Should().HaveCount(3);
        GetSession(context.Window).Should().BeSameAs(original);
        AssertDocument(context.Window, a, "A");
        AssertDocument(WindowFor(b), b, "B");
        AssertDocument(WindowFor(c), c, "C");
        Windows().Select(window => GetSession(window).Workbook).Distinct().Should().HaveCount(3);
        dialogs.Should().Be(0);
        context.AssertRecentFiles(a, b, c);
    });

    [Fact]
    public Task SequentialNativeRequests_PreserveEveryPreviouslyOpenedDocument() => Run(async context =>
    {
        var a = context.WriteWorkbook("A");
        var b = context.WriteWorkbook("B");
        var c = context.WriteWorkbook("C");
        (await context.ActivateAsync(a)).Should().Be(0);
        var original = GetSession(context.Window);

        var dialogs = await context.ActivateAsync(b);
        dialogs += await context.ActivateAsync(c);

        Windows().Should().HaveCount(3);
        GetSession(context.Window).Should().BeSameAs(original);
        AssertDocument(context.Window, a, "A");
        AssertDocument(WindowFor(b), b, "B");
        AssertDocument(WindowFor(c), c, "C");
        dialogs.Should().Be(0);
        context.AssertRecentFiles(a, b, c);
    });

    [Fact]
    public Task WindowAwaitingAnOpenConfirmation_IsNotReusedByNativeActivation() => Run(async context =>
    {
        var original = GetSession(context.Window);
        original.AddSheet();
        var pendingPath = context.WriteWorkbook("Pending");
        var b = context.WriteWorkbook("B");
        var pendingOpen = context.StartOpenPath(context.Window, pendingPath);
        await DrainInputAsync();
        var confirmation = context.Window.OwnedWindows.Should().ContainSingle().Which;
        Field<bool>(context.Window, "_isOpening").Should().BeTrue();
        try
        {
            var dialogs = await context.ActivateAsync([b], confirmation);

            GetSession(context.Window).Should().BeSameAs(original);
            pendingOpen.IsCompleted.Should().BeFalse();
            context.Window.OwnedWindows.Should().Contain(confirmation);
            Field<bool>(context.Window, "_isOpening").Should().BeTrue();
            Windows().Should().HaveCount(2, "native activation must use a separate window while ordinary Open is pending");
            AssertDocument(Windows().Single(window => window != context.Window), b, "B");
            dialogs.Should().Be(0);
        }
        finally
        {
            CancelDialog(confirmation);
            await context.CompleteAsync(pendingOpen);
        }
        GetSession(context.Window).Should().BeSameAs(original);
        original.IsDirty.Should().BeTrue();
        Field<bool>(context.Window, "_isOpening").Should().BeFalse();
    });

    [Fact]
    public Task ExplicitNewBlankDocument_IsRetainedWhenAnotherDocumentIsActivated() => Run(async context =>
    {
        var startup = GetSession(context.Window);
        var create = (Task)typeof(ShippingMainWindow).GetMethod("CreateNewWorkbookAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(context.Window, null)!;
        await context.CompleteAsync(create);
        var explicitNew = GetSession(context.Window);
        explicitNew.Should().NotBeSameAs(startup);
        explicitNew.CurrentFilePath.Should().BeNull();
        explicitNew.IsDirty.Should().BeFalse();
        var b = context.WriteWorkbook("B");

        var dialogs = await context.ActivateAsync(b);

        GetSession(context.Window).Should().BeSameAs(explicitNew, "only the untouched startup placeholder is reusable");
        dialogs.Should().Be(0);
        AssertDocument(Windows().Single(window => window != context.Window), b, "B");
    });

    [Fact]
    public Task CleanTemplateDocument_IsRetainedWhenAnotherDocumentIsActivated() => Run(async context =>
    {
        var template = context.WriteTemplate();
        await context.OpenPathAsync(context.Window, template);
        var original = GetSession(context.Window);
        original.CurrentFilePath.Should().BeNull("opening a real template creates an unsaved document");
        original.IsDirty.Should().BeFalse();
        var originalWorkbook = original.Workbook;
        var b = context.WriteWorkbook("B");

        var dialogs = await context.ActivateAsync(b);

        GetSession(context.Window).Should().BeSameAs(original);
        original.Workbook.Should().BeSameAs(originalWorkbook);
        original.ActiveSheet.GetCell(original.ActiveCell)!.Value.Should().Be(new TextValue("Template"));
        dialogs.Should().Be(0);
        AssertDocument(Windows().Single(window => window != context.Window), b, "B");
    });

    [Fact]
    public Task EditedThenUndoneBlankDocument_RetainsItsSessionAndRedoHistory() => Run(async context =>
    {
        var original = GetSession(context.Window);
        var address = original.ActiveCell;
        original.ExecuteReviewCommand(EditCellsCommand.ForValue(address.Sheet, address, new TextValue("synthetic edit")), address)
            .Success.Should().BeTrue();
        original.UndoLastEdit().Success.Should().BeTrue();
        original.CanUndo.Should().BeFalse();
        original.CanRedo.Should().BeTrue();
        original.DirtyGeneration.Should().BeGreaterThan(0);
        var dirtyBefore = original.IsDirty;
        var b = context.WriteWorkbook("B");

        var dialogs = await context.ActivateAsync(b);

        GetSession(context.Window).Should().BeSameAs(original);
        original.IsDirty.Should().Be(dirtyBefore);
        original.CanRedo.Should().BeTrue();
        dialogs.Should().Be(0);
        AssertDocument(Windows().Single(window => window != context.Window), b, "B");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReentrantActivationDuringNewWindowOpened_PreservesBothRequestedDocuments(bool occupiedWindow) => Run(async context =>
    {
        var a = context.WriteWorkbook("A");
        var b = context.WriteWorkbook("B");
        var c = context.WriteWorkbook("C");
        var bItem = await context.GetFileAsync(b);
        var cItem = await context.GetFileAsync(c);
        WorkbookSession? original = null;
        if (occupiedWindow)
        {
            await context.OpenPathAsync(context.Window, a);
            original = GetSession(context.Window);
        }
        else
        {
            context.Window.AllowCloseWithoutDirtyPromptForParityCapture();
            context.Window.Close();
            Windows().Should().BeEmpty();
        }

        var intercepted = false;
        Task? nested = null;
        using var subscription = Window.WindowOpenedEvent.AddClassHandler<ShippingMainWindow>((candidate, _) =>
        {
            if (intercepted || ReferenceEquals(candidate, context.Window))
                return;
            intercepted = true;
            EventHandler? onOpened = null;
            onOpened = (_, _) =>
            {
                candidate.Opened -= onOpened;
                candidate.Activate();
                nested = context.StartActivation([cItem]);
            };
            candidate.Opened += onOpened;
        });
        try
        {
            (await context.CompleteAsync(context.StartActivation([bItem]))).Should().Be(0);
        }
        finally
        {
            if (nested is not null)
                await context.CompleteAsync(nested);
        }

        intercepted.Should().BeTrue("the first activation must expose a newly created shipping window");
        nested.Should().NotBeNull("the second request is injected by that window's actual Opened callback");
        Windows().Should().HaveCount(occupiedWindow ? 3 : 2,
            "a new window must be reserved before Show exposes it to reentrant native activation");
        AssertDocument(WindowFor(b), b, "B");
        AssertDocument(WindowFor(c), c, "C");
        if (occupiedWindow)
        {
            GetSession(context.Window).Should().BeSameAs(original);
            AssertDocument(context.Window, a, "A");
            context.AssertRecentFiles(a, b, c);
        }
        else
            context.AssertRecentFiles(b, c);
    });

    // These are harness watchdog contracts, not native activation latency assertions.
    [Fact]
    public Task ActivationWatchdog_CompletedSuccessAfterDeadline_IsAccepted() => Run(async context =>
    {
        (await context.CompleteAsync(Task.CompletedTask, watchdogTimeout: TimeSpan.Zero)).Should().Be(0);
    });

    [Fact]
    public Task ActivationWatchdog_CompletedFaultAfterDeadline_PropagatesOriginalFailure() => Run(async context =>
    {
        var expected = new InvalidOperationException("synthetic activation task failure");
        var operation = Task.FromException(expected);
        try
        {
            var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                context.CompleteAsync(operation, watchdogTimeout: TimeSpan.Zero));
            actual.Should().BeSameAs(expected);
        }
        finally
        {
            // Observe the controlled fault even when the old watchdog masks it in the red baseline.
            _ = operation.Exception;
        }
    });

    [Fact]
    public Task ActivationWatchdog_CompletedCancellationAfterDeadline_PropagatesCancellation() => Run(async context =>
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var operation = Task.FromCanceled(cancellation.Token);
        var actual = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            context.CompleteAsync(operation, watchdogTimeout: TimeSpan.Zero));
        actual.CancellationToken.Should().Be(cancellation.Token);
    });

    [Fact]
    public Task ActivationWatchdog_PendingTaskAfterDeadline_StillTimesOut() => Run(async context =>
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var actual = await Assert.ThrowsAsync<TimeoutException>(() =>
                context.CompleteAsync(pending.Task, watchdogTimeout: TimeSpan.Zero));
            actual.Message.Should().Be("The shipping native activation did not complete after its dialogs were canceled.");
            pending.Task.IsCompleted.Should().BeFalse();
        }
        finally
        {
            // Retire and await this exact controlled task; no background worker or orphan is created.
            pending.TrySetResult();
            await pending.Task;
        }
    });

    private static Task Run(Func<ActivationContext, Task> test) => Session.Dispatch(async () =>
    {
        Windows().Should().BeEmpty("this fixture must not own another test's shipping windows");
        using var directory = new TestTemporaryDirectory("freex-native-preservation-");
        var originalProduct = AppProduct.Current;
        var originalOptions = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var originalColors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ActivationContext? context = null;
        try
        {
            var profile = Path.Combine(directory.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "recent-colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            AppOptionsStore.StorePath.Should().Be(Path.Combine(profile, "options.json"));
            RecentColorsStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent-colors.json"));
            AutosaveSnapshotStore.CreateDefault(PlatformApplicationDataPathProvider.LocalInstance)
                .GetSnapshotPath("owned").Should().Be(Path.Combine(profile, "Recovery", "owned.fxl"));
            var window = new ShippingMainWindow([]);
            context = new ActivationContext(window, directory.Path, Path.Combine(profile, "recent.json"));
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            await DrainInputAsync();
            await test(context);
        }
        finally
        {
            try
            {
                try
                {
                    if (context is not null)
                        await context.ReapAsync();
                }
                finally
                {
                    foreach (var window in Windows())
                    {
                        foreach (var dialog in window.OwnedWindows.ToArray())
                            CancelDialog(dialog);
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                    }
                    await DrainInputAsync();
                    Windows().Should().BeEmpty();
                }
            }
            finally
            {
                AppProduct.Current = originalProduct;
                Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, originalOptions);
                Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, originalColors);
            }
        }
        return true;
    }, CancellationToken.None);

    private static ShippingMainWindow[] Windows()
    {
        var registry = typeof(ShippingMainWindow).GetField("WindowRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        return ((IEnumerable)registry.GetType().GetProperty("Windows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(registry)!)
            .Cast<ShippingMainWindow>().ToArray();
    }

    private static ShippingMainWindow WindowFor(string path) => Windows().Single(window => GetSession(window).CurrentFilePath == path);

    private static void AssertDocument(ShippingMainWindow window, string path, string marker)
    {
        var session = GetSession(window);
        session.CurrentFilePath.Should().Be(path);
        session.IsDirty.Should().BeFalse();
        var sheet = session.ActiveSheet;
        sheet.GetCell(new CellAddress(sheet.Id, 1, 1))!.Value.Should().Be(new TextValue(marker));
        window.Title.Should().Contain(Path.GetFileName(path));
    }

    private static WorkbookSession GetSession(ShippingMainWindow window) => Field<WorkbookSession>(window, "_session");

    private static T Field<T>(object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private static void Press(ShippingMainWindow window, Key key, PhysicalKey physicalKey)
    {
        window.KeyPress(key, RawInputModifiers.None, physicalKey, null);
        window.KeyRelease(key, RawInputModifiers.None, physicalKey, null);
    }

    private static void CancelDialog(Window dialog)
    {
        // Native activation can move focus to the modal owner. Click the real Cancel button
        // rather than routing a synthetic Escape through whichever top-level now has focus.
        var cancel = dialog.GetVisualDescendants().OfType<Button>().SingleOrDefault(control =>
            AutomationProperties.GetAutomationId(control) == "DirtyWorkbookCancelButton");
        if (cancel is not null)
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        else
            dialog.Close();
    }

    private static async Task DrainInputAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    private sealed class ActivationContext(ShippingMainWindow window, string directory, string recentPath)
    {
        private readonly List<Task> _tasks = [];
        public ShippingMainWindow Window { get; } = window;

        public string WriteWorkbook(string marker)
        {
            var workbook = WorkbookFactory.Create();
            var sheet = workbook.GetSheet("Sheet1")!;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue(marker));
            var path = Path.Combine(directory, marker + ".fxl");
            using var stream = File.Create(path);
            new NativeJsonAdapter().Save(workbook, stream);
            return path;
        }

        public string WriteTemplate()
        {
            var workbook = WorkbookFactory.Create();
            var sheet = workbook.GetSheet("Sheet1")!;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Template"));
            var path = Path.Combine(directory, "Template.xltx");
            using var stream = File.Create(path);
            new XlsxFileAdapter().Save(workbook, stream);
            return path;
        }

        public string WriteInvalidWorkbook()
        {
            var path = Path.Combine(directory, "Invalid.fxl");
            File.WriteAllText(path, "synthetic invalid JSON workbook");
            return path;
        }

        public Task StartOpenPath(ShippingMainWindow target, string path)
        {
            var task = (Task)typeof(ShippingMainWindow).GetMethod("OpenWorkbookPathAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(target, [path, null, true])!;
            _tasks.Add(task);
            return task;
        }

        public async Task OpenPathAsync(ShippingMainWindow target, string path) =>
            (await CompleteAsync(StartOpenPath(target, path))).Should().Be(0);

        public Task<int> ActivateAsync(params string[] paths) => ActivateAsync(paths, null);

        public async Task<int> ActivateAsync(string[] paths, Window? retainedDialog)
        {
            var items = new List<IStorageItem>();
            foreach (var path in paths)
                items.Add(await GetFileAsync(path));
            return await CompleteAsync(StartActivation(items), retainedDialog);
        }

        public async Task<IStorageFile> GetFileAsync(string path) =>
            Assert.IsAssignableFrom<IStorageFile>(await Window.StorageProvider.TryGetFileFromPathAsync(new Uri(path)));

        public Task StartActivation(IReadOnlyList<IStorageItem> items)
        {
            var task = (Task)typeof(ShippingApp).GetMethod("OpenNativeActivatedFilesAsync", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [items])!;
            _tasks.Add(task);
            return task;
        }

        // Cancel unexpected real dialogs so a regression becomes an assertion, not a hung host.
        // The busy-window case deliberately retains its already pending ordinary-Open dialog.
        public async Task<int> CompleteAsync(
            Task task,
            Window? retainedDialog = null,
            TimeSpan? watchdogTimeout = null)
        {
            var dismissed = new HashSet<Window>();
            var elapsed = Stopwatch.StartNew();
            do
            {
                await DrainInputAsync();
                foreach (var dialog in Windows().SelectMany(candidate => candidate.OwnedWindows).ToArray())
                    if (dialog != retainedDialog && dismissed.Add(dialog))
                        CancelDialog(dialog);
                if (!task.IsCompleted)
                    await Task.Delay(10);
                if (!task.IsCompleted && elapsed.Elapsed > (watchdogTimeout ?? TimeSpan.FromSeconds(15)))
                    throw new TimeoutException("The shipping native activation did not complete after its dialogs were canceled.");
            } while (!task.IsCompleted);
            try
            {
                await task;
            }
            finally
            {
                _tasks.Remove(task);
            }
            await DrainInputAsync();
            return dismissed.Count;
        }

        public async Task ReapAsync()
        {
            foreach (var task in _tasks.ToArray())
                await CompleteAsync(task);
        }

        public void AssertRecentFiles(params string[] expected)
        {
            var persisted = RecentFilesStore.Load(recentPath);
            persisted.LastLoadError.Should().BeNull();
            persisted.Snapshot().Select(entry => entry.Path).Should().BeEquivalentTo(expected);
        }
    }

}

file static class ShippingNativeActivationWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
