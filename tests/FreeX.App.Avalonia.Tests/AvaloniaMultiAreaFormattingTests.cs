using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Headless;
using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaMultiAreaFormattingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task RibbonFormattingAndFillRetainAndUpdateBothAreas()
    {
        await Session.Dispatch(() =>
        {
            using var workbookSession = new WorkbookSessionFactory().CreateNew(viewportHeight: 720, viewportWidth: 1120);
            var window = new MainWindow([], workbookSession);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var first = GridRange.Parse("A1:A3", sheet.Id);
                var second = GridRange.Parse("E5:E7", sheet.Id);
                sheet.SetCell(first.Start, new NumberValue(10));
                sheet.SetCell(second.Start, new NumberValue(20));
                window.Session.SelectRanges(second, [first, second]);

                Invoke(window, "FillSelectedRange", FillCellsDirection.Down);
                window.Session.SelectedRanges.Should().Equal(first, second);
                sheet.GetValue(first.End).Should().Be(new NumberValue(10));
                sheet.GetValue(second.End).Should().Be(new NumberValue(20));

                Invoke(window, "ApplyRibbonFontSize", "18");
                Invoke(window, "ApplySelectedRangeBorderPreset", CellBorderPreset.Outside);
                window.Session.SelectedRanges.Should().Equal(first, second);
                foreach (var address in new[] { first.Start, second.Start })
                {
                    var styleId = sheet.GetCell(address)?.StyleId ?? sheet.GetStyleOnly(address.Row, address.Col)!.Value;
                    var style = window.Session.Workbook.GetStyle(styleId);
                    style.FontSize.Should().Be(18);
                    style.BorderTop.Style.Should().Be(BorderStyle.Thin);
                }
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static void Invoke(MainWindow window, string name, object argument) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [argument]);
}
