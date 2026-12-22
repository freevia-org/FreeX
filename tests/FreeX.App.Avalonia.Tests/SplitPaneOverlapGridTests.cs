using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class SplitPaneOverlapGridTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BuildSheetGrid_RendersOverlappingCellsHeadersAndSelectionInEachBand(
        bool splitRows, bool splitColumns)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var session = window.Session;
                var sheet = session.Workbook.AddSheet("Overlap");
                session.SelectSheet(sheet.Id);
                session.UpdateViewportSize(880, 1440);
                var a1 = new CellAddress(sheet.Id, 1, 1);
                sheet.SetCell(a1, new TextValue("Repeated"));
                session.SelectCell(a1);
                session.SetSplitPanes(splitRows ? 3u : null, splitColumns ? 3u : null)
                    .Success.Should().BeTrue();
                session.SetViewportOrigin(1, 1);
                session.ViewportOrigin.Should().Be((1u, 1u));

                var grid = FindInnerGrid(window.RebuildSheetGridForTest());
                var header = session.IsShowingHeadings ? 1 : 0;
                var rows = splitRows ? new[] { header, header + 2 } : new[] { header };
                var columns = splitColumns ? new[] { header, header + 2 } : new[] { header };
                var expectedSlots = rows.SelectMany(row => columns.Select(column => (row, column))).ToArray();

                var cells = WithId(grid, "Cell_A1").ToArray();
                cells.Select(Slot).Should().BeEquivalentTo(expectedSlots);
                WithId(grid, "WorksheetSelectionOutline").Select(Slot).Should().BeEquivalentTo(expectedSlots);
                WithId(grid, "WorksheetActiveCellBox").Select(Slot).Should().BeEquivalentTo(expectedSlots);

                if (session.IsShowingHeadings)
                {
                    HeaderSlots(grid, "RowHeader_1").Select(Grid.GetRow).Should().BeEquivalentTo(rows);
                    HeaderSlots(grid, "ColumnHeader_A").Select(Grid.GetColumn).Should().BeEquivalentTo(columns);
                }
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static IEnumerable<Control> WithId(Grid grid, string id) =>
        grid.Children.OfType<Control>().Where(control => AutomationProperties.GetAutomationId(control) == id);

    private static IEnumerable<Grid> HeaderSlots(Grid grid, string id) =>
        grid.Children.OfType<Grid>().Where(slot => WithId(slot, id).Any());

    private static (int Row, int Column) Slot(Control control) =>
        (Grid.GetRow(control), Grid.GetColumn(control));

    private static Grid FindInnerGrid(Control built) =>
        built is Grid { Background: not null } grid
            ? grid
            : ((Grid)built).Children.OfType<Grid>().First(child => child.Background is not null);
}
