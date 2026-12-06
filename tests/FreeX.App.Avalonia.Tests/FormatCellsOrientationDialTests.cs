extern alias ProductionAvalonia;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Threading;

using FormatCellsOrientationDial = ProductionAvalonia::FreeX.App.Avalonia.FormatCellsOrientationDial;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormatCellsOrientationDialTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task PointerArcMapsToExcelSignedDegreesAndRaisesAngleChanges()
    {
        await Session.Dispatch(() =>
        {
            var dial = new FormatCellsOrientationDial();
            dial.Measure(new Size(120, 96));
            dial.Arrange(new Rect(0, 0, 120, 96));
            var changes = new List<int>();
            dial.AngleChanged += (_, angle) => changes.Add(angle);

            // The arc baseline is y=80; the endpoints map to positive counterclockwise and
            // negative clockwise values using the same signed convention as Format Cells.
            dial.SetAngleFromPointer(new Point(12, 80));
            dial.Angle.Should().Be(90);
            dial.SetAngleFromPointer(new Point(60, 32));
            dial.Angle.Should().Be(0);
            dial.SetAngleFromPointer(new Point(108, 80));
            dial.Angle.Should().Be(-90);
            changes.Should().Equal(90, 0, -90);

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task KeyboardAdjustsByOneOrFifteenAndStackedTextReturnsToRotation()
    {
        await Session.Dispatch(() =>
        {
            var dial = new FormatCellsOrientationDial { Angle = 10 };

            var left = SendKey(dial, Key.Left);
            left.Handled.Should().BeTrue();
            dial.Angle.Should().Be(11);

            SendKey(dial, Key.Left, KeyModifiers.Shift).Handled.Should().BeTrue();
            dial.Angle.Should().Be(26);

            SendKey(dial, Key.Home).Handled.Should().BeTrue();
            dial.Angle.Should().Be(0);

            dial.Angle = 255;
            SendKey(dial, Key.Right).Handled.Should().BeTrue();
            dial.Angle.Should().Be(-1, "adjusting a stacked-text value starts from horizontal orientation");

            dial.Angle = 120;
            dial.Angle.Should().Be(90);
            dial.Angle = -120;
            dial.Angle.Should().Be(-90);
            dial.Angle = 255;
            dial.Angle.Should().Be(255);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FormatCellsDialSliderAndExactEntryStaySynchronizedIncludingStackedText()
    {
        await Session.Dispatch(async () =>
        {
            var owner = new MainWindow([]);
            try
            {
                owner.Show();
                var openTask = owner.ShowFormatCellsDialogForTestAsync(1);
                await DrainAsync();
                var dialog = owner.OwnedWindows.OfType<Window>()
                    .Single(window => AutomationProperties.GetAutomationId(window) == "FormatCellsCompactDialog");
                var dial = FindByAutomationId<FormatCellsOrientationDial>(dialog, "FormatCellsTextRotationDial");
                var degrees = FindByAutomationId<TextBox>(dialog, "FormatCellsTextRotationBox");
                var slider = FindByAutomationId<Slider>(dialog, "FormatCellsTextRotationSlider");

                dial.Should().NotBeNull();
                degrees.Should().NotBeNull();
                slider.Should().NotBeNull();
                KeyboardNavigation.GetIsTabStop(dial!).Should().BeTrue();

                dial!.Angle = 30;
                degrees!.Text.Should().Be("30");
                slider!.Value.Should().Be(30);

                slider.Value = -45;
                dial.Angle.Should().Be(-45);
                degrees.Text.Should().Be("-45");

                degrees.Text = "255";
                dial.Angle.Should().Be(255);
                slider.Value.Should().Be(0, "stacked text is outside the slider's -90..90 range");

                dialog.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "FormatCellsCancelButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();
                await openTask;
            }
            finally
            {
                owner.AllowCloseWithoutDirtyPromptForParityCapture();
                owner.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static KeyEventArgs SendKey(FormatCellsOrientationDial dial, Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        var args = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            KeyModifiers = modifiers,
            Source = dial,
        };
        dial.RaiseEvent(args);
        return args;
    }

    private static T? FindByAutomationId<T>(Window dialog, string automationId)
        where T : Control => dialog.GetVisualDescendants().OfType<T>()
            .FirstOrDefault(control => AutomationProperties.GetAutomationId(control) == automationId);

    private static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
