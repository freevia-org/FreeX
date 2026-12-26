extern alias ProductionAvalonia;

using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.Core.Model;
using FreeX.App.Services;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaWorksheetShortcutFocusTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SheetShortcut_KeepsWorksheetFocusAndArrowNavigation(bool group) => Run(async windows =>
    {
        var window = windows[0];
        var session = WorkbookSessionOf(window);
        var first = session.ActiveSheet;
        var second = session.Workbook.AddSheet("Second");
        session.Workbook.AddSheet("Third");
        session.SelectSheet(first.Id);
        await NavigateAndFocusCell(window, "C3");

        var modifiers = RawInputModifiers.Control | (group ? RawInputModifiers.Shift : RawInputModifiers.None);
        Press(window, Key.PageDown, PhysicalKey.PageDown, modifiers);
        await DrainAsync();
        session.ActiveSheet.Id.Should().Be(second.Id);
        session.IsWorkbookGrouped.Should().Be(group);
        AssertWorksheetFocus(window);

        var address = session.ActiveCell;
        Press(window, Key.Down, PhysicalKey.ArrowDown, RawInputModifiers.None);
        await DrainAsync();
        session.ActiveCell.Row.Should().Be(address.Row + 1);
        session.ActiveCell.Col.Should().Be(address.Col);
        AssertWorksheetFocus(window);

        if (group)
        {
            Press(window, Key.PageUp, PhysicalKey.PageUp, modifiers);
            await DrainAsync();
            session.ActiveSheet.Id.Should().Be(first.Id);
            session.IsWorkbookGrouped.Should().BeFalse();
            AssertWorksheetFocus(window);
        }
    });

    private static Task Run(Func<IReadOnlyList<ShippingMainWindow>, Task> test, int windowCount = 1) => Session.Dispatch(async () =>
    {
        var windows = new List<ShippingMainWindow>();
        try
        {
            for (var index = 0; index < windowCount; index++)
            {
                var window = new ShippingMainWindow([]);
                windows.Add(window);
                window.Show();
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                window.UpdateLayout();
            }
            await DrainAsync();
            await test(windows);
        }
        finally
        {
            foreach (var window in windows.AsEnumerable().Reverse())
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            await DrainAsync();
        }
        return true;
    }, CancellationToken.None);

    private static async Task<Border> NavigateAndFocusCell(ShippingMainWindow window, string address)
    {
        var nameBox = NameBox(window);
        nameBox.Focus().Should().BeTrue();
        nameBox.Text = address;
        Press(window, Key.Enter, PhysicalKey.Enter);
        await DrainAsync();
        nameBox.Text.Should().Be(address);
        var cell = Cell(window, address);
        cell.Focus().Should().BeTrue();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(cell);
        return cell;
    }

    private static WorkbookSession WorkbookSessionOf(ShippingMainWindow window) =>
        (WorkbookSession)(typeof(ShippingMainWindow).GetField("_session",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(window)
            ?? throw new InvalidOperationException("The shipping workbook session was not found."));

    private static Border Cell(ShippingMainWindow window, string address) => window.GetVisualDescendants().OfType<Border>()
        .Single(control => AutomationProperties.GetAutomationId(control) == "Cell_" + address);

    private static TextBox NameBox(ShippingMainWindow window) => window.GetVisualDescendants().OfType<TextBox>()
        .Single(control => AutomationProperties.GetAutomationId(control) == "CellAddressText");

    private static void AssertWorksheetFocus(ShippingMainWindow window)
    {
        var focused = Assert.IsAssignableFrom<Control>(window.FocusManager!.GetFocusedElement());
        (AutomationProperties.GetAutomationId(focused)?.StartsWith("Cell_", StringComparison.Ordinal) == true ||
            focused.GetVisualDescendants().Any(child => AutomationProperties.GetAutomationId(child) == "Cell_C3"))
            .Should().BeTrue("Sheet shortcuts must retain worksheet focus");
    }

    private static void Press(ShippingMainWindow window, Key key, PhysicalKey physicalKey, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, physicalKey, null);
        window.KeyRelease(key, modifiers, physicalKey, null);
    }

    private static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}

file static class WorksheetShortcutWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window)
    {
        var field = typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The shipping window close guard was not found.");
        field.SetValue(window, true);
    }
}
