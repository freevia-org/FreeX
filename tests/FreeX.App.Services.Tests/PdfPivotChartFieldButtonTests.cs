using FluentAssertions;
using Free.Shared.Drawing;
using Free.Shared.Pdf;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PdfPivotChartFieldButtonTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PrintedFieldButtons_HaveAuthoredGeometryAndNeutralColorsAtHalfScale(bool blackAndWhite)
    {
        var fixture = Export(blackAndWhite: blackAndWhite);
        fixture.Bounds.Height.Should().BeApproximately(120, 0.00001,
            "the 240-unit chart is printed at 50 percent");
        var buttons = ButtonGroups(fixture.Page).Should().ContainSingle().Subject;
        var fills = buttons.Ops.OfType<PdfFillRect>().ToArray();
        var borders = buttons.Ops.OfType<PdfStrokeRect>().ToArray();
        var labels = buttons.Ops.OfType<PdfText>().ToArray();
        labels.Select(label => label.Text).Should().Equal("Pivot Sales", "Axis Fields", "Values");
        fills.Should().HaveCount(3);
        borders.Should().HaveCount(3);

        // FixedTextMeasurer gives 5 authored units per character at font size 10.
        // Buttons add ten horizontal and six vertical units of chrome; the text height is 12.
        var left = 4d;
        for (var index = 0; index < labels.Length; index++)
        {
            var label = labels[index];
            var width = label.Text.Length * 5 + 10;
            var fill = fills[index];
            fill.Color.Should().Be(new PdfColor(242, 242, 242));
            borders[index].Color.Should().Be(new PdfColor(128, 128, 128));
            label.Color.Should().Be(new PdfColor(64, 64, 64));
            fill.X.Should().BeApproximately((fixture.Bounds.Left + left * fixture.ChartScaleX) * fixture.PageScaleX, 0.00001);
            fill.Y.Should().BeApproximately(fixture.Page.HeightPoints -
                (fixture.Bounds.Top + 22 * fixture.ChartScaleY) * fixture.PageScaleY, 0.00001);
            fill.Width.Should().BeApproximately(width * fixture.ChartScaleX * fixture.PageScaleX, 0.00001);
            fill.Height.Should().BeApproximately(18 * fixture.ChartScaleY * fixture.PageScaleY, 0.00001);
            borders[index].X.Should().BeApproximately(fill.X, 0.00001);
            borders[index].Y.Should().BeApproximately(fill.Y, 0.00001);
            borders[index].Width.Should().BeApproximately(fill.Width, 0.00001);
            borders[index].Height.Should().BeApproximately(fill.Height, 0.00001);
            label.X.Should().BeApproximately((fixture.Bounds.Left + (left + 5) * fixture.ChartScaleX) * fixture.PageScaleX, 0.00001);
            label.Y.Should().BeApproximately(fixture.Page.HeightPoints -
                (fixture.Bounds.Top + 17 * fixture.ChartScaleY) * fixture.PageScaleY, 0.00001);
            label.FontSize.Should().BeApproximately(10 * fixture.ChartScaleY * fixture.PageScaleY, 0.00001);
            left += width + 2;
        }

        buttons.X.Should().BeApproximately(fixture.Bounds.Left * fixture.PageScaleX, 0.00001);
        buttons.Width.Should().BeApproximately(fixture.Bounds.Width * fixture.PageScaleX, 0.00001);
        buttons.Height.Should().BeApproximately(fixture.Bounds.Height * fixture.PageScaleY, 0.00001,
            "field labels must be clipped to the printed chart rather than extend into worksheet content");
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void NonPivotChartsAndTheMasterVisibilitySwitch_EmitNoFieldButtons(bool isPivotChart, bool showButtons)
    {
        var fixture = Export(chart =>
        {
            chart.IsPivotChart = isPivotChart;
            chart.ShowPivotChartFieldButtons = showButtons;
        });
        ButtonGroups(fixture.Page).Should().BeEmpty();
        Flatten(fixture.Page.Ops).OfType<PdfText>().Select(text => text.Text)
            .Should().NotContain(new[] { "Pivot Sales", "Axis Fields", "Values" });
    }

    [Theory]
    [InlineData(true, false, false, "Pivot Sales")]
    [InlineData(false, true, false, "Axis Fields")]
    [InlineData(false, false, true, "Values")]
    [InlineData(false, true, true, "Axis Fields|Values")]
    [InlineData(true, false, true, "Pivot Sales|Values")]
    [InlineData(true, true, false, "Pivot Sales|Axis Fields")]
    [InlineData(false, false, false, "")]
    public void Subflags_ControlWhichLabelsArePrintedAndPackRemainingButtonsFromTheInset(
        bool reportFilter, bool axis, bool values, string expected)
    {
        var fixture = Export(chart =>
        {
            chart.ShowPivotChartReportFilterButtons = reportFilter;
            chart.ShowPivotChartAxisFieldButtons = axis;
            chart.ShowPivotChartValueFieldButtons = values;
        });
        var groups = ButtonGroups(fixture.Page).ToArray();
        string[] expectedLabels = expected.Length == 0 ? [] : expected.Split('|');
        groups.SelectMany(group => group.Ops).OfType<PdfText>().Select(text => text.Text)
            .Should().Equal(expectedLabels);
        if (expectedLabels.Length == 0)
        {
            groups.Should().BeEmpty();
            return;
        }

        var firstBox = groups.Should().ContainSingle().Subject.Ops.OfType<PdfFillRect>().First();
        firstBox.X.Should().BeApproximately((fixture.Bounds.Left + 4 * fixture.ChartScaleX) * fixture.PageScaleX, 0.00001,
            "turning off earlier field types must not leave an empty button slot");
    }

    [Theory]
    [InlineData(null, "PivotTable")]
    [InlineData("", "PivotTable")]
    [InlineData("   ", "PivotTable")]
    [InlineData("Quarterly Pivot", "Quarterly Pivot")]
    public void ReportFilterButton_UsesThePivotNameOrTheBlankNameFallback(string? pivotName, string expected)
    {
        var fixture = Export(chart => chart.PivotTableName = pivotName);
        var labels = ButtonGroups(fixture.Page).Should().ContainSingle().Subject.Ops.OfType<PdfText>().ToArray();
        labels.Select(text => text.Text).Should().Equal(expected, "Axis Fields", "Values");
        labels[0].Text.Should().NotBeNullOrWhiteSpace();
    }

    private static Fixture Export(Action<ChartModel>? configure = null, bool blackAndWhite = false)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ScaleToFit = new WorksheetScaleToFit(50, null, null);
        sheet.PrintArea = GridRange.Parse("A1:L20", sheet.Id);
        sheet.PrintBlackAndWhite = blackAndWhite;
        // Keep source cells outside the printed area so their text cannot satisfy label assertions.
        sheet.SetCell(new CellAddress(sheet.Id, 40, 1), new TextValue("Period"));
        sheet.SetCell(new CellAddress(sheet.Id, 40, 2), new TextValue("Metric"));
        for (uint row = 41; row <= 43; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Group {row - 40}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row - 30));
        }
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A40:B43", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            IsPivotChart = true, PivotTableName = "Pivot Sales",
            Left = 20, Top = 20, Width = 360, Height = 240, ShowLegend = false,
        };
        configure?.Invoke(chart);
        sheet.Charts.Add(chart);
        var measurer = new FixedTextMeasurer();
        var pagination = PagePaginationPlanner.Paginate(
            sheet.PrintArea.Value, sheet.ScaleToFit, sheet.PrintTitleRows, sheet.PrintTitleColumns,
            sheet.PaperSize, sheet.PageOrientation, sheet.PageMargins,
            sheet.RowHeights, sheet.DefaultRowHeight, sheet.ColumnWidths, sheet.DefaultColumnWidth,
            sheet.HeaderMargin, sheet.FooterMargin, sheet.RowPageBreaks, sheet.ColumnPageBreaks);
        var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pagination, 0, measurer)!;
        var bounds = layout.Charts.Should().ContainSingle().Subject.Bounds;
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook,
            PortablePdfExportPlanner.CreatePlan(printPlan, workbook), textMeasurer: measurer).Pages.First();
        return new Fixture(page, bounds, bounds.Width / chart.Width, bounds.Height / chart.Height,
            page.WidthPoints / layout.PageBounds.Width, page.HeightPoints / layout.PageBounds.Height);
    }

    private static IEnumerable<PdfClipGroup> ButtonGroups(PdfContentPage page) =>
        Flatten(page.Ops).OfType<PdfClipGroup>().Where(group =>
            group.Ops.OfType<PdfFillRect>().Any(rect => rect.Color == new PdfColor(242, 242, 242)));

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
                _ => null,
            };
            if (children is null)
                continue;
            foreach (var child in Flatten(children))
                yield return child;
        }
    }

    private sealed record Fixture(PdfContentPage Page, LayoutRect Bounds,
        double ChartScaleX, double ChartScaleY, double PageScaleX, double PageScaleY);

    private sealed class FixedTextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) =>
            string.IsNullOrEmpty(text) ? TextSize.Empty : new TextSize(text.Length * fontSize / 2, fontSize * 1.2);
    }
}
