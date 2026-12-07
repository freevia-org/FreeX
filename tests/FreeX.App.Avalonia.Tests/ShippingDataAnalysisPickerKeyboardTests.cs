using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Actual shipping Data Analysis picker with global owned-dialog keyboard installed by
/// the existing fixture. Keys enter through Headless's raw input route and its focused item.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingDataAnalysisPickerKeyboardTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task PickerInitialFocus_IsInsideToolList_AndDoesNotStealLaterFocus(string culture) =>
        WithPicker(culture, async (fixture, owner, picker, list, opener) =>
        {
            var before = fixture.Capture();
            // No list.Focus or item.Focus before this assertion: isolate actual startup focus.
            var focused = picker.FocusManager?.GetFocusedElement() as Control;
            (ReferenceEquals(focused, list) || ReferenceEquals(focused?.FindAncestorOfType<ListBox>(), list))
                .Should().BeTrue("the WPF picker initially focuses the selected tool rather than OK");
            await Task.Delay(250);
            await Fixture.DrainAsync();
            focused = picker.FocusManager?.GetFocusedElement() as Control;
            (ReferenceEquals(focused, list) || ReferenceEquals(focused?.FindAncestorOfType<ListBox>(), list))
                .Should().BeTrue("initial focus must remain in the tool list after pending activation/layout work");
            var cancel = Fixture.Find<Button>(picker, "DataAnalysisCancelButton");
            cancel.Focus().Should().BeTrue();
            await Task.Delay(250);
            await Fixture.DrainAsync();
            picker.FocusManager!.GetFocusedElement().Should().BeSameAs(cancel,
                "initial-focus completion must preserve an explicit later focus choice");
            Press(picker, Key.Escape, PhysicalKey.Escape);
            await opener.WaitAsync(TimeSpan.FromSeconds(3));
            await Fixture.DrainAsync();
            owner.OwnedWindows.Should().BeEmpty();
            owner.IsActive.Should().BeTrue();
            fixture.AssertModelUnchanged(before);
        });

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task FocusedSelectedTool_ReturnOpensItsRealDialog_ThenEscapeReturnsOwner(string culture) =>
        WithPicker(culture, async (fixture, owner, picker, list, opener) =>
        {
            var before = fixture.Capture();
            // Deliberately focus to isolate Enter from the independently tested initial-focus defect.
            await FocusDescriptiveStatisticsAsync(picker, list);
            var expectedTitle = list.SelectedItem!.ToString();
            Press(picker, Key.Enter, PhysicalKey.Enter);
            Window? tool = null;
            for (var attempt = 0; attempt < 30 && tool is null; attempt++)
            {
                await Fixture.DrainAsync();
                tool = owner.OwnedWindows.FirstOrDefault(window =>
                    global::Avalonia.Automation.AutomationProperties.GetAutomationId(window) == "DataAnalysisToolDialog");
                if (tool is null) await Task.Delay(10);
            }
            tool.Should().NotBeNull("Return from the focused selected list item must accept the WPF default action");
            picker.IsVisible.Should().BeFalse();
            tool!.Title.Should().Be(expectedTitle);
            tool.Owner.Should().BeSameAs(owner);
            owner.OwnedWindows.Should().ContainSingle().Which.Should().BeSameAs(tool);
            fixture.AssertModelUnchanged(before);
            Press(tool, Key.Escape, PhysicalKey.Escape);
            await opener.WaitAsync(TimeSpan.FromSeconds(3));
            await Fixture.DrainAsync();
            owner.OwnedWindows.Should().BeEmpty();
            owner.IsActive.Should().BeTrue();
            fixture.AssertModelUnchanged(before);
        });

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task FocusedToolList_EscapeCancelsWithoutModelOrHistoryMutation(string culture) =>
        WithPicker(culture, async (fixture, owner, picker, list, opener) =>
        {
            var before = fixture.Capture();
            await FocusDescriptiveStatisticsAsync(picker, list);
            Press(picker, Key.Escape, PhysicalKey.Escape);
            await opener.WaitAsync(TimeSpan.FromSeconds(3));
            await Fixture.DrainAsync();
            picker.IsVisible.Should().BeFalse();
            owner.OwnedWindows.Should().BeEmpty();
            owner.IsActive.Should().BeTrue();
            fixture.AssertModelUnchanged(before);
        });

    [Theory]
    [InlineData(RawInputModifiers.Shift)]
    [InlineData(RawInputModifiers.Control)]
    [InlineData(RawInputModifiers.Alt)]
    [InlineData(RawInputModifiers.Meta)]
    public Task FocusedItem_ModifiedEnterIsNotReinterpretedByPickerRepair(RawInputModifiers modifiers) =>
        WithPicker("en-US", async (fixture, owner, picker, list, opener) =>
        {
            var before = fixture.Capture();
            await FocusDescriptiveStatisticsAsync(picker, list);
            Press(picker, Key.Enter, PhysicalKey.Enter, modifiers);
            await Fixture.DrainAsync();
            picker.IsVisible.Should().BeTrue("the narrow repair adds only unmodified Enter, preserving current modified-item behavior");
            opener.IsCompleted.Should().BeFalse();
            owner.OwnedWindows.Should().ContainSingle().Which.Should().BeSameAs(picker);
            fixture.AssertModelUnchanged(before);
            Press(picker, Key.Escape, PhysicalKey.Escape);
            await opener.WaitAsync(TimeSpan.FromSeconds(3));
        });

    private static async Task FocusDescriptiveStatisticsAsync(Window picker, ListBox list)
    {
        var startingItem = list.GetVisualDescendants().OfType<ListBoxItem>().Single(item => item.IsSelected);
        startingItem.Focus().Should().BeTrue("the composite list's realized item is focusable, not the ListBox itself");
        picker.FocusManager!.GetFocusedElement().Should().BeSameAs(startingItem);
        Press(picker, Key.Home, PhysicalKey.Home);
        for (var step = 0; step < 5; step++) Press(picker, Key.Down, PhysicalKey.ArrowDown);
        await Fixture.DrainAsync();
        list.SelectedIndex.Should().Be(5, "Home then Down five times selects Descriptive Statistics");
        var selectedItem = list.GetVisualDescendants().OfType<ListBoxItem>().Single(item => item.IsSelected);
        selectedItem.Focus().Should().BeTrue();
        picker.FocusManager!.GetFocusedElement().Should().BeSameAs(selectedItem,
            "Enter must target the actual focused item class handler, not a synthetic event on the window");
    }

    private static void Press(Window window, Key key, PhysicalKey physical,
        RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var releaseOwner = window.Owner ?? window;
        window.KeyPress(key, modifiers, physical, null);
        var releaseTarget = window.IsVisible ? window : releaseOwner;
        if (releaseTarget.IsVisible)
            releaseTarget.KeyRelease(key, modifiers, physical, null);
    }

    private static Task WithPicker(string culture,
        Func<Fixture, Window, Window, ListBox, Task, Task> test) =>
        Fixture.Run(async fixture =>
        {
            var owner = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            var opener = (Task)owner.GetType().GetMethod("ShowDataAnalysisDialogAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, null)!;
            try
            {
                await Fixture.DrainAsync();
                var picker = owner.OwnedWindows.Should().ContainSingle().Which;
                global::Avalonia.Automation.AutomationProperties.GetAutomationId(picker).Should().Be("DataAnalysisDialog");
                var list = Fixture.Find<ListBox>(picker, "DataAnalysisToolList");
                list.ItemCount.Should().BeGreaterThan(5);
                await test(fixture, owner, picker, list, opener);
            }
            finally
            {
                foreach (var child in owner.OwnedWindows.ToArray())
                {
                    foreach (var nested in child.OwnedWindows.ToArray()) nested.Close();
                    if (child.IsVisible) child.Close();
                }
                await opener.WaitAsync(TimeSpan.FromSeconds(3));
                await Fixture.DrainAsync();
            }
        }, culture);
}
