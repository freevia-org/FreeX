using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

/// <summary>
/// Regression coverage for the printed/exported counterpart of the r141 chart hidden-data leak. The
/// on-screen chart reads <c>ViewportService.BuildChartDataCells</c>, which OMITS cells in hidden rows/
/// columns when <see cref="ChartModel.ShowDataInHiddenRowsAndColumns"/> is off. The print/PDF chart
/// text overlays (<see cref="PrintChartTextOverlayPlanner"/>) instead seed their lookup from a
/// PAGE-scoped cell lookup and only overlay the chart data cells on top, so anything the chart data
/// cells omit falls through to the page's un-filtered real value:
///
/// <list type="bullet">
/// <item>the portable page-model path (<see cref="PageContentRenderModelBuilder"/>, used by the
/// Avalonia print preview and by <c>WorkbookPdfContentBuilder</c>'s PDF export on BOTH platforms)
/// passed <c>chartDataCells: null</c> and a lookup that added every cell of the chart's DataRange
/// unconditionally -- so plain (non-merged) hidden rows/columns leaked into printed data labels,
/// tick labels and legend entries;</item>
/// <item>the WPF path (<c>PrintRenderer.ChartTextOverlays</c>) seeds from <c>ViewportModel.Cells</c>,
/// which deliberately retains hidden merge-ANCHOR rows -- the exact r141 cell class.</item>
/// </list>
///
/// Both are exercised below with real production types (real <see cref="Workbook"/>/<see cref="Sheet"/>,
/// real <see cref="ViewportService"/>), not a hand-built lookup.
/// </summary>
public sealed class PageContentRenderModelBuilderChartHiddenDataOverlayTests
{
    [Fact]
    public void Build_PrintedMultilineLabelKeepsBlankLineSpacing()
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        var chart = sheet.Charts.Single();
        chart.ShowDataLabels = false;
        chart.PointDataLabelFormats = [new(0, 0, CustomTextXml: """
            <c:tx xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                  xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:rich><a:bodyPr/><a:p><a:r><a:t>First</a:t></a:r><a:br/><a:br/>
                <a:r><a:t>Last</a:t></a:r></a:p></c:rich>
            </c:tx>
            """)];
        var layout = PageContentRenderModelBuilder.Build(workbook, sheet, Paginate(sheet), 0, Measurer)!;
        var overlays = layout.Charts.Single().TextOverlays;
        var first = overlays.Single(item => item.Text == "First");
        var last = overlays.Single(item => item.Text == "Last");
        last.Y.Should().BeGreaterThan(first.Y + first.FontSize);
        last.X.Should().BeGreaterThan(first.X);
    }

    private const string HiddenCategory = "Zeta";
    private const double HiddenValue = 777777;
    private static readonly FakeTextMeasurer Measurer = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_RepeatsChartAnchoredInPrintTitleBand(bool columns)
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        var chart = sheet.Charts.Single();
        if (columns)
        {
            sheet.PrintTitleColumns = new WorksheetRepeatRange(1, 1);
            sheet.ColumnPageBreaks.Add(3);
            chart.Left = 4;
            chart.Top = 24;
            chart.Width = 110;
            chart.Height = 10;
        }
        else
        {
            sheet.PrintTitleRows = new WorksheetRepeatRange(1, 1);
            sheet.RowPageBreaks.Add(5);
            chart.Left = 24;
            chart.Top = 4;
            chart.Width = 30;
            chart.Height = 40;
        }

        var pagination = Paginate(sheet);
        pagination.PageCount.Should().BeGreaterThan(1);
        var first = PageContentRenderModelBuilder.Build(workbook, sheet, pagination, 0, Measurer)!;
        var later = PageContentRenderModelBuilder.Build(workbook, sheet, pagination, 1, Measurer)!;
        var firstChart = first.Charts.Should().ContainSingle().Subject;
        var laterChart = later.Charts.Should().ContainSingle().Subject;
        laterChart.Bounds.Should().Be(firstChart.Bounds);
        laterChart.BodyClip.Should().NotBeNull();
        if (columns)
            laterChart.BodyClip!.Value.Right.Should().BeLessThan(laterChart.Bounds.Right);
        else
            laterChart.BodyClip!.Value.Bottom.Should().BeLessThan(laterChart.Bounds.Bottom);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_RepeatsChartInNonuniformTitleBandWithHiddenIndex(bool columns)
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        var chart = sheet.Charts.Single();
        chart.Width = 10;
        chart.Height = 5;
        double precedingGridSize;
        if (columns)
        {
            sheet.PrintTitleColumns = new WorksheetRepeatRange(2, 4);
            sheet.HiddenCols.Add(3);
            sheet.ColumnWidths[1] = 12;
            sheet.ColumnWidths[2] = 5;
            sheet.ColumnWidths[4] = 15;
            sheet.ColumnPageBreaks.Add(6);
            chart.Left = ChartAnchorGeometry.SumColumnPixels(sheet, 1, 3) + 2;
            chart.Top = 24;
            precedingGridSize = ColumnWidthPixelMapper.ColumnWidthToPixels(12);
        }
        else
        {
            sheet.PrintTitleRows = new WorksheetRepeatRange(2, 4);
            sheet.HiddenRows.Add(3);
            sheet.RowHeights[1] = 31;
            sheet.RowHeights[2] = 12;
            sheet.RowHeights[4] = 35;
            sheet.RowPageBreaks.Add(8);
            chart.Left = 24;
            chart.Top = ChartAnchorGeometry.SumRowPixels(sheet, 1, 3) + 2;
            precedingGridSize = 31;
        }

        var pagination = Paginate(sheet);
        var first = PageContentRenderModelBuilder.Build(workbook, sheet, pagination, 0, Measurer)!.Charts.Single();
        var later = PageContentRenderModelBuilder.Build(workbook, sheet, pagination, 1, Measurer)!.Charts.Single();
        var delta = columns ? first.Bounds.Left - later.Bounds.Left : first.Bounds.Top - later.Bounds.Top;
        delta.Should().BeApproximately(precedingGridSize, 0.001);
    }

    [Fact]
    public void Build_PrintedIndividualLabelsUseCurrentCellText()
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        var chart = sheet.Charts.Single();
        chart.ShowDataLabels = false;
        chart.PointDataLabelFormats = [new(0, 0, CustomTextXml:
            "<c:tx xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:strRef><c:f>$D$1</c:f><c:strCache><c:pt idx=\"0\"><c:v>Stale</c:v></c:pt></c:strCache></c:strRef></c:tx>")];
        var address = new CellAddress(sheet.Id, 1, 4);
        sheet.SetCell(address, new TextValue("Current"));
        BuildOverlayTexts(workbook, sheet).Should().Contain("Current").And.NotContain("Stale");
        sheet.SetCell(address, new TextValue("Edited"));
        BuildOverlayTexts(workbook, sheet).Should().Contain("Edited").And.NotContain("Stale");
    }

    [Fact]
    public void Build_PrintedChartOverlaysOmitHiddenRowDataWhenChartHidesIt()
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        sheet.HiddenRows.Add(3); // the row carrying HiddenCategory / HiddenValue

        var texts = BuildOverlayTexts(workbook, sheet);

        texts.Should().NotBeEmpty("the printed chart must still plan its own overlays");
        texts.Should().NotContain(text => text.Contains(HiddenCategory, StringComparison.Ordinal));
        texts.Should().NotContain(text => text.Contains("777777", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_PrintedChartOverlaysKeepHiddenRowDataWhenChartShowsIt()
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: true);
        sheet.HiddenRows.Add(3);

        var texts = BuildOverlayTexts(workbook, sheet);

        texts.Should().Contain(text => text.Contains(HiddenCategory, StringComparison.Ordinal));
    }

    [Fact]
    public void Build_PrintedChartOverlaysOmitHiddenColumnDataWhenChartHidesIt()
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        sheet.HiddenCols.Add(1); // the whole category column

        var texts = BuildOverlayTexts(workbook, sheet);

        texts.Should().NotBeEmpty();
        // Only the CATEGORY column is hidden here, so the (visible) value column still plots -- the
        // category text must fall back to the ordinal placeholder instead of the hidden cell text,
        // exactly as ViewportService.BuildChartDataCells's per-cell row/col predicate implies.
        texts.Should().NotContain(text => text.Contains(HiddenCategory, StringComparison.Ordinal));
        texts.Should().NotContain(text => text.Contains("Jan", StringComparison.Ordinal));
        texts.Should().Contain("1");
    }

    [Fact]
    public void Build_PrintedChartCategoriesUseInheritedNumberFormats()
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(12));
        sheet.ColumnStyles[1] = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00" });

        BuildOverlayTexts(workbook, sheet).Should().Contain("12.00");
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Pie)]
    public void Build_PrintedChartOverlaysUseLiveIndependentReferences(ChartType type)
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        var other = workbook.AddSheet("Other, Sales");
        other.SetCell(new CellAddress(other.Id, 1, 2), new TextValue("Live sales"));
        other.SetCell(new CellAddress(other.Id, 2, 1), new TextValue("LiveCat"));
        other.SetCell(new CellAddress(other.Id, 2, 2), new NumberValue(123));
        other.SetCell(new CellAddress(other.Id, 3, 1), new TextValue("SecondCat"));
        other.SetCell(new CellAddress(other.Id, 3, 2), new NumberValue(456));
        var chart = sheet.Charts.Single();
        chart.Type = type;
        chart.VerbatimSeriesFormulas = [new ChartSeriesVerbatimFormulas(0, "'Other, Sales'!$B$2:$B$3", "'Other, Sales'!$A$2:$A$3", "'Other, Sales'!$B$1")];

        var texts = BuildOverlayTexts(workbook, sheet);
        texts.Should().Contain(text => text.Contains("LiveCat", StringComparison.Ordinal));
        texts.Should().NotContain(text => text.Contains("Zeta", StringComparison.Ordinal));
        if (type == ChartType.Column)
            texts.Should().Contain("Live sales");

        other.SetCell(new CellAddress(other.Id, 2, 1), new TextValue("UpdatedCat"));
        BuildOverlayTexts(workbook, sheet).Should().Contain(text => text.Contains("UpdatedCat", StringComparison.Ordinal));
        other.HiddenRows.Add(2);
        var visible = BuildOverlayTexts(workbook, sheet);
        visible.Should().NotContain(text => text.Contains("UpdatedCat", StringComparison.Ordinal));
        visible.Should().Contain(text => text.Contains("SecondCat", StringComparison.Ordinal));
        chart.ShowDataInHiddenRowsAndColumns = true;
        BuildOverlayTexts(workbook, sheet).Should().Contain(text => text.Contains("UpdatedCat", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_PrintedChartOverlaysResolveSheetScopedNames()
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        var other = workbook.AddSheet("Other");
        other.SetCell(new CellAddress(other.Id, 1, 1), new TextValue("ScopedCat"));
        other.SetCell(new CellAddress(other.Id, 1, 2), new NumberValue(17));
        workbook.DefineNamedRange("SalesValues", GridRange.Parse("B2:B4", sheet.Id));
        workbook.DefineNamedRange("SalesValues", GridRange.Parse("B1:B1", other.Id), null, other.Id);
        workbook.DefineNamedRange("SalesLabels", GridRange.Parse("A1:A1", other.Id), null, other.Id);
        sheet.Charts.Single().VerbatimSeriesFormulas =
            [new ChartSeriesVerbatimFormulas(0, "Other!SalesValues", "Other!SalesLabels", null)];

        BuildOverlayTexts(workbook, sheet).Should().Contain(text => text.Contains("ScopedCat", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Pie)]
    public void Build_PrintedCellLabelsFollowLiveVisibleSourcePoints(ChartType type)
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        var labels = workbook.AddSheet("Labels, Sales");
        labels.SetCell(new CellAddress(labels.Id, 1, 1), new TextValue("First label"));
        labels.SetCell(new CellAddress(labels.Id, 2, 1), new TextValue("Hidden label"));
        labels.SetCell(new CellAddress(labels.Id, 3, 1), new TextValue("Third label"));
        var chart = sheet.Charts.Single();
        chart.Type = type;
        chart.ShowDataLabels = false;
        chart.RangeDataLabels = [new(0, 0, "Stale label")];
        chart.SeriesRangeDataLabels = [new(0, "'Labels, Sales'!$A$1:$A$3", 3, [])];
        sheet.HiddenRows.Add(3);

        var texts = BuildOverlayTexts(workbook, sheet);
        texts.Should().Contain("First label").And.Contain("Third label");
        texts.Should().NotContain("Hidden label").And.NotContain("Stale label");
        labels.SetCell(new CellAddress(labels.Id, 3, 1), new TextValue("Edited label"));
        BuildOverlayTexts(workbook, sheet).Should().Contain("Edited label");
        chart.RangeDataLabels.Single().Text.Should().Be("Stale label");
    }

    [Fact]
    public void Build_PrintedChartOverlaysUseCachedSeriesForSyntheticRanges()
    {
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        var chart = sheet.Charts.Single();
        chart.DataRange = GridRange.Parse("A1:A1", sheet.Id);
        chart.EmbeddedSeriesData =
        [
            new ChartEmbeddedSeriesData(0, "Cached sales", ["CacheA", "CacheB"], [12, 24])
        ];

        var texts = BuildOverlayTexts(workbook, sheet);
        texts.Should().Contain("Cached sales");
        texts.Should().Contain(text => text.Contains("CacheA", StringComparison.Ordinal));
        texts.Should().NotContain(text => text.Contains("Zeta", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_WpfPrintPathOverlaysOmitHiddenMergeAnchorRowData()
    {
        // The WPF print renderer seeds PrintChartTextOverlayPlanner from ViewportModel.Cells and
        // ViewportModel.ChartDataCells. A hidden merge-ANCHOR row with a still-visible remainder is
        // deliberately kept in ViewportModel.Cells (ViewportService.BuildRowMetrics), so it reaches
        // the planner as a real page cell.
        //
        // Two independent mechanisms now keep it out of the printed overlays, and this test guards
        // both ends of that: ViewportService.BuildChartDataCells claims the anchor's key with a BLANK
        // placeholder (the r141 fix, which exists precisely so a page-cell fallback cannot re-admit
        // the value), and BuildCellLookup filters hidden cells out of the page seed. The placeholder
        // alone covers merge anchors only -- the plain hidden row/column cases above are the ones that
        // fail without the seed filter -- so this case is defense in depth against either mechanism
        // regressing on its own.
        var (workbook, sheet) = CreateChartWorkbook(showDataInHiddenRowsAndColumns: false);
        sheet.HiddenRows.Add(3);
        sheet.ReplaceMergedRegions(
        [
            new GridRange(new CellAddress(sheet.Id, 3, 1), new CellAddress(sheet.Id, 4, 1)),
            new GridRange(new CellAddress(sheet.Id, 3, 2), new CellAddress(sheet.Id, 4, 2))
        ]);

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(TopRow: 1, LeftCol: 1, AvailableHeight: 2000, AvailableWidth: 2000));

        // Precondition: the leak source really is present in the page-scoped seed.
        var pageCellLookup = viewport.Cells.ToDictionary(cell => (cell.Row, cell.Col));
        pageCellLookup.Should().ContainKey((3u, 1u), "the hidden merge-anchor row stays in ViewportModel.Cells");
        pageCellLookup[(3u, 1u)].DisplayText.Should().Be(HiddenCategory,
            "the page seed carries the hidden anchor's REAL text -- that is the leak source");
        viewport.ChartDataCells.Where(cell => cell.Row == 3)
            .Should().OnlyContain(cell => cell.DisplayText == "",
                "ViewportService exposes hidden merge anchors only as blank placeholders, never as their real value");

        var texts = PrintChartTextOverlayPlanner.Build(
                sheet.Charts[0],
                workbook.Theme,
                new LayoutRect(0, 0, 380, 210),
                viewport.ChartDataCells,
                pageCellLookup,
                (text, fontSize) => new PrintChartOverlayTextMetrics(text.Length * fontSize * 0.6, text.Length * fontSize * 0.6),
                sheet)
            .Select(overlay => overlay.Text)
            .ToList();

        texts.Should().NotBeEmpty();
        texts.Should().NotContain(text => text.Contains(HiddenCategory, StringComparison.Ordinal));
        texts.Should().NotContain(text => text.Contains("777777", StringComparison.Ordinal));
    }

    private static IReadOnlyList<string> BuildOverlayTexts(Workbook workbook, Sheet sheet)
    {
        var layout = PageContentRenderModelBuilder.Build(
            workbook,
            sheet,
            Paginate(sheet),
            0,
            Measurer,
            new DateTime(2026, 1, 1));
        layout.Should().NotBeNull();
        return layout!.Charts
            .SelectMany(chart => chart.TextOverlays)
            .Select(overlay => overlay.Text)
            .ToList();
    }

    private static PagePaginationResult Paginate(Sheet sheet)
    {
        var printRange = sheet.PrintArea ?? sheet.GetUsedRange()
            ?? new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
        return PagePaginationPlanner.Paginate(
            printRange,
            sheet.ScaleToFit,
            sheet.PrintTitleRows,
            sheet.PrintTitleColumns,
            sheet.PaperSize,
            sheet.PageOrientation,
            sheet.PageMargins,
            sheet.RowPageBreaks,
            sheet.ColumnPageBreaks);
    }

    private static (Workbook Workbook, Sheet Sheet) CreateChartWorkbook(bool showDataInHiddenRowsAndColumns)
    {
        var workbook = new Workbook { Name = "Book1.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Jan"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(8));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue(HiddenCategory));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(HiddenValue));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("Mar"));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(11));
        sheet.PrintArea = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 20, 8));

        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
            Title = "Printed chart",
            Left = 24,
            Top = 24,
            Width = 380,
            Height = 210,
            ShowLegend = true,
            LegendPosition = ChartLegendPosition.Right,
            ShowDataLabels = true,
            ShowDataLabelCategoryName = true,
            ShowDataLabelValue = true,
            ShowDataInHiddenRowsAndColumns = showDataInHiddenRowsAndColumns
        });

        return (workbook, sheet);
    }
}
