extern alias ProductionAvalonia;

using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaWorksheetPageKeyRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task Down_FromFocusedWorksheetCell_MovesOneRow() => Run(async window =>
    {
        await NavigateAndFocusCell(window, "A100");

        Press(window, Key.Down, PhysicalKey.ArrowDown);
        await DrainInputAsync();

        NameBox(window).Text.Should().Be("A101", "ordinary routed grid input must reach the production window");
    });

    [Theory]
    [InlineData(Key.PageDown, PhysicalKey.PageDown, true)]
    [InlineData(Key.PageUp, PhysicalKey.PageUp, false)]
    public Task Paging_FromFocusedWorksheetCell_MovesByAWorksheetPage(
        Key key, PhysicalKey physicalKey, bool movesDown) => Run(async window =>
    {
        var cell = await NavigateAndFocusCell(window, "A100");
        var viewer = cell.GetVisualAncestors().OfType<ScrollViewer>().Single();
        viewer.HorizontalScrollBarVisibility.Should().Be(ScrollBarVisibility.Disabled);
        viewer.VerticalScrollBarVisibility.Should().Be(ScrollBarVisibility.Disabled);
        var route = new List<string>();
        window.AddHandler(InputElement.KeyDownEvent,
            (_, e) => route.Add($"window tunnel: {e.Key}, handled={e.Handled}, source={e.Source?.GetType().Name}"),
            RoutingStrategies.Tunnel, handledEventsToo: true);
        viewer.AddHandler(InputElement.KeyDownEvent,
            (_, e) => route.Add($"worksheet viewer bubble: {e.Key}, handled={e.Handled}"),
            RoutingStrategies.Bubble, handledEventsToo: true);
        window.AddHandler(InputElement.KeyDownEvent,
            (_, e) => route.Add($"window bubble: {e.Key}, handled={e.Handled}"),
            RoutingStrategies.Bubble, handledEventsToo: true);

        // The direct RaiseKeyDownForTest helper bypasses the ScrollViewer's class handler.
        // Raw headless input must traverse the same focused-cell route as a native key.
        Press(window, key, physicalKey);
        await DrainInputAsync();

        var address = NameBox(window).Text!;
        address.Should().StartWith("A");
        var row = uint.Parse(address[1..], System.Globalization.CultureInfo.InvariantCulture);
        var because = "a ready worksheet must page even though its enclosing ScrollViewer uses custom scrollbars; route: "
            + string.Join(" | ", route);
        if (movesDown)
            row.Should().BeGreaterThan(100, because);
        else
            row.Should().BeLessThan(100, because);
    });

    [Fact]
    public Task PageDown_WhileNameBoxHasFocus_DoesNotNavigateTheWorksheet() => Run(async window =>
    {
        await NavigateAndFocusCell(window, "A100");
        var nameBox = NameBox(window);
        nameBox.Focus().Should().BeTrue();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(nameBox);

        Press(window, Key.PageDown, PhysicalKey.PageDown);
        await DrainInputAsync();

        nameBox.Text.Should().Be("A100");
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(nameBox,
            "paging a text input must not be redirected to the worksheet");
    });

    private static Task Run(Func<ShippingMainWindow, Task> test) => Session.Dispatch(async () =>
    {
        var window = new ShippingMainWindow([]);
        try
        {
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            await DrainInputAsync();
            await test(window);
        }
        finally
        {
            window.Close();
            await DrainInputAsync();
        }
        return true;
    }, CancellationToken.None);

    private static async Task<Border> NavigateAndFocusCell(ShippingMainWindow window, string address)
    {
        var nameBox = NameBox(window);
        nameBox.Focus().Should().BeTrue();
        nameBox.Text = address;
        Press(window, Key.Enter, PhysicalKey.Enter);
        await DrainInputAsync();
        nameBox.Text.Should().Be(address);

        var cell = window.GetVisualDescendants().OfType<Border>()
            .Single(control => AutomationProperties.GetAutomationId(control) == "Cell_" + address);
        cell.Focus().Should().BeTrue("the paging key must originate from a real worksheet cell");
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(cell);
        return cell;
    }

    private static TextBox NameBox(ShippingMainWindow window) => window.GetVisualDescendants().OfType<TextBox>()
        .Single(control => AutomationProperties.GetAutomationId(control) == "CellAddressText");

    private static void Press(ShippingMainWindow window, Key key, PhysicalKey physicalKey)
    {
        window.KeyPress(key, RawInputModifiers.None, physicalKey, null);
        window.KeyRelease(key, RawInputModifiers.None, physicalKey, null);
    }

    private static async Task DrainInputAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
