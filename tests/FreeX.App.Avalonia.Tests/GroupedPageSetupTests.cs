using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Headless;
using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class GroupedPageSetupTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplyPageSetup_UpdatesSelectedSheetsAndUndoesAsOneEdit(bool grouped)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                var session = window.Session;
                var first = session.ActiveSheet;
                var second = session.Workbook.AddSheet("Second");
                var outside = session.Workbook.AddSheet("Outside");
                if (grouped)
                    session.SelectSheetFromTab(second.Id, selectRange: false, toggle: true);

                session.GetCurrentGroupedEditSheetIds().Should()
                    .BeEquivalentTo(grouped ? new[] { first.Id, second.Id } : new[] { first.Id });
                var active = session.ActiveSheet;
                var fields = PageSetupDialogModel.FromSheet(active) with
                {
                    Orientation = WorksheetPageOrientation.Landscape,
                    ScalingMode = PageSetupScalingMode.FitToPages,
                    FitToWideText = "2",
                    FitToTallText = "1"
                };
                var apply = typeof(MainWindow).GetMethod(
                    "ApplyPageSetupFieldsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await (Task)apply.Invoke(window, [active, fields, PageSetupDialogAction.Ok])!;

                var fit = new WorksheetScaleToFit(null, 2, 1);
                first.PageOrientation.Should().Be(WorksheetPageOrientation.Landscape);
                first.ScaleToFit.Should().Be(fit);
                second.PageOrientation.Should().Be(grouped ? WorksheetPageOrientation.Landscape : WorksheetPageOrientation.Portrait);
                second.ScaleToFit.Should().Be(grouped ? fit : WorksheetScaleToFit.Default);
                outside.PageOrientation.Should().Be(WorksheetPageOrientation.Portrait);
                outside.ScaleToFit.Should().Be(WorksheetScaleToFit.Default);

                session.UndoLastEdit().Success.Should().BeTrue();
                first.PageOrientation.Should().Be(WorksheetPageOrientation.Portrait);
                first.ScaleToFit.Should().Be(WorksheetScaleToFit.Default);
                second.PageOrientation.Should().Be(WorksheetPageOrientation.Portrait);
                second.ScaleToFit.Should().Be(WorksheetScaleToFit.Default);
                outside.PageOrientation.Should().Be(WorksheetPageOrientation.Portrait);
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
