using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaFindReplaceResultsRefreshTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ReplaceAndReplaceAll_RefreshVisibleResultsWithinOriginalScope()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var first = new CellAddress(sheet.Id, 2, 2);
                var second = new CellAddress(sheet.Id, 3, 2);
                var outside = new CellAddress(sheet.Id, 100, 1);
                foreach (var address in new[] { first, second, outside })
                    sheet.SetCell(address, new TextValue("alpha"));

                window.Session.SelectRange(new GridRange(first, second));
                await window.ShowReplaceDialogForTestAsync();
                var dialog = window.OwnedWindows.Single(w =>
                    AutomationProperties.GetAutomationId(w) == "FindReplaceDialog");
                Find<TextBox>(dialog, "FindReplaceReplaceFindBox").Text = "alpha";
                Find<TextBox>(dialog, "FindReplaceReplaceWithBox").Text = "beta";

                Click(dialog, "FindReplaceFindAllButton");
                var results = Find<ListBox>(dialog, "FindReplaceResultsList");
                results.Items.Count.Should().Be(2);

                Click(dialog, "FindReplaceReplaceButton");
                results.Items.Count.Should().Be(1);

                Click(dialog, "FindReplaceReplaceAllButton");
                FindReplaceTestDialogs.DismissReplaceAllResult(dialog);
                results.Items.Count.Should().Be(0);
                sheet.GetValue(first.Row, first.Col).Should().Be(new TextValue("beta"));
                sheet.GetValue(second.Row, second.Col).Should().Be(new TextValue("beta"));
                sheet.GetValue(outside.Row, outside.Col).Should().Be(new TextValue("alpha"));
                dialog.Close();
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    if (owned.IsVisible)
                        owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static T Find<T>(Window dialog, string id) where T : Control =>
        dialog.GetVisualDescendants().OfType<T>()
            .Single(control => AutomationProperties.GetAutomationId(control) == id);

    [Theory]
    [InlineData("FindReplaceFindBox")]
    [InlineData("FindReplaceReplaceFindBox")]
    public async Task EditingEitherSearchBox_InvalidatesFindAllResults(string boxId)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("alpha"));
                await window.ShowFindReplaceTabbedDialogForTestAsync();
                var dialog = window.OwnedWindows.Single(w =>
                    AutomationProperties.GetAutomationId(w) == "FindReplaceDialog");
                Find<TextBox>(dialog, "FindReplaceFindBox").Text = "alpha";
                Click(dialog, "FindReplaceFindAllButton");
                var results = Find<ListBox>(dialog, "FindReplaceResultsList");
                results.Items.Count.Should().Be(1);

                if (boxId == "FindReplaceReplaceFindBox")
                {
                    Find<TabControl>(dialog, "FindReplaceTabs").SelectedIndex = 1;
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                }
                Find<TextBox>(dialog, boxId).Text = "beta";
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                results.Items.Count.Should().Be(0);
                results.IsEffectivelyVisible.Should().BeFalse();
                dialog.Close();
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    if (owned.IsVisible)
                        owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ChangingMatchCase_InvalidatesFindAllResults()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("Alpha"));
                await window.ShowFindReplaceTabbedDialogForTestAsync();
                var dialog = window.OwnedWindows.Single(w =>
                    AutomationProperties.GetAutomationId(w) == "FindReplaceDialog");
                Find<TextBox>(dialog, "FindReplaceFindBox").Text = "alpha";
                Click(dialog, "FindReplaceFindAllButton");
                var results = Find<ListBox>(dialog, "FindReplaceResultsList");
                results.Items.Count.Should().Be(1);
                Find<CheckBox>(dialog, "FindReplaceMatchCaseBox").IsChecked = true;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                results.Items.Count.Should().Be(0);
                results.IsEffectivelyVisible.Should().BeFalse();
                dialog.Close();
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    if (owned.IsVisible)
                        owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReplaceCommands_KeepKeyboardFocusInDialog()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var first = new CellAddress(sheet.Id, 2, 2);
                var second = new CellAddress(sheet.Id, 3, 2);
                sheet.SetCell(first, new TextValue("alpha"));
                sheet.SetCell(second, new TextValue("alpha"));
                await window.ShowReplaceDialogForTestAsync();
                var dialog = window.OwnedWindows.Single(w =>
                    AutomationProperties.GetAutomationId(w) == "FindReplaceDialog");
                Find<TextBox>(dialog, "FindReplaceReplaceFindBox").Text = "alpha";
                Find<TextBox>(dialog, "FindReplaceReplaceWithBox").Text = "beta";

                foreach (var id in new[] { "FindReplaceReplaceButton", "FindReplaceReplaceAllButton" })
                {
                    var button = Find<Button>(dialog, id);
                    button.Focus().Should().BeTrue();
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
                    if (id == "FindReplaceReplaceAllButton")
                    {
                        FindReplaceTestDialogs.DismissReplaceAllResult(dialog);
                        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    }
                    dialog.FocusManager?.GetFocusedElement().Should().BeSameAs(button);
                }

                sheet.GetValue(first.Row, first.Col).Should().Be(new TextValue("beta"));
                sheet.GetValue(second.Row, second.Col).Should().Be(new TextValue("beta"));
                dialog.Close();
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    if (owned.IsVisible)
                        owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FindAll_KeyboardNavigationKeepsFocusInResults()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var addresses = new[] { 2u, 3u, 4u }
                    .Select(row => new CellAddress(sheet.Id, row, 2)).ToArray();
                foreach (var address in addresses)
                    sheet.SetCell(address, new TextValue("alpha"));

                await window.ShowFindReplaceTabbedDialogForTestAsync();
                var dialog = window.OwnedWindows.Single(w =>
                    AutomationProperties.GetAutomationId(w) == "FindReplaceDialog");
                Find<TextBox>(dialog, "FindReplaceFindBox").Text = "alpha";
                Click(dialog, "FindReplaceFindAllButton");
                foreach (var combo in dialog.GetVisualDescendants().OfType<ComboBox>().Where(box => box.Parent is Grid))
                    Grid.GetColumn(combo).Should().BeGreaterThan(0, "option boxes must not cover their labels");
                var results = Find<ListBox>(dialog, "FindReplaceResultsList");
                results.SelectedIndex = 0;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var first = results.GetVisualDescendants().OfType<ListBoxItem>()
                    .Single(item => item.IsSelected);
                first.Focus().Should().BeTrue();

                dialog.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                dialog.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                results.SelectedIndex.Should().Be(1);
                window.Session.ActiveCell.Should().Be(addresses[1]);
                (dialog.FocusManager?.GetFocusedElement() as Control)
                    .Should().NotBeNull().And.Match<Control>(control =>
                        control == results || results.GetVisualDescendants().Contains(control));

                dialog.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                dialog.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                results.SelectedIndex.Should().Be(2);
                window.Session.ActiveCell.Should().Be(addresses[2]);
                dialog.Close();
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    if (owned.IsVisible)
                        owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static void Click(Window dialog, string id)
    {
        var button = Find<Button>(dialog, id);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
    }
}

internal static class FindReplaceTestDialogs
{
    public static void DismissReplaceAllResult(Window dialog)
    {
        var result = dialog.OwnedWindows.OfType<Free.Shared.Shell.Avalonia.AvaloniaUserMessageDialog>()
            .Single(window => window.IsVisible);
        result.MessageIcon.Should().Be(Free.Shared.AppServices.UserMessageIcon.Information);
        var ok = result.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault);
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, ok));
    }
}
