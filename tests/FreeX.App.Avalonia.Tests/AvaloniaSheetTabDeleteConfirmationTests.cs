using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaSheetTabDeleteConfirmationTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task SheetTabDelete_CancelKeepsGroupedSheetsAndHistoryUntouched() => Run(window =>
    {
        var workbook = window.Session.Workbook;
        var first = workbook.Sheets[0];
        var details = workbook.AddSheet("Details");
        var charts = workbook.AddSheet("Charts");
        // Excel deletes empty sheets without asking, so give the group content to lose.
        details.SetCell(new CellAddress(details.Id, 1, 1), new NumberValue(1));
        window.RefreshShellForTest();
        window.Session.SelectSheetFromTab(details.Id, selectRange: false, toggle: true);
        window.RefreshShellForTest();
        window.Session.IsWorkbookGrouped.Should().BeTrue();
        window.Session.CanUndo.Should().BeFalse();

        WithPrompt(
            window,
            expectedTitle: UiText.Get("MainWindowMessage_DeleteSheetTitle"),
            expectedMessage: UiText.Format("MainWindowMessage_DeleteSheetsPrompt", 2),
            expectedButtons: UserMessageButtons.YesNo,
            expectedIcon: UserMessageIcon.Question,
            answer: "No",
            invoke: () => ClickSheetTabDelete(window, details.Id));

        workbook.Sheets.Select(sheet => sheet.Name).Should().Equal(first.Name, details.Name, charts.Name);
        window.Session.IsWorkbookGrouped.Should().BeTrue();
        window.Session.CanUndo.Should().BeFalse();
        window.OwnedWindows.Should().BeEmpty();
        return Task.CompletedTask;
    });

    [Fact]
    public Task SheetTabDelete_YesDeletesTheWholeSelectedGroupAfterOneConfirmation() => Run(window =>
    {
        var workbook = window.Session.Workbook;
        var first = workbook.Sheets[0];
        var details = workbook.AddSheet("Details");
        var charts = workbook.AddSheet("Charts");
        // Excel deletes empty sheets without asking, so give the group content to lose.
        details.SetCell(new CellAddress(details.Id, 1, 1), new NumberValue(1));
        window.RefreshShellForTest();
        window.Session.SelectSheetFromTab(details.Id, selectRange: false, toggle: true);
        window.RefreshShellForTest();
        window.Session.IsWorkbookGrouped.Should().BeTrue();

        WithPrompt(
            window,
            expectedTitle: UiText.Get("MainWindowMessage_DeleteSheetTitle"),
            expectedMessage: UiText.Format("MainWindowMessage_DeleteSheetsPrompt", 2),
            expectedButtons: UserMessageButtons.YesNo,
            expectedIcon: UserMessageIcon.Question,
            answer: "Yes",
            invoke: () => ClickSheetTabDelete(window, details.Id));

        workbook.Sheets.Select(sheet => sheet.Name).Should().Equal(charts.Name);
        window.Session.ActiveSheet.Id.Should().Be(charts.Id);
        window.Session.CanUndo.Should().BeTrue();
        window.OwnedWindows.Should().BeEmpty();
        first.Name.Should().Be("Sheet1");
        return Task.CompletedTask;
    });

    [Fact]
    public Task SheetTabDelete_GroupContainingEveryVisibleSheetShowsWarningInsteadOfConfirmation() => Run(window =>
    {
        var workbook = window.Session.Workbook;
        var first = workbook.Sheets[0];
        var details = workbook.AddSheet("Details");
        window.RefreshShellForTest();
        window.Session.SelectAllVisibleSheets();
        window.RefreshShellForTest();
        window.Session.IsWorkbookGrouped.Should().BeTrue();

        WithPrompt(
            window,
            expectedTitle: UiText.Get("MainWindowMessage_DeleteSheetTitle"),
            expectedMessage: UiText.Get("MainWindowMessage_DeleteOnlyVisibleSheet"),
            expectedButtons: UserMessageButtons.Ok,
            expectedIcon: UserMessageIcon.Warning,
            answer: "Ok",
            invoke: () => ClickSheetTabDelete(window, first.Id));

        workbook.Sheets.Select(sheet => sheet.Name).Should().Equal(first.Name, details.Name);
        window.Session.IsWorkbookGrouped.Should().BeTrue();
        window.Session.CanUndo.Should().BeFalse();
        window.OwnedWindows.Should().BeEmpty();
        return Task.CompletedTask;
    });

    private static void ClickSheetTabDelete(MainWindow window, SheetId sheetId)
    {
        var button = window.SheetTabButtonForTest(sheetId);
        button.Should().NotBeNull();
        var menu = button!.ContextMenu;
        menu.Should().NotBeNull();
        menu!.Open(button);
        try
        {
            var deleteItem = menu.Items.OfType<MenuItem>().Single(item =>
                Equals(item.Header, UiText.Get("MainWindow_Header_DeleteSheet")));
            deleteItem.IsEnabled.Should().BeTrue();
            deleteItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        finally
        {
            menu.Close();
        }
    }

    private static void WithPrompt(
        MainWindow owner,
        string expectedTitle,
        string expectedMessage,
        UserMessageButtons expectedButtons,
        UserMessageIcon expectedIcon,
        string answer,
        Action invoke)
    {
        Exception? promptFailure = null;
        var answered = false;
        var returned = false;
        Dispatcher.UIThread.Post(() =>
        {
            if (returned)
                return;

            AvaloniaSynchronousUserMessageDialog? dialog = null;
            try
            {
                dialog = owner.OwnedWindows.OfType<AvaloniaSynchronousUserMessageDialog>().Single();
                dialog.IsVisible.Should().BeTrue();
                owner.IsEnabled.Should().BeFalse();
                dialog.Title.Should().Be(expectedTitle);
                dialog.GetVisualDescendants().OfType<TextBlock>().Should().Contain(text =>
                    text.Text == expectedMessage);
                dialog.MessageButtons.Should().Be(expectedButtons);
                dialog.MessageIcon.Should().Be(expectedIcon);
                dialog.DismissedResult.Should().Be(
                    expectedButtons == UserMessageButtons.YesNo ? UserMessageResult.No : UserMessageResult.Ok);

                var buttons = dialog.GetVisualDescendants().OfType<Button>().ToArray();
                answered = true;
                if (answer is "Yes" or "Ok")
                    buttons.Single(button => button.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else
                    buttons.Single(button => button.IsCancel).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            catch (Exception ex)
            {
                promptFailure = ex;
            }
            finally
            {
                dialog?.Close();
            }
        }, DispatcherPriority.Background);

        invoke();
        returned = true;
        if (promptFailure is not null)
            ExceptionDispatchInfo.Capture(promptFailure).Throw();
        answered.Should().BeTrue("the sheet command must show its owned prompt before changing the workbook");
        owner.OwnedWindows.Should().BeEmpty();
        owner.IsEnabled.Should().BeTrue();
    }

    private static Task Run(Func<MainWindow, Task> test) => Headless.Dispatch(async () =>
    {
        var window = new MainWindow([], null!, new FreeXOptionsRuntimeSession(
            load: static () => new AppOptions(), save: static _ => true));
        try
        {
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            await test(window);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray())
                dialog.Close();
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }

        return true;
    }, CancellationToken.None);
}
