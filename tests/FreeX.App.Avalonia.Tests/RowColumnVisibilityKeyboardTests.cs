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

    [Fact]
    public async Task MacCommandShiftSpaceSelectsTheEntireWorksheet()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.ActiveSheet;
            window.Session.SelectCell(new CellAddress(sheet.Id, 4, 3));
            try
            {
                var args = new KeyEventArgs { Key = Key.Space, KeyModifiers = KeyModifiers.Meta | KeyModifiers.Shift };
                await window.RaiseKeyDownForTest(args);
                args.Handled.Should().BeTrue();
                var range = window.Session.SelectedRange;
                range.Start.Row.Should().Be(1);
                range.Start.Col.Should().Be(1);
                range.End.Row.Should().Be(CellAddress.MaxRow);
                range.End.Col.Should().Be(CellAddress.MaxCol);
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
    [InlineData(KeyModifiers.Control, true)]
    [InlineData(KeyModifiers.Shift, false)]
    public async Task WholeDimensionShortcutExpandsEverySelectedArea(KeyModifiers modifiers, bool columns)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.ActiveSheet;
            var first = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 3, 3));
            var second = new GridRange(new CellAddress(sheet.Id, 6, 6), new CellAddress(sheet.Id, 7, 7));
            var active = new CellAddress(sheet.Id, 7, 7);
            window.Session.SelectRanges(second, [first, second], active);
            try
            {
                var args = new KeyEventArgs { Key = Key.Space, KeyModifiers = modifiers };
                await window.RaiseKeyDownForTest(args);
                args.Handled.Should().BeTrue();
                window.Session.ActiveCell.Should().Be(active);
                window.Session.SelectedRanges.Should().HaveCount(2);
                foreach (var area in window.Session.SelectedRanges)
                    (columns ? area.RowCount : area.ColCount).Should().Be(columns ? CellAddress.MaxRow : CellAddress.MaxCol);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task WholeColumnsShortcutCombinesOverlappingExpandedAreas()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.ActiveSheet;
            var first = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 3, 3));
            var second = new GridRange(new CellAddress(sheet.Id, 6, 3), new CellAddress(sheet.Id, 7, 4));
            var active = new CellAddress(sheet.Id, 7, 4);
            window.Session.SelectRanges(second, [first, second], active);
            try
            {
                await window.RaiseKeyDownForTest(new KeyEventArgs { Key = Key.Space, KeyModifiers = KeyModifiers.Control });
                var area = window.Session.SelectedRanges.Should().ContainSingle().Subject;
                area.Start.Col.Should().Be(2);
                area.End.Col.Should().Be(4);
                window.Session.ActiveCell.Should().Be(active);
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
