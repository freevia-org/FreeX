using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PdfChartAxisExtentTests
{
    private sealed class FixedTextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) =>
            string.IsNullOrEmpty(text) ? TextSize.Empty : new TextSize(text.Length * fontSize / 2, fontSize * 1.2);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(4, false)]
    [InlineData(1, true)]
    [InlineData(4, true)]
    public void PrintedAxesSpanTheirFullScales(int categoryCount, bool reverse)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ScaleToFit = new WorksheetScaleToFit(50, null, null);
        sheet.PrintArea = GridRange.Parse("A1:AB20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 40, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 40, 2), new TextValue("Sales"));
        for (uint i = 1; i <= categoryCount; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 40 + i, 1), new TextValue($"Group {i}"));
            sheet.SetCell(new CellAddress(sheet.Id, 40 + i, 2), new NumberValue(i * 7));
        }

        var chart = new ChartModel
        {
            Type = ChartType.Line,
            DataRange = GridRange.Parse($"A40:B{40 + categoryCount}", sheet.Id),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            Left = 20, Top = 20, Width = 360, Height = 240, ShowLegend = false,
            XAxisLineColor = new CellColor(210, 30, 40),
            YAxisLineColor = new CellColor(20, 170, 60),
            XAxisMajorTickStyle = ChartAxisTickStyle.None,
            XAxisMinorTickStyle = ChartAxisTickStyle.None,
            YAxisMajorTickStyle = ChartAxisTickStyle.None,
            YAxisMinorTickStyle = ChartAxisTickStyle.None,
            XAxisReverseOrder = reverse,
            YAxisReverseOrder = reverse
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
        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        plan.IsReady.Should().BeTrue(plan.StatusText);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(
            workbook, PortablePdfExportPlanner.CreatePlan(plan, workbook), textMeasurer: measurer).Pages.First();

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
        var chartLayout = ChartLayoutEngine.Layout(request);
        var category = chartLayout.CategoryAxis!;
        var value = chartLayout.ValueAxis!;
        var sx = page.WidthPoints / layout.PageBounds.Width;
        var sy = page.HeightPoints / layout.PageBounds.Height;
        double X(double x) => (bounds.Left + x * bounds.Width / chart.Width) * sx;
        double Y(double y) => page.HeightPoints - (bounds.Top + y * bounds.Height / chart.Height) * sy;

        var lines = Flatten(page.Ops).OfType<PdfLine>().ToArray();
        var xLine = lines.Where(l => l.Color == new PdfColor(210, 30, 40))
            .OrderByDescending(l => Math.Abs(l.X2 - l.X1)).First();
        xLine.X1.Should().BeApproximately(X(category.Scale.ScreenMin), 0.00001);
        xLine.X2.Should().BeApproximately(X(category.Scale.ScreenMax), 0.00001);
        xLine.Y1.Should().BeApproximately(Y(category.LinePosition), 0.00001);
        xLine.Y2.Should().BeApproximately(Y(category.LinePosition), 0.00001);

        var yLine = lines.Where(l => l.Color == new PdfColor(20, 170, 60))
            .OrderByDescending(l => Math.Abs(l.Y2 - l.Y1)).First();
        yLine.X1.Should().BeApproximately(X(value.LinePosition), 0.00001);
        yLine.X2.Should().BeApproximately(X(value.LinePosition), 0.00001);
        yLine.Y1.Should().BeApproximately(Y(value.Scale.ScreenMin), 0.00001);
        yLine.Y2.Should().BeApproximately(Y(value.Scale.ScreenMax), 0.00001);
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
