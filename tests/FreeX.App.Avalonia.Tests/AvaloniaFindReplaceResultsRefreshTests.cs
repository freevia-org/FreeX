using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaFindReplaceResultsRefreshTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ReplaceAndReplaceAll_RefreshVisibleResultsWithinOriginalScope()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var first = new CellAddress(sheet.Id, 2, 2);
                var second = new CellAddress(sheet.Id, 3, 2);
                var outside = new CellAddress(sheet.Id, 100, 1);
                foreach (var address in new[] { first, second, outside })
                    sheet.SetCell(address, new TextValue("alpha"));

                window.Session.SelectRange(new GridRange(first, second));
                await window.ShowReplaceDialogForTestAsync();
                var dialog = window.OwnedWindows.Single(w =>
                    AutomationProperties.GetAutomationId(w) == "FindReplaceDialog");
                Find<TextBox>(dialog, "FindReplaceReplaceFindBox").Text = "alpha";
                Find<TextBox>(dialog, "FindReplaceReplaceWithBox").Text = "beta";

                Click(dialog, "FindReplaceFindAllButton");
                var results = Find<ListBox>(dialog, "FindReplaceResultsList");
                results.Items.Count.Should().Be(2);

                Click(dialog, "FindReplaceReplaceButton");
                results.Items.Count.Should().Be(1);

                Click(dialog, "FindReplaceReplaceAllButton");
                results.Items.Count.Should().Be(0);
                sheet.GetValue(first.Row, first.Col).Should().Be(new TextValue("beta"));
                sheet.GetValue(second.Row, second.Col).Should().Be(new TextValue("beta"));
                sheet.GetValue(outside.Row, outside.Col).Should().Be(new TextValue("alpha"));
                dialog.Close();
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    if (owned.IsVisible)
                        owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static T Find<T>(Window dialog, string id) where T : Control =>
        dialog.GetVisualDescendants().OfType<T>()
            .Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static void Click(Window dialog, string id)
    {
        var button = Find<Button>(dialog, id);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
    }
}
