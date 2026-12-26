using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Headless;

using FluentAssertions;

using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ChartCommentsPaneMutualExclusionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task OpeningEitherPane_ClosesTheOtherPane()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var address = new CellAddress(sheet.Id, 2, 2);
                sheet.ThreadedComments[address] = new ThreadedComment("Review this");
                var chart = new ChartModel
                {
                    Title = "Sales",
                    Type = ChartType.Column,
                    DataRange = GridRange.Parse("A1:B3", sheet.Id)
                };
                sheet.Charts.Add(chart);
                window.Show();

                var comments = GetHost(window, "_commentsPaneHost");
                var format = GetHost(window, "_chartFormatPaneHost");
                ShowComments(window);
                comments.IsVisible.Should().BeTrue();
                format.IsVisible.Should().BeFalse();

                typeof(MainWindow).GetMethod("ShowChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [chart, ChartElementRef.ChartArea]);
                format.IsVisible.Should().BeTrue();
                comments.IsVisible.Should().BeFalse();
                comments.Child.Should().BeNull();

                ShowComments(window);
                comments.IsVisible.Should().BeTrue();
                format.IsVisible.Should().BeFalse();
            }
            finally
            {
                window.CloseCommentsPane(restoreGridFocus: false);
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }
        }, CancellationToken.None);
    }

    private static Border GetHost(MainWindow window, string name) =>
        (Border)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static void ShowComments(MainWindow window)
    {
        var method = typeof(MainWindow).GetMethod("ShowCommentsListAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        ((Task)method.Invoke(window, null)!).GetAwaiter().GetResult();
    }
}
