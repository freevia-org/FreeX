extern alias ProductionAvalonia;

using System.Collections;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.Protection;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Exercises the shipping protection forms, nested confirmation and their real session/model effects.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingProtectionDialogBehaviorTests
{
    private const string SyntheticPassword = "sheet-qa-password";
    private static readonly SheetProtectionPermission[] ChosenPermissions =
        [SheetProtectionPermission.SelectLockedCells, SheetProtectionPermission.Sort];
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task ConfirmationCancel_ReturnsToUnchangedParent_AndParentCancelDoesNotProtect() => Run(async fixture =>
    {
        var before = fixture.Capture();
        var parent = await fixture.OpenAsync();
        ConfigureProtectInputs(parent, SyntheticPassword);
        var child = await OpenConfirmationAsync(parent);

        Click(child, "ConfirmProtectionPasswordCancelButton");
        await DrainAsync();

        child.IsVisible.Should().BeFalse();
        parent.IsVisible.Should().BeTrue();
        parent.OwnedWindows.Should().BeEmpty();
        fixture.PendingOpener!.IsCompleted.Should().BeFalse();
        Find<TextBox>(parent, "ProtectSheetPasswordBox").Text.Should().Be(SyntheticPassword);
        ReadPermissions(parent).Should().BeEquivalentTo(ChosenPermissions);
        fixture.AssertUnchanged(before);

        Click(parent, "ProtectSheetCancelButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged(before);
    });

    [Fact]
    public Task ConfirmationMismatch_ShowsOwnedWarning_AndKeepsBothFormsWithoutMutation() => Run(async fixture =>
    {
        var before = fixture.Capture();
        var parent = await fixture.OpenAsync();
        ConfigureProtectInputs(parent, SyntheticPassword);
        var child = await OpenConfirmationAsync(parent);
        var input = Find<TextBox>(child, "ConfirmProtectionPasswordBox");
        input.Text = "different-synthetic-password";

        Click(child, "ConfirmProtectionPasswordOkButton");
        await DrainAsync();

        var warning = child.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        warning.Owner.Should().BeSameAs(child);
        warning.MessageIcon.Should().Be(UserMessageIcon.Warning);
        warning.MessageButtons.Should().Be(UserMessageButtons.Ok);
        warning.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text)
            .Should().Contain(UiText.Get("Protection_TheConfirmationPasswordDoesNotMatch"));
        parent.IsVisible.Should().BeTrue();
        child.IsVisible.Should().BeTrue();
        fixture.PendingOpener!.IsCompleted.Should().BeFalse();
        fixture.AssertUnchanged(before);

        warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();

        child.IsVisible.Should().BeTrue();
        child.OwnedWindows.Should().BeEmpty();
        child.FocusManager!.GetFocusedElement().Should().BeSameAs(input);
        input.SelectionStart.Should().Be(0);
        input.SelectionEnd.Should().Be(input.Text!.Length);
        fixture.AssertUnchanged(before);

        Click(child, "ConfirmProtectionPasswordCancelButton");
        await DrainAsync();
        Click(parent, "ProtectSheetCancelButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged(before);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Accept_ProtectsWithChosenPermissions_UsesHistory_AndRoundTripsTheUiProducedWorkbook(bool withPassword) =>
        Run(async fixture =>
        {
            var before = fixture.Capture();
            var password = withPassword ? SyntheticPassword : string.Empty;
            await fixture.ProtectThroughFormsAsync(password);

            AssertProtected(fixture.Sheet, password);
            // Both hosts dispatch the same successful non-noop Core protection command. CommandBus
            // pushes that command once and uses its Revert; this is not an assumed Excel Undo rule.
            fixture.WorkbookSession.UndoStackDepth.Should().Be(before.UndoDepth + 1);
            fixture.WorkbookSession.PeekUndoCommand()!.Label.Should().Be("Protect Sheet");
            fixture.WorkbookSession.IsDirty.Should().BeTrue();

            AssertXlsxRoundTripOfUiWorkbook(fixture, password);

            fixture.WorkbookSession.UndoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            before.Model.AssertMatches(fixture.Sheet);
            fixture.WorkbookSession.UndoStackDepth.Should().Be(before.UndoDepth);
            fixture.WorkbookSession.CanRedo.Should().BeTrue();
            // The fixture explicitly records its newly adopted workbook as the clean savepoint.
            fixture.WorkbookSession.IsDirty.Should().BeFalse();

            fixture.WorkbookSession.RedoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            AssertProtected(fixture.Sheet, password);
            fixture.WorkbookSession.UndoStackDepth.Should().Be(before.UndoDepth + 1);
            fixture.WorkbookSession.IsDirty.Should().BeTrue();
            AssertXlsxRoundTripOfUiWorkbook(fixture, password);
        });

    [Fact]
    public Task Unprotect_WrongPasswordKeepsTheShippingFormAndState_ThenCorrectPasswordCanBeUndone() => Run(async fixture =>
    {
        // Establish protection through the actual accepted parent/child forms, not command.Apply.
        await fixture.ProtectThroughFormsAsync(SyntheticPassword);
        var before = fixture.Capture();
        var canceled = await fixture.OpenAsync();
        Find<TextBox>(canceled, "ProtectSheetPasswordBox").Text = SyntheticPassword;
        Click(canceled, "ProtectSheetCancelButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged(before);

        var parent = await fixture.OpenAsync();
        var password = Find<TextBox>(parent, "ProtectSheetPasswordBox");
        password.Text = "wrong-synthetic-password";

        Click(parent, "ProtectSheetOkButton");
        await DrainAsync();

        parent.IsVisible.Should().BeTrue();
        parent.OwnedWindows.Should().BeEmpty();
        fixture.PendingOpener!.IsCompleted.Should().BeFalse();
        var warning = Find<TextBlock>(parent, "ProtectSheetWarningText");
        warning.IsVisible.Should().BeTrue();
        warning.Text.Should().NotBeNullOrWhiteSpace();
        fixture.AssertUnchanged(before);

        // Correct the input in the SAME still-open form after the rejected attempt.
        password.Text = SyntheticPassword;
        Click(parent, "ProtectSheetOkButton");
        await fixture.AwaitClosedAsync();

        fixture.Sheet.IsProtected.Should().BeFalse();
        fixture.Sheet.ProtectionPassword.Should().BeNull();
        fixture.Sheet.ProtectionPermissions.Should().BeEmpty();
        fixture.Sheet.ProtectionMetadata.Should().BeNull();
        fixture.WorkbookSession.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        fixture.WorkbookSession.PeekUndoCommand()!.Label.Should().Be("Unprotect Sheet");

        fixture.WorkbookSession.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        before.Model.AssertMatches(fixture.Sheet);
        fixture.WorkbookSession.UndoStackDepth.Should().Be(before.UndoDepth);
    });

    private static async Task<Window> OpenConfirmationAsync(Window parent)
    {
        Click(parent, "ProtectSheetOkButton");
        await DrainAsync();
        var child = parent.OwnedWindows.Should().ContainSingle().Which;
        AutomationProperties.GetAutomationId(child).Should().Be("ConfirmProtectionPasswordDialog");
        child.Owner.Should().BeSameAs(parent);
        child.IsVisible.Should().BeTrue();
        return child;
    }

    private static void ConfigureProtectInputs(Window parent, string password)
    {
        Find<TextBox>(parent, "ProtectSheetPasswordBox").Text = password;
        for (var index = 0; index < SheetProtectionOptions.All.Count; index++)
            Find<CheckBox>(parent, $"ProtectSheetPermission{index}Box").IsChecked =
                ChosenPermissions.Contains(SheetProtectionOptions.All[index].Permission);
    }

    private static IEnumerable<SheetProtectionPermission> ReadPermissions(Window parent) =>
        SheetProtectionOptions.All.Where((_, index) =>
            Find<CheckBox>(parent, $"ProtectSheetPermission{index}Box").IsChecked == true)
            .Select(option => option.Permission);

    private static void AssertProtected(Sheet sheet, string password)
    {
        sheet.IsProtected.Should().BeTrue();
        sheet.ProtectionPermissions.Should().BeEquivalentTo(ChosenPermissions);
        if (password.Length == 0)
            sheet.ProtectionPassword.Should().BeNull();
        else
        {
            sheet.ProtectionPassword.Should().NotBe(password);
            ProtectionPasswordHelper.VerifyStoredPassword(sheet.ProtectionPassword, password).Should().BeTrue();
            ProtectionPasswordHelper.VerifyStoredPassword(sheet.ProtectionPassword, "wrong-synthetic-password").Should().BeFalse();
        }
    }

    private static void AssertXlsxRoundTripOfUiWorkbook(ProtectionFixture fixture, string password)
    {
        // The serialized input is the very workbook modified by the shipping form callbacks.
        // This is adapter persistence proof; it does not claim native picker/permission coverage.
        using var output = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(fixture.WorkbookSession.Workbook, output);
        output.Length.Should().BeGreaterThan(0);
        output.Position = 0;
        var loaded = adapter.Load(output);
        var sheet = loaded.Sheets.Single(item => item.Name == fixture.Sheet.Name);
        AssertProtected(sheet, password);
    }

    private static Task Run(Func<ProtectionFixture, Task> test) => Headless.Dispatch(async () =>
    {
        using var directory = new TestTemporaryDirectory("freex-shipping-protection-");
        var originalProduct = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        ProtectionFixture? fixture = null;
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
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            await DrainAsync();
            fixture = new ProtectionFixture(window);
            await test(fixture);
        }
        finally
        {
            try
            {
                if (window is not null)
                {
                    try
                    {
                        CloseOwnedChildren(window);
                        await DrainAsync();
                        if (fixture?.PendingOpener is { } pending)
                            await pending.WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    finally
                    {
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                        await DrainAsync();
                        var registry = typeof(ShippingMainWindow).GetField("WindowRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                        ((IEnumerable)registry.GetType().GetProperty("Windows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(registry)!)
                            .Cast<ShippingMainWindow>().Should().NotContain(window);
                    }
                }
            }
            finally
            {
                AppProduct.Current = originalProduct;
                Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, options);
                Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, colors);
            }
        }
        return true;
    }, CancellationToken.None);

    private sealed class ProtectionFixture
    {
        private readonly ShippingMainWindow _window;

        public ProtectionFixture(ShippingMainWindow window)
        {
            _window = window;
            WorkbookSession = (WorkbookSession)typeof(ShippingMainWindow)
                .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Sheet = WorkbookSession.ActiveSheet;
            Sheet.SetCell(CellAddress.Parse("A1", Sheet.Id), new TextValue("Synthetic protection fixture"));
            // This newly adopted fixture is clean at its initial history position. No file save is claimed.
            WorkbookSession.MarkSavedFromHost();
        }

        public WorkbookSession WorkbookSession { get; }
        public Sheet Sheet { get; }
        public Task? PendingOpener { get; private set; }

        public async Task<Window> OpenAsync()
        {
            if (PendingOpener is { } previous)
                previous.IsCompleted.Should().BeTrue();
            PendingOpener = (Task)typeof(ShippingMainWindow)
                .GetMethod("ShowProtectSheetDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, null)!;
            await DrainAsync();
            var parent = _window.OwnedWindows.Should().ContainSingle().Which;
            AutomationProperties.GetAutomationId(parent).Should().Be("ProtectSheetDialog");
            parent.Owner.Should().BeSameAs(_window);
            parent.IsVisible.Should().BeTrue();
            return parent;
        }

        public async Task ProtectThroughFormsAsync(string password)
        {
            var parent = await OpenAsync();
            ConfigureProtectInputs(parent, password);
            if (password.Length > 0)
            {
                var child = await OpenConfirmationAsync(parent);
                Find<TextBox>(child, "ConfirmProtectionPasswordBox").Text = password;
                Click(child, "ConfirmProtectionPasswordOkButton");
            }
            else
            {
                Click(parent, "ProtectSheetOkButton");
                await DrainAsync();
                parent.OwnedWindows.Should().BeEmpty();
            }
            await AwaitClosedAsync();
        }

        public async Task AwaitClosedAsync()
        {
            await PendingOpener!.WaitAsync(TimeSpan.FromSeconds(5));
            await DrainAsync();
            _window.OwnedWindows.Should().BeEmpty();
        }

        public StateSnapshot Capture() => new(
            ModelSnapshot.Capture(Sheet), WorkbookSession.UndoStackDepth, WorkbookSession.UndoStackVersion,
            WorkbookSession.IsDirty, WorkbookSession.DirtyGeneration);

        public void AssertUnchanged(StateSnapshot expected)
        {
            expected.Model.AssertMatches(Sheet);
            WorkbookSession.UndoStackDepth.Should().Be(expected.UndoDepth);
            WorkbookSession.UndoStackVersion.Should().Be(expected.UndoVersion);
            WorkbookSession.IsDirty.Should().Be(expected.IsDirty);
            WorkbookSession.DirtyGeneration.Should().Be(expected.DirtyGeneration);
        }
    }

    private sealed record StateSnapshot(ModelSnapshot Model, int UndoDepth, long UndoVersion, bool IsDirty, int DirtyGeneration);

    private sealed record ModelSnapshot(
        bool IsProtected, string? Password, SheetProtectionPermission[] Permissions,
        bool HasMetadata, KeyValuePair<string, string>[] Metadata)
    {
        public static ModelSnapshot Capture(Sheet sheet) => new(
            sheet.IsProtected, sheet.ProtectionPassword, sheet.ProtectionPermissions.ToArray(),
            sheet.ProtectionMetadata is not null, sheet.ProtectionMetadata?.All.ToArray() ?? []);

        public void AssertMatches(Sheet sheet)
        {
            sheet.IsProtected.Should().Be(IsProtected);
            sheet.ProtectionPassword.Should().Be(Password);
            sheet.ProtectionPermissions.Should().Equal(Permissions);
            (sheet.ProtectionMetadata is not null).Should().Be(HasMetadata);
            (sheet.ProtectionMetadata?.All.ToArray() ?? []).Should().BeEquivalentTo(Metadata);
        }
    }

    private static T Find<T>(Window dialog, string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static void Click(Window dialog, string id) =>
        Find<Button>(dialog, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void CloseOwnedChildren(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray())
        {
            CloseOwnedChildren(child);
            child.Close();
        }
    }

    private static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}

file static class ShippingProtectionWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
