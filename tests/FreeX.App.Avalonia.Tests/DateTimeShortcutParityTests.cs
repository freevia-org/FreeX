using System.Reflection;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class DateTimeShortcutParityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shortcut_RepeatsAtCurrentCellAndUndoesAsOneEdit(bool time)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var session = window.Session;
                var sheet = session.ActiveSheet;
                sheet.DefaultColumnWidth = 3;
                sheet.ColumnWidths[3] = 4;
                var first = new CellAddress(sheet.Id, 1, 1);
                var second = new CellAddress(sheet.Id, 1, 2);
                var custom = new CellAddress(sheet.Id, 1, 3);
                window.Show();
                session.SelectCell(first);
                typeof(MainWindow).GetMethod("InsertCurrentDateOrTime", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [time]);
                var value = sheet.GetValue(first);
                value.Should().NotBe(BlankValue.Instance);
                if (!time)
                    sheet.ColumnWidths[1].Should().BeGreaterThan(sheet.DefaultColumnWidth);
                session.CanRepeatLastAction.Should().BeTrue();
                session.SelectCell(second);
                session.RepeatLastAction().Success.Should().BeTrue();
                sheet.GetValue(second).Should().Be(value);
                session.SelectCell(custom);
                session.RepeatLastAction().Success.Should().BeTrue();
                sheet.GetValue(custom).Should().Be(value);
                sheet.ColumnWidths[3].Should().Be(4);
                session.UndoLastEdit().Success.Should().BeTrue();
                sheet.GetValue(custom).Should().Be(BlankValue.Instance);
                session.UndoLastEdit().Success.Should().BeTrue();
                sheet.GetValue(second).Should().Be(BlankValue.Instance);
                session.UndoLastEdit().Success.Should().BeTrue();
                sheet.GetValue(first).Should().Be(BlankValue.Instance);
                sheet.ColumnWidths.Should().NotContainKey(1u);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
