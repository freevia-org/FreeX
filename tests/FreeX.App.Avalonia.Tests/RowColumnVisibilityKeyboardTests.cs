using System.Reflection;
using Avalonia.Headless;
using Avalonia.Input;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class RowColumnVisibilityKeyboardTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(Key.D9, true)]
    [InlineData(Key.D0, false)]
    public async Task GridShortcutsHideAndUnhideSelectedDimensions(Key key, bool rows)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("Visibility");
            window.Session.SelectSheet(sheet.Id);
            window.Session.SelectCell(new CellAddress(sheet.Id, 3, 3));
            try
            {
                var hide = new KeyEventArgs { Key = key, KeyModifiers = KeyModifiers.Control };
                await window.RaiseKeyDownForTest(hide);
                hide.Handled.Should().BeTrue();
                (rows ? sheet.HiddenRows.Contains(3) : sheet.HiddenCols.Contains(3)).Should().BeTrue();

                var unhide = new KeyEventArgs { Key = key, KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift };
                await window.RaiseKeyDownForTest(unhide);
                unhide.Handled.Should().BeTrue();
                (rows ? sheet.HiddenRows.Contains(3) : sheet.HiddenCols.Contains(3)).Should().BeFalse();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(Key.D9)]
    [InlineData(Key.D0)]
    public async Task VisibilityHandlerLeavesInlineEditsAlone(Key key)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("Editing");
            window.Session.SelectSheet(sheet.Id);
            var cell = new CellAddress(sheet.Id, 3, 3);
            window.Session.SelectCell(cell);
            try
            {
                window.BeginInlineCellEditForTest(cell, "text", 4);
                var args = new KeyEventArgs { Key = key, KeyModifiers = KeyModifiers.Control };
                var handler = typeof(MainWindow).GetMethod("TryHandleRowColumnVisibilityShortcut",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                ((bool)handler.Invoke(window, [args])!).Should().BeFalse();
                args.Handled.Should().BeFalse();
                sheet.HiddenRows.Should().BeEmpty();
                sheet.HiddenCols.Should().BeEmpty();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
