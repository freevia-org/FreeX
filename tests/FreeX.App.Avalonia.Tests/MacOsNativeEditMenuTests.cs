using System.Reflection;
using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.Backstage;
using FreeX.App.Presentation.Shell;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class MacOsNativeEditMenuTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task FormulaEditor_CopyCutAndPasteUseSelectedTextWithoutCommittingTheCell() =>
        Run(async window =>
        {
            var address = window.Session.ActiveCell;
            var oldValue = window.Session.ActiveSheet.GetValue(address);
            window.BeginFormulaEditForTest(address, "Pending");
            var editor = GetField<TextBox>(window, "_formulaBox");
            editor.Focus().Should().BeTrue();
            editor.SelectionStart = 1;
            editor.SelectionEnd = 4;
            var clipboard = new AvaloniaPlatformClipboard(() => window.Clipboard,
                new AvaloniaPlatformClipboardOptions(FlushAfterWrite: false));

            await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Copy);
            await DrainInputAsync();
            (await clipboard.ReadTextAsync()).Value.Should().Be("end");
            editor.Text.Should().Be("Pending");
            window.Session.ActiveSheet.GetValue(address).Should().Be(oldValue);
            window.Session.FormulaEditAddress.Should().Be(address);

            await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Cut);
            await DrainInputAsync();
            editor.Text.Should().Be("Ping");
            (await clipboard.ReadTextAsync()).Value.Should().Be("end");

            (await clipboard.WriteAsync(new PlatformClipboardContent(Text: "aste"))).IsSuccess.Should().BeTrue();
            editor.CaretIndex = 1;
            editor.SelectionStart = editor.SelectionEnd = 1;
            await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Paste);
            await DrainInputAsync();
            editor.Text.Should().Be("Pasteing");
            window.Session.ActiveSheet.GetValue(address).Should().Be(oldValue);
            window.Session.FormulaEditAddress.Should().Be(address);
            window.Session.IsDirty.Should().BeFalse("native text edits must stay pending until a cell commit");
        });

    [Fact]
    public Task FormulaEditor_SelectAllKeepsTheWorksheetSelectionAndPendingEdit() =>
        Run(async window =>
        {
            var range = window.Session.SelectedRange;
            window.BeginFormulaEditForTest(window.Session.ActiveCell, "Pending formula");
            var editor = GetField<TextBox>(window, "_formulaBox");
            editor.Focus().Should().BeTrue();
            editor.SelectionStart = editor.SelectionEnd = 2;

            await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.SelectAll);

            editor.SelectedText.Should().Be("Pending formula");
            window.Session.SelectedRange.Should().Be(range);
            window.Session.FormulaEditAddress.Should().NotBeNull();
        });

    [Fact]
    public Task OwnedModelessEditor_UndoRedoAndSelectAllStayInsideTheDialog() =>
        Run(async window =>
        {
            var editor = new TextBox { Text = "original", IsUndoEnabled = true };
            var dialog = new Window { Content = editor, Width = 320, Height = 120 };
            try
            {
                dialog.Show(window);
                editor.Focus().Should().BeTrue();
                editor.SelectAll();
                dialog.KeyTextInput("changed");
                await DrainInputAsync();
                editor.Text.Should().Be("changed");
                editor.CanUndo.Should().BeTrue();

                window.RefreshNativeTextEditMenuAvailability();
                GetField<NativeMenuItem>(window, "_undoMenuItem").IsEnabled.Should().BeTrue(
                    "the dialog has text undo even though the workbook has no undo history");
                await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Undo);
                editor.Text.Should().Be("original");
                await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Redo);
                editor.Text.Should().Be("changed");
                await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.SelectAll);
                editor.SelectedText.Should().Be("changed");
                window.Session.IsDirty.Should().BeFalse();
                window.Session.CanUndo.Should().BeFalse();
            }
            finally
            {
                dialog.Close();
            }
        });

    [Fact]
    public Task ReadOnlyEditor_DisablesMutationsAndNeverFallsThroughToWorksheetCommands() =>
        Run(async window =>
        {
            var editor = new TextBox { Text = "read only", IsReadOnly = true };
            var dialog = new Window { Content = editor, Width = 320, Height = 120 };
            try
            {
                dialog.Show(window);
                editor.Focus().Should().BeTrue();
                editor.SelectAll();
                window.RefreshNativeTextEditMenuAvailability();

                GetField<NativeMenuItem>(window, "_copyMenuItem").IsEnabled.Should().BeTrue();
                GetField<NativeMenuItem>(window, "_selectAllMenuItem").IsEnabled.Should().BeTrue();
                foreach (var field in new[] { "_cutMenuItem", "_pasteMenuItem", "_undoMenuItem", "_redoMenuItem" })
                    GetField<NativeMenuItem>(window, field).IsEnabled.Should().BeFalse();

                await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Cut);
                await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Paste);
                editor.Text.Should().Be("read only");
                window.Session.IsDirty.Should().BeFalse();
                window.Session.FormulaEditAddress.Should().BeNull();
            }
            finally
            {
                dialog.Close();
            }
        });

    [Fact]
    public Task OwnedDialogButtonFocus_DisablesEditCommandsAndKeepsWorksheetSelection() =>
        Run(async window =>
        {
            var button = new Button { Content = "Find Next" };
            var dialog = new Window { Content = button, Width = 320, Height = 120 };
            var range = window.Session.SelectedRange;
            try
            {
                dialog.Show(window);
                button.Focus().Should().BeTrue();
                window.FocusManager!.GetFocusedElement().Should().BeSameAs(button);
                window.OwnedWindows.Should().Contain(dialog);
                window.RefreshNativeTextEditMenuAvailability();
                GetField<NativeMenuItem>(window, "_selectAllMenuItem").IsEnabled.Should().BeFalse();
                GetField<NativeMenuItem>(window, "_pasteMenuItem").IsEnabled.Should().BeFalse();

                await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.SelectAll);
                window.Session.SelectedRange.Should().Be(range);
            }
            finally
            {
                dialog.Close();
            }
        });

    [Fact]
    public Task WorksheetFocus_SelectAllStillUsesTheWorkbookCommand() =>
        Run(async window =>
        {
            window.ActiveCellBorderForTest!.Focus().Should().BeTrue();
            await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.SelectAll);
            window.Session.SelectedRange.CellCount.Should().BeGreaterThan(1);
        });

    [Theory]
    [InlineData(NativeMenuItemId.Undo)]
    [InlineData(NativeMenuItemId.Redo)]
    [InlineData(NativeMenuItemId.Cut)]
    [InlineData(NativeMenuItemId.Copy)]
    [InlineData(NativeMenuItemId.Paste)]
    [InlineData(NativeMenuItemId.SelectAll)]
    public Task BackstageRailFocus_NativeEditCommandsKeepTheHiddenWorksheetAndClipboardUnchanged(
        NativeMenuItemId command) => Run(async window =>
        {
            var address = window.Session.ActiveCell;
            SeedUndoAndRedo(window, address);
            var value = window.Session.ActiveSheet.GetValue(address);
            var range = window.Session.SelectedRange;
            var depth = window.Session.UndoStackDepth;
            var historyVersion = window.Session.UndoStackVersion;
            var dirty = window.Session.IsDirty;
            var clipboard = CreateClipboard(window);
            (await clipboard.WriteAsync(new PlatformClipboardContent(Text: "clipboard sentinel"))).IsSuccess.Should().BeTrue();
            await FocusBackstageHomeAsync(window);

            window.RefreshNativeTextEditMenuAvailability();
            foreach (var field in NativeEditMenuFields)
                GetField<NativeMenuItem>(window, field).IsEnabled.Should().BeFalse(
                    "Backstage rail focus must not enable an Edit command against the hidden worksheet");

            // Invoke the same dispatcher as native-menu clicks. Routed-key tests cannot cover this
            // path because the native menu bypasses Backstage's KeyDown tunnel blocker.
            await window.ExecuteNativeEditMenuCommandAsync(command);
            await DrainInputAsync();

            window.IsBackstageOverlayVisibleForTest.Should().BeTrue();
            window.Session.ActiveSheet.GetValue(address).Should().Be(value);
            window.Session.ActiveCell.Should().Be(address);
            window.Session.SelectedRange.Should().Be(range);
            window.Session.UndoStackDepth.Should().Be(depth);
            window.Session.UndoStackVersion.Should().Be(historyVersion);
            window.Session.CanUndo.Should().BeTrue();
            window.Session.CanRedo.Should().BeTrue();
            window.Session.IsDirty.Should().Be(dirty);
            window.Session.HasPendingClipboardMarquee.Should().BeFalse();
            (await clipboard.ReadTextAsync()).Value.Should().Be("clipboard sentinel");
        });

    [Fact]
    public Task ClosingBackstage_RestoresNativeWorksheetUndoRedoAndSelectAll() => Run(async window =>
    {
        var address = window.Session.ActiveCell;
        var originalValue = window.Session.ActiveSheet.GetValue(address);
        SeedUndoAndRedo(window, address);
        var editedValue = window.Session.ActiveSheet.GetValue(address);
        await FocusBackstageHomeAsync(window);
        window.RefreshNativeTextEditMenuAvailability();
        GetField<NativeMenuItem>(window, "_undoMenuItem").IsEnabled.Should().BeFalse();

        window.HideBackstageOverlayForTest();
        window.UpdateLayout();
        window.ActiveCellBorderForTest!.Focus().Should().BeTrue();
        await DrainInputAsync();
        window.IsBackstageOverlayVisibleForTest.Should().BeFalse();
        GetField<NativeMenuItem>(window, "_undoMenuItem").IsEnabled.Should().BeTrue();
        GetField<NativeMenuItem>(window, "_selectAllMenuItem").IsEnabled.Should().BeTrue();

        await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Undo);
        window.Session.ActiveSheet.GetValue(address).Should().Be(originalValue);
        await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Redo);
        window.Session.ActiveSheet.GetValue(address).Should().Be(editedValue);
        await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.SelectAll);
        window.Session.SelectedRange.CellCount.Should().BeGreaterThan(1);
    });

    [Fact]
    public Task BackstagePrintTextBox_NativeEditCommandsKeepEditingTheTextBox() => Run(async window =>
    {
        var address = window.Session.ActiveCell;
        SeedUndoAndRedo(window, address);
        var value = window.Session.ActiveSheet.GetValue(address);
        var range = window.Session.SelectedRange;
        var historyVersion = window.Session.UndoStackVersion;
        typeof(MainWindow).GetMethod("ShowBackstagePrintPane", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, null);
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        await DrainInputAsync();
        window.IsBackstageOverlayVisibleForTest.Should().BeTrue();
        var copies = window.GetVisualDescendants().OfType<TextBox>()
            .First(box => box.IsEffectivelyVisible && box.Text == "1");
        copies.Focus().Should().BeTrue();
        copies.Text = "23";
        copies.SelectionStart = copies.SelectionEnd = 1;

        await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.SelectAll);
        copies.SelectedText.Should().Be("23");
        window.RefreshNativeTextEditMenuAvailability();
        GetField<NativeMenuItem>(window, "_copyMenuItem").IsEnabled.Should().BeTrue();
        GetField<NativeMenuItem>(window, "_cutMenuItem").IsEnabled.Should().BeTrue();
        var clipboard = CreateClipboard(window);
        await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Copy);
        await DrainInputAsync();
        (await clipboard.ReadTextAsync()).Value.Should().Be("23");
        await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Cut);
        await DrainInputAsync();
        copies.Text.Should().BeEmpty();
        (await clipboard.ReadTextAsync()).Value.Should().Be("23");

        (await clipboard.WriteAsync(new PlatformClipboardContent(Text: "7"))).IsSuccess.Should().BeTrue();
        window.RefreshNativeTextEditMenuAvailability();
        GetField<NativeMenuItem>(window, "_pasteMenuItem").IsEnabled.Should().BeTrue();
        await window.ExecuteNativeEditMenuCommandAsync(NativeMenuItemId.Paste);
        await DrainInputAsync();
        copies.Text.Should().Be("7");
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(copies);
        window.Session.ActiveSheet.GetValue(address).Should().Be(value);
        window.Session.SelectedRange.Should().Be(range);
        window.Session.UndoStackVersion.Should().Be(historyVersion);
        window.Session.FormulaEditAddress.Should().BeNull();
        window.IsBackstageOverlayVisibleForTest.Should().BeTrue();

        // Moving from the pane editor back to the rail must remove the editor's enabled-state
        // override rather than leave its Cut/Copy/Paste commands targeting the worksheet.
        var rail = window.BackstagePaneButtonForTest(FreeXBackstagePaneId.Home)!;
        rail.Focus().Should().BeTrue();
        await DrainInputAsync();
        foreach (var field in NativeEditMenuFields)
            GetField<NativeMenuItem>(window, field).IsEnabled.Should().BeFalse();
    });

    private static readonly string[] NativeEditMenuFields =
        ["_undoMenuItem", "_redoMenuItem", "_cutMenuItem", "_copyMenuItem", "_pasteMenuItem", "_selectAllMenuItem"];

    private static AvaloniaPlatformClipboard CreateClipboard(MainWindow window) =>
        new(() => window.Clipboard, new AvaloniaPlatformClipboardOptions(FlushAfterWrite: false));

    private static void SeedUndoAndRedo(MainWindow window, CellAddress address)
    {
        window.Session.ExecuteReviewCommand(EditCellsCommand.ForValue(address.Sheet, address,
            new TextValue("first worksheet edit")), address).Success.Should().BeTrue();
        window.Session.ExecuteReviewCommand(EditCellsCommand.ForValue(address.Sheet, address,
            new TextValue("second worksheet edit")), address).Success.Should().BeTrue();
        window.Session.UndoLastEdit().Success.Should().BeTrue();
        window.Session.CanUndo.Should().BeTrue();
        window.Session.CanRedo.Should().BeTrue();
        // Session commands above bypass the normal UI command path.
        typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, ["Ready"]);
    }

    private static async Task FocusBackstageHomeAsync(MainWindow window)
    {
        window.ShowBackstageOverlayForTest();
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        await DrainInputAsync();
        window.IsBackstageOverlayVisibleForTest.Should().BeTrue();
        var rail = window.BackstagePaneButtonForTest(FreeXBackstagePaneId.Home)!;
        rail.Focus().Should().BeTrue();
        await DrainInputAsync();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(rail);
    }

    private static Task Run(Func<MainWindow, Task> test) =>
        Session.Dispatch(async () =>
        {
            // Never inherit the developer's persisted formula-bar visibility or a preceding
            // test's options. The focused formula editor must exist in this fixture.
            var options = new AppOptions { ShowFormulaBar = true };
            var optionsSession = new FreeXOptionsRuntimeSession(
                initialOptions: options,
                load: () => options.Clone(),
                save: _ => true);
            var window = new MainWindow([], null!, optionsSession);
            try
            {
                window.Show();
                await DrainInputAsync();
                await test(window);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);

    private static T GetField<T>(MainWindow window, string name) where T : class =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static async Task DrainInputAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
