using System.Reflection;
using System.Threading;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class MacOsFlashFillFeedbackTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task FlashFill_NoExamples_ShowsLocalizedWarningWithoutMutation() => RunOnUiThread(async () =>
    {
        var window = new MainWindow([]);
        Task? operation = null;
        try
        {
            window.Show();
            var sheet = window.Session.ActiveSheet;
            SetText(sheet, 1, 1, "John Smith");
            SetText(sheet, 2, 1, "Jane Doe");
            SetText(sheet, 3, 1, "Bob Brown");
            window.Session.SelectRange(Range(sheet, 1, 1, 3, 1));

            operation = InvokeFlashFillAsync(window);
            await DrainInputAsync();

            var warning = window.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
            warning.MessageIcon.Should().Be(UserMessageIcon.Warning);
            warning.Title.Should().Be(UiText.Get("MainWindowMessage_FlashFillTitle"));
            warning.GetVisualDescendants().OfType<TextBlock>()
                .Select(block => block.Text)
                .Should().Contain(UiText.Get("MainWindowMessage_FlashFillNoExamples"));
            sheet.GetValue(1, 2).Should().Be(BlankValue.Instance);
            sheet.GetValue(2, 2).Should().Be(BlankValue.Instance);
            sheet.GetValue(3, 2).Should().Be(BlankValue.Instance);
            window.Session.CanUndo.Should().BeFalse();

            ClickDefaultButton(warning);
            await DrainInputAsync();
            await operation;
        }
        finally
        {
            CloseWindowAndOwnedDialogs(window);
            if (operation is not null)
                await Task.WhenAny(operation, Task.Delay(1000));
        }
    });

    [Fact]
    public Task FlashFill_ExamplesWithoutAdjacentBlanks_ShowsInformationInsteadOfSuccessStatus() => RunOnUiThread(async () =>
    {
        var window = new MainWindow([]);
        Task? operation = null;
        try
        {
            window.Show();
            var sheet = window.Session.ActiveSheet;
            for (uint row = 1; row <= 3; row++)
            {
                SetText(sheet, row, 1, $"Left {row}");
                SetText(sheet, row, 2, $"Middle {row}");
                SetText(sheet, row, 3, $"Right {row}");
            }
            window.Session.SelectRange(Range(sheet, 1, 2, 3, 2));

            operation = InvokeFlashFillAsync(window);
            await DrainInputAsync();

            var info = window.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
            info.MessageIcon.Should().Be(UserMessageIcon.Information);
            info.Title.Should().Be(UiText.Get("MainWindowMessage_FlashFillTitle"));
            info.GetVisualDescendants().OfType<TextBlock>()
                .Select(block => block.Text)
                .Should().Contain(UiText.Get("MainWindowMessage_FlashFillNoBlankAdjacentCells"));
            window.Session.CanUndo.Should().BeFalse();

            ClickDefaultButton(info);
            await DrainInputAsync();
            await operation;
        }
        finally
        {
            CloseWindowAndOwnedDialogs(window);
            if (operation is not null)
                await Task.WhenAny(operation, Task.Delay(1000));
        }
    });

    private static Task RunOnUiThread(Func<Task> test) => Session.Dispatch(test, CancellationToken.None);

    private static Task InvokeFlashFillAsync(MainWindow window)
    {
        var method = typeof(MainWindow).GetMethod("FlashFillSelectedRangeAsync", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing FlashFillSelectedRangeAsync handler.");
        return method.Invoke(window, null) as Task
            ?? throw new InvalidOperationException("FlashFillSelectedRangeAsync did not return a Task.");
    }

    private static GridRange Range(Sheet sheet, uint startRow, uint column, uint endRow, uint endColumn) =>
        new(new CellAddress(sheet.Id, startRow, column), new CellAddress(sheet.Id, endRow, endColumn));

    private static void SetText(Sheet sheet, uint row, uint column, string value) =>
        sheet.SetCell(new CellAddress(sheet.Id, row, column), new TextValue(value));

    private static void ClickDefaultButton(AvaloniaUserMessageDialog dialog) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task DrainInputAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    private static void CloseWindowAndOwnedDialogs(MainWindow window)
    {
        foreach (var child in window.OwnedWindows.OfType<Window>().ToArray())
        {
            try { child.Close(); } catch { /* best effort cleanup */ }
        }

        try
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        catch { /* best effort cleanup */ }
    }
}
