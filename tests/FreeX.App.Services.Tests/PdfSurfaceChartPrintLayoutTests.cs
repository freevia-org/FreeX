using FluentAssertions;
using Free.Shared.Drawing;
using Free.Shared.Pdf;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PdfSurfaceChartPrintLayoutTests
{
    private sealed class FixedTextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) =>
            string.IsNullOrEmpty(text) ? TextSize.Empty : new TextSize(text.Length * fontSize / 2, fontSize * 1.2);
    }

    [Theory]
    [InlineData(ChartType.Surface)]
    [InlineData(ChartType.ThreeDSurface)]
    public void PrintedSurfaceScalesAuthoredGeometryInsteadOfRelayingOutAtGridWidth(ChartType type)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        // The print grid and chart anchor use different column-width conversions. A narrow
        // default width makes their difference visible without changing the chart's aspect.
        sheet.DefaultColumnWidth = 2;
        sheet.ScaleToFit = new WorksheetScaleToFit(null, 1, 1);
        sheet.PrintArea = GridRange.Parse("A1:AB20", sheet.Id);
        var categories = new[] { "North", "South", "East", "West" };
        double?[] sales = [8, 24, 15, 31];
        double?[] costs = [4, 12, 9, 18];
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Costs"));
        for (var i = 0; i < categories.Length; i++)
        {
            var row = (uint)i + 2;
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(categories[i]));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(sales[i]!.Value));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(costs[i]!.Value));
        }

        var chart = new ChartModel
        {
            Type = type, DataRange = GridRange.Parse("A1:C5", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            Left = 20, Top = 20, Width = 360, Height = 240, ShowLegend = false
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
        Math.Abs(bounds.Width - chart.Width).Should().BeGreaterThan(10, "the print grid must exercise a different width");

        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
            workbook, new WorkbookExportPrintIntent(
                WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(
            workbook, PortablePdfExportPlanner.CreatePlan(printPlan, workbook), textMeasurer: measurer)
            .Pages.Should().ContainSingle().Subject;

        // The preview lays out in authored coordinates before scaling the visual to the
        // page rectangle. Compare every PDF path vertex against that same layout.
        var geometry = SurfaceChartPlanner.Build(chart,
            [new ChartSeriesData { SeriesIndex = 0, Name = "Sales", Values = sales },
             new ChartSeriesData { SeriesIndex = 1, Name = "Costs", Values = costs }],
            categories, new LayoutRect(28, 28, chart.Width - 56, chart.Height - 56), measurer);
        var expected = geometry.Primitives.Where(p => p.Points.Count >= 2).ToArray();
        var paths = Flatten(page.Ops).OfType<PdfPath>().ToArray();
        paths.Should().HaveCount(expected.Length);
        var pageScaleX = page.WidthPoints / layout.PageBounds.Width;
        var pageScaleY = page.HeightPoints / layout.PageBounds.Height;
        for (var i = 0; i < expected.Length; i++)
        {
            var contour = paths[i].Contours.Should().ContainSingle().Subject;
            var actual = new[] { contour.Start }.Concat(contour.Segments.Select(s => s.End)).ToArray();
            actual.Should().HaveCount(expected[i].Points.Count);
            for (var j = 0; j < actual.Length; j++)
            {
                var point = expected[i].Points[j];
                actual[j].X.Should().BeApproximately(
                    (bounds.Left + point.X * bounds.Width / chart.Width) * pageScaleX, 0.00001);
                actual[j].Y.Should().BeApproximately(
                    page.HeightPoints - (bounds.Top + point.Y * bounds.Height / chart.Height) * pageScaleY, 0.00001);
            }
        }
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
