using Avalonia;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using FreeX.App.Avalonia;
using FreeX.Core.Model;
using Geometry = FreeX.App.Avalonia.MergedCellDiagonalGeometry;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class MergedCellDiagonalGeometryTests
{
    [Fact]
    public void ScrolledFragment_UsesWholeMergeAndOffsetsFromAnchor()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet");
        var merge = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 5, 5));
        sheet.DefaultRowHeight = 20;
        sheet.RowHeights[3] = 30;
        sheet.DefaultColumnWidth = 8.43;
        sheet.ColumnWidths[3] = 15;

        var normal = Geometry.GetBounds(sheet, merge, 2, 2, 2, 2, 1, false);
        var scrolled = Geometry.GetBounds(sheet, merge, 4, 4, 2, 2, 1, false);
        var firstTwoColumns = ExcelColumnWidthConverter.ColumnWidthToPixels(8.43)
            + ExcelColumnWidthConverter.ColumnWidthToPixels(15);

        normal.Y.Should().Be(0);
        normal.Height.Should().Be(90);
        scrolled.X.Should().Be(-firstTwoColumns);
        scrolled.Y.Should().Be(-50);
        scrolled.Width.Should().Be(normal.Width);
        scrolled.Height.Should().Be(normal.Height);
    }

    [Fact]
    public void HiddenDimensions_AreCollapsedOnceAndZoomAndFormulaWidthsApply()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet") { DefaultRowHeight = 20 };
        var merge = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 4));
        sheet.HiddenRows.Add(1);
        sheet.FilterHiddenRows.Add(2);
        sheet.GroupHiddenRows.Add(2);
        sheet.RowHeights[2] = 100;
        sheet.HiddenCols.Add(1);
        sheet.GroupHiddenCols.Add(1);
        sheet.ColumnWidths[1] = 100;

        var bounds = Geometry.GetBounds(sheet, merge, 3, 2, 2, 2, 2, true);
        bounds.Y.Should().Be(0);
        bounds.Height.Should().Be(80);
        var columnWidth = ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.DefaultColumnWidth) * 4;
        bounds.X.Should().Be(0);
        bounds.Width.Should().Be(columnWidth * 3);
    }

    [Fact]
    public async Task DiagonalPanel_UsesLogicalEndpointsAndClipsToFragment()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        await session.Dispatch(() =>
        {
            var style = new CellStyle
            {
                BorderDiagonalDown = new CellBorder(BorderStyle.Thin),
                BorderDiagonalUp = new CellBorder(BorderStyle.Thin)
            };
            var panel = new CellBorderPanel(style, diagonalBounds: new Rect(-40, -20, 120, 80));
            panel.Measure(new Size(40, 30));
            panel.Arrange(new Rect(0, 0, 40, 30));

            panel.ClipToBounds.Should().BeTrue();
            var lines = panel.Children.OfType<Line>().ToArray();
            lines.Should().HaveCount(2);
            lines[0].StartPoint.Should().Be(new Point(-40, -20));
            lines[0].EndPoint.Should().Be(new Point(80, 60));
            lines[1].StartPoint.Should().Be(new Point(-40, 60));
            lines[1].EndPoint.Should().Be(new Point(80, -20));
        }, CancellationToken.None);
    }

}
