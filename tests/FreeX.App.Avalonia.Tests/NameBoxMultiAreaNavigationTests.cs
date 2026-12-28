using System.Threading;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class NameBoxMultiAreaNavigationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData("A1,C3")]
    [InlineData("FirstArea,SecondArea")]
    [InlineData("'Fixture Sheet'!A1,'Fixture Sheet'!C3")]
    public async Task EnterSelectsBothAreasOnTheSameSheet(string reference)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                window.UpdateLayout();
                var sheet = window.Session.Workbook.AddSheet("Fixture Sheet");
                var first = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
                var second = new GridRange(new CellAddress(sheet.Id, 3, 3), new CellAddress(sheet.Id, 3, 3));
                window.Session.Workbook.DefineNamedRange("FirstArea", first);
                window.Session.Workbook.DefineNamedRange("SecondArea", second);
                window.Session.SelectSheet(sheet.Id);
                window.CellAddressBoxTextForTest = reference;
                window.RaiseCellAddressBoxKeyDownForTest(new KeyEventArgs { Key = Key.Enter });

                window.Session.ActiveCell.Should().Be(first.Start);
                window.Session.SelectedRange.Should().Be(first);
                window.Session.SelectedRanges.Should().Equal(first, second);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task EnterExpandsEachAreaToContainMergedCells()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.Workbook.AddSheet("MergedFixture");
                var first = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
                var merged = new GridRange(new CellAddress(sheet.Id, 3, 3), new CellAddress(sheet.Id, 4, 4));
                sheet.AddMergedRegion(merged);
                window.Session.SelectSheet(sheet.Id);
                window.CellAddressBoxTextForTest = "A1,C3";
                window.RaiseCellAddressBoxKeyDownForTest(new KeyEventArgs { Key = Key.Enter });

                window.Session.SelectedRanges.Should().Equal(first, merged);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task GoToRangesRejectsCrossSheetAreasWithoutChangingSelection()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("FirstFixture");
            var other = window.Session.Workbook.AddSheet("OtherFixture");
            window.Session.SelectSheet(sheet.Id);
            var initial = new CellAddress(sheet.Id, 5, 5);
            window.Session.SelectCell(initial);
            var selected = window.Session.SelectedRange;
            var areas = window.Session.SelectedRanges.ToArray();
            var first = new CellAddress(sheet.Id, 1, 1);
            var second = new CellAddress(other.Id, 3, 3);

            var result = window.Session.GoToRanges([new GridRange(first, first), new GridRange(second, second)]);

            result.Success.Should().BeFalse();
            window.Session.ActiveSheet.Id.Should().Be(sheet.Id);
            window.Session.ActiveCell.Should().Be(initial);
            window.Session.SelectedRange.Should().Be(selected);
            window.Session.SelectedRanges.Should().Equal(areas);
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }, CancellationToken.None);
    }
}
