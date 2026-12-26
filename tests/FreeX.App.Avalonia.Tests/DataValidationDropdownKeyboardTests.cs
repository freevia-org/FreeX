using System.Reflection;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class DataValidationDropdownKeyboardTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task StalePickerCannotWriteToAnotherCellOrInterruptAnEdit(bool startEdit) => Session.Dispatch(() =>
    {
        var main = new MainWindow([]);
        var sheet = main.Session.ActiveSheet;
        var first = new CellAddress(sheet.Id, 1, 1);
        var second = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(first, new TextValue("First"));
        sheet.SetCell(second, new TextValue("Untouched"));
        main.Session.SelectRange(new GridRange(first, first));
        var plan = new DataValidationDropdownPlan(["First", "Second"], "First", new(0, 0, 100, 25));
        var dropdown = (ComboBox)typeof(MainWindow).GetMethod("CreateDataValidationDropdown",
            BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, [plan, 100d, 25d])!;
        var host = new Window { Content = dropdown, Width = 250, Height = 150 };
        host.Show();
        try
        {
            dropdown.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            dropdown.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
            if (startEdit)
                main.Session.BeginFormulaEdit(first);
            else
                main.Session.SelectRange(new GridRange(second, second));
            dropdown.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal(new TextValue("First"), sheet.GetValue(1, 1));
            Assert.Equal(new TextValue("Untouched"), sheet.GetValue(2, 1));
            if (startEdit)
                Assert.Equal(first, main.Session.FormulaEditAddress);
        }
        finally
        {
            main.Session.CancelFormulaEdit();
            host.Close();
            main.AllowCloseWithoutDirtyPromptForParityCapture();
            main.Close();
        }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task KeyboardNavigationCommitsOnlyOnAcceptance(bool accept) => Session.Dispatch(() =>
    {
        var main = new MainWindow([]);
        var sheet = main.Session.ActiveSheet;
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("First"));
        main.Session.SelectRange(new GridRange(address, address));
        var plan = new DataValidationDropdownPlan(["First", "Second", "Third"], "First", new(0, 0, 100, 25));
        var dropdown = (ComboBox)typeof(MainWindow).GetMethod("CreateDataValidationDropdown",
            BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, [plan, 100d, 25d])!;
        var host = new Window { Content = dropdown, Width = 250, Height = 150 };
        host.Show();
        try
        {
            dropdown.Focus();
            dropdown.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            void Send(Key key) => dropdown.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = key,
                KeyModifiers = KeyModifiers.None
            });
            Send(Key.Down);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, dropdown.SelectedIndex);
            Assert.Equal(new TextValue("First"), sheet.GetValue(1, 1));
            var key = accept ? Key.Enter : Key.Escape;
            Send(key);
            Dispatcher.UIThread.RunJobs();
            Assert.False(dropdown.IsDropDownOpen);
            Assert.Equal(new TextValue(accept ? "Second" : "First"), sheet.GetValue(1, 1));
        }
        finally
        {
            host.Close();
            main.AllowCloseWithoutDirtyPromptForParityCapture();
            main.Close();
        }
    }, CancellationToken.None);
}
