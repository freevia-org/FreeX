using System.Reflection;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class DateTimeShortcutSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shortcut_UsesSelectionStartAndRepeatsOnNewSelection(bool time)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var session = window.Session;
                var sheet = session.ActiveSheet;
                var first = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 4, 4));
                var second = new GridRange(new CellAddress(sheet.Id, 6, 6), new CellAddress(sheet.Id, 8, 8));
                window.Show();
                session.SelectRanges(first, [first], first.End);
                session.ActiveCell.Should().Be(first.End);

                typeof(MainWindow).GetMethod("InsertCurrentDateOrTime", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [time]);
                var value = sheet.GetValue(first.Start);
                value.Should().NotBe(BlankValue.Instance);
                sheet.GetValue(first.End).Should().Be(BlankValue.Instance);
                session.SelectedRange.Should().Be(first);
                session.ActiveCell.Should().Be(first.End);
                session.CanRepeatLastAction.Should().BeTrue();

                session.SelectRanges(second, [second], second.End);
                session.RepeatLastAction().Success.Should().BeTrue();
                sheet.GetValue(second.Start).Should().Be(value);
                sheet.GetValue(second.End).Should().Be(BlankValue.Instance);

                session.UndoLastEdit().Success.Should().BeTrue();
                sheet.GetValue(second.Start).Should().Be(BlankValue.Instance);
                session.UndoLastEdit().Success.Should().BeTrue();
                sheet.GetValue(first.Start).Should().Be(BlankValue.Instance);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
