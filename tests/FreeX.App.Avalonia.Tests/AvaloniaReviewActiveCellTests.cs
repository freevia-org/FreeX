using System.Reflection;
using Avalonia.Headless;
using Free.Shared.Ribbon;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaReviewActiveCellTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DeleteUsesActiveCellWithinSelection(bool threaded) => Run(window =>
    {
        var session = window.Session;
        var sheet = session.ActiveSheet;
        var first = new CellAddress(sheet.Id, 1, 1);
        var active = new CellAddress(sheet.Id, 3, 3);
        var range = new GridRange(first, active);
        sheet.Comments[first] = "First note";
        sheet.Comments[active] = "Active note";
        if (threaded)
        {
            sheet.ThreadedComments[first] = new ThreadedComment("First thread");
            sheet.ThreadedComments[active] = new ThreadedComment("Active thread");
        }
        session.SelectRanges(range, [range], active);
        window.RibbonCommandRegistryForTest!.TryGet(new RibbonCommandId("Delete Comment"), out var command)
            .Should().BeTrue();
        var stateful = Assert.IsAssignableFrom<IRibbonStatefulCommand>(command);
        stateful.GetState().IsEnabled.Should().BeTrue();
        stateful.Execute(RibbonCommandContext.Empty);

        sheet.Comments[first].Should().Be("First note");
        if (threaded)
        {
            sheet.ThreadedComments[first].Text.Should().Be("First thread");
            sheet.ThreadedComments.Should().NotContainKey(active);
            sheet.Comments[active].Should().Be("Active note");
        }
        else sheet.Comments.Should().NotContainKey(active);
        session.ActiveCell.Should().Be(active);
        session.SelectedRange.Should().Be(range);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.Comments[active].Should().Be("Active note");
        if (threaded) sheet.ThreadedComments[active].Text.Should().Be("Active thread");
    });

    [Fact]
    public Task ResolveUsesActiveCellWithinSelection() => Run(window =>
    {
        var session = window.Session;
        var sheet = session.ActiveSheet;
        var first = new CellAddress(sheet.Id, 1, 1);
        var active = new CellAddress(sheet.Id, 3, 3);
        var range = new GridRange(first, active);
        sheet.ThreadedComments[first] = new ThreadedComment("First thread");
        sheet.ThreadedComments[active] = new ThreadedComment("Active thread");
        session.SelectRanges(range, [range], active);
        typeof(MainWindow).GetMethod("ResolveActiveCellThreadedComment", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [true]);

        sheet.ThreadedComments[first].IsResolved.Should().BeFalse();
        sheet.ThreadedComments[active].IsResolved.Should().BeTrue();
        session.ActiveCell.Should().Be(active);
        session.SelectedRange.Should().Be(range);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.ThreadedComments[active].IsResolved.Should().BeFalse();
    });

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
