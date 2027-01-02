extern alias ProductionAvalonia;

using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Services;
using FreeX.App.Presentation.Backstage;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Actual shipping New pane with current public storage APIs. The original source has
/// no chooser, so these compile before the repair and fail at the missing consumer control.
/// Managed bookmark lifecycle proof only; native folder grants/cold process remain separate.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingPersonalTemplatesLibraryTests
{
    [Fact]
    public Task FolderChoiceUnavailable_OwnedWarningReturnsFocusWithoutChangingLocationOrWorkbook() =>
        Run(async (fixture, window, storage) =>
        {
            var before = fixture.Capture();
            storage.Failure = "revoked";
            var choose = Choose(ShowNew(window));
            choose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => window.OwnedWindows.Any());
            var warning = window.OwnedWindows.Should().ContainSingle().Which;
            warning.Owner.Should().BeSameAs(window);
            try
            {
                warning.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).Should()
                    .Contain(UiText.Get("Backstage_New_TemplateFolderUnavailable"));
                File.Exists(StorePath()).Should().BeFalse();
                fixture.AssertModelUnchanged(before);
            }
            finally { warning.Close(); }
            await UntilAsync(() => choose.IsEnabled);
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(choose);
            storage.ActiveLeases.Should().Be(0);
        });

    [Fact]
    public Task FolderPickerCancel_DuplicateClickDoesNotMutateWorkbookOrCreateLocation() =>
        Run(async (fixture, window, storage) =>
        {
            var before = fixture.Capture();
            var pane = ShowNew(window);
            var choose = Choose(pane);
            storage.HoldPicker = true;
            choose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => storage.PickerCalls == 1);
            try
            {
                choose.IsEnabled.Should().BeFalse();
                choose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Fixture.DrainAsync();
                storage.PickerCalls.Should().Be(1);
            }
            finally { storage.CancelPicker(); }
            await UntilAsync(() => choose.IsEnabled);
            fixture.AssertModelUnchanged(before);
            File.Exists(StorePath()).Should().BeFalse();
            storage.ActiveLeases.Should().Be(0);
        });

    [Fact]
    public Task SelectedFolder_PersistsThenRestoresInAFreshWindowWithoutAnotherPicker() =>
        Run(async (fixture, window, storage) =>
        {
            var before = fixture.Capture();
            var pane = ShowNew(window);
            Choose(pane).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => Templates(pane).Length == 1);
            File.Exists(StorePath()).Should().BeTrue();
            var saved = File.ReadAllBytes(StorePath());
            storage.PickerCalls.Should().Be(1);
            fixture.AssertModelUnchanged(before);
            ShippingMainWindow? reopened = null;
            try
            {
                reopened = new ShippingMainWindow([]);
                IsolateDefaultLibrary(reopened);
                reopened.Show();
                await Fixture.DrainAsync();
                var restored = ShowNew(reopened);
                Choose(restored); // Compile-safe baseline also establishes the actual chooser exists.
                await UntilAsync(() => Templates(restored).Length == 1);
                AutomationProperties.GetName(Templates(restored).Single()).Should().Be("Library-Synthetic");
                storage.PickerCalls.Should().Be(1, "a fresh window must restore the persisted folder bookmark");
                File.ReadAllBytes(StorePath()).Should().Equal(saved);
                storage.ActiveLeases.Should().Be(0);
            }
            finally
            {
                if (reopened is not null)
                {
                    reopened.AllowCloseWithoutDirtyPromptForParityCapture();
                    reopened.Close();
                    await Fixture.DrainAsync();
                }
            }
        });

    [Fact]
    public Task TemplateOpen_ReacquiresFolderAndHoldsItUntilActualUntitledWorkbookLoadCompletes() =>
        Run(async (fixture, window, storage) =>
        {
            var pane = ShowNew(window);
            Choose(pane).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => Templates(pane).Length == 1);
            var sourceBytes = File.ReadAllBytes(storage.TemplatePath);
            storage.HoldOpen = true;
            storage.OnOpenLeaseDispose = () => Session(window).ActiveSheet.GetValue(1, 1);
            Templates(pane).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => storage.ChildOpenCalls == 1);
            try
            {
                storage.ActiveLeases.Should().Be(1, "the folder remains granted while the real consumer awaits its child");
                Session(window).Should().BeSameAs(fixture.Session);
            }
            finally { storage.AllowOpen(); }
            // The open releases its folder lease only once the actual load has finished, so wait for
            // that rather than for a fixed time: a cold first load takes seconds on a busy runner.
            await UntilSettledAsync(storage.OpenLeaseReleased);
            storage.ActiveLeases.Should().Be(0);
            Session(window).ActiveSheet.GetValue(1, 1).Should().Be(new TextValue("TEMPLATE-ORIGINAL"));
            storage.ValueAtOpenLeaseDispose.Should().Be(new TextValue("TEMPLATE-ORIGINAL"),
                "the lease must cover the awaited production load, not only enumeration or path lookup");
            Session(window).CurrentFilePath.Should().BeNull("templates open as new documents, never adopt the source path");
            Session(window).DisplayName.Should().Be("Library-Synthetic");
            Session(window).IsDirty.Should().BeFalse();
            File.ReadAllBytes(storage.TemplatePath).Should().Equal(sourceBytes);
            Session(window).CurrentFileAccessIdentity.Should().BeNull("folder authorization is not a backing workbook identity");
        });

    [Fact]
    public Task TemplateOpen_RevokedAfterListing_ReturnsToChooserWithoutRetargetingOrChangingWorkbook() =>
        Run(async (fixture, window, storage) =>
        {
            var pane = ShowNew(window);
            var choose = Choose(pane);
            choose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => Templates(pane).Length == 1);
            var before = fixture.Capture();
            var saved = File.ReadAllBytes(StorePath());
            var original = File.ReadAllBytes(storage.TemplatePath);
            storage.Failure = "revoked";

            Templates(pane).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => window.OwnedWindows.Any());
            var warning = window.OwnedWindows.Should().ContainSingle().Which;
            try
            {
                warning.Owner.Should().BeSameAs(window);
                fixture.AssertModelUnchanged(before);
            }
            finally { warning.Close(); }
            await UntilAsync(() => choose.IsEnabled);

            var status = Fixture.Find<TextBlock>(pane, "BackstageNewTemplateFolderStatus");
            status.IsVisible.Should().BeTrue("revoked template access must show the rechoose state");
            status.Text.Should().Be(UiText.Get("Backstage_New_TemplateFolderUnavailable"));
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(choose);
            File.ReadAllBytes(StorePath()).Should().Equal(saved);
            File.ReadAllBytes(storage.TemplatePath).Should().Equal(original);
            storage.ActiveLeases.Should().Be(0);
            fixture.AssertModelUnchanged(before);
        });

    [Theory]
    [InlineData("revoked")]
    [InlineData("mismatched")]
    public Task SavedFolder_RevokedOrMismatchedBookmarkDoesNotRetargetOrMutateWorkbook(string failure) =>
        Run(async (fixture, window, storage) =>
        {
            var pane = ShowNew(window);
            Choose(pane).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => Templates(pane).Length == 1);
            var before = fixture.Capture();
            var saved = File.ReadAllBytes(StorePath());
            storage.Failure = failure;
            pane = ShowNew(window);
            await UntilAsync(() => Fixture.Find<TextBlock>(pane, "BackstageNewTemplateFolderStatus").IsVisible);
            Fixture.Find<TextBlock>(pane, "BackstageNewTemplateFolderStatus").Text.Should()
                .Be(UiText.Get("Backstage_New_TemplateFolderUnavailable"));
            Templates(pane).Should().BeEmpty();
            Choose(pane).IsEnabled.Should().BeTrue();
            File.ReadAllBytes(StorePath()).Should().Equal(saved, "a bookmark may not be rebound to a different directory");
            storage.ActiveLeases.Should().Be(0);
            fixture.AssertModelUnchanged(before);
        });

    [Fact]
    public Task MalformedSavedLocation_ShowsUnavailableWithoutUsingPayloadOrMutatingWorkbook() =>
        Run(async (fixture, window, storage) =>
        {
            Choose(ShowNew(window));
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath())!);
            File.WriteAllText(StorePath(), "{\"Version\":1,\"LocalPath\":null,\"BookmarkPayload\":42}");
            var before = fixture.Capture();
            var pane = ShowNew(window);
            await UntilAsync(() => Fixture.Find<TextBlock>(pane, "BackstageNewTemplateFolderStatus").IsVisible);
            Templates(pane).Should().BeEmpty();
            storage.BookmarkCalls.Should().Be(0);
            fixture.AssertModelUnchanged(before);
        });

    private static async Task Run(Func<Fixture, ShippingMainWindow, Storage, Task> test)
    {
        using var files = new TestTemporaryDirectory("freex-template-library-");
        var storage = new Storage(files.Path);
        await Fixture.Run(async fixture =>
        {
            var window = (ShippingMainWindow)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            IsolateDefaultLibrary(window);
            try { await test(fixture, window, storage); }
            finally
            {
                storage.CancelPicker();
                storage.AllowOpen();
                await UntilAsync(() => storage.ActiveLeases == 0);
                storage.ActiveLeases.Should().Be(0);
            }
        }, "en-US", configureServices: () => ScopedStorageProviderFactoryOverride.Enter(storage));
    }

    private static Control ShowNew(ShippingMainWindow window)
    {
        typeof(ShippingMainWindow).GetMethod("ShowBackstageOverlay", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
        var frame = (AvaloniaBackstageFrame)typeof(ShippingMainWindow).GetField("_backstageOverlay",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        frame.TryActivateEntry("freex.backstage.pane.new").Should().BeTrue();
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return frame.CurrentPaneContent!;
    }
    private static void IsolateDefaultLibrary(ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetProperty("LiveBackstagePersonalTemplatesProvider",
            BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window,
            (Func<IReadOnlyList<FreeXBackstageTemplateEntry>>)(() => []));
    private static Button Choose(Control pane) => pane.GetVisualDescendants().OfType<Button>()
        .Where(button => AutomationProperties.GetAutomationId(button) == "BackstageNewChooseTemplatesFolderButton")
        .Should().ContainSingle("the actual New pane needs an explicit personal-templates folder chooser").Which;
    private static Button[] Templates(Control pane) => pane.GetVisualDescendants().OfType<Button>()
        .Where(button => AutomationProperties.GetAutomationId(button) == "BackstageNewTemplateButton").ToArray();
    private static WorkbookSession Session(ShippingMainWindow window) =>
        (WorkbookSession)typeof(ShippingMainWindow).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    private static string StorePath() => JsonSettingsStore<Dictionary<string, string>>.GetProductFilePath(
        "personal-templates.json", PlatformApplicationDataPathProvider.Instance);
    // Waits for an operation of the app itself to finish, however long it takes; the bound only
    // catches a real hang.
    private static async Task UntilSettledAsync(Task settled)
    {
        var hang = DateTime.UtcNow.AddSeconds(60);
        while (!settled.IsCompleted && DateTime.UtcNow < hang) { await Fixture.DrainAsync(); await Task.Delay(10); }
        settled.IsCompleted.Should().BeTrue("the template open must finish and release its folder lease");
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline) { await Fixture.DrainAsync(); await Task.Delay(10); }
        condition().Should().BeTrue("the bounded actual New-pane operation must settle");
    }
    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?> invoke) where T : class
    {
        var proxy = DispatchProxy.Create<T, ShippingPrintReadyPdfSaveTests.StorageDispatchProxy>();
        ((ShippingPrintReadyPdfSaveTests.StorageDispatchProxy)(object)proxy).Dispatch = invoke;
        return proxy;
    }

    private sealed class Storage : IStorageProviderFactory
    {
        private readonly string _folder;
        private readonly TaskCompletionSource<IReadOnlyList<IStorageFolder>> _pick = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _openLeaseReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Storage(string folder)
        {
            _folder = folder;
            TemplatePath = Path.Combine(folder, "Library-Synthetic.xltx");
            var workbook = WorkbookFactory.Create(new WorkbookCreationOptions(UserName: ""));
            workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 1, 1), new TextValue("TEMPLATE-ORIGINAL"));
            using var stream = File.Create(TemplatePath);
            new XltxFileAdapter().Save(workbook, stream);
        }
        public string TemplatePath { get; }
        public bool HoldPicker { get; set; }
        public bool HoldOpen { get; set; }
        public string? Failure { get; set; }
        public int PickerCalls { get; private set; }
        public int BookmarkCalls { get; private set; }
        public int ChildOpenCalls { get; private set; }
        public int ActiveLeases { get; private set; }
        public Func<ScalarValue>? OnOpenLeaseDispose { get; set; }
        public ScalarValue? ValueAtOpenLeaseDispose { get; private set; }
        public Task OpenLeaseReleased => _openLeaseReleased.Task;
        public void CancelPicker() => _pick.TrySetResult([]);
        public void AllowOpen() => _open.TrySetResult();
        public IStorageProvider CreateProvider(TopLevel topLevel) => Proxy<IStorageProvider>((method, args) => method.Name switch
        {
            "get_CanPickFolder" or "get_CanOpen" or "get_CanSave" => true,
            "OpenFolderPickerAsync" => PickAsync(),
            "OpenFolderBookmarkAsync" => ReopenAsync((string)args![0]!),
            _ => throw new NotSupportedException("Unexpected controlled provider member: " + method.Name),
        });
        private Task<IReadOnlyList<IStorageFolder>> PickAsync()
        {
            PickerCalls++;
            return HoldPicker ? _pick.Task : Task.FromResult<IReadOnlyList<IStorageFolder>>([Folder(bookmarked: false)]);
        }
        private Task<IStorageBookmarkFolder?> ReopenAsync(string bookmark)
        {
            bookmark.Should().Be("opaque-synthetic-folder-bookmark");
            BookmarkCalls++;
            return Task.FromResult(Failure == "revoked" ? null : Folder(bookmarked: true));
        }
        private IStorageBookmarkFolder Folder(bool bookmarked)
        {
            if (bookmarked) ActiveLeases++;
            var disposed = false;
            var openIntent = false;
            return Proxy<IStorageBookmarkFolder>((method, args) =>
            {
                switch (method.Name)
                {
                    case "get_Path": return new Uri(Failure == "mismatched" && bookmarked ? Path.Combine(_folder, "different") : _folder);
                    case "get_Name": return "Synthetic Templates";
                    case "get_CanBookmark": return true;
                    case "SaveBookmarkAsync": return Task.FromResult<string?>("opaque-synthetic-folder-bookmark");
                    case "GetItemsAsync": return Items();
                    case "GetFileAsync": openIntent = true; return ChildAsync((string)args![0]!);
                    case "Dispose":
                        if (!disposed && bookmarked)
                        {
                            ActiveLeases--;
                            if (openIntent && OnOpenLeaseDispose is not null) ValueAtOpenLeaseDispose = OnOpenLeaseDispose();
                            if (openIntent) _openLeaseReleased.TrySetResult();
                        }
                        disposed = true; return null;
                    default: throw new NotSupportedException("Unexpected controlled folder member: " + method.Name);
                }
            });
        }
        private async IAsyncEnumerable<IStorageItem> Items()
        {
            await Task.Yield();
            yield return FileItem(TemplatePath);
            yield return FileItem(Path.Combine(_folder, "ignored.txt"));
            yield return FileItem(Path.Combine(_folder, "~$Lock.xltx"));
        }
        private async Task<IStorageFile?> ChildAsync(string name)
        {
            name.Should().Be(Path.GetFileName(TemplatePath));
            ChildOpenCalls++;
            if (HoldOpen) await _open.Task;
            return FileItem(TemplatePath);
        }
        private static IStorageFile FileItem(string path) => Proxy<IStorageFile>((method, args) => method.Name switch
        {
            "get_Path" => new Uri(path),
            "get_Name" => Path.GetFileName(path),
            "get_CanBookmark" => false,
            "Dispose" => null,
            _ => throw new NotSupportedException("Unexpected controlled item member: " + method.Name),
        });
    }
}

file static class PersonalTemplatesTestWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
