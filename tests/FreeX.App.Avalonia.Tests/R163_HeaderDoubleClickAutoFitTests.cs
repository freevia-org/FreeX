using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Headless;

using FluentAssertions;

using FreeX.App.Presentation.GridInteraction;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// R163: physical double-click AutoFit must reach the same committed sizing path as WPF for both
/// axes. The long seeded values make a default-width/default-height result an observable failure.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class R163_HeaderDoubleClickAutoFitTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task HeaderAutoFit_GrowsLongColumnAndShrinksTallRow()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("HeaderAutoFitFixture");
                window.Session.SelectSheet(sheet.Id);
                sheet.SetCell(
                    new CellAddress(sheet.Id, 1, 1),
                    new TextValue("A deterministic long value proving physical header AutoFit routing"));

                var defaultColumnWidth = sheet.DefaultColumnWidth;
                InvokeAutoFitColumnFromHeader(window, 1);

                sheet.ColumnWidths[1].Should().BeGreaterThan(defaultColumnWidth);

                sheet.RowHeights[2] = sheet.DefaultRowHeight + 24;
                var tallRowHeight = sheet.RowHeights[2];
                InvokeAutoFitRowFromHeader(window, 2);

                sheet.RowHeights[2].Should().BeLessThan(tallRowHeight);
                sheet.RowHeights[2].Should().Be(sheet.DefaultRowHeight);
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
    [InlineData(true)]
    [InlineData(false)]
    public async Task HeaderResizePreviewRestoresDisjointBandsAndLeavesGapsUntouched(bool columns)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("ResizePreviewFixture");
                window.Session.SelectSheet(sheet.Id);
                var sizes = columns ? sheet.ColumnWidths : sheet.RowHeights;
                sizes[2] = 31;
                sizes[4] = 47;
                var snapshots = columns
                    ? new[] { GridResizePreviewPlanner.CaptureColumnSnapshot(sheet, 2, 2), GridResizePreviewPlanner.CaptureColumnSnapshot(sheet, 6, 6) }
                    : new[] { GridResizePreviewPlanner.CaptureRowSnapshot(sheet, 2, 2), GridResizePreviewPlanner.CaptureRowSnapshot(sheet, 6, 6) };
                var kindType = typeof(MainWindow).GetNestedType("HeaderResizeKind", BindingFlags.NonPublic)!;
                var dragType = typeof(MainWindow).GetNestedType("HeaderResizeDrag", BindingFlags.NonPublic)!;
                var kind = Enum.Parse(kindType, columns ? "Column" : "Row");
                var drag = Activator.CreateInstance(dragType, kind, 2u, 2u, 2u, window, null, 0d, 0d, snapshots)!;
                typeof(MainWindow).GetMethod("PreviewHeaderResize", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [drag, 96d]);

                sizes[2].Should().Be(sizes[6]);
                sizes[4].Should().Be(47);
                typeof(MainWindow).GetMethod("RestoreHeaderResizeOriginal", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [drag]);
                sizes.Should().ContainKey(2u).WhoseValue.Should().Be(31);
                sizes.Should().ContainKey(4u).WhoseValue.Should().Be(47);
                sizes.Should().NotContainKey(6u);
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
    [InlineData(true)]
    [InlineData(false)]
    public async Task HeaderAutoFitPreservesDisjointSelectedBands(bool columns)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("DisjointHeaderFixture");
                window.Session.SelectSheet(sheet.Id);
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A long first label\nsecond line\nthird line"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new TextValue("Another long label\nsecond line\nthird line"));
                var first = columns
                    ? new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, CellAddress.MaxRow, 1))
                    : new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, CellAddress.MaxCol));
                var second = columns
                    ? new GridRange(new CellAddress(sheet.Id, 1, 3), new CellAddress(sheet.Id, CellAddress.MaxRow, 3))
                    : new GridRange(new CellAddress(sheet.Id, 3, 1), new CellAddress(sheet.Id, 3, CellAddress.MaxCol));
                window.Session.SelectRanges(second, [first, second]);

                if (columns)
                    InvokeAutoFitColumnFromHeader(window, 1);
                else
                    InvokeAutoFitRowFromHeader(window, 1);

                window.Session.SelectedRanges.Should().Equal(first, second);
                if (columns)
                {
                    sheet.ColumnWidths[1].Should().BeGreaterThan(sheet.DefaultColumnWidth);
                    sheet.ColumnWidths[3].Should().BeGreaterThan(sheet.DefaultColumnWidth);
                }
                else
                {
                    sheet.RowHeights[1].Should().BeGreaterThan(sheet.DefaultRowHeight);
                    sheet.RowHeights[3].Should().BeGreaterThan(sheet.DefaultRowHeight);
                }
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
    public async Task HeaderAutoFitAcrossHiddenBoundary_UnhidesAndSizesContiguousSpan()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("HiddenBoundaryAutoFitFixture");
                window.Session.SelectSheet(sheet.Id);
                sheet.SetCell(
                    new CellAddress(sheet.Id, 1, 2),
                    new TextValue("A long value in the first hidden column"));
                sheet.SetCell(
                    new CellAddress(sheet.Id, 1, 3),
                    new TextValue("A longer value in the second hidden column"));
                sheet.HiddenCols.Add(2);
                sheet.HiddenCols.Add(3);

                InvokeAutoFitColumnFromHeader(window, 2);

                sheet.HiddenCols.Should().BeEmpty();
                sheet.ColumnWidths[2].Should().BeGreaterThan(sheet.DefaultColumnWidth);
                sheet.ColumnWidths[3].Should().BeGreaterThan(sheet.DefaultColumnWidth);
                window.Session.SelectedRange.Should().Be(
                    new GridRange(
                        new CellAddress(sheet.Id, 1, 2),
                        new CellAddress(sheet.Id, CellAddress.MaxRow, 3)));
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
    public async Task RowHeaderAutoFitAcrossHiddenBoundary_UnhidesAndSizesContiguousSpan()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("HiddenRowBoundaryAutoFitFixture");
                window.Session.SelectSheet(sheet.Id);
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Hidden row value"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Another hidden row value"));
                sheet.HiddenRows.Add(2);
                sheet.HiddenRows.Add(3);

                InvokeAutoFitRowFromHeader(window, 2);

                sheet.HiddenRows.Should().BeEmpty();
                // Excel fits one line of the default Aptos Narrow 11 font to 14.5pt.
                sheet.RowHeights[2].Should().BeApproximately(14.5 * 96.0 / 72.0, 0.01);
                sheet.RowHeights[3].Should().BeApproximately(14.5 * 96.0 / 72.0, 0.01);
                window.Session.SelectedRange.Should().Be(
                    new GridRange(
                        new CellAddress(sheet.Id, 2, 1),
                        new CellAddress(sheet.Id, 3, CellAddress.MaxCol)));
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
    public async Task VisibleRowResizeHandle_MapsFollowingHiddenRunThroughSharedPlanner()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("HiddenBoundaryHandleFixture");
                window.Session.SelectSheet(sheet.Id);
                sheet.HiddenRows.Add(4);
                sheet.HiddenRows.Add(5);

                var target = (uint)typeof(MainWindow)
                    .GetMethod("ResolveRowResizeHandleTarget", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [3u])!;

                target.Should().Be(4u);
                GridResizePreviewPlanner.GetRowResizeRange(sheet, selectedRange: null, target)
                    .Should().Be((4u, 5u));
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
    public void HiddenBoundaryResize_UsesNoOpClickAndAllowsPositiveDrag()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var rowHandle = source[
            source.IndexOf("private Control AddRowResizeHandle(", StringComparison.Ordinal)..
            source.IndexOf("private static Border CreateHeaderResizeHandle", StringComparison.Ordinal)];
        var commitResize = source[
            source.IndexOf("private void CommitHeaderResize(", StringComparison.Ordinal)..
            source.IndexOf("private void PreviewHeaderResize(", StringComparison.Ordinal)];

        rowHandle.Should().NotContain("if (displayedHeight <= 0)");
        rowHandle.Should().Contain("BeginHeaderResize(args, handle, HeaderResizeKind.Row, row, displayedHeight);");
        commitResize.Should().Contain("GridResizeSizePlanner.IsMeaningfulDrag(drag.StartPointer, pointer)");
        commitResize.Should().Contain("drag.Pointer.Capture(null);");
        commitResize.Should().Contain("if (!meaningfulDrag)");
        commitResize.Should().Contain("args.Handled = true;");

        var noOpGuard = commitResize.IndexOf("if (!meaningfulDrag)", StringComparison.Ordinal);
        var commandPath = commitResize.IndexOf(
            "if (drag.Kind == HeaderResizeKind.Column)", noOpGuard, StringComparison.Ordinal);
        commandPath.Should().BeGreaterThan(noOpGuard);
        var multiBandPath = commitResize.IndexOf("if (drag.Snapshots.Count > 1)", noOpGuard, StringComparison.Ordinal);
        multiBandPath.Should().BeGreaterThan(noOpGuard);
        commitResize[noOpGuard..multiBandPath]
            .Should().NotContain("_session.SetHeaderBandsSizePixels(")
            .And.NotContain("_session.SetColumnsWidthPixels(")
            .And.NotContain("_session.SetRowsHeightPixels(")
            .And.NotContain("RefreshShell(")
            .And.Contain("return;");
        commitResize.IndexOf("drag.Pointer.Capture(null);", StringComparison.Ordinal)
            .Should().BeLessThan(noOpGuard,
                "a no-movement click must release capture before taking the no-op return");
        var firstCommand = commitResize.IndexOf("_session.SetColumnsWidthPixels(", StringComparison.Ordinal);
        firstCommand.Should().BeGreaterThan(noOpGuard,
            "a no-movement collapsed click must exit before issuing a resize command");
    }

    private static void InvokeAutoFitColumnFromHeader(MainWindow window, uint col) =>
        typeof(MainWindow)
            .GetMethod("AutoFitColumnFromHeader", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [col]);

    private static void InvokeAutoFitRowFromHeader(MainWindow window, uint row) =>
        typeof(MainWindow)
            .GetMethod("AutoFitRowFromHeader", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [row]);

    private static string RepoFile(params string[] parts) =>
        TestWorkspaceFileLocator.ResolveFromDirectoryContainingFile(
            "FreeX.slnx", parts);
}
