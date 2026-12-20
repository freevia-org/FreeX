using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;

using FluentAssertions;

using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class CommentsPaneWorkbookReplacementTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ReplaceSession_ClosesOldCommentsPane_AndReopeningShowsNewWorkbook()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var oldSheet = window.Session.ActiveSheet;
                var oldAddress = new CellAddress(oldSheet.Id, 2, 2);
                oldSheet.ThreadedComments[oldAddress] = new ThreadedComment("Old workbook comment");
                window.Show();

                ShowComments(window);
                window.UpdateLayout();
                var pane = GetPane(window);
                pane.IsVisible.Should().BeTrue();
                FindText(pane, "ReviewCommentListText_B2").Should().Contain("Old workbook comment");

                // Reassigning the identical session is a no-op.
                window.ReplaceSession(window.Session);
                pane.IsVisible.Should().BeTrue();

                var replacement = new WorkbookSessionFactory().CreateNew(600, 800, includeObjects: true);
                var newSheet = replacement.ActiveSheet;
                var newAddress = new CellAddress(newSheet.Id, 2, 2);
                newSheet.ThreadedComments[newAddress] = new ThreadedComment("New workbook comment");

                window.ReplaceSession(replacement);

                pane.IsVisible.Should().BeFalse("the old workbook's comments must not remain actionable");
                pane.Child.Should().BeNull();
                newSheet.ThreadedComments[newAddress].Text.Should().Be("New workbook comment");
                newSheet.ThreadedComments[newAddress].IsResolved.Should().BeFalse();

                ShowComments(window);
                window.UpdateLayout();
                pane.IsVisible.Should().BeTrue();
                FindText(pane, "ReviewCommentListText_B2").Should().Contain("New workbook comment");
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

    private static void ShowComments(MainWindow window)
    {
        var method = typeof(MainWindow).GetMethod("ShowCommentsListAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        ((Task)method.Invoke(window, null)!).GetAwaiter().GetResult();
    }

    private static Border GetPane(MainWindow window) =>
        (Border)typeof(MainWindow)
            .GetField("_commentsPaneHost", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(window)!;

    private static string? FindText(Border pane, string id) =>
        pane.GetVisualDescendants()
            .OfType<TextBlock>()
            .FirstOrDefault(control => AutomationProperties.GetAutomationId(control) == id)
            ?.Text;
}
