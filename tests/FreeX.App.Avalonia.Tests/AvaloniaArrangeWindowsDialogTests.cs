using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaArrangeWindowsDialogTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task ArrangeWindowsDialog_OffersExcelArrangementsAndReturnsTheChoice() =>
        Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var prompt = window.PromptArrangeWindowsAsync(WorkbookWindowArrangement.Cascade);
                var dialog = window.OwnedWindows.OfType<Window>().Should().ContainSingle().Which;
                dialog.Title.Should().Be(UiText.Get("ArrangeWindows_Title"));

                T Find<T>(string automationId) where T : Control =>
                    dialog.GetVisualDescendants().OfType<T>()
                        .Single(control => AutomationProperties.GetAutomationId(control) == automationId);

                Find<RadioButton>("ArrangeWindowsCascade").IsChecked.Should().BeTrue();
                foreach (var id in new[] { "ArrangeWindowsTiled", "ArrangeWindowsHorizontal", "ArrangeWindowsVertical" })
                    Find<RadioButton>(id).IsChecked.Should().BeFalse();

                Find<RadioButton>("ArrangeWindowsVertical").IsChecked = true;
                Find<CheckBox>("ArrangeWindowsActiveWorkbookOnly").IsChecked = true;
                Find<Button>("ArrangeWindowsOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                var choice = await prompt;
                choice.Should().Be(new MainWindow.ArrangeWindowsDialogChoice(WorkbookWindowArrangement.Vertical, ActiveWorkbookOnly: true));
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
}
