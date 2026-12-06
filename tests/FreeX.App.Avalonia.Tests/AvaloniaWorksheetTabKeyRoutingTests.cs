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
public sealed class AvaloniaWorksheetTabKeyRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task Down_FromReadyCell_IsARoutedInputControl() => Run(async windows =>
    {
        var window = windows[0];
        await NavigateAndFocusCell(window, "C3");
        Press(window, Key.Down, PhysicalKey.ArrowDown);
        await DrainAsync();
        NameBox(window).Text.Should().Be("C4");
    });

    [Theory]
    [InlineData(false, "D3")]
    [InlineData(true, "B3")]
    public Task Tab_FromReadyCell_MovesHorizontallyAndKeepsWorksheetFocus(bool reverse, string expected) => Run(async windows =>
    {
        var window = windows[0];
        await NavigateAndFocusCell(window, "C3");
        var route = Trace(window);
        PressTab(window, reverse);
        await DrainAsync();
        NameBox(window).Text.Should().Be(expected, "raw Tab must reach worksheet navigation; " + string.Join(" | ", route));
        AssertWorksheetFocus(window);
    });

    [Theory]
    [InlineData(false, "D3")]
    [InlineData(true, "B3")]
    public Task Tab_FromWorksheetHostFallback_MovesHorizontally(bool reverse, string expected) => Run(async windows =>
    {
        var window = windows[0];
        var cell = await NavigateAndFocusCell(window, "C3");
        var viewer = cell.GetVisualAncestors().OfType<ScrollViewer>().Single();
        var host = Assert.IsAssignableFrom<Control>(viewer.Content);
        host.Focus().Should().BeTrue();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(host);
        PressTab(window, reverse);
        await DrainAsync();
        NameBox(window).Text.Should().Be(expected);
        AssertWorksheetFocus(window);
    });

    [Theory]
    [InlineData(false, "C2")]
    [InlineData(true, "C3")]
    public Task Tab_WithinRectangle_CyclesWithoutCollapsingTheSelection(bool reverse, string expected) => Run(async windows =>
    {
        var window = windows[0];
        await NavigateAndFocusCell(window, "B2");
        var sheet = WorkbookSessionOf(window).ActiveSheet.Id;
        var range = new GridRange(CellAddress.Parse("B2", sheet), CellAddress.Parse("C3", sheet));
        WorkbookSessionOf(window).SelectRange(range);
        await DrainAsync();
        Cell(window, "B2").Focus().Should().BeTrue();
        // Forward from B2 visits C2; reverse wraps to C3. Keep the range and its anchor intact.
        var expectedAddress = expected;
        PressTab(window, reverse);
        await DrainAsync();
        WorkbookSessionOf(window).ActiveCell.Should().Be(CellAddress.Parse(expectedAddress, sheet));
        WorkbookSessionOf(window).SelectedRange.Should().Be(range);
        AssertWorksheetFocus(window);
    });

    [Theory]
    [InlineData(false, "D3")]
    [InlineData(true, "B3")]
    public Task Tab_InActualF2Editor_CommitsThroughTheEditorRoute(bool reverse, string expected) => Run(async windows =>
    {
        var window = windows[0];
        await NavigateAndFocusCell(window, "C3");
        Press(window, Key.F2, PhysicalKey.F2);
        await DrainAsync();
        var editor = Assert.IsAssignableFrom<TextBox>(window.FocusManager!.GetFocusedElement());
        AutomationProperties.GetAutomationId(editor).Should().Be("WorksheetInlineCellEditor");
        window.KeyTextInput("42");
        await DrainAsync();
        editor.Text.Should().Be("42");
        PressTab(window, reverse);
        await DrainAsync();
        WorkbookSessionOf(window).ActiveSheet.GetValue(CellAddress.Parse("C3", WorkbookSessionOf(window).ActiveSheet.Id)).Should().Be(new NumberValue(42));
        NameBox(window).Text.Should().Be(expected);
        AssertWorksheetFocus(window);
    });

    [Fact]
    public Task PlainTab_InNameBox_LeavesWorksheetSelectionUnchanged() => Run(async windows =>
    {
        var window = windows[0];
        await NavigateAndFocusCell(window, "C3");
        var before = WorkbookSessionOf(window).ActiveCell;
        var nameBox = NameBox(window);
        nameBox.Focus().Should().BeTrue();
        PressTab(window, reverse: false);
        await DrainAsync();
        WorkbookSessionOf(window).ActiveCell.Should().Be(before);
        window.FocusManager!.GetFocusedElement().Should().NotBeSameAs(nameBox);
    });

    [Fact]
    public Task PlainTab_OnToolbarButton_LeavesWorksheetSelectionUnchanged() => Run(async windows =>
    {
        var window = windows[0];
        await NavigateAndFocusCell(window, "C3");
        var button = window.GetVisualDescendants().OfType<Button>().First(control =>
            control.IsEffectivelyVisible && control.IsEffectivelyEnabled && control.Focusable &&
            !control.GetVisualAncestors().Any(ancestor => ancestor is ScrollViewer viewer && viewer.Content is Control host &&
                host.GetVisualDescendants().Any(child => AutomationProperties.GetAutomationId(child) == "Cell_C3")));
        button.Focus().Should().BeTrue();
        var before = WorkbookSessionOf(window).ActiveCell;
        PressTab(window, reverse: false);
        await DrainAsync();
        WorkbookSessionOf(window).ActiveCell.Should().Be(before);
        window.FocusManager!.GetFocusedElement().Should().NotBeSameAs(button);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task ControlTab_FromGridOrNameBox_SwitchesToTheOtherWorkbook(bool reverse, bool nameBoxFocus) => Run(async windows =>
    {
        var first = windows[0];
        var second = windows[1];
        await NavigateAndFocusCell(first, "C3");
        if (nameBoxFocus)
            NameBox(first).Focus().Should().BeTrue();
        var before = WorkbookSessionOf(first).ActiveCell;
        var route = Trace(first);
        Press(first, Key.Tab, PhysicalKey.Tab,
            RawInputModifiers.Control | (reverse ? RawInputModifiers.Shift : RawInputModifiers.None));
        await DrainAsync();
        WorkbookSessionOf(first).ActiveCell.Should().Be(before);
        var focused = Assert.IsAssignableFrom<global::Avalonia.Visual>(first.FocusManager!.GetFocusedElement());
        TopLevel.GetTopLevel(focused).Should().BeSameAs(second, "Ctrl+Tab must switch windows before default Tab focus traversal; " + string.Join(" | ", route));
    }, windowCount: 2);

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
            .Should().BeTrue("Tab must remain in the worksheet, not transfer to shell controls");
    }

    private static List<string> Trace(ShippingMainWindow window)
    {
        var route = new List<string>();
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            route.Add($"window tunnel {e.Key} handled={e.Handled} source={e.Source?.GetType().Name}"), RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            route.Add($"window bubble {e.Key} handled={e.Handled} focus={window.FocusManager?.GetFocusedElement()?.GetType().Name}"), RoutingStrategies.Bubble, handledEventsToo: true);
        return route;
    }

    private static void PressTab(ShippingMainWindow window, bool reverse) =>
        Press(window, Key.Tab, PhysicalKey.Tab, reverse ? RawInputModifiers.Shift : RawInputModifiers.None);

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

file static class ShippingTabKeyWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window)
    {
        var field = typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The shipping window close guard was not found.");
        field.SetValue(window, true);
    }
}
