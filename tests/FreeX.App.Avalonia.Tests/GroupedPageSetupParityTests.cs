using System.Reflection;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class GroupedPageSetupParityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task PageSetup_AppliesToEveryGroupedSheet()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                var workbook = window.Session.Workbook;
                var first = workbook.AddSheet("PageSetupFirst");
                var second = workbook.AddSheet("PageSetupSecond");
                window.Session.SelectSheet(first.Id);
                window.Session.SelectSheetFromTab(second.Id, selectRange: false, toggle: true);
                window.Session.GetCurrentGroupedEditSheetIds().Should().BeEquivalentTo([first.Id, second.Id]);

                var fields = PageSetupDialogModel.FromSheet(second) with
                {
                    Orientation = WorksheetPageOrientation.Landscape
                };
                var apply = typeof(MainWindow).GetMethod(
                    "ApplyPageSetupFieldsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await (Task)apply.Invoke(window, [second, fields, PageSetupDialogAction.Ok])!;

                first.PageOrientation.Should().Be(WorksheetPageOrientation.Landscape);
                second.PageOrientation.Should().Be(WorksheetPageOrientation.Landscape);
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
