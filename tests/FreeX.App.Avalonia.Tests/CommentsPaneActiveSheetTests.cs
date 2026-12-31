using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.App.Presentation.Comments;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class CommentsPaneActiveSheetTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task SheetSwitchRefreshesRowsAndPreservesFilterAndHistory()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var first = window.Session.ActiveSheet;
                var second = window.Session.Workbook.AddSheet("Second");
                var empty = window.Session.Workbook.AddSheet("Empty");
                var firstAddress = new CellAddress(first.Id, 2, 2);
                var secondAddress = new CellAddress(second.Id, 3, 3);
                first.ThreadedComments[firstAddress] = new ThreadedComment("First");
                second.ThreadedComments[secondAddress] = new ThreadedComment("Second") { IsResolved = true };
                window.Session.UpdateViewportSize(880, 1440);
                window.Show();
                ((Task)Invoke(window, "ShowCommentsListAsync")!).GetAwaiter().GetResult();
                window.UpdateLayout();
                var pane = (Border)typeof(MainWindow).GetField("_commentsPaneHost", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                var list = Find<ListBox>(pane, "ReviewCommentList");
                var filter = Find<ComboBox>(pane, "ReviewCommentListFilter");
                var goTo = Find<Button>(pane, "ReviewCommentListOpenButton");
                var toggle = Find<Button>(pane, "ReviewCommentListToggleResolvedButton");
                Rows(list).Should().Equal(firstAddress);

                filter.SelectedIndex = 2;
                Rows(list).Should().BeEmpty();
                SelectSheet(window, second.Id);
                filter.SelectedIndex.Should().Be(2);
                Rows(list).Should().Equal(secondAddress);
                goTo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Session.ActiveCell.Should().Be(secondAddress);

                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                second.ThreadedComments[secondAddress].IsResolved.Should().BeFalse();
                Rows(list).Should().BeEmpty();
                Invoke(window, "UndoLastEdit");
                Rows(list).Should().Equal(secondAddress);
                Invoke(window, "RedoLastEdit");
                Rows(list).Should().BeEmpty();

                SelectSheet(window, empty.Id);
                filter.SelectedIndex.Should().Be(2);
                Rows(list).Should().BeEmpty();
                goTo.IsEnabled.Should().BeFalse();
                toggle.IsEnabled.Should().BeFalse();
                SelectSheet(window, first.Id);
                filter.SelectedIndex = 0;
                Rows(list).Should().Equal(firstAddress);
            }
            finally
            {
                window.CloseCommentsPane(restoreGridFocus: false);
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task GoToRespectsProtectedSheetSelectionPermissions()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var original = window.Session.ActiveCell;
                var commentAddress = new CellAddress(sheet.Id, 2, 2);
                sheet.ThreadedComments[commentAddress] = new ThreadedComment("Comment");
                sheet.ProtectionPermissions.Clear();
                sheet.IsProtected = true;
                window.Session.UpdateViewportSize(880, 1440);
                window.Show();
                ((Task)Invoke(window, "ShowCommentsListAsync")!).GetAwaiter().GetResult();
                window.UpdateLayout();
                var pane = (Border)typeof(MainWindow).GetField("_commentsPaneHost", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                var goTo = Find<Button>(pane, "ReviewCommentListOpenButton");

                goTo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Session.ActiveCell.Should().Be(original);

                sheet.ProtectionPermissions.Add(SheetProtectionPermission.SelectLockedCells);
                goTo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Session.ActiveCell.Should().Be(commentAddress);
            }
            finally
            {
                window.CloseCommentsPane(restoreGridFocus: false);
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task StaleRowCannotNavigateOrModifyAnotherSheet()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var first = window.Session.ActiveSheet;
                var second = window.Session.Workbook.AddSheet("Second");
                var firstAddress = new CellAddress(first.Id, 2, 2);
                var secondAddress = new CellAddress(second.Id, 2, 2);
                first.ThreadedComments[firstAddress] = new ThreadedComment("First");
                second.ThreadedComments[secondAddress] = new ThreadedComment("Second");
                window.Session.UpdateViewportSize(880, 1440);
                window.Show();
                ((Task)Invoke(window, "ShowCommentsListAsync")!).GetAwaiter().GetResult();
                window.UpdateLayout();
                var pane = (Border)typeof(MainWindow).GetField("_commentsPaneHost", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                var list = Find<ListBox>(pane, "ReviewCommentList");
                var goTo = Find<Button>(pane, "ReviewCommentListOpenButton");
                // Simulate a session change before the shell has refreshed the pane.
                window.Session.SelectSheet(second.Id);
                var originalCell = window.Session.ActiveCell;
                goTo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Session.ActiveCell.Should().Be(originalCell);
                Rows(list).Should().Equal(secondAddress);

                window.Session.SelectSheet(first.Id);
                Find<Button>(pane, "ReviewCommentListToggleResolvedButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                first.ThreadedComments[firstAddress].IsResolved.Should().BeFalse();
                second.ThreadedComments[secondAddress].IsResolved.Should().BeFalse();
                Rows(list).Should().Equal(firstAddress);
            }
            finally
            {
                window.CloseCommentsPane(restoreGridFocus: false);
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }
        }, CancellationToken.None);
    }

    private static CellAddress[] Rows(ListBox list) =>
        list.ItemsSource!.Cast<CommentListRowPlan>().Select(row => row.Address).ToArray();

    private static T Find<T>(Control root, string id) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static object? Invoke(MainWindow window, string name) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)!
            .Invoke(window, null);

    private static void SelectSheet(MainWindow window, SheetId sheetId) =>
        typeof(MainWindow).GetMethod("SelectSheet", BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(SheetId)], null)!
            .Invoke(window, [sheetId]);
}
