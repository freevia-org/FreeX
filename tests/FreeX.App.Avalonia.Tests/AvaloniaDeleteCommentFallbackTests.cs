using System.Reflection;
using Avalonia.Headless;
using Free.Shared.Ribbon;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaDeleteCommentFallbackTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DeleteComment_UsesThreadFirstAndRestoresAnnotationsOnUndo(bool threaded)
    {
        return Run(window =>
        {
            var sheet = window.Session.ActiveSheet;
            var cell = new CellAddress(sheet.Id, 1, 1);
            sheet.Comments[cell] = "Legacy note";
            sheet.CommentAuthors[cell] = "Note author";
            sheet.ShownComments.Add(cell);
            if (threaded)
                sheet.ThreadedComments[cell] = new ThreadedComment("Thread") { Replies = [new CommentReply("Reply")] };
            window.Session.SelectCell(cell);

            var command = DeleteCommentCommand(window);
            command.GetState().IsEnabled.Should().BeTrue();
            command.Execute(RibbonCommandContext.Empty);

            if (threaded)
            {
                sheet.ThreadedComments.Should().NotContainKey(cell);
                sheet.Comments[cell].Should().Be("Legacy note");
                sheet.CommentAuthors[cell].Should().Be("Note author");
            }
            else
            {
                sheet.Comments.Should().NotContainKey(cell);
            }

            window.Session.UndoLastEdit().Success.Should().BeTrue();
            sheet.Comments[cell].Should().Be("Legacy note");
            sheet.CommentAuthors[cell].Should().Be("Note author");
            sheet.ShownComments.Should().Contain(cell);
            if (threaded)
            {
                sheet.ThreadedComments[cell].Text.Should().Be("Thread");
                sheet.ThreadedComments[cell].Replies.Should().ContainSingle(reply => reply.Text == "Reply");
            }
            else sheet.ThreadedComments.Should().NotContainKey(cell);
        });
    }

    [Fact]
    public Task ContextDeleteComment_UsesClickedCellForFallbackAndPreservesSelection()
    {
        return Run(window =>
        {
            var sheet = window.Session.ActiveSheet;
            var active = new CellAddress(sheet.Id, 1, 1);
            var clicked = new CellAddress(sheet.Id, 2, 2);
            sheet.ThreadedComments[active] = new ThreadedComment("Active thread");
            sheet.Comments[clicked] = "Clicked note";
            window.Session.SelectCell(active);

            typeof(MainWindow).GetMethod("DeleteContextReviewAnnotation", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, [clicked, true]);

            sheet.Comments.Should().NotContainKey(clicked);
            sheet.ThreadedComments[active].Text.Should().Be("Active thread");
            window.Session.ActiveCell.Should().Be(active);
            window.Session.UndoLastEdit().Success.Should().BeTrue();
            sheet.Comments[clicked].Should().Be("Clicked note");
        });
    }

    [Fact]
    public Task DeleteComment_NoAnnotationIsDisabledAndDoesNotCreateUndoEntry()
    {
        return Run(window =>
        {
            var command = DeleteCommentCommand(window);
            command.GetState().IsEnabled.Should().BeFalse();
            command.Execute(RibbonCommandContext.Empty);
            window.Session.CanUndo.Should().BeFalse();
        });
    }

    private static IRibbonStatefulCommand DeleteCommentCommand(MainWindow window)
    {
        window.RibbonCommandRegistryForTest!.TryGet(new RibbonCommandId("Delete Comment"), out var command)
            .Should().BeTrue();
        return Assert.IsAssignableFrom<IRibbonStatefulCommand>(command);
    }

    private static Task Run(Action<MainWindow> test) => Headless.Dispatch(() =>
    {
        var window = new MainWindow([]);
        try { test(window); }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);
}
