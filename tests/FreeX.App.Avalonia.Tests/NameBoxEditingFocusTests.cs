using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class NameBoxEditingFocusTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task AbandonedNameBoxEditRestoresSelectionAndAllowsSubsequentNavigation() => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        try
        {
            window.Show();
            var sheet = window.Session.Workbook.AddSheet("Name box focus");
            window.Session.SelectSheet(sheet.Id);
            window.SelectCellForTest(new CellAddress(sheet.Id, 1, 1));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
            var box = window.GetVisualDescendants().OfType<TextBox>()
                .Single(control => AutomationProperties.GetAutomationId(control) == "CellAddressText");
            box.Focus().Should().BeTrue();
            // A paste or input method can change the text without a KeyDown event.
            box.Text = "UnfinishedName";
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            box.Text.Should().Be("UnfinishedName");
            window.SheetGridHostForTest.Focus().Should().BeTrue();
            box.Text.Should().Be("A1");

            window.SelectCellForTest(new CellAddress(sheet.Id, 5, 3));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
            box.Text.Should().Be("C5");

            box.Focus().Should().BeTrue();
            box.Text = "B2:D4";
            box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
            window.Session.SelectedRange.Should().Be(GridRange.Parse("B2:D4", sheet.Id));
            box.Text.Should().Be("B2");

        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);
}
