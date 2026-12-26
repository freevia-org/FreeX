using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class EditCommitMergedDestinationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(Key.Enter, true)]
    [InlineData(Key.Tab, true)]
    [InlineData(Key.Enter, false)]
    [InlineData(Key.Tab, false)]
    public Task InlineCommit_SelectsEntireDestinationMerge(Key key, bool merged) => Session.Dispatch(() =>
    {
        var window = CreateWindow(out var sheet);
        try
        {
            var source = new CellAddress(sheet.Id, 1, 1);
            var destination = key == Key.Enter ? new CellAddress(sheet.Id, 2, 1) : new CellAddress(sheet.Id, 1, 2);
            var farCorner = key == Key.Enter ? new CellAddress(sheet.Id, 2, 2) : new CellAddress(sheet.Id, 1, 3);
            var expected = new GridRange(destination, merged ? farCorner : destination);
            if (merged)
                sheet.AddMergedRegion(expected);
            window.Session.SelectCell(source);
            window.BeginInlineCellEditForTest(source, "42", 2);
            var commit = new KeyEventArgs { Key = key, KeyModifiers = KeyModifiers.None };
            window.RaiseInlineCellEditorKeyDownForTest(commit);
            commit.Handled.Should().BeTrue();
            sheet.GetValue(source).Should().Be(new NumberValue(42));
            window.Session.ActiveCell.Should().Be(destination);
            window.Session.SelectedRange.Should().Be(expected);
            window.Session.SelectedRanges.Should().ContainSingle().Which.Should().Be(expected);
        }
        finally
        {
            Close(window);
        }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task InlineCommit_WithinSelectionStillCyclesWithoutCollapsing() => Session.Dispatch(() =>
    {
        var window = CreateWindow(out var sheet);
        try
        {
            var source = new CellAddress(sheet.Id, 2, 2);
            var range = new GridRange(source, new CellAddress(sheet.Id, 4, 2));
            window.Session.SelectAnchoredRange(source, range.End);
            window.BeginInlineCellEditForTest(source, "42", 2);
            window.RaiseInlineCellEditorKeyDownForTest(new KeyEventArgs { Key = Key.Enter });
            sheet.GetValue(source).Should().Be(new NumberValue(42));
            window.Session.ActiveCell.Should().Be(new CellAddress(sheet.Id, 3, 2));
            window.Session.SelectedRange.Should().Be(range);
        }
        finally
        {
            Close(window);
        }
        return true;
    }, CancellationToken.None);

    private static MainWindow CreateWindow(out Sheet sheet)
    {
        var window = new MainWindow([]);
        sheet = window.Session.Workbook.AddSheet("Merged destination");
        window.Session.SelectSheet(sheet.Id);
        window.Show();
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        window.UpdateLayout();
        return window;
    }

    private static void Close(MainWindow window)
    {
        window.AllowCloseWithoutDirtyPromptForParityCapture();
        window.Close();
    }
}
