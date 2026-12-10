using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaShellFocusCycleRuntimeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task F6AndShiftF6TraverseTheMountedShellInBothDirections() => Run(async window =>
    {
        var worksheetCell = FindByAutomationId<Border>(window, "Cell_A1");
        var formulaBox = FindByAutomationId<TextBox>(window, "FormulaBox");
        var zoomText = FindByAutomationId<TextBlock>(window, "StatusZoomText");
        var activeTabName = window.Session.ActiveSheet.Name;
        var activeSheetTab = window.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == activeTabName);

        worksheetCell.Focus().Should().BeTrue();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(worksheetCell);

        Press(window, Key.F6, PhysicalKey.F6);
        await DrainInputAsync();
        var ribbonTarget = window.FocusManager!.GetFocusedElement();
        var targetDescription = ribbonTarget is Control targetControl
            ? $"{targetControl.GetType().Name}; id={AutomationProperties.GetAutomationId(targetControl)}; " +
              $"name={AutomationProperties.GetName(targetControl)}; visible={targetControl.IsVisible}; " +
              $"focusable={targetControl.Focusable}; enabled={targetControl.IsEnabled}"
            : ribbonTarget?.GetType().Name ?? "no focused control";
        ribbonTarget.Should().BeOfType<Button>(
            $"F6 leaves the worksheet for the first available ribbon command; actual focus: {targetDescription}");
        ribbonTarget.Should().NotBeSameAs(worksheetCell);

        Press(window, Key.F6, PhysicalKey.F6);
        await DrainInputAsync();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(formulaBox);

        Press(window, Key.F6, PhysicalKey.F6);
        await DrainInputAsync();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(activeSheetTab);

        Press(window, Key.F6, PhysicalKey.F6);
        await DrainInputAsync();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(zoomText);

        Press(window, Key.F6, PhysicalKey.F6);
        await DrainInputAsync();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(worksheetCell);

        Press(window, Key.F6, PhysicalKey.F6, RawInputModifiers.Shift);
        await DrainInputAsync();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(zoomText);

        Press(window, Key.F6, PhysicalKey.F6, RawInputModifiers.Shift);
        await DrainInputAsync();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(activeSheetTab);

        Press(window, Key.F6, PhysicalKey.F6, RawInputModifiers.Shift);
        await DrainInputAsync();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(formulaBox);

        Press(window, Key.F6, PhysicalKey.F6, RawInputModifiers.Shift);
        await DrainInputAsync();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(ribbonTarget);

        Press(window, Key.F6, PhysicalKey.F6, RawInputModifiers.Shift);
        await DrainInputAsync();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(worksheetCell);
        window.Session.ActiveCell.ToA1().Should().Be("A1");
    });

    [Fact]
    public Task F6FormulaBarTypingStaysADraftUntilCommit() => Run(async window =>
    {
        var address = window.Session.ActiveCell;
        var original = new TextValue("focus-cycle sentinel");
        window.Session.ActiveSheet.SetCell(address, original);
        window.Session.SelectCell(address);
        window.UpdateLayout();
        await DrainInputAsync();

        var worksheetCell = FindByAutomationId<Border>(window, $"Cell_{address.ToA1()}");
        var formulaBox = FindByAutomationId<TextBox>(window, "FormulaBox");
        worksheetCell.Focus().Should().BeTrue();

        Press(window, Key.F6, PhysicalKey.F6);
        await DrainInputAsync();
        Press(window, Key.F6, PhysicalKey.F6);
        await DrainInputAsync();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(formulaBox);

        formulaBox.SelectAll();
        window.KeyTextInput("draft text");
        await DrainInputAsync();

        formulaBox.Text.Should().Be("draft text");
        window.Session.ActiveCell.Should().Be(address);
        window.Session.ActiveSheet.GetCell(address.Row, address.Col)!.Value.Should().Be(original,
            "typing after F6 must edit the formula-bar draft without committing to the worksheet");

        Press(window, Key.Escape, PhysicalKey.Escape);
        await DrainInputAsync();
        formulaBox.Text.Should().Be("focus-cycle sentinel");
        window.Session.ActiveSheet.GetCell(address.Row, address.Col)!.Value.Should().Be(original);
        window.Session.ActiveCell.Should().Be(address);
    });

    private static Task Run(Func<MainWindow, Task> test) => Session.Dispatch(async () =>
    {
        // These tests require Formula Bar in the F6 cycle. Keep their options in-memory so the
        // persisted user preference (which may be changed by earlier tests) cannot hide it.
        var options = new AppOptions { ShowFormulaBar = true };
        var optionsSession = new FreeXOptionsRuntimeSession(
            initialOptions: options,
            load: () => options.Clone(),
            save: _ => true);
        var window = new MainWindow([], null!, optionsSession);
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
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
            await DrainInputAsync();
        }
        return true;
    }, CancellationToken.None);

    private static T FindByAutomationId<T>(MainWindow window, string automationId)
        where T : Control => window.GetVisualDescendants().OfType<T>()
            .Single(control => AutomationProperties.GetAutomationId(control) == automationId);

    private static void Press(
        MainWindow window,
        Key key,
        PhysicalKey physicalKey,
        RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, physicalKey, null);
        window.KeyRelease(key, modifiers, physicalKey, null);
    }

    private static async Task DrainInputAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
