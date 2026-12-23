using System.Reflection;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Free.Shared.Shell;
using FreeX.Core.Model;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ShippingGoToMnemonicTests
{
    [Theory]
    [InlineData("en-US", Key.G, PhysicalKey.G, "g", true)]
    [InlineData("fr-FR", Key.A, PhysicalKey.A, "a", true)]
    [InlineData("en-US", Key.G, PhysicalKey.G, "g", false)]
    [InlineData("fr-FR", Key.A, PhysicalKey.A, "a", false)]
    public Task LocalizedAccessKeysFocusHistoryAndReference_OpenSpecial_AndPreserveAcceptCancel(
        string culture, Key historyKey, PhysicalKey historyPhysical, string historySymbol, bool accept) =>
        Fixture.Run(async fixture =>
        {
            var owner = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            fixture.Session.Workbook.DefineNamedRange("SecondTarget", new GridRange(fixture.Address("B2"), fixture.Address("B2")));
            var before = fixture.Capture();
            var originalAddress = fixture.Session.ActiveCell;
            var opener = (Task)owner.GetType()
                .GetMethod("ShowGoToDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(owner, null)!;
            try
            {
                var dialog = await DialogWithControlAsync(owner, GoToDialogVisualMetrics.ReferenceInputAutomationId);
                var input = Fixture.Find<TextBox>(dialog, GoToDialogVisualMetrics.ReferenceInputAutomationId);
                var history = Fixture.Find<ListBox>(dialog, GoToDialogVisualMetrics.HistoryListAutomationId);
                var specialButton = Fixture.Find<Button>(dialog, GoToDialogVisualMetrics.SpecialButtonAutomationId);
                dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(input);
                AssertLabel(history, "GoTo_GoTo2");
                AssertLabel(input, "GoTo_Reference");
                ControlAutomationPeer.CreatePeerForElement(specialButton)!.GetAccessKey().Should()
                    .Be(ShellStringText.CreateAcceleratorKey(UiText.Get("GoTo_Special")));

                input.Text = "B2";
                input.CaretIndex = 1;
                Press(dialog, historyKey, historyPhysical, historySymbol);
                await Fixture.DrainAsync();
                dialog.FocusManager.GetFocusedElement().Should().BeSameAs(input,
                    "a mnemonic letter without Alt must not move keyboard focus");
                Press(dialog, historyKey, historyPhysical, historySymbol, RawInputModifiers.Alt);
                await Fixture.DrainAsync();
                dialog.FocusManager.GetFocusedElement().Should().BeSameAs(history);
                history.Focusable.Should().BeTrue("the mnemonic's target must accept keyboard focus");
                history.ItemCount.Should().BeGreaterThan(1);
                Press(dialog, Key.Down, PhysicalKey.ArrowDown);
                await Fixture.DrainAsync();
                history.SelectedIndex.Should().Be(1);
                input.Text.Should().Be((string)history.SelectedItem!);

                Press(dialog, Key.R, PhysicalKey.R, "r", RawInputModifiers.Alt);
                await Fixture.DrainAsync();
                dialog.FocusManager.GetFocusedElement().Should().BeSameAs(input);
                input.SelectionStart.Should().Be(0);
                input.SelectionEnd.Should().Be(input.Text!.Length);
                input.Text = "B2";

                Press(dialog, Key.S, PhysicalKey.S, "s", RawInputModifiers.Alt);
                var special = await DialogWithControlAsync(owner, "GoToSpecialCancelButton");
                special.Should().NotBeSameAs(dialog);
                special.IsDialog.Should().BeTrue();
                dialog.IsVisible.Should().BeTrue();
                Press(special, Key.Escape, PhysicalKey.Escape);
                await Fixture.DrainAsync();
                special.IsVisible.Should().BeFalse();
                dialog.IsVisible.Should().BeTrue("cancelling Special must retain the original Go To dialog");
                input.Text.Should().Be("B2");

                dialog.Activate();
                if (accept)
                {
                    input.Focus().Should().BeTrue();
                    Press(dialog, Key.Enter, PhysicalKey.Enter);
                }
                else
                {
                    history.Focus().Should().BeTrue();
                    Press(dialog, Key.Escape, PhysicalKey.Escape);
                }
                await opener.WaitAsync(TimeSpan.FromSeconds(3));
                await Fixture.DrainAsync();
                dialog.IsVisible.Should().BeFalse();
                owner.OwnedWindows.Should().BeEmpty();
                fixture.Session.ActiveCell.Should().Be(accept ? fixture.Address("B2") : originalAddress);
                fixture.AssertModelUnchanged(before);
            }
            finally
            {
                foreach (var child in owner.OwnedWindows.ToArray())
                    if (child.IsVisible)
                        child.Close();
                await opener.WaitAsync(TimeSpan.FromSeconds(3));
                await Fixture.DrainAsync();
            }
        }, culture);

    private static void AssertLabel(Control field, string resourceKey)
    {
        var label = AutomationProperties.GetLabeledBy(field).Should().BeOfType<Label>().Subject;
        label.Target.Should().BeSameAs(field);
        var accessText = label.Content.Should().BeOfType<global::Avalonia.Controls.Primitives.AccessText>().Subject;
        accessText.Text.Should().Be(UiText.Get(resourceKey));
        var peer = ControlAutomationPeer.CreatePeerForElement(field)!;
        peer.GetLabeledBy().Should().BeSameAs(ControlAutomationPeer.CreatePeerForElement(label));
        peer.GetAccessKey().Should().Be(ShellStringText.CreateAcceleratorKey(UiText.Get(resourceKey)));
    }

    private static void Press(Window window, Key key, PhysicalKey physical, string? symbol = null,
        RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var releaseOwner = window.Owner ?? window;
        window.KeyPress(key, modifiers, physical, symbol);
        var releaseTarget = window.IsVisible ? window : releaseOwner;
        if (releaseTarget.IsVisible)
            releaseTarget.KeyRelease(key, modifiers, physical, symbol);
    }

    private static async Task<Window> DialogWithControlAsync(Window owner, string id)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            await Fixture.DrainAsync();
            var dialog = owner.OwnedWindows.FirstOrDefault(window => window.IsVisible &&
                window.GetVisualDescendants().OfType<Control>().Any(control => AutomationProperties.GetAutomationId(control) == id));
            if (dialog is not null)
                return dialog;
            await Task.Delay(10);
        }
        throw new InvalidOperationException("Actual shipping dialog did not open: " + id);
    }
}
