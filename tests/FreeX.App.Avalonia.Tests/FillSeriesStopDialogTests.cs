using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FillSeriesStopDialogTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SingleSeedWithStop_FillsInSelectedDirectionAndUndoes(bool rows)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                var session = window.Session;
                var sheet = session.ActiveSheet;
                var seed = new CellAddress(sheet.Id, 1, 1);
                sheet.SetCell(seed, new NumberValue(1));
                session.SelectCell(seed);
                window.Show();
                var flow = (Task)typeof(MainWindow).GetMethod("ShowFillSeriesDialogAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                var dialog = window.OwnedWindows.Single();
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
                Find<RadioButton>(rows ? "FillSeriesRowsButton" : "FillSeriesColumnsButton").IsChecked = true;
                Find<TextBox>("FillSeriesStopValueBox").Text = "5";
                Find<Button>("FillSeriesOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await flow.WaitAsync(TimeSpan.FromSeconds(30));
                for (uint i = 1; i <= 5; i++)
                {
                    var address = new CellAddress(sheet.Id, rows ? 1u : i, rows ? i : 1u);
                    sheet.GetValue(address.Row, address.Col).Should().Be(new NumberValue(i));
                }
                var beyond = new CellAddress(sheet.Id, rows ? 1u : 6u, rows ? 6u : 1u);
                sheet.GetValue(beyond.Row, beyond.Col).Should().Be(BlankValue.Instance);
                session.UndoLastEdit().Success.Should().BeTrue();
                sheet.GetValue(rows ? 1u : 2u, rows ? 2u : 1u).Should().Be(BlankValue.Instance);
                sheet.GetValue(1, 1).Should().Be(new NumberValue(1));
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }
}
