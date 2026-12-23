using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Services;
using FreeX.Core.Model;
using CellAlignment = FreeX.Core.Model.HorizontalAlignment;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class WorksheetAlignmentIndentTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    private const int Indent = 3;
    private const string Sample = "FX";

    [Theory]
    [InlineData(CellAlignment.Center)]
    [InlineData(CellAlignment.Fill)]
    public Task CenterAndFill_IgnoreIndentInWorksheetAndPrintPreview(CellAlignment alignment) =>
        WithCells(alignment, Sample, (window, sheet, grid) =>
        {
            var baselineCell = Cell(grid, "B1");
            var indentedCell = Cell(grid, "B2");
            var baseline = Text(baselineCell);
            var indented = Text(indentedCell);
            baseline.Text.Should().NotBeNullOrEmpty();
            indented.Text.Should().Be(baseline.Text,
                "Fill must repeat across the same available width even when a stored indent is present");
            var first = InkBounds(baseline, baselineCell);
            var second = InkBounds(indented, indentedCell);
            second.Left.Should().BeApproximately(first.Left, 0.01);
            second.Right.Should().BeApproximately(first.Right, 0.01);
            if (alignment == CellAlignment.Center)
                ((second.Left + second.Right) / 2).Should().BeApproximately(indentedCell.Bounds.Width / 2, 0.01,
                    "WPF centers on the cell, without adding the stored indent to its left inset");
            else
                second.Left.Should().BeApproximately(2, 0.01,
                    "WPF Fill begins at the ordinary two-pixel cell inset");

            PrintPreviewPaginationContext.TryCreate(window.Session.Workbook, sheet, new AvaloniaTextMeasurer(), out var context)
                .Should().BeTrue();
            var page = MainWindow.BuildPreviewPageView(context, pageIndex: 0);
            Layout(page);
            var printed = page.GetVisualDescendants().OfType<SelectableTextBlock>()
                .Where(text => text.Text?.StartsWith(Sample, StringComparison.Ordinal) == true).ToArray();
            printed.Should().HaveCount(2);
            printed[1].Text.Should().Be(printed[0].Text);
            InkBounds(printed[1], page).Left.Should().BeApproximately(InkBounds(printed[0], page).Left, 0.01,
                "preview must retain the same alignment anchor for the same two cells");
        });

    [Theory]
    [InlineData(CellAlignment.Left, 24)]
    [InlineData(CellAlignment.Right, -24)]
    public Task LeftAndRight_KeepEightPixelIndentPerLevel(CellAlignment alignment, double expectedShift) =>
        WithCells(alignment, Sample, (_, _, grid) =>
        {
            var baselineCell = Cell(grid, "B1");
            var indentedCell = Cell(grid, "B2");
            var baseline = InkBounds(Text(baselineCell), baselineCell);
            var indented = InkBounds(Text(indentedCell), indentedCell);
            (indented.Left - baseline.Left).Should().BeApproximately(expectedShift, 0.01);
            (indented.Right - baseline.Right).Should().BeApproximately(expectedShift, 0.01);
            if (alignment == CellAlignment.Left)
                indented.Left.Should().BeApproximately(2 + Indent * 8, 0.01);
            else
                indented.Right.Should().BeApproximately(indentedCell.Bounds.Width - 2 - Indent * 8, 0.01);
        });

    [Fact]
    public Task CenteredOverflow_KeepsTheSameContinuationOriginWithStoredIndent() =>
        WithCells(CellAlignment.Center,
            "Centered text extending far past both edges of the worksheet column into its empty neighbors",
            (_, _, grid) =>
            {
                var overlay = grid.GetVisualDescendants().OfType<Canvas>().Single(canvas =>
                    AutomationProperties.GetAutomationId(canvas) == "WorksheetCellTextOverflowOverlay");
                var hosts = overlay.Children.OfType<Canvas>().ToArray();
                // Both rows spill on both sides. Each clipped continuation paints the same full text.
                hosts.Length.Should().BeGreaterThanOrEqualTo(2);
                hosts.Select(Canvas.GetTop).Distinct().Should().HaveCount(2,
                    "both worksheet rows must have visible overflow");
                var origins = hosts.Select(host =>
                {
                    var text = host.Children.OfType<TextBlock>().Single();
                    return Canvas.GetLeft(host) + Canvas.GetLeft(text);
                }).ToArray();
                foreach (var origin in origins.Skip(1))
                    origin.Should().BeApproximately(origins[0], 0.01);
                var first = Cell(grid, "B1");
                var second = Cell(grid, "B2");
                Text(second).Margin.Should().Be(Text(first).Margin,
                    "the clipped in-cell text and its continuations must use the same centered anchor");
            }, columnWidth: 12);

    private static Task WithCells(CellAlignment alignment, string value, Action<MainWindow, Sheet, Control> test,
        double columnWidth = 180) =>
        Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("IndentAnchors");
                sheet.ShowHeadings = false;
                sheet.ColumnWidths[2] = columnWidth;
                foreach (var row in new uint[] { 1, 2 })
                {
                    var address = new CellAddress(sheet.Id, row, 2);
                    sheet.SetCell(address, new TextValue(value));
                    sheet.GetCell(address)!.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle
                    {
                        HorizontalAlignment = alignment,
                        IndentLevel = row == 1 ? 0 : Indent,
                        FontName = "Arial",
                        FontSize = 12,
                    });
                }
                window.Session.SelectSheet(sheet.Id);
                window.Session.UpdateViewportSize(500, 1000);
                var grid = window.RebuildSheetGridForTest();
                Layout(grid);
                test(window, sheet, grid);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    private static void Layout(Control control)
    {
        control.Measure(new Size(1200, 900));
        control.Arrange(new Rect(0, 0, 1200, 900));
    }

    private static Border Cell(Control grid, string address) => grid.GetVisualDescendants().OfType<Border>()
        .Single(border => AutomationProperties.GetAutomationId(border) == "Cell_" + address);

    private static TextBlock Text(Control cell) => cell.GetVisualDescendants().OfType<TextBlock>().Single();

    private static (double Left, double Right) InkBounds(TextBlock text, Visual relativeTo)
    {
        var line = text.TextLayout.TextLines.Should().ContainSingle().Which;
        var transform = text.TransformToVisual(relativeTo);
        transform.Should().NotBeNull();
        var left = transform!.Value.Transform(new Point(line.Start, 0)).X;
        return (left, left + line.WidthIncludingTrailingWhitespace);
    }
}
