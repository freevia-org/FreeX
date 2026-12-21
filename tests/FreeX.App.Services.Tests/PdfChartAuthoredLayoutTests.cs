using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PdfChartAuthoredLayoutTests
{
    private sealed class FixedTextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) =>
            string.IsNullOrEmpty(text) ? TextSize.Empty : new TextSize(text.Length * fontSize / 2, fontSize * 1.2);
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Line)]
    public void PrintedChartPreservesAuthoredPlotProportionsAcrossGridWidths(ChartType type)
    {
        (double X, double Y, double Width, double Height) PlotAtColumnWidth(double columnWidth)
        {
            var workbook = new Workbook();
            var sheet = workbook.AddSheet("Sheet1");
            sheet.DefaultColumnWidth = columnWidth;
            sheet.ScaleToFit = new WorksheetScaleToFit(50, null, null);
            sheet.PrintArea = GridRange.Parse("A1:AB20", sheet.Id);
            sheet.SetCell(new CellAddress(sheet.Id, 40, 1), new TextValue("Category"));
            sheet.SetCell(new CellAddress(sheet.Id, 40, 2), new TextValue("Sales"));
            for (uint row = 41; row <= 44; row++)
            {
                sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Group {row - 39}"));
                sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 7));
            }
            var chart = new ChartModel
            {
                Type = type, DataRange = GridRange.Parse("A40:B44", sheet.Id),
                FirstRowIsHeader = true, FirstColIsCategories = true,
                Left = 20, Top = 20, Width = 360, Height = 240, ShowLegend = false,
                PlotAreaFillColor = new CellColor(210, 30, 40)
            };
            sheet.Charts.Add(chart);
            var measurer = new FixedTextMeasurer();
            var pagination = PagePaginationPlanner.Paginate(
                sheet.PrintArea.Value, sheet.ScaleToFit, sheet.PrintTitleRows, sheet.PrintTitleColumns,
                sheet.PaperSize, sheet.PageOrientation, sheet.PageMargins,
                sheet.RowHeights, sheet.DefaultRowHeight, sheet.ColumnWidths, sheet.DefaultColumnWidth,
                sheet.HeaderMargin, sheet.FooterMargin, sheet.RowPageBreaks, sheet.ColumnPageBreaks);
            var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pagination, 0, measurer)!;
            var bounds = layout.Charts.Should().ContainSingle().Subject.Bounds;
            bounds.Height.Should().BeApproximately(chart.Height * 0.5, 0.00001);
            var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
                workbook, new WorkbookExportPrintIntent(
                    WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
            printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
            var page = WorkbookPdfContentBuilder.BuildWithPageSetup(
                workbook, PortablePdfExportPlanner.CreatePlan(printPlan, workbook), textMeasurer: measurer)
                .Pages.Should().ContainSingle().Subject;
            var plot = Flatten(page.Ops).OfType<PdfFillRect>()
                .Where(op => op.Color == new PdfColor(210, 30, 40)).Should().ContainSingle().Subject;
            ChartLayoutRequestBuilder.ChartCellValueAccessor readCell =
                (uint row, uint col, out ScalarValue? raw, out double value, out string display) =>
                {
                    raw = sheet.GetValue(row, col);
                    display = raw?.ToString() ?? "";
                    return ChartRenderPolicyPlanner.TryGetNumericValue(raw, display, out value);
                };
            var request = ChartLayoutRequestBuilder.TryBuild(chart,
                new PlotRect(28, 28, chart.Width - 56, chart.Height - 56), readCell, measurer,
                sheet, ChartSeriesNameResolver.Create(workbook, chart), ChartSeriesValueResolver.Create(workbook, chart))!
                .WithChartSize(chart.Width, chart.Height);
            var expected = ChartLayoutEngine.Layout(request).PlotArea;
            var sx = page.WidthPoints / layout.PageBounds.Width;
            var sy = page.HeightPoints / layout.PageBounds.Height;
            var category = Flatten(page.Ops).OfType<PdfText>().First(text => text.Text == "Group 2");
            category.FontSize.Should().BeApproximately(
                ChartAxisLabelStyle.FontSize(chart, horizontal: true) * sy * bounds.Height / chart.Height, 0.00001);
            var actual = ((plot.X / sx - bounds.Left) / bounds.Width,
                ((page.HeightPoints - plot.Y - plot.Height) / sy - bounds.Top) / bounds.Height,
                plot.Width / sx / bounds.Width, plot.Height / sy / bounds.Height);
            actual.Item1.Should().BeApproximately(expected.Left / chart.Width, 0.00001);
            actual.Item2.Should().BeApproximately(expected.Top / chart.Height, 0.00001);
            actual.Item3.Should().BeApproximately(expected.Width / chart.Width, 0.00001);
            actual.Item4.Should().BeApproximately(expected.Height / chart.Height, 0.00001);
            return actual;
        }

        var narrow = PlotAtColumnWidth(2);
        var wide = PlotAtColumnWidth(8);
        narrow.X.Should().BeApproximately(wide.X, 0.00001);
        narrow.Y.Should().BeApproximately(wide.Y, 0.00001);
        narrow.Width.Should().BeApproximately(wide.Width, 0.00001);
        narrow.Height.Should().BeApproximately(wide.Height, 0.00001);
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> ops)
    {
        foreach (var op in ops)
        {
            yield return op;
            var children = op switch
            {
                PdfClipGroup clip => clip.Ops,
                PdfOpacityGroup opacity => opacity.Ops,
                PdfRotationGroup rotation => rotation.Ops,
                _ => null
            };
            if (children is null)
                continue;
            foreach (var child in Flatten(children))
                yield return child;
        }
    }
}
