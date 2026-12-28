using System.Reflection;
using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.Core.Commands;
using FluentAssertions;
using Free.Shared.Shell;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ZoomAndGoToSpecialMnemonicTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ClickingZoomCustomSelectsPercentageForTyping()
    {
        await Session.Dispatch(async () =>
        {
            var owner = new MainWindow([]);
            Window? dialog = null;
            Task? opener = null;
            try
            {
                owner.Show();
                opener = Open(owner, "ShowZoomDialogAsync");
                dialog = await WaitForDialog(owner);
                var controls = dialog.GetVisualDescendants().OfType<Control>().ToArray();
                var custom = Find<RadioButton>(controls, ZoomDialogVisualMetrics.CustomButtonAutomationId);
                var percentage = Find<TextBox>(controls, ZoomDialogVisualMetrics.CustomPercentBoxAutomationId);
                custom.IsChecked = true;
                custom.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);

                custom.IsChecked.Should().BeTrue();
                dialog.FocusManager?.GetFocusedElement().Should().BeSameAs(percentage);
                percentage.SelectionStart.Should().Be(0);
                percentage.SelectionEnd.Should().Be(percentage.Text!.Length);
                dialog.KeyTextInput("125");
                percentage.Text.Should().Be("125");
                Find<Button>(controls, ZoomDialogVisualMetrics.OkButtonAutomationId)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await opener;
            }
            finally
            {
                if (dialog?.IsVisible == true)
                    dialog.Close();
                if (opener is not null)
                    await opener;
                owner.AllowCloseWithoutDirtyPromptForParityCapture();
                if (owner.IsVisible)
                    owner.Close();
            }

            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ZoomAccessKeysSelectOptionsAndFocusCustomPercentage()
    {
        await Session.Dispatch(async () =>
        {
            var owner = new MainWindow([]);
            Window? dialog = null;
            Task? opener = null;
            try
            {
                owner.Show();
                opener = Open(owner, "ShowZoomDialogAsync");
                dialog = await WaitForDialog(owner);
                var controls = dialog.GetVisualDescendants().OfType<Control>().ToArray();
                var custom = Find<RadioButton>(controls, ZoomDialogVisualMetrics.CustomButtonAutomationId);
                var fit = Find<RadioButton>(controls, ZoomDialogVisualMetrics.FitSelectionButtonAutomationId);
                var percentage = Find<TextBox>(controls, ZoomDialogVisualMetrics.CustomPercentBoxAutomationId);

                SendKey(dialog, Key.F, KeyModifiers.None).Handled.Should().BeFalse();
                SendKey(dialog, Key.F, KeyModifiers.Alt).Handled.Should().BeTrue();
                fit.IsChecked.Should().BeTrue();
                SendKey(dialog, Key.C, KeyModifiers.Alt).Handled.Should().BeTrue();
                custom.IsChecked.Should().BeTrue();
                dialog.FocusManager?.GetFocusedElement().Should().BeSameAs(percentage);
                percentage.SelectionStart.Should().Be(0);
                percentage.SelectionEnd.Should().Be(percentage.Text!.Length);
            }
            finally
            {
                if (dialog?.IsVisible == true)
                    dialog.Close();
                if (opener is not null)
                    await opener;
                owner.AllowCloseWithoutDirtyPromptForParityCapture();
                if (owner.IsVisible)
                    owner.Close();
            }

            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task GoToSpecialAccessKeysSelectKindAndToggleEnabledValueTypes()
    {
        await Session.Dispatch(async () =>
        {
            var owner = new MainWindow([]);
            Window? dialog = null;
            Task? opener = null;
            try
            {
                owner.Show();
                opener = Open(owner, "ShowGoToSpecialInputDialogAsync");
                dialog = await WaitForDialog(owner);
                var controls = dialog.GetVisualDescendants().OfType<Control>().ToArray();
                var formulas = controls.OfType<RadioButton>().Single(button =>
                    button.Tag is FreeX.App.Services.GoToSpecialChoice { Kind: GoToSpecialKind.Formulas });
                var numbers = Find<CheckBox>(controls, "GoToSpecialNumbersBox");

                numbers.IsEnabled.Should().BeFalse();
                SendKey(dialog, Key.U, KeyModifiers.Alt).Handled.Should().BeFalse();
                SendKey(dialog, Key.F, KeyModifiers.Alt).Handled.Should().BeTrue();
                formulas.IsChecked.Should().BeTrue();
                numbers.IsEnabled.Should().BeTrue();
                SendKey(dialog, Key.U, KeyModifiers.Alt).Handled.Should().BeTrue();
                numbers.IsChecked.Should().BeFalse();
            }
            finally
            {
                if (dialog?.IsVisible == true)
                    dialog.Close();
                if (opener is not null)
                    await opener;
                owner.AllowCloseWithoutDirtyPromptForParityCapture();
                if (owner.IsVisible)
                    owner.Close();
            }

            return 0;
        }, CancellationToken.None);
    }

    private static T Find<T>(IEnumerable<Control> controls, string id) where T : Control =>
        controls.OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static KeyEventArgs SendKey(Window dialog, Key key, KeyModifiers modifiers)
    {
        var args = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            KeyModifiers = modifiers,
        };
        dialog.RaiseEvent(args);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
        return args;
    }

    private static Task Open(MainWindow owner, string method) =>
        (Task)typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes)!
            .Invoke(owner, null)!;

    private static async Task<Window> WaitForDialog(MainWindow owner)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (owner.OwnedWindows.FirstOrDefault(window => window.IsVisible) is { } dialog)
                return dialog;

            await Task.Delay(25);
        }

        throw new TimeoutException("The dialog did not open.");
    }
}
