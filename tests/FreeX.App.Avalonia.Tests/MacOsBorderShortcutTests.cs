using Avalonia.Headless;
using Avalonia.Input;
using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class MacOsBorderShortcutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(Key.Up, CellBorderPreset.Top)]
    [InlineData(Key.Right, CellBorderPreset.Right)]
    [InlineData(Key.Down, CellBorderPreset.Bottom)]
    [InlineData(Key.Left, CellBorderPreset.Left)]
    [InlineData(Key.D0, CellBorderPreset.Outside)]
    public void MacChords_ResolveOnlyWithExactModifiers(Key key, CellBorderPreset preset)
    {
        var modifiers = KeyModifiers.Meta | KeyModifiers.Alt;
        MainWindow.GetMacBorderPreset(true, key, modifiers).Should().Be(preset);
        MainWindow.GetMacBorderPreset(false, key, modifiers).Should().BeNull();
        MainWindow.GetMacBorderPreset(true, key, modifiers | KeyModifiers.Shift).Should().BeNull();
        MainWindow.GetMacBorderPreset(true, key, KeyModifiers.Alt).Should().BeNull();
    }

    [Fact]
    public void MacOptionHyphen_ResolvesToClearOutside()
    {
        var modifiers = KeyModifiers.Meta | KeyModifiers.Alt;
        MainWindow.GetMacBorderPreset(true, Key.OemMinus, modifiers).Should().Be(CellBorderPreset.ClearOutside);
        MainWindow.GetMacBorderPreset(false, Key.OemMinus, modifiers).Should().BeNull();
    }

    [Theory]
    [InlineData(Key.Up, 2, 3, 0)]
    [InlineData(Key.Right, 3, 4, 1)]
    [InlineData(Key.Down, 4, 3, 2)]
    [InlineData(Key.Left, 3, 2, 3)]
    public async Task MacArrow_AppliesOnlySelectedOutsideEdgeAndUndoes(Key key, int row, int col, int edge)
    {
        if (!OperatingSystem.IsMacOS())
            return;

        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([], null!, null);
            var sheet = window.Session.Workbook.AddSheet("BorderShortcut");
            window.Session.SelectSheet(sheet.Id);
            var start = new CellAddress(sheet.Id, 2, 2);
            var end = new CellAddress(sheet.Id, 4, 4);
            window.Session.SelectRange(new GridRange(start, end));
            try
            {
                var args = new KeyEventArgs { Key = key, KeyModifiers = KeyModifiers.Meta | KeyModifiers.Alt };
                await window.RaiseKeyDownForTest(args);
                args.Handled.Should().BeTrue();
                var style = window.Session.Workbook.GetStyle(sheet.GetEffectiveStyleId((uint)row, (uint)col));
                var borders = new[] { style.BorderTop, style.BorderRight, style.BorderBottom, style.BorderLeft };
                borders[edge].Style.Should().Be(BorderStyle.Thin);
                var middleStyle = window.Session.Workbook.GetStyle(sheet.GetEffectiveStyleId(3, 3));
                new[] { middleStyle.BorderTop, middleStyle.BorderRight, middleStyle.BorderBottom, middleStyle.BorderLeft }
                    .Should().OnlyContain(border => border.Style == BorderStyle.None);
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                var restoredStyle = window.Session.Workbook.GetStyle(sheet.GetEffectiveStyleId((uint)row, (uint)col));
                new[] { restoredStyle.BorderTop, restoredStyle.BorderRight, restoredStyle.BorderBottom, restoredStyle.BorderLeft }
                    .Should().OnlyContain(border => border.Style == BorderStyle.None);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }
}
