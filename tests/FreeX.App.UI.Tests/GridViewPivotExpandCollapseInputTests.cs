using System.Windows;
using FluentAssertions;
using FreeX.App.Presentation.PivotUI;
using FreeX.App.UI;
using FreeX.Core.Model;

namespace FreeX.App.UI.Tests;

public sealed class GridViewPivotExpandCollapseInputTests
{
    private static GridView CreateGrid()
    {
        var grid = new GridView
        {
            Width = 320,
            Height = 200,
            ShowHeaders = false,
            ShowGridLines = false,
            Viewport = new ViewportModel(
                [],
                [new RowMetric(1, 30, 0), new RowMetric(2, 30, 30)],
                [new ColMetric(1, 80, 0), new ColMetric(2, 80, 80), new ColMetric(3, 80, 160)]),
        };

        grid.Measure(new Size(320, 200));
        grid.Arrange(new Rect(0, 0, 320, 200));
        grid.UpdateLayout();
        return grid;
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ColumnButtonHit_RaisesTheOppositeExpandedState(bool isExpanded, bool expectedExpanded)
    {
        WpfTestThread.Run(() =>
        {
            var sheet = SheetId.New();
            var cell = new CellAddress(sheet, 1, 2);
            var grid = CreateGrid();
            grid.PivotColumnLabelAdornments =
            [new PivotColumnLabelAdornment(cell, ShowExpandCollapseButton: true, isExpanded)];

            CellAddress? requestedCell = null;
            bool? requestedExpanded = null;
            grid.PivotColumnLabelExpandCollapseRequested += (address, expanded) =>
            {
                requestedCell = address;
                requestedExpanded = expanded;
            };

            // Column 2 begins at x=80. Its rendered 8px control is offset 2px from that edge;
            // row 1 is 30px high, placing the control at y=11..19.
            grid.TryHandlePivotLabelExpandCollapseClick(new Point(86, 15)).Should().BeTrue();

            requestedCell.Should().Be(cell);
            requestedExpanded.Should().Be(expectedExpanded);
        });
    }

    [Fact]
    public void ClickOutsidePivotButtons_DoesNotRaiseAnExpandCollapseRequest()
    {
        WpfTestThread.Run(() =>
        {
            var grid = CreateGrid();
            var cell = new CellAddress(SheetId.New(), 1, 2);
            grid.PivotColumnLabelAdornments =
            [new PivotColumnLabelAdornment(cell, ShowExpandCollapseButton: true, IsExpanded: true)];
            var requested = false;
            grid.PivotColumnLabelExpandCollapseRequested += (_, _) => requested = true;

            grid.TryHandlePivotLabelExpandCollapseClick(new Point(120, 15)).Should().BeFalse();
            requested.Should().BeFalse();
        });
    }

    [Fact]
    public void HiddenColumnButton_DoesNotHandleTheClick()
    {
        WpfTestThread.Run(() =>
        {
            var grid = CreateGrid();
            grid.PivotColumnLabelAdornments =
            [new PivotColumnLabelAdornment(
                new CellAddress(SheetId.New(), 1, 2),
                ShowExpandCollapseButton: false,
                IsExpanded: true)];

            grid.TryHandlePivotLabelExpandCollapseClick(new Point(86, 15)).Should().BeFalse();
        });
    }

    [Fact]
    public void RowButtonHit_RaisesTheOppositeExpandedState()
    {
        WpfTestThread.Run(() =>
        {
            var cell = new CellAddress(SheetId.New(), 1, 1);
            var grid = CreateGrid();
            grid.PivotRowLabelAdornments =
            [new PivotRowLabelAdornment(cell, IndentLevel: 1, ShowExpandCollapseButton: true, IsExpanded: true)];
            CellAddress? requestedCell = null;
            bool? requestedExpanded = null;
            grid.PivotRowLabelExpandCollapseRequested += (address, expanded) =>
            {
                requestedCell = address;
                requestedExpanded = expanded;
            };

            // A one-level indent adds 8px to the usual 2px control inset in column 1.
            grid.TryHandlePivotLabelExpandCollapseClick(new Point(14, 15)).Should().BeTrue();

            requestedCell.Should().Be(cell);
            requestedExpanded.Should().BeFalse();
        });
    }
}
