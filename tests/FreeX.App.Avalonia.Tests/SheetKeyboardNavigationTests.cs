using System.Reflection;
using Avalonia.Headless;
using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class SheetKeyboardNavigationTests
{
    [Theory]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public async Task MovingPastVisibleEdgePreservesGroupedSheets(int direction, bool extend)
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        await session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                window.Session.AddSheet();
                window.Session.AddSheet();
                var ids = window.Session.SheetTabs.Select(tab => tab.Id).ToArray();
                var edge = direction < 0 ? ids[0] : ids[^1];
                var neighbor = direction < 0 ? ids[1] : ids[^2];
                window.Session.SelectSheet(edge);
                window.Session.SelectSheetFromTab(neighbor, selectRange: false, toggle: true);
                window.Session.SelectSheetPreservingGroup(edge);
                var navigate = typeof(MainWindow).GetMethod("SelectAdjacentVisibleSheetFromKeyboard",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;

                navigate.Invoke(window, [direction, extend]).Should().Be(true);
                window.Session.ActiveSheet.Id.Should().Be(edge);
                window.Session.GetCurrentGroupedEditSheetIds().Should().BeEquivalentTo([edge, neighbor]);

                var focusTab = typeof(MainWindow).GetMethod("SelectSheetTabFromKeyboard",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                focusTab.Invoke(window, [edge, false]);
                window.Session.GetCurrentGroupedEditSheetIds().Should().BeEquivalentTo([edge, neighbor]);

                navigate.Invoke(window, [-direction, false]).Should().Be(true);
                window.Session.ActiveSheet.Id.Should().Be(neighbor);
                window.Session.GetCurrentGroupedEditSheetIds().Should().Equal(neighbor);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
